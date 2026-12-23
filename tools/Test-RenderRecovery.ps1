# Called from Invoke-LiveSessionTests.ps1 -RenderRecoveryOnly. Faults never
# use installed fonts directly or change registration on the machine.
if (!$RenderRecoveryOnly -or $tag -notmatch '^live-[0-9a-f]{32}$' -or $envBlock.OVERSHELL_SELFTEST_INSTANCE -ne $tag -or
    $envBlock.OVERSHELL_STATE_DIR -ne $state -or $envBlock.TEMP -ne $root -or !$desktop) { throw 'Requires the isolated live-session runner' }
$crash=Join-Path $root 'overshell-crash.log'
$self=Join-Path $root 'overshell-selftest.log'
function Start-FontTarget($mode) {
    $argsForWindow=@('--instance','main','--fresh')
    if ($Exe -ne $UpgradeExe) {
        $source=Start-Ui $argsForWindow
        Wait-Check { (Endpoint).pid -eq $source.Id -and (Api '').tabs[0].acceptsInput } 'the source renderer owns a real terminal'
        $original=(Api '').tabs[0].id
        $argsForWindow=@('--upgrade','--instance','main')
    }
    $envBlock.OVERSHELL_SELFTEST=$mode
    $target=Start-Ui $argsForWindow $UpgradeExe
    $envBlock.OVERSHELL_SELFTEST=''
    if ($Exe -ne $UpgradeExe) {
        Wait-Check { $source.HasExited -and (Endpoint).pid -eq $target.Id -and (Api "/$original").acceptsInput } 'the patched UI adopted the original live terminal'
        Check (@(WorkerProcesses)[0].ExecutablePath -eq $Exe) 'the selected source host is still running'
    }
    return $target
}
$main=Start-FontTarget 'fontloss'
Wait-Check { (Test-Path $self) -and (Select-String -LiteralPath $self -SimpleMatch '=== selftest end ===' -Quiet) } 'the WPF dispatcher returned to idle after font loss'
Check (!$main.HasExited -and (Endpoint).pid -eq $main.Id -and (Select-String -LiteralPath $self -SimpleMatch 'selftest (fontloss) result: ALL PASS' -Quiet)) 'the original UI recovered both usable tabs without restarting'
Check ((Test-Path "$root\font-recovered.png") -and (Get-Item $crash).Length -lt 128KB) 'real badge capture and a bounded diagnostic trace'
Stop-Ui $main
Wait-Check { !(WorkerProcesses) } 'the first fixture closed normally'

foreach ($yes in $true,$false) {
    $ui=Start-FontTarget 'renderloop'
    Wait-Check { (Endpoint).pid -eq $ui.Id -and (Api '').tabs[0].acceptsInput } 'the persistent-fault fixture has an interactive shell'
    $worker=Get-Process -Id @(WorkerProcesses)[0].ProcessId
    $null=$worker.Handle
    $tab=(Api '').tabs[0].id
    $markerPath=(Join-Path $root 'ready-for-font-loss').Replace("'", "''")
    Send $tab "`$global:marker='preserved-'+`$PID; `$marker | Set-Content -LiteralPath '$markerPath'"
    Wait-Check { Test-Path "$root\ready-for-font-loss" } 'a live shell variable and its process identity were recorded'
    $marker=Get-Content "$root\ready-for-font-loss"
    Wait-Check { [OverShellSelfTest.Desktop]::Windows($tag,$ui.Id) -like '*|Reconnect workspace*' } 'a persistent failure stopped the bad renderer and offered a native reconnect'
    Check (!$worker.HasExited -and !(Test-Path "$state\endpoint.json")) 'the host survived and the bad UI released its input endpoint'
    Check ([OverShellSelfTest.Desktop]::AnswerReconnect($tag,$ui.Id,$yes)) "the isolated recovery prompt accepted reconnect=$yes"
    if ($yes) {
        Wait-Check { (Endpoint).pid -ne $ui.Id -and (Api "/$tab").acceptsInput } 'reconnect reached the exact original terminal'
        $next=Get-Process -Id (Endpoint).pid
        $processes.Add($next)
        $cmd=(Get-CimInstance Win32_Process -Filter "ProcessId=$($next.Id)").CommandLine
        Check ($cmd -match '--attach main --expect [a-f0-9]{32} --safe-ui') 'the new window is a strict generation-bound safe UI'
    } else {
        Check ($ui.WaitForExit(8000) -and !$worker.HasExited -and !(Test-Path "$state\endpoint.json")) 'declining reconnect leaves the live workspace in the background'
        $next=Start-Ui @('--attach','main','--safe-ui') $UpgradeExe
        Wait-Check { (Endpoint).pid -eq $next.Id -and (Api "/$tab").acceptsInput } 'manual strict attach still works after declining'
    }
    Check ($ui.WaitForExit(8000) -and !$worker.HasExited) 'the retired UI exited without ending the session host'
    Send $tab '"verified-"+$global:marker'
    Wait-Check { (Text $tab).Contains("verified-$marker") } 'same PowerShell PID, variable and working input after recovery'
    Stop-Ui $next
    Wait-Check { !(WorkerProcesses) } 'explicit close after recovery released the isolated host'
    Remove-Item -LiteralPath "$root\ready-for-font-loss"
}
Check ((Get-Item $crash).Length -lt 256KB) 'three real font failures produced only small diagnostic samples'
