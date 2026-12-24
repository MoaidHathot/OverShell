# Run only from Invoke-LiveSessionTests.ps1 -HostUpgradeOnly. The real WPF
# review and confirmation buttons are invoked on the disposable desktop.
if (!$HostUpgradeOnly -or $tag -notmatch '^live-[0-9a-f]{32}$' -or $envBlock.OVERSHELL_SELFTEST_INSTANCE -ne $tag -or
    $envBlock.OVERSHELL_STATE_DIR -ne $state -or !$desktop) { throw 'Requires the isolated live-session runner' }
# The source host supplies prompt and delivery evidence. Two different builds
# can both support it (e.g. 0.13.0 -> 0.13.1); older hosts need manual review.
$sourceBuild=[semver](Get-Item -LiteralPath $Exe).VersionInfo.ProductVersion
$supportsIdle=$Exe -eq $UpgradeExe -or $sourceBuild -ge [semver]'0.13.0'
$resume = Join-Path $root 'resume.ps1'
[IO.File]::WriteAllText($resume, @'
param($Conversation)
$ErrorActionPreference = 'Stop'
[IO.File]::AppendAllText("$PSScriptRoot\resumes.txt", "$Conversation`n")
if (Test-Path "$PSScriptRoot\mismatch") { $Conversation = 'session-other' }
$report = @{tab=$env:OVERSHELL_TAB_ID;source='fixture';harness='qa';seq=1;state='idle';session=@{id=$Conversation;title='Review checkout'}} | ConvertTo-Json
$headers = @{Authorization="Bearer $env:OVERSHELL_TOKEN"}
[void](Invoke-RestMethod -Uri "$env:OVERSHELL_ENDPOINT/v1/report" -Method Post -Headers $headers -ContentType 'application/json' -Body $report)
'@)
$rule = @{id='qa';displayName='Fixture';resumeCommand="& '$resume' {sessionId}";resumeLastCommand="Write-Host incorrect-latest"}
[void][IO.Directory]::CreateDirectory("$config\agents")
[IO.File]::WriteAllText("$config\agents\qa.jsonc", ($rule | ConvertTo-Json -Compress))
$driver = Join-Path $root 'press.ps1'
[IO.File]::WriteAllText($driver, @'
param([long]$Handle,[string]$Action,[string]$Result)
$ErrorActionPreference='Stop'
try {
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $root=[System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]::new($Handle))
    $disabled=$Action.StartsWith('disabled-')
    $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,($Action -replace '^disabled-',''))
    $button=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
    if (!$button -or $button.Current.IsEnabled -eq $disabled) { throw "Unexpected availability: $Action" }
    if (!$disabled) { $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    [IO.File]::WriteAllText($Result,'ok')
} catch { [IO.File]::WriteAllText($Result,$_.Exception.Message) }
'@)
function Press($proc,$window,$button) {
    $out = Join-Path $root ($button+'-'+[guid]::NewGuid().ToString('N')+'.txt')
    $handle = [long](([OverShellSelfTest.Desktop]::Windows($tag,$proc.Id) | Where-Object { $_ -match $window } | Select-Object -First 1) -split '\|')[0]
    if (!$handle) { throw "No $window window in the fixture" }
    $reader = [OverShellSelfTest.Desktop]::Start($tag,"$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe",[string[]]@('-NoProfile','-ExecutionPolicy','Bypass','-File',$driver,[string]$handle,$button,$out),$envBlock)
    $job=[Diagnostics.Process]::GetProcessById($reader)
    try { if (!$job.WaitForExit(12000)) { $job.Kill(); throw 'UI automation timeout' } } finally { $job.Dispose() }
    if ((Get-Content -Raw $out) -ne 'ok') { throw "$button failed: $(Get-Content -Raw $out)" }
}
function Report-Fixture($seq,$status,$path=$state,$target=$tab,$conversation='session-41',$title='Review checkout') {
    $ep=Endpoint $path
    $body=@{tab=$target;harness='qa';state=$status;source='fixture';seq=$seq;session=@{id=$conversation;title=$title}} | ConvertTo-Json
    [void](Invoke-RestMethod -Uri "$($ep.url)/v1/report" -Headers @{Authorization="Bearer $($ep.token)"} -Method Post -NoProxy -ContentType 'application/json' -Body $body)
}
# A tab created through the control API is intentionally ineligible for an
# automatic restore. Use an ordinary local recipe for the restorable shell.
[void][IO.Directory]::CreateDirectory("$config\workspaces")
$recipe = @{name='Build';tabs=@(@{label='Build console';group='Tools';cwd=$root})}
[IO.File]::WriteAllText("$config\workspaces\build.jsonc", ($recipe | ConvertTo-Json -Depth 4))
$original=Start-Ui @('--instance','main')
Wait-Check { (Endpoint).pid -eq $original.Id -and (Api '').tabs[0].acceptsInput } 'Main is running in the private pool'
$tab=(Api '').tabs[0].id
$hostBefore=@(WorkerProcesses)[0]
$workerBefore=Get-Process -Id $hostBefore.ProcessId
$null=$workerBefore.Handle
Report-Fixture 1 'working'
$open=Start-Ui @('--instance','main','overshell://workspace/build')
Wait-Check { $open.HasExited -and $open.ExitCode -eq 0 -and (Api '').tabs.Count -eq 2 } 'a local workspace recipe adds one ordinary shell'
$shell=((Api '').tabs | Where-Object label -eq 'Build console').id
Wait-Check { (Api "/$shell").acceptsInput -and (Api "/$tab").state -eq 'Working' } 'working agent and second shell are live'
Send $shell "`$PID | Set-Content '$root\first-pid.txt'"
Wait-Check { (Test-Path "$root\first-pid.txt") -and (Get-Content -Raw "$state\session.json" | ConvertFrom-Json).tabs.Count -eq 2 } 'initial recovery metadata available'
$check=Start-Ui @('--upgrade-host','--preview') $UpgradeExe
Check ($check.WaitForExit(15000) -and $check.ExitCode -eq 1 -and !$original.HasExited) 'read-only preview detects active work'
if ($supportsIdle -and !$HostUpgradeFailures) {
    Report-Fixture 2 'idle'
    # Finishing a turn in a background tab displays Done until the user views it.
    Wait-Check { (Api "/$tab").state -in 'Idle','Done' } 'fixture can go idle independently of the second shell'
    $ready=Start-Ui @('--upgrade-host','--preview') $UpgradeExe
    Check ($ready.WaitForExit(15000) -and $ready.ExitCode -eq 0) 'idle preview succeeds without starting the review'
    $controlled=(Api '' @{label='Control-only fixture';activate=$false;cwd=$root}).id
    Wait-Check { (Api "/$controlled").acceptsInput -and (Get-Content -Raw "$state\session.json" | ConvertFrom-Json).tabs.Count -eq 3 } 'a controlled terminal joins the otherwise idle pool'
    $unsafe=Start-Ui @('--upgrade-host','--preview') $UpgradeExe
    Check ($unsafe.WaitForExit(15000) -and $unsafe.ExitCode -eq 1 -and !$workerBefore.HasExited) 'control-created shells block a host restart even after saving'
    [void](BlockApi manage @{block=$controlled;action='close'})
    Wait-Check { (Api '').tabs.Count -eq 2 -and (Get-Content -Raw "$state\session.json" | ConvertFrom-Json).tabs.Count -eq 2 } 'unrelated shells stay live when removing the fixture'
    Send $shell "'running' | Set-Content '$root\sleep-started'; Start-Sleep -Seconds 7; 'done' | Set-Content '$root\sleep-done'"
    Wait-Check { Test-Path "$root\sleep-started" } 'an in-process PowerShell job is running without child processes'
    $during=Start-Ui @('--upgrade-host','--preview') $UpgradeExe
    Check ($during.WaitForExit(6000) -and $during.ExitCode -eq 1 -and !(Test-Path "$root\sleep-done")) 'a quiet in-process command blocks restart'
    Wait-Check { Test-Path "$root\sleep-done" } 'PowerShell job completed normally'
    Report-Fixture 3 'working'
    Wait-Check { (Api "/$tab").state -eq 'Working' } 'fixture is busy again'
}
function Confirm-Restart([switch]$Scheduled, [scriptblock]$BeforeConfirm) {
    $options=@('--upgrade-host')
    if ($Scheduled) { $options+='--when-idle' }
    $script:upgrade=Start-Ui $options $UpgradeExe
    Wait-Check { Test-Path "$root\host-upgrade-review.png" } 'restart review rendered'
    Press $script:upgrade 'Session host upgrade' 'Accept'
    Wait-Check { [OverShellSelfTest.Desktop]::Windows($tag,$script:upgrade.Id) -match 'End processes' } 'explicit confirmation appears before any changes'
    if ($BeforeConfirm) { & $BeforeConfirm }
    Press $script:upgrade 'End processes' 'Proceed'
}
if ($HostUpgradeFailures) {
    Report-Fixture 2 'idle'
    Wait-Check { (Api "/$tab").state -in 'Idle','Done' } 'fixture finishes before the refusal checks'
    function Interrupted($case) {
        Wait-Check { Test-Path "$root\host-upgrade-interrupted.png" } "$case is reported as an interruption" 42
        Check (!(Test-Path "$root\host-upgrade-result.png")) "$case is never reported as verified"
        Press $upgrade 'Session host upgrade' 'Cancel'
        [void]$upgrade.WaitForExit(7000)
        Move-Item -LiteralPath "$root\host-upgrade-interrupted.png" -Destination "$root\$case.png"
        Move-Item -LiteralPath "$root\host-upgrade-review.png" -Destination "$root\$case-review.png"
    }
    $ruleFile = "$config\agents\qa.jsonc"
    $baseRule = [IO.File]::ReadAllText($ruleFile)
    Confirm-Restart -BeforeConfirm { [IO.File]::WriteAllText($ruleFile,$baseRule.Replace('{sessionId}','-Conversation {sessionId}')) }
    Interrupted 'changed-rule'
    Check (!$original.HasExited -and !$workerBefore.HasExited -and !(Test-Path "$root\resumes.txt")) 'a rule edit revoked approval before disconnect'
    [IO.File]::WriteAllText($ruleFile,$baseRule)

    # The most recent workspace disconnects first. Main can still be read for
    # preflight but cannot atomically replace its session during final save.
    $docs = Start-Ui @('--instance','docs')
    $docsPath = Join-Path $state 'instances\id-docs'
    Wait-Check { (Endpoint $docsPath).pid -eq $docs.Id -and (Api '' $null $docsPath).tabs[0].acceptsInput -and (Test-Path "$docsPath\session.json") } 'both workspaces have recovery data'
    $docsId = (Api '' $null $docsPath).tabs[0].id
    $lock = [IO.File]::Open("$state\session.json", 'Open', 'Read', 'Read')
    try {
        Confirm-Restart
        Wait-Check { $docs.HasExited } 'one workspace detached before the blocked final save'
        Interrupted 'blocked-save'
    } finally { $lock.Dispose() }
    Wait-Check { (Endpoint $docsPath).pid -ne $docs.Id -and (Api "/$docsId" $null $docsPath).acceptsInput } 'strict recovery reconnected the original terminal automatically'
    $reattached=[Diagnostics.Process]::GetProcessById((Endpoint $docsPath).pid)
    $processes.Add($reattached)
    Check (!$original.HasExited -and !$workerBefore.HasExited -and (Api "/$tab").acceptsInput -and !(Test-Path "$root\resumes.txt")) 'a refused save preserved both live workspaces without resuming'
    Stop-Ui $reattached

    [IO.File]::WriteAllText("$root\mismatch",'')
    Confirm-Restart
    Wait-Check { $workerBefore.HasExited -and $original.HasExited -and (Endpoint).pid -ne $original.Id } 'deliberate conversation mismatch occurs after host replacement' 40
    $restored=[Diagnostics.Process]::GetProcessById((Endpoint).pid)
    $processes.Add($restored)
    Interrupted 'wrong-conversation'
    Check ((Api '').tabs[0].sessionId -eq 'session-other' -and @(Get-Content "$root\resumes.txt").Count -eq 1) 'a mismatched report leaves the new UI available without retrying'
    $copy=Get-ChildItem "$state\sessions\host-upgrade-*.json" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $saved=(Get-Content -Raw $copy.FullName | ConvertFrom-Json).tabs[0]
    Check ($saved.sessionId -eq 'session-41' -and !$saved.resumeCommand -and !$saved.pending) 'History retains the intended conversation without stored commands or prompts'
    Stop-Ui $restored
    return
}
if ($supportsIdle) { Confirm-Restart -Scheduled }
else {
    $upgrade=Start-Ui @('--upgrade-host','--when-idle') $UpgradeExe
    Wait-Check { Test-Path "$root\host-upgrade-review.png" } 'review rendered on a source without prompt and outbox signals'
    Press $upgrade 'Session host upgrade' 'disabled-Accept'
    Check (!$workerBefore.HasExited) 'missing evidence cannot arm an automatic restart'
}
Press $upgrade 'Session host upgrade' 'Cancel'
Check ($upgrade.WaitForExit(7000) -and !$original.HasExited -and (Api "/$tab").acceptsInput) 'cancellation leaves the original agent live'
Move-Item -LiteralPath "$root\host-upgrade-review.png" -Destination "$root\before-cancel.png"
if ($supportsIdle) { Confirm-Restart -Scheduled }
$docs=Start-Ui @('--instance','docs')
$docsPath=Join-Path $state 'instances\id-docs'
Wait-Check { (Endpoint $docsPath).pid -eq $docs.Id -and (Api '' $null $docsPath).tabs[0].acceptsInput } 'a second workspace was added'
if ($supportsIdle) {
    Wait-Check { Test-Path "$root\host-upgrade-interrupted.png" } 'changing the reviewed workspace set revokes the scheduled restart'
    Check (!$original.HasExited -and !$workerBefore.HasExited -and !(Test-Path "$root\resumes.txt")) 'changed scope stopped before ending processes'
    Press $upgrade 'Session host upgrade' 'Cancel'
    [void]$upgrade.WaitForExit(7000)
    Move-Item -LiteralPath "$root\host-upgrade-review.png" -Destination "$root\before-change.png"
    $docsTab=(Api '' $null $docsPath).tabs[0].id
    Report-Fixture 1 'idle' $docsPath $docsTab 'session-42' 'Write migration guide'
    Wait-Check { (Api "/$docsTab" $null $docsPath).sessionId -eq 'session-42' } 'the second workspace owns a distinct conversation'
}
$hide=Start-Ui @('--disconnect','--instance','docs')
Wait-Check { $hide.HasExited -and $docs.HasExited -and (Test-Path "$docsPath\session.json") } 'second workspace runs in the background'
Check (!$workerBefore.HasExited -and !$original.HasExited) 'busy work still belongs to the original processes'
if ($supportsIdle) { Confirm-Restart -Scheduled }
Report-Fixture 4 'idle'
if ($supportsIdle) {
    Wait-Check { Test-Path "$root\host-upgrade-waiting.png" } 'idle checks begin after the agent finishes'
} else {
    Wait-Check { (Api "/$tab").state -in 'Idle','Done' } 'agent confirms idle before a manual restart'
    Confirm-Restart
}
Wait-Check { $workerBefore.HasExited -and $original.HasExited -and (Endpoint).pid -ne $original.Id } 'host and UI have both restarted' 50
$restored=[Diagnostics.Process]::GetProcessById((Endpoint).pid)
$processes.Add($restored)
Wait-Check { (Api '').tabs.Count -eq 2 -and (Api '').tabs[0].acceptsInput -and 'session-41' -in @(Get-Content "$root\resumes.txt") } 'two new Main terminals and an actual agent resume'
Wait-Check { Test-Path "$root\host-upgrade-result.png" } 'coordinator reports recovery outcome'
$expected=if ($supportsIdle) { 'session-42,session-41' } else { 'session-41' }
Check (((Get-Content "$root\resumes.txt") -join ',') -eq $expected) 'each conversation was resumed by its exact ID, once'
$tabs=(Api '').tabs
Check ($tabs[0].id -ne $tab -and $tabs[0].sessionId -eq 'session-41' -and $tabs[1].label -eq 'Build console' -and $tabs[1].group -eq 'Tools' -and $tabs[1].cwd -eq $root) 'order, names, group and directory restored'
Send $tabs[1].id "`$PID | Set-Content '$root\second-pid.txt'"
Wait-Check { (Get-Content "$root\second-pid.txt") -ne (Get-Content "$root\first-pid.txt") } 'PowerShell really restarted'
Check ($restored.Path -eq $UpgradeExe -and $workerBefore.HasExited) 'the target UI replaced the original host and renderer'
Check (@(Get-ChildItem "$state\sessions\host-upgrade-*.json").Count -eq 1) 'independent verified recovery snapshot remains in History'
Check (!(Test-Path "$docsPath\endpoint.json") -and @(Get-ChildItem "$docsPath\sessions\host-upgrade-*.json").Count -eq 1) 'the background workspace has its own copy and became hidden again'
$again=Start-Ui @('--attach','docs') $UpgradeExe
Wait-Check { (Endpoint $docsPath).pid -eq $again.Id -and (Api '' $null $docsPath).tabs.Count -eq 1 } 'strict attach finds the restored background terminal'
if ($supportsIdle) {
    Wait-Check { (Api '' $null $docsPath).tabs[0].sessionId -eq 'session-42' } 'the background workspace recovered its own agent'
}
Stop-Ui $again
Stop-Ui $upgrade
Stop-Ui $restored
