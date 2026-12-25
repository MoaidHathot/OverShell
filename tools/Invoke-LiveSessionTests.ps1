<#
.SYNOPSIS
Runs real, isolated host/UI processes on a private Windows desktop. No input injection.
.DESCRIPTION
Uses a unique state root, configuration, pipe namespace and desktop per invocation.
Pass two different builds to exercise cross-version replacement and rollback.
Use -IndicatorsOnly to isolate the handoff of a shared agent status publisher.
Use -RedrawOnly to exercise a long-lived full-screen app after history eviction.
Use -ProgressOnly to exercise terminal progress across a live handoff.
Use -HostUpgradeOnly to exercise a confirmed, process-replacing host upgrade.
Use -HostUpgradeFailures with a current build for refusal and partial recovery.
Use -RenderRecoveryOnly for private WPF font disappearance and persistent layout failures.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [string] $UpgradeExe = $Exe,
    [string] $LegacyExe,
    [switch] $LuaSdk,
    [switch] $Blocks,
    [switch] $IndicatorsOnly,
    [switch] $RedrawOnly,
    [switch] $ProgressOnly,
    [switch] $HostUpgradeOnly,
    [switch] $HostUpgradeFailures,
    [switch] $RenderRecoveryOnly,
    [string] $Output = (Join-Path $PSScriptRoot '..\artifacts\selftest\live-instances')
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$UpgradeExe = (Resolve-Path -LiteralPath $UpgradeExe).Path
if ($HostUpgradeFailures) {
    if ($UpgradeExe -ne $Exe) { throw 'Failure injection needs the same current build on both sides.' }
    $HostUpgradeOnly = $true
}
& "$PSScriptRoot\Invoke-SelfTest.ps1" -LoadDesktopOnly
$tag = 'live-' + [Guid]::NewGuid().ToString('N')
$root = [IO.Directory]::CreateDirectory((Join-Path $Output $tag)).FullName
$config = [IO.Directory]::CreateDirectory((Join-Path $root 'config')).FullName
if ($LuaSdk) {
    $modes = [IO.Directory]::CreateDirectory((Join-Path $config 'modes')).FullName
    [IO.File]::WriteAllText((Join-Path $modes 'lifecycle.lua'), @'
local s = overshell
if (s.apiLevel or 1) < 2 then return end
local ready, reconnected = 0, false
s.events.on('workspace.ready', function(e)
  ready, reconnected = ready + 1, e.data.reconnected
end)
s.mode.register{id='check-ready',run=function(c)
  assert(ready == 1 and reconnected, 'expected one workspace.ready after attachment')
  assert(s.tabs.get(c.id).id == c.tab and s.panes.get(c.id).tab == c.tab)
end}
'@)
}
$state = [IO.Directory]::CreateDirectory((Join-Path $root 'state')).FullName
$fixture = Join-Path $root 'profiles.json'
[IO.File]::WriteAllText($fixture, '{"defaultProfile":"QA","profiles":{"list":[{"guid":"302a0b80-f71f-49ed-83d2-057c26d389db","name":"QA","commandline":"powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass"}]}}')
[IO.File]::WriteAllText((Join-Path $config 'settings.jsonc'), '{"endpoint":{"confirmInput":false},"protocol":{"register":false},"updates":{"onNewerLaunch":"keep"},"session":{"onWindowClose":"terminate","confirmCloseWithAgents":false},"extensions":{"summon":{"enabled":false}},"notifications":{"sinks":{"sound":{"enabled":false},"toast":{"enabled":false}}}}')
$envBlock = @{ OVERSHELL_CONFIG_DIR=$config; OVERSHELL_STATE_DIR=$state; OVERSHELL_WT_SETTINGS=$fixture; OVERSHELL_SELFTEST_INSTANCE=$tag;
    OVERSHELL_SELFTEST=''; OVERSHELL_TRACE_AGENTS='1'; TEMP=$root; TMP=$root }
$desktop = [OverShellSelfTest.Desktop]::Create($tag)
$started = Get-Date
$processes = [Collections.Generic.List[Diagnostics.Process]]::new()
$log = Join-Path $root 'checks.log'
function Check($condition, $label) {
    if (!$condition) { throw "FAIL: $label" }
    [IO.File]::AppendAllText($log, "PASS: $label`n")
    Write-Host "PASS: $label"
}
function Wait-Check([scriptblock]$condition, $label, $seconds=22) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $seconds) {
        try { if (& $condition) { Check $true $label; return } }
        catch { $lastError = $_.Exception.Message }
        Start-Sleep -Milliseconds 120
    }
    throw "FAIL: $label ($lastError)"
}
function Start-Ui([string[]]$Options, [string]$Image = $Exe) {
    $childId = [OverShellSelfTest.Desktop]::Start($tag, $Image, [string[]](@('--no-detach') + $Options), $envBlock)
    $p = [Diagnostics.Process]::GetProcessById($childId)
    [void]$p.Handle # retain an OS handle to get ExitCode even for a fast handoff
    $processes.Add($p)
    return $p
}
function Stop-Ui($process) {
    if (!$process.HasExited) {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        while (!$process.HasExited -and $clock.Elapsed.TotalSeconds -lt 8) {
            if ([OverShellSelfTest.Desktop]::CloseWindows($tag, $process.Id, [string[]]@()) -gt 0) { break }
            Start-Sleep -Milliseconds 80
        }
        if (!$process.WaitForExit(10000)) { throw "UI $($process.Id) did not close" }
    }
}
function Endpoint($path = $state) { [IO.File]::ReadAllText((Join-Path $path 'endpoint.json')) | ConvertFrom-Json }
function Api($route, $body = $null, $path = $state) {
    $ep = Endpoint $path
    $options = @{ Uri=$ep.url + '/v1/tabs' + $route; Headers=@{ Authorization='Bearer ' + $ep.token }; TimeoutSec=5; NoProxy=$true }
    if ($null -ne $body) { $options.Method='Post'; $options.ContentType='application/json'; $options.Body=($body | ConvertTo-Json -Depth 5) }
    Invoke-RestMethod @options
}
function BlockApi($op, $data, $path = $state) {
    $ep = Endpoint $path
    Invoke-RestMethod -Uri ($ep.url + '/v1/blocks/' + $op) -Headers @{ Authorization='Bearer ' + $ep.token } -TimeoutSec 8 -NoProxy `
        -Method Post -ContentType 'application/json' -Body ($data | ConvertTo-Json -Depth 8)
}
function Text($tab) { (Api "/$tab/screen").rows -join ' ' }
function Send($tab, $line) { [void](Api "/$tab/input" @{text=$line;enter=$true}) }
function Check-Shortcuts($label, $path = $state) {
    Wait-Check { (Api "/$tab" $null $path).shortcutHint -like '*(global)*' } "Windows global registration active after $label"
    $endpoint = Endpoint $path
    $options = @{ Headers=@{Authorization='Bearer '+$endpoint.token}; NoProxy=$true; Method='Post'; ContentType='application/json'; SkipHttpErrorCheck=$true; TimeoutSec=5 }
    foreach ($keys in $shortcuts) {
        $null = Invoke-RestMethod @options -Uri "$($endpoint.url)/v1/tabs/$tab/shortcut" -Body (@{keys=$keys} | ConvertTo-Json) -StatusCodeVariable code
        Check ($code -eq 409) "$keys remains reserved after $label"
    }
}
function Heartbeat {
    $stream = [IO.File]::Open((Join-Path $root 'beats.txt'), 'Open', 'Read', 'ReadWrite')
    $reader = [IO.StreamReader]::new($stream)
    try { while (!$reader.EndOfStream) { $reader.ReadLine() } } finally { $reader.Dispose() }
}
function WorkerProcesses {
    $ids = @($processes | ForEach-Object { $_.Id })
    Get-CimInstance Win32_Process -Filter "name='OverShell.exe'" | Where-Object {
        $_.CreationDate -ge $started -and $_.ParentProcessId -in $ids -and $_.ExecutablePath -in @($Exe,$UpgradeExe) -and $_.CommandLine -match '--session-host'
    }
}
Write-Host "Evidence: $root"
try {
    if ($RenderRecoveryOnly) {
        . "$PSScriptRoot\Test-RenderRecovery.ps1"
        return
    }
    if ($HostUpgradeOnly) {
        . "$PSScriptRoot\Test-HostUpgrade.ps1"
        return
    }
    if ($ProgressOnly) {
        $settings = Get-Content "$config\settings.jsonc" -Raw | ConvertFrom-Json -AsHashtable
        $settings.sessionHost = @{historyMiB=1;diskMiB=0}
        $settings.detection = @{processProbeIntervalMs=60000}
        [IO.File]::WriteAllText("$config\settings.jsonc", ($settings | ConvertTo-Json -Depth 8).Replace("`r`n", "`n"))
        $main = Start-Ui @('--instance','main')
        Wait-Check { (Endpoint).pid -eq $main.Id -and (Api '').tabs[0].acceptsInput } 'initial terminal attached'
        $tab = (Api '').tabs[0].id
        function ReportProgressState($id,$seq,$stateName,$conversation=$id) {
            $ep = Endpoint
            $msg = @{tab=$id;source='progress-test';harness='fixture';state=$stateName;seq=$seq;session=@{id=$conversation}} | ConvertTo-Json
            [void](Invoke-RestMethod -Uri "$($ep.url)/v1/report" -Method Post -Headers @{Authorization="Bearer $($ep.token)"} -NoProxy -ContentType 'application/json' -Body $msg)
        }
        $measured = (Api '' @{label='Measurable';activate=$false}).id
        $cleared = (Api '' @{label='Cleared';activate=$false}).id
        Wait-Check { (Api "/$measured").acceptsInput -and (Api "/$cleared").acceptsInput } 'background terminals attached'
        foreach ($id in $tab,$measured,$cleared) { ReportProgressState $id 1 'working' }
        Send $tab '$e=[char]27; $a=[char]7; Write-Host "${e}]777;notify;fixture;old${a}${a}${e}]9;4;3;0${a}"; Write-Host ("started-" + "block")'
        Send $measured '$e=[char]27; $a=[char]7; Write-Host "${e}]9;4;3;0${a}${e}]9;4;1;63${a}"'
        Send $cleared '$e=[char]27; $a=[char]7; Write-Host "${e}]9;4;3;0${a}${e}]9;4;0;0${a}"'
        $trace = Join-Path $root 'overshell-agents.log'
        Wait-Check { (Text $tab) -match 'started-block' -and (Select-String -LiteralPath $trace -Pattern 'signal Progress').Count -ge 5 } 'the original UI saw the progress changes and final clear'
        # Inspect the rendered WPF controls, including in previously released
        # builds. The helper runs on the same private desktop as the fixture.
        $probe = Join-Path $root 'progress-probe.ps1'
        [IO.File]::WriteAllText($probe, @'
param([long]$Handle,[string]$OutFile)
$ErrorActionPreference='Stop'
try {
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $window = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]::new($Handle))
    $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::ProgressBar)
    $elements=$window.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition)
    $bar=foreach ($element in $elements) {
        $pattern=$null
        $value=if ($element.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern,[ref]$pattern)) { $pattern.Current.Value } else { 'busy' }
        if ($element.Current.AutomationId -eq 'TabProgress' -and !$element.Current.IsOffscreen -and $element.Current.BoundingRectangle.Width -gt 0) { $value }
    }
    [IO.File]::WriteAllText($OutFile,(ConvertTo-Json -InputObject @($bar) -Compress))
} catch { [IO.File]::WriteAllText($OutFile,$_.Exception.Message) }
'@)
        function Check-Bars($process,$stage,[string]$expected) {
            $windows=[OverShellSelfTest.Desktop]::Windows($tag, $process.Id)
            $handle = [long](($windows | Where-Object {$_ -match 'OverShell' } | Select-Object -First 1) -split '\|')[0]
            $file = "$root\$stage.json"
            $probeId = [OverShellSelfTest.Desktop]::Start($tag,"$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe",[string[]]@('-NoProfile','-ExecutionPolicy','Bypass','-File',$probe,[string]$handle,$file),$envBlock)
            $reader=[Diagnostics.Process]::GetProcessById($probeId)
            try {
                if (!$reader.WaitForExit(12000)) { $reader.Kill(); throw 'Timed out reading the test desktop' }
                $actual = @(Get-Content -Raw -LiteralPath $file | ConvertFrom-Json) -join ','
                Check ($actual -eq $expected) "$stage visible progress: [$actual], expected [$expected]"
            } finally { $reader.Dispose() }
        }
        Check-Bars $main 'initial' 'busy,0.63'
        $events = @(Select-String -LiteralPath $trace -Pattern 'signal (Bell|Notification|Progress|PromptMark)').Count
        $replacement = Start-Ui @('--upgrade','--instance','main') $UpgradeExe
        Wait-Check { $main.HasExited -and (Endpoint).pid -eq $replacement.Id -and (Api "/$tab").state -eq 'Working' } 'the same agent is still working after replacement'
        Check-Bars $replacement 'upgraded' 'busy,0.63'
        Check (@(Select-String -LiteralPath $trace -Pattern 'signal (Bell|Notification|Progress|PromptMark)').Count -eq $events) 'no historical signals entered the live event queue'
        $dev = Join-Path $state 'instances\id-dev'
        $other = Start-Ui @('--instance','dev') $UpgradeExe
        Wait-Check { (Endpoint $dev).pid -eq $other.Id -and (Api '' $null $dev).tabs[0].acceptsInput } 'destination workspace ready'
        $move = Start-Ui @('--instance','main','--move-tab',$measured,'--to','dev') $UpgradeExe
        Wait-Check { $move.HasExited -and (Api "/$measured" $null $dev).acceptsInput } 'the measured terminal moved live'
        Check-Bars $other 'moved' '0.63'
        Check-Bars $replacement 'source' 'busy'
        if ($Exe -eq $UpgradeExe) {
            # A current host can restore progress even after all its OSC bytes
            # are gone. Previous hosts only have the retained stream available.
            Send $tab '[Console]::Write(("z" * 600000)); Write-Host ("after-" + "eviction")'
            Wait-Check { (Text $tab) -match 'after-eviction' } 'the progress marker aged out of the 1 MiB journal'
            # The journal still ends in a busy OSC, but it belongs to the
            # previous conversation. A host's explicit clear must take priority.
            Send $cleared 'Write-Host "${e}]9;4;3;0${a}"'
            Wait-Check { @(Select-String -LiteralPath $trace -SimpleMatch "[$cleared] signal Progress state=3").Count -eq 2 } 'another conversation emitted its own busy signal'
            ReportProgressState $cleared 2 'working' 'replacement-conversation'
            Wait-Check { (Api "/$cleared").sessionId -eq 'replacement-conversation' } 'another conversation took ownership of that tab'
        }
        $hide = Start-Ui @('--disconnect','--instance','main') $UpgradeExe
        Wait-Check { $hide.HasExited -and $replacement.HasExited } 'Main disconnected while working'
        $back = Start-Ui @('--attach','main') $UpgradeExe
        Wait-Check { (Endpoint).pid -eq $back.Id -and (Api "/$tab").state -eq 'Working' } 'reconnected without another task'
        Check-Bars $back 'reattached' 'busy'
        Send $tab 'Write-Host "${e}]9;4;0;0${a}"'
        Wait-Check { Select-String -LiteralPath $trace -SimpleMatch "[$tab] signal Progress state=0" -Quiet } 'a live clear supersedes the restored progress'
        Check-Bars $back 'cleared' ''
        Stop-Ui $other
        Stop-Ui $back
        return
    }
    if ($RedrawOnly) {
        # Like a TUI, draw a full frame only at startup or on resize. The rest of
        # the stream changes one line, long enough to evict the initial frame.
        $settings = Get-Content "$config\settings.jsonc" -Raw | ConvertFrom-Json -AsHashtable
        $settings.sessionHost = @{historyMiB=1;diskMiB=0}
        [IO.File]::WriteAllText("$config\settings.jsonc", ($settings | ConvertTo-Json -Depth 8).Replace("`r`n", "`n"))
        $worker = Join-Path $root 'viewport.ps1'
        [IO.File]::WriteAllText($worker, @'
$ErrorActionPreference = 'Stop'
$esc = [char]27
function Draw($size) {
    $frame = "WORKSPACE $PID $size"
    [Console]::Write("$esc[0m$esc[2J$esc[H$frame$esc[3;3HUnchanged content$esc[7;3HReady for input")
    [IO.File]::AppendAllText("$PSScriptRoot\frames.txt", "$frame`n")
}
[Console]::Write("$esc[?1049h$esc[?25l")
try {
    $size = "$([Console]::WindowWidth)x$([Console]::WindowHeight)"
    Draw $size
    $batch = "$esc[5;3H$esc[38;2;99;185;144mUpdating 1$esc[5;3H$esc[38;2;99;144;185mUpdating 2" * 128
    for ($i=0; $i -lt 100; $i++) { [Console]::Write($batch) }
    [Console]::Write("$esc[5;3H$esc[0mStream complete")
    while (!(Test-Path "$PSScriptRoot\stop")) {
        $next = "$([Console]::WindowWidth)x$([Console]::WindowHeight)"
        if ($next -ne $size) {
            $size = $next
            Draw $size
            [Console]::Write("$esc[5;3HStream complete")
        }
        Start-Sleep -Milliseconds 10
    }
} finally { [Console]::Write("$esc[?25h$esc[?1049l") }
'@)
        $main = Start-Ui @('--instance','main')
        Wait-Check { (Endpoint).pid -eq $main.Id -and (Api '').tabs[0].acceptsInput } 'original renderer is ready'
        $plain = (Api '').tabs[0].id
        $tab = (Api '' @{label='Full screen';activate=$false}).id
        Wait-Check { (Api "/$plain").isActive -and (Api "/$tab").acceptsInput } 'the TUI is in a non-selected tab'
        Send $plain "'unchanged-'+'shell-marker'"
        Send $tab "& '$worker'"
        Wait-Check { (Text $tab) -match 'Stream complete' -and (Text $plain) -match 'unchanged-shell-marker' } 'delta stream drained on the original UI'
        $frame = Get-Content "$root\frames.txt" -Tail 1
        function FullFrame {
            $rows = (Api "/$tab/screen").rows
            $rows[0].Trim() -eq $frame -and $rows[2].Trim() -eq 'Unchanged content' -and $rows[4].Trim() -eq 'Stream complete' -and $rows[6].Trim() -eq 'Ready for input'
        }
        function CaptureFrame($name) {
            [IO.File]::WriteAllText("$root\$name.txt", (((Api "/$tab/screen").rows | ForEach-Object { $_.TrimEnd() }) -join "`n"))
        }
        CaptureFrame 'before'
        Check (FullFrame) "complete initial screen: $frame"
        $replacement = Start-Ui @('--upgrade','--instance','main') $UpgradeExe
        Wait-Check { $main.HasExited -and (Endpoint).pid -eq $replacement.Id -and (Api "/$tab").acceptsInput } 'reconnected to the same background terminal'
        try { Wait-Check { FullFrame } 'the new renderer recovered the static rows, original grid and process without typing' }
        finally { CaptureFrame 'after' }
        Check ((Api "/$plain").isActive -and (Text $plain) -match 'unchanged-shell-marker') 'the normal shell kept its focus and contents'
        Write-Host "Frames: $((Get-Content "$root\frames.txt") -join ', ')"
        [IO.File]::WriteAllText("$root\stop",'')
        Wait-Check { (Text $tab) -notmatch 'Stream complete' } 'leaving the alternate screen restores the underlying terminal'
        Stop-Ui $replacement
        return
    }
    if ($IndicatorsOnly) {
        # Model an event-only desktop indicator. It publishes only changes and
        # clears its own output on shutdown, including a realistic cleanup delay.
        $sink = Join-Path $root 'signals.log'
        $publisher = Join-Path $root 'publisher.ps1'
        [IO.File]::WriteAllText($publisher, @'
param($File)
$owner = $env:OVERSHELL_HOST_PID
function Mark($value) { [IO.File]::AppendAllText($File, "$owner $value`n") }
Mark 'started'
$last = ''
while ($null -ne ($line = [Console]::ReadLine())) {
    $event = $line | ConvertFrom-Json
    if ($event.type -eq 'shutdown') { break }
    $status = if ($event.tabs[0].isAgent -and $event.tabs[0].isRunning) { $event.tabs[0].state } else { 'empty' }
    if ($last -ne $status) { Mark $status; $last = $status }
}
Start-Sleep -Milliseconds 850
Mark 'cleared'
'@)
        $settings = Get-Content "$config\settings.jsonc" -Raw | ConvertFrom-Json -AsHashtable
        $settings.extensions['test.indicator'] = @{process=@{command='powershell.exe'; args=@('-NoProfile','-ExecutionPolicy','Bypass','-File',$publisher,$sink); shutdownTimeoutMs=2500}}
        [IO.File]::WriteAllText("$config\settings.jsonc", ($settings | ConvertTo-Json -Depth 8).Replace("`r`n","`n"))
        $main = Start-Ui @('--instance','main')
        Wait-Check { (Endpoint).pid -eq $main.Id -and (Api '').tabs[0].acceptsInput } 'original terminal is attached'
        $tab = (Api '').tabs[0].id
        function ReportState($seq, $stateName) {
            $ep = Endpoint
            $message = @{tab=$tab;source='fixture';harness='fixture';state=$stateName;seq=$seq;session=@{id='one';title='Checkout changes'}} | ConvertTo-Json
            [void](Invoke-RestMethod -Uri "$($ep.url)/v1/report" -Method Post -Headers @{Authorization="Bearer $($ep.token)"} -NoProxy -ContentType 'application/json' -Body $message)
        }
        ReportState 1 'working'
        Wait-Check { (Get-Content $sink -Tail 1 -ErrorAction Stop) -eq "$($main.Id) Working" } 'first UI published Working'
        $replacement = Start-Ui @('--upgrade','--instance','main') $UpgradeExe
        Wait-Check { $main.HasExited -and (Endpoint).pid -eq $replacement.Id -and (Api "/$tab").state -eq 'Working' } 'the same live agent is still working after replacement'
        Wait-Check { (Get-Content $sink) -contains "$($replacement.Id) Working" } 'replacement published the restored state without another agent report'
        $signals = @(Get-Content $sink)
        Write-Host "Publisher handoff: $($signals -join ', ')"
        Check ($signals[-1] -eq "$($replacement.Id) Working") 'outgoing shutdown cannot erase the new indicator'
        Check ($signals.IndexOf("$($main.Id) cleared") -ge 0 -and $signals.IndexOf("$($main.Id) cleared") -lt $signals.IndexOf("$($replacement.Id) started")) 'only one publisher owns the desktop signal at a time'
        ReportState 2 'blocked'
        Wait-Check { (Get-Content $sink -Tail 1) -eq "$($replacement.Id) Blocked" } 'the new publisher continues to follow state changes'
        Stop-Ui $replacement
        Check ((Get-Content $sink -Tail 1) -eq "$($replacement.Id) cleared") 'ordinary shutdown still clears the indicator'
        return
    }
    if ($LegacyExe) {
        $oldState = [IO.Directory]::CreateDirectory((Join-Path $root 'legacy')).FullName
        $envBlock.OVERSHELL_STATE_DIR = $oldState
        $old = Start-Ui @() (Resolve-Path -LiteralPath $LegacyExe).Path
        Wait-Check { (Endpoint $oldState).pid -eq $old.Id -and (Api '' $null $oldState).tabs.Count -gt 0 } 'legacy window is running'
        $original = (Api '' $null $oldState).tabs[0].id
        $upgrade = Start-Ui @('--upgrade','--instance','main') $UpgradeExe
        Check ($upgrade.WaitForExit(10000) -and $upgrade.ExitCode -eq 2 -and !(WorkerProcesses)) 'an upgrade request cannot create a host over a legacy Main'
        $trace = Join-Path $root 'overshell-agents.log'
        Check ((Select-String -LiteralPath $trace -SimpleMatch 'Live upgrades require a workspace started in 0.9.0 or later' -Quiet)) 'the launcher explains the pre-host boundary when no default host exists'
        $elsewhere = Start-Ui @('--host','absent','--upgrade','--instance','main') $UpgradeExe
        Check ($elsewhere.WaitForExit(10000) -and $elsewhere.ExitCode -eq 2 -and (Select-String -LiteralPath $trace -SimpleMatch "No running host responded in pool 'absent'" -Quiet)) 'a named pool never blames the legacy Main in another pool'
        $parallel = Start-Ui @()
        Wait-Check { (Get-ChildItem "$oldState\instances\id-window-*\endpoint.json").Count -eq 1 } 'a pre-host window keeps ownership of main'
        $retry = Start-Ui @('--upgrade','--instance','main') $UpgradeExe
        Check ($retry.WaitForExit(10000) -and $retry.ExitCode -eq 2) 'a side-by-side host cannot take over the pre-host Main'
        Check ((Endpoint $oldState).pid -eq $old.Id -and !$old.HasExited -and (Api '' $null $oldState).tabs[0].id -eq $original) 'the legacy window still owns its original terminal and control endpoint'
        Stop-Ui $parallel
        Stop-Ui $old
        $envBlock.OVERSHELL_STATE_DIR = $state
    }
    $main = Start-Ui @()
    Wait-Check { (Endpoint).pid -eq $main.Id -and (Api '').tabs.Count -eq 1 } 'first launch owns the main workspace'
    $tab = (Api '').tabs[0].id
    # Keep the global chord distinct from the aliases fixture's F24.
    $shortcuts = @('ctrl+alt+f11','ctrl+alt+f9 j','ctrl+alt+shift+f22')
    foreach ($keys in $shortcuts) {
        [void](Api "/$tab/shortcut" @{keys=$keys;global=($keys -eq $shortcuts[-1])})
    }
    Check-Shortcuts 'assignment'
    $worker = Join-Path $root 'worker.ps1'
    [IO.File]::WriteAllText($worker, @'
$ErrorActionPreference = 'Stop'
$done = $false
while (!(Test-Path "$PSScriptRoot\stop")) {
    [IO.File]::AppendAllText("$PSScriptRoot\beats.txt", "$PID`n")
    if (!$done -and (Test-Path "$PSScriptRoot\report")) {
        $body = @{tab=$env:OVERSHELL_TAB_ID;source='fixture';seq=1;state='blocked';harness='fixture';requestId='live-test';requestKind='question'} | ConvertTo-Json
        $headers = @{Authorization="Bearer $env:OVERSHELL_TOKEN"}
        Invoke-RestMethod -Method Post -Uri "$env:OVERSHELL_ENDPOINT/v1/report" -Headers $headers -ContentType 'application/json' -Body $body | Out-Null
        Write-Output 'printed-without-ui'
        $done = $true
    }
    if ($done -and !$answered) {
        $poll = Invoke-RestMethod -Uri "$env:OVERSHELL_ENDPOINT/v1/tabs/$env:OVERSHELL_TAB_ID/commands?holdMs=0" -Headers $headers
        if ($poll.commands.Count -gt 0) {
            $first = $poll.commands[0]
            [IO.File]::WriteAllText("$PSScriptRoot\answer.txt", $first.requestId + ':' + $first.response)
            $answered = $true
        }
    }
    Start-Sleep -Milliseconds 180
}
'@)
    Wait-Check { (Text $tab) -match 'PS ' } 'terminal accepts commands'
    Send $tab "`$liveValue='retained';`$PID | Set-Content '$root\shell.txt';'before-'+'upgrade';powershell.exe -NoProfile -ExecutionPolicy Bypass -File '$worker'"
    Wait-Check { @(Heartbeat).Count -ge 3 } 'a real child job is running'
    $terminalPid = [IO.File]::ReadAllText("$root\shell.txt").Trim()
    $jobId = @(Heartbeat)[0]
    $focus = Start-Ui @() $UpgradeExe
    Check ($focus.WaitForExit(10000) -and $focus.ExitCode -eq 0 -and (Endpoint).pid -eq $main.Id) 'a plain launch focuses Main without creating another workspace'
    $other = Start-Ui @('--new-instance')
    Wait-Check { (Get-ChildItem "$state\instances\id-window-*\endpoint.json").Count -eq 1 } 'an explicit new window opens independently'
    Stop-Ui $other
    $work = Start-Ui @('--instance','dev','--isolated') $UpgradeExe
    $dev = "$state\instances\id-dev"
    Wait-Check { (Endpoint $dev).pid -eq $work.Id -and (Test-Path "$dev\instance-config\settings.jsonc") } 'named instance has isolated settings and its own state'
    $reuse = Start-Ui @('--instance','DEV')
    Check ($reuse.WaitForExit(10000) -and $reuse.ExitCode -eq 0 -and (Endpoint $dev).pid -eq $work.Id) "named reuse keeps the existing process (exit $($reuse.ExitCode))"
    $reuse = Start-Ui @('--reuse')
    Check ($reuse.WaitForExit(10000) -and $reuse.ExitCode -eq 0 -and !$work.HasExited) 'reuse hands off and exits without launching a third UI'
    $new = Start-Ui @('--instance','dev','--new-tab')
    Wait-Check { $new.HasExited -and (Api '' $null $dev).tabs.Count -eq 2 } 'new-tab reaches the named window'
    $temporary = Start-Ui @('--temporary','--clone-layout','dev')
    Wait-Check { (Get-ChildItem "$state\instances\id-temp-*\endpoint.json").Count -eq 1 } 'temporary clone has a separate control endpoint'
    $temp = (Get-ChildItem "$state\instances\id-temp-*")[0].FullName
    Wait-Check { (Api '' $null $temp).tabs.Count -eq 2 } 'clone starts independent shells with the same layout'
    Stop-Ui $temporary
    Wait-Check { !(Test-Path $temp) } 'temporary configuration and state are discarded'
    $tear = Start-Ui @('--instance','dev','--new-window')
    Wait-Check { $tear.HasExited -and ((Api '' $null $dev).tabs | Where-Object detached).Count -eq 1 } 'new-window creates a top-level terminal in the requested UI process'
    [void](Api "/$tab/presentation" @{mode='floating'})
    Check ((Api "/$tab").floating) 'the working terminal is floating before disconnect'
    $disconnect = Start-Ui @('--disconnect','--instance','main')
    Check ($main.WaitForExit(12000) -and $disconnect.WaitForExit(5000)) 'a requested disconnect closes only the UI'
    $n = @(Heartbeat).Count
    [IO.File]::WriteAllText("$root\report",'')
    Wait-Check { @(Heartbeat).Count -gt $n + 5 } 'child process advances during disconnection'
    $main = Start-Ui @('--instance','main')
    Wait-Check { (Endpoint).pid -eq $main.Id -and (Api '').tabs[0].id -eq $tab } 'reconnect uses the same terminal ID'
    Wait-Check { (Api "/$tab").floating } 'reconnection restores the floating panel'
    Check-Shortcuts 'reattach'
    Check (!([IO.File]::ReadAllText("$state\session.json").Contains($shortcuts[0]))) 'live shortcuts are never written to disk restore data'
    Wait-Check { (Text $tab) -match 'printed-without-ui' -and (Api "/$tab").state -eq 'Blocked' } 'output and integration reports received without a UI are restored'
    $main.Kill()
    [void]$main.WaitForExit(5000)
    $main = Start-Ui @('--instance','main')
    Wait-Check { (Endpoint).pid -eq $main.Id -and (Text $tab) -match 'printed-without-ui' } 'abrupt UI death does not lose the terminal'
    Wait-Check { (Api "/$tab").floating } 'a replacement renderer restores the panel after a UI crash'
    Check-Shortcuts 'UI crash'
    $replacement = Start-Ui @('--upgrade','--instance','main') $UpgradeExe
    Wait-Check { $main.HasExited -and (Endpoint).pid -eq $replacement.Id -and (Text $tab) -match 'printed-without-ui' } 'ready replacement owns input and the previous UI exits'
    Wait-Check { (Api "/$tab").floating } 'a committed UI upgrade restores the floating panel'
    [void](Api "/$tab/presentation" @{mode='hide'})
    Check-Shortcuts 'replacement'
    if ($LuaSdk) {
        Wait-Check { (BlockApi mode @{id='check-ready';source=$tab}).source -eq $tab } 'Lua sees one ready workspace after a staged UI upgrade commits'
    }
    $workerImage = @(WorkerProcesses)[0].ExecutablePath
    Check ($replacement.Path -eq $UpgradeExe -and $workerImage -eq $Exe) "running UI $((Get-Item $replacement.Path).VersionInfo.ProductVersion) on original host $((Get-Item $workerImage).VersionInfo.ProductVersion)"
    if ($Exe -ne $UpgradeExe) {
        $rollback = Start-Ui @('--rollback','main') $UpgradeExe
        Wait-Check { $rollback.HasExited -and $replacement.HasExited -and (Endpoint).pid -ne $replacement.Id -and (Text $tab) -match 'printed-without-ui' } 'post-commit rollback attaches the previous executable'
        Check ($rollback.ExitCode -eq 0) 'rollback confirms the previous executable took ownership'
        $oldUi = [Diagnostics.Process]::GetProcessById((Endpoint).pid)
        $processes.Add($oldUi)
        Check ($oldUi.Path -eq $Exe) 'rollback used the original UI path'
        Check (!(Api "/$tab").floating) 'hiding a panel before rollback clears its live presentation'
        $detachedId = ((Api '' $null $dev).tabs | Where-Object detached).id
        [void](Api "/$detachedId/presentation" @{mode='floating'} $dev)
        $batch = Start-Ui @('--upgrade-all') $UpgradeExe
        Wait-Check { $batch.HasExited -and $oldUi.HasExited -and $work.HasExited -and (Endpoint).pid -ne $oldUi.Id -and (Endpoint $dev).pid -ne $work.Id } 'batch replacement switches both connected windows'
        Check ($batch.ExitCode -eq 0) 'batch launcher confirms both handoffs'
        $replacement = [Diagnostics.Process]::GetProcessById((Endpoint).pid)
        $work = [Diagnostics.Process]::GetProcessById((Endpoint $dev).pid)
        $processes.Add($replacement)
        $processes.Add($work)
        Check ($replacement.Path -eq $UpgradeExe -and $work.Path -eq $UpgradeExe) 'both UIs are on the requested build'
        Wait-Check { $t = Api "/$detachedId" $null $dev; $t.detached -and $t.floating } 'batch replacement restores a detached terminal and its floating presentation'
        [void](Api "/$detachedId/presentation" @{mode='hide'} $dev)
    }
    $cwd = (Api "/$tab").cwd
    [void](Api '' @{label='Project companion';cwd=$cwd;group='Group A';alias='companion'})
    [void](Api '' @{label='Different project';cwd=$root;alias='other'})
    Wait-Check { (Api '').tabs.Count -eq 3 -and (Api '/alias:companion').cwd -eq $cwd -and (Api '/alias:other').cwd -ne $cwd } 'project selection has two matching tabs and an unrelated project'
    $companion = (Api '/alias:companion').id
    $destTab = (Api '' $null $dev).tabs[0].id
    [void](Api "/$destTab/shortcut" @{keys='ctrl+alt+f9'} $dev)
    $rejected = Start-Ui @('--instance','main','--move-project',$tab,'--to','dev')
    Check ($rejected.WaitForExit(12000) -and $rejected.ExitCode -eq 2) 'a project shortcut conflict is reported to the calling process'
    Wait-Check { (Api '').tabs.Count -eq 3 -and (Api '' $null $dev).tabs.Count -eq 3 } 'the rejected move leaves every terminal with its original window'
    [void](Api "/$destTab/shortcut" @{remove=$true} $dev)
    $move = Start-Ui @('--instance','main','--move-project',$tab,'--to','dev')
    Wait-Check { $move.HasExited -and $move.ExitCode -eq 0 -and (Api '').tabs.Count -eq 1 -and (Api '' $null $dev).tabs.Count -eq 5 } 'move a live project without stopping the running agent or moving unrelated tabs'
    Check ((Api '/alias:companion' $null $dev).group -eq 'Group A' -and (Api "/$tab" $null $dev).state -eq 'Blocked') 'group, alias and agent request survive the move'
    Check-Shortcuts 'project migration' $dev
    $move = Start-Ui @('--instance','dev','--move-tab',$tab,'--to','main')
    Wait-Check { $move.HasExited -and (Api '').tabs.Count -eq 2 -and (Text $tab) -match 'printed-without-ui' } 'move just the working terminal back'
    $merge = Start-Ui @('--instance','dev','--merge-into','main')
    Wait-Check { $merge.HasExited -and $work.HasExited -and (Api '').tabs.Count -eq 6 -and (Api '/alias:companion').id -eq $companion } 'merge transfers the remaining live set and retires the empty window'
    Check-Shortcuts 'return and merge'
    if ($LuaSdk) {
        Check ((BlockApi mode @{id='check-ready';source=$tab}).source -eq $tab) 'ordinary tab transfers do not replay workspace.ready'
    }
    [void](Api "/$tab/shortcut" @{remove=$true})
    Check ((Api "/$companion/shortcut" @{keys=$shortcuts[0]}).tabId -eq $companion) 'explicit removal frees the original key after transfer'
    $n = @(Heartbeat).Count
    Wait-Check { @(Heartbeat).Count -gt $n + 2 } 'job is still producing work after UI replacement'
    Check (@(Heartbeat | Select-Object -Unique).Count -eq 1) "same worker PID $jobId across disconnect, crash and upgrade"
    Wait-Check { (Api "/$tab").replyChannel -eq 'Integration' } 'command polling remains attached to the moved tab'
    [void](Api "/$tab/reply" @{text='migration-ok'})
    Wait-Check { [IO.File]::ReadAllText("$root\answer.txt") -eq 'live-test:migration-ok' } 'the original child receives a reply for the same pending question'
    [IO.File]::WriteAllText("$root\stop",'')
    Wait-Check { !(Get-Process -Id $jobId -ErrorAction SilentlyContinue) } 'job exited normally'
    Send $tab '"shell-" + $PID + "-" + $liveValue'
    Wait-Check { (Text $tab) -match "shell-$terminalPid-retained" } 'same PowerShell PID, variables and working terminal input'
    Send $tab '"current-total-" + (Invoke-RestMethod "$env:OVERSHELL_ENDPOINT/v1/tabs" -Headers @{Authorization="Bearer $env:OVERSHELL_TOKEN"}).tabs.Count'
    Wait-Check { (Text $tab) -match 'current-total-6' } 'the original child integration endpoint follows its current UI after moves'
    if ($Blocks) {
        $split = (BlockApi open @{ app='terminal'; source=$tab; presentation=@{mode='split'; direction='below'; size='36%'}; activate=$true }).id
        Wait-Check { (Api "/$split").acceptsInput } 'a terminal in a mixed pane is attached to the live session host'
        Send $split "`$PID | Set-Content '$root\pane.txt';`$proof='same pane'"
        Wait-Check { Test-Path "$root\pane.txt" } 'the split process records an identity before handoff'
        $panePid = [IO.File]::ReadAllText("$root\pane.txt").Trim()
        $sheet = BlockApi mode @{id='review';source=$split;input=@{plan='Transient review'}}
        Check ($sheet.blocks.Count -eq 3) 'a real mode is attached to the split shell before disconnect'
        $disconnect = Start-Ui @('--disconnect','--instance','main') $UpgradeExe
        Check ($replacement.WaitForExit(12000) -and $disconnect.WaitForExit(5000)) 'the mixed UI disconnects cleanly'
        $replacement = Start-Ui @('--instance','main') $UpgradeExe
        Wait-Check { (Endpoint).pid -eq $replacement.Id -and (Api "/$split").acceptsInput } 'mixed UI reconnects to the original host'
        if ($LuaSdk) {
            Wait-Check { (BlockApi mode @{id='check-ready';source=$split}).source -eq $split } 'Lua resolves a restored live pane after a mixed-layout reconnect'
        }
        $restoredBlocks = (BlockApi list @{}).blocks
        Check (($restoredBlocks | Where-Object id -eq $tab).tabId -eq ($restoredBlocks | Where-Object id -eq $split).tabId) 'live shell split geometry is restored on reconnect'
        Check (@($restoredBlocks | Where-Object id -in $sheet.blocks).Count -eq 0) 'externally published panel data is not replayed on attach'
        Send $split '"reconnected-" + $PID + "-" + $proof'
        Wait-Check { (Text $split) -match "reconnected-$panePid-same pane" } 'a split terminal keeps its own PID, variables and input'
        $refreshed = BlockApi mode @{id='review';source=$split;input=@{plan='Republished after reconnect'}}
        Check ($refreshed.blocks.Count -eq 3 -and $refreshed.source -eq $split) 'the public mode API can republish to the original source ID'
    }
    Stop-Ui $work
    Stop-Ui $replacement
    Wait-Check { !(WorkerProcesses) } 'clean shutdown releases the session host'

    # Deliberately exercise host loss in a separate pool. No UI is writing the
    # checkpoint at the time the new request arrives. No agent commands are run.
    $sharedPolicy = '{"endpoint":{"confirmInput":false},"protocol":{"register":false},"sessionHost":{"checkpointSeconds":300},"session":{"resumeAgents":false,"onWindowClose":"disconnect"},"extensions":{"summon":{"enabled":false}}}'
    [IO.File]::WriteAllText((Join-Path $config 'settings.jsonc'), $sharedPolicy)
    $probe = Start-Ui @('--attach','missing')
    Check ($probe.WaitForExit(5000) -and $probe.ExitCode -ne 0 -and !(WorkerProcesses)) 'strict attach never allocates a host when absent'
    $test = Start-Ui @('--dev')
    $lab = "$state\hosts\pool-development\instances\id-dev"
    Wait-Check { (Endpoint $lab).pid -eq $test.Id -and (Api '' $null $lab).tabs[0].isRunning } 'development preset has separate host and storage'
    $liveId = (Api '' $null $lab).tabs[0].id
    $script = Join-Path $root 'request-after-close.ps1'
    [IO.File]::WriteAllText($script, @'
[IO.File]::WriteAllText("$PSScriptRoot\request-ready", "$PID")
while (!(Test-Path "$PSScriptRoot\submit")) { Start-Sleep -Milliseconds 100 }
$body = @{tab=$env:OVERSHELL_TAB_ID;source='fixture';seq=1;state='blocked';harness='fixture';requestId='lost';requestKind='question';message='recovery-marker';session=@{id='checkpoint-id'}} | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "$env:OVERSHELL_ENDPOINT/v1/report" -Headers @{Authorization="Bearer $env:OVERSHELL_TOKEN"} -ContentType 'application/json' -Body $body | Out-Null
'@)
    [void](Api "/$liveId/input" @{text="& '$script'";enter=$true} $lab)
    Wait-Check { Test-Path "$root\request-ready" } 'real shell ready before closing the UI'
    Stop-Ui $test
    $labHost = @(WorkerProcesses)[0]
    Check ($null -ne $labHost) 'normal window close keeps a persistent instance alive'
    # No UI can forward a settings event. Only the shared host policy changes;
    # the isolated UI's copy still requests a five-minute interval.
    [IO.File]::WriteAllText("$config\new-settings.jsonc", $sharedPolicy.Replace('300','1'))
    [IO.File]::Move("$config\new-settings.jsonc", "$config\settings.jsonc", $true)
    [IO.File]::WriteAllText("$root\submit",'')
    Wait-Check {
        $checkpoint = [IO.File]::ReadAllText("$lab\host-checkpoint.json") | ConvertFrom-Json
        $checkpoint.tabs[0].sessionId -eq 'checkpoint-id' -and $checkpoint.tabs[0].pending.title -eq 'recovery-marker'
    } 'the disconnected host reloads shared policy and checkpoints a new request and session ID'
    $labProcess = [Diagnostics.Process]::GetProcessById($labHost.ProcessId)
    $labProcess.Kill()
    [void]$labProcess.WaitForExit(10000)
    $missing = Start-Ui @('--host','development','--attach','dev')
    Check ($missing.WaitForExit(5000) -and $missing.ExitCode -ne 0 -and !(WorkerProcesses)) 'strict attach refuses disk recovery after host loss'
    $recovery = Start-Ui @('--dev')
    Wait-Check { (Endpoint $lab).pid -eq $recovery.Id -and (Api '' $null $lab).tabs[0].isRunning } 'an explicit cold launch recovers after host loss'
    $restored = (Api '' $null $lab).tabs[0]
    Check ($restored.id -ne $liveId -and $restored.sessionId -eq 'checkpoint-id' -and !$restored.request) 'cold recovery preserves metadata without resurrecting an actionable request'
    # Simulate an already connected control client. Removing endpoint.json alone
    # cannot tell this client that the terminal transport has gone away.
    $globalKey = @{ keys=$shortcuts[-1]; global=$true }
    [void](Api "/$($restored.id)/shortcut" $globalKey $lab)
    $binding = Endpoint $lab
    $activeHost = @(WorkerProcesses)[0]
    $activeProcess = [Diagnostics.Process]::GetProcessById($activeHost.ProcessId)
    $activeProcess.Kill()
    [void]$activeProcess.WaitForExit(10000)
    Wait-Check { !(Test-Path "$lab\endpoint.json") } 'disconnected UI stops advertising its control endpoint'
    $control = @{ Headers=@{ Authorization='Bearer '+$binding.token }; NoProxy=$true; TimeoutSec=5; SkipHttpErrorCheck=$true }
    $url = $binding.url + '/v1/tabs/' + $restored.id
    $cached = Invoke-RestMethod @control -Uri $url
    Check ($cached.state -eq 'Disconnected' -and $cached.isConnected -eq $false -and $cached.acceptsInput -eq $false -and !$cached.isRunning -and !$cached.request) 'disconnection is explicit and distinct from a shell exit'
    foreach ($operation in @('input','reply')) {
        $result = Invoke-RestMethod @control -Uri "$url/$operation" -Method Post -ContentType 'application/json' -Body '{"text":"fixture-only"}' -StatusCodeVariable code
        Check ($code -eq 503 -and $result.error -match 'disconnected') "a disconnected UI rejects $operation from an existing control client"
    }
    $spare = Start-Ui @('--temporary')
    Wait-Check { (Get-ChildItem "$state\instances\id-temp-*\endpoint.json").Count -eq 1 } 'an independent window can start while the disconnected UI remains open'
    $path = (Get-ChildItem "$state\instances\id-temp-*\endpoint.json")[0].DirectoryName
    $spareId = (Api '' $null $path).tabs[0].id
    Check ((Api "/$spareId/shortcut" $globalKey $path).tabId -eq $spareId) 'a disconnected window releases its native global keys before closing'
    Stop-Ui $spare
    Stop-Ui $recovery
}
finally {
    [IO.File]::WriteAllText("$root\stop",'')
    foreach ($process in $processes) {
        if (!$process.HasExited) { try { Stop-Ui $process } catch { $process.Kill() } }
    }
    foreach ($child in WorkerProcesses) {
        $workerProcess = Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue
        if ($workerProcess -and !$workerProcess.WaitForExit(5000)) { $workerProcess.Kill() }
    }
    [OverShellSelfTest.Desktop]::Close($desktop)
}
