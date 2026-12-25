<#
.SYNOPSIS
Measures repeated real UI disconnect/attach cycles on one private Windows desktop.
.DESCRIPTION
The default is a bounded 30-terminal, 100-reconnection gate. -Hours 24 or 48
spreads the cycles over that interval. A gap in monotonic samples is reported so
sleep/resume can be tested manually without suspending a workstation from CI.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [ValidateRange(3,100)] [int] $Terminals = 30,
    [ValidateRange(1,10000)] [int] $Cycles = 100,
    [ValidateRange(0,168)] [double] $Hours = 0,
    [string] $Output = (Join-Path $PSScriptRoot '..\artifacts\selftest\endurance'),
    [switch] $InteractiveEditor
)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\Invoke-SelfTest.ps1" -LoadDesktopOnly
$Exe = (Resolve-Path -LiteralPath $Exe).Path
$tag = 'soak-' + [guid]::NewGuid().ToString('N')
$root = [IO.Directory]::CreateDirectory((Join-Path $Output $tag)).FullName
$config = [IO.Directory]::CreateDirectory((Join-Path $root 'config')).FullName
$state = [IO.Directory]::CreateDirectory((Join-Path $root 'state')).FullName
$profileFile = "$root\profiles.json"
[IO.File]::WriteAllText($profileFile, '{"defaultProfile":"Load","profiles":{"list":[{"guid":"302a0b80-f71f-49ed-83d2-057c26d389db","name":"Load","commandline":"cmd.exe /d /q"}]}}')
[IO.File]::WriteAllText("$config\settings.jsonc",'{"endpoint":{"confirmInput":false},"protocol":{"register":false},"session":{"onWindowClose":"disconnect"},"extensions":{"summon":{"enabled":false}},"sessionHost":{"historyMiB":1,"memoryMiB":16,"diskMiB":1,"checkpointSeconds":2},"notifications":{"sinks":{"toast":{"enabled":false},"sound":{"enabled":false}}}}')
$envBlock = @{ OVERSHELL_CONFIG_DIR=$config; OVERSHELL_STATE_DIR=$state; OVERSHELL_WT_SETTINGS=$profileFile; OVERSHELL_SELFTEST_INSTANCE=$tag;
    OVERSHELL_SELFTEST=''; OVERSHELL_TRACE_AGENTS='1'; TEMP=$root; TMP=$root }
$desktop = [OverShellSelfTest.Desktop]::Create($tag)
$started = Get-Date
$clock = [Diagnostics.Stopwatch]::StartNew()
$samples = [Collections.Generic.List[object]]::new()
function Launch([string[]]$Arguments) {
    $child = [OverShellSelfTest.Desktop]::Start($tag, $Exe, [string[]](@('--no-detach') + $Arguments), $envBlock)
    $p = [Diagnostics.Process]::GetProcessById($child)
    [void]$p.Handle
    $p
}
function Until([scriptblock] $condition, $label) {
    $limit = $clock.Elapsed.TotalSeconds + 60
    while ($clock.Elapsed.TotalSeconds -lt $limit) {
        try { if (& $condition) { return } } catch { $last = $_.Exception.Message }
        Start-Sleep -Milliseconds 75
    }
    throw "Timeout: $label ($last)"
}
function Api($route = '', $body = $null) {
    $ep = [IO.File]::ReadAllText("$state\endpoint.json") | ConvertFrom-Json
    if ($ep.pid -ne $ui.Id) { throw 'Not the expected UI' }
    $argsMap = @{ Uri=$ep.url+'/v1/tabs'+$route; Headers=@{Authorization='Bearer '+$ep.token}; TimeoutSec=8; NoProxy=$true }
    if ($null -ne $body) { $argsMap.Method='Post'; $argsMap.ContentType='application/json'; $argsMap.Body=($body | ConvertTo-Json -Depth 5) }
    Invoke-RestMethod @argsMap
}
function ListLive {
    $info = [Diagnostics.ProcessStartInfo]::new($Exe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.ArgumentList.Add('--instances')
    foreach ($entry in $envBlock.GetEnumerator()) { $info.Environment[$entry.Key] = $entry.Value }
    $p = [Diagnostics.Process]::Start($info)
    try { $p.StandardOutput.ReadToEnd() } finally { $p.Dispose() }
}
function Identities {
    $live = ListLive
    $live | Set-Content -LiteralPath "$root\last-inventory.txt"
    $lines = [regex]::Matches($live,'(?m)^  ([0-9a-f]+)  PID (\d+)  ')
    if ($lines.Count -ne $Terminals) { throw "Expected $Terminals live PIDs, found $($lines.Count)" }
    return ($lines | ForEach-Object { $_.Value } | Sort-Object) -join ','
}
function Detached {
    $controller = Launch @('--disconnect','--instance','main')
    try {
        if (!$controller.WaitForExit(10000) -or $controller.ExitCode -ne 0 -or !$ui.WaitForExit(20000)) { throw 'Disconnect failed' }
    } finally { $controller.Dispose() }
}
function Restored { $tabs = (Api).tabs; $tabs.Count -eq $Terminals -and @($tabs | Where-Object { !$_.isRunning }).Count -eq 0 }
function Sample($cycle, $latency) {
    $owner.Refresh()
    $ui.Refresh()
    $probe = [Diagnostics.Stopwatch]::StartNew()
    $null = Api
    $point = [pscustomobject]@{ cycle=$cycle; seconds=[math]::Round($clock.Elapsed.TotalSeconds,2); connectMs=$latency;
        controlMs=$probe.ElapsedMilliseconds; hostPid=$owner.Id; hostCpuSeconds=$owner.TotalProcessorTime.TotalSeconds;
        handles=$owner.HandleCount; hostPrivateMiB=[Math]::Round($owner.PrivateMemorySize64/1MB,2);
        hostResidentMiB=[Math]::Round($owner.WorkingSet64/1MB,2); uiResidentMiB=[Math]::Round($ui.WorkingSet64/1MB,2) }
    $samples.Add($point)
    $point | Export-Csv -NoTypeInformation -Append -LiteralPath "$root\samples.csv"
}
Write-Host "Evidence: $root"
try {
    $ui = Launch @()
    Until { (Api).tabs[0].isRunning } 'first shell'
    $hostPid = [int]([regex]::Match((ListLive),'\(PID (\d+), protocol').Groups[1].Value)
    $owner = [Diagnostics.Process]::GetProcessById($hostPid)
    if ($hostPid -lt 1 -or $owner.Path -ne $Exe -or $owner.StartTime -lt $started) { throw 'Unexpected host identity' }
    $first = (Api).tabs[0].id
    [void](Api "/$first/input" @{ text='set ENDURANCE=preserved'; enter=$true })
    for ($i=1; $i -lt $Terminals; $i++) {
        $request = @{ label="Terminal $i" }
        if ($i -eq 1 -and $InteractiveEditor) {
            $request.process = @{executable=(Get-Command nvim.exe).Source; arguments=@('--clean','-n','-i','NONE','-c',"call setline(1, 'editor-before-reconnect')")}
        }
        [void](Api '' $request)
    }
    Until { Restored } 'all initial processes'
    $tabs = (Api).tabs
    if ($InteractiveEditor) {
        $editor = ($tabs | Where-Object label -eq 'Terminal 1').id
        Until { ((Api "/$editor/screen").rows -join ' ').Contains('editor-before-reconnect') } 'Neovim alternate screen'
    }
    $source = $tabs[-1].id
    [void](Api "/$source/input" @{text='for /L %i in (1,1,40000) do @echo %i streaming terminal output abcdefghijklmnopqrstuvwxyz';enter=$true})
    [void](Api "/$source/input" @{text='echo completed-load';enter=$true})
    Until { ((Api "/$source/screen").rows -join ' ') -match 'completed-load' } 'large output drain'
    $identity = Identities
    $identity | Set-Content -LiteralPath "$root\pids.txt"
    Sample 0 0
    for ($i=1; $i -le $Cycles; $i++) {
        $target = $Hours * 3600 * $i / $Cycles
        while ($clock.Elapsed.TotalSeconds -lt $target) {
            Start-Sleep -Seconds ([Math]::Min(30, $target - $clock.Elapsed.TotalSeconds))
            Sample $i 0
        }
        if ($i % 10 -eq 0) { $ui.Kill(); [void]$ui.WaitForExit(12000) } else { Detached }
        $ui.Dispose()
        $timing = [Diagnostics.Stopwatch]::StartNew()
        $ui = Launch @('--attach','main')
        Until { Restored } "reattach cycle $i"
        $latency = $timing.ElapsedMilliseconds
        $marker = "pass-$i-"
        [void](Api "/$first/input" @{text="echo $marker%ENDURANCE%";enter=$true})
        Until { ((Api "/$first/screen").rows -join ' ').Contains($marker+'preserved') } "live input $i"
        if ($InteractiveEditor -and ($i -eq 1 -or $i % 10 -eq 0)) {
            $before = if ($i -eq 1) { 'editor-before-reconnect' } else { "editor-after-$previousEditorCycle" }
            Until { ((Api "/$editor/screen").rows -join ' ').Contains($before) } "restored interactive screen $i"
            [void](Api "/$editor/input" @{text=":call setline(1, 'editor-after-$i')"; enter=$true})
            Until { ((Api "/$editor/screen").rows -join ' ').Contains("editor-after-$i") } "interactive editor input $i"
            $previousEditorCycle = $i
        }
        if ((Identities) -ne $identity) { throw "Terminal identity changed at cycle $i" }
        Sample $i $latency
        if ($i % 10 -eq 0) { Write-Host "Cycle $i / $Cycles ($latency ms)" }
    }
    $times = @($samples | Where-Object connectMs -gt 0 | Sort-Object connectMs)
    $result = [pscustomobject]@{ cycles=$Cycles; terminals=$Terminals; durationSeconds=$clock.Elapsed.TotalSeconds;
        medianMs=$times[[int][Math]::Floor(($times.Count-1)*0.5)].connectMs; p95Ms=$times[[int][Math]::Floor(($times.Count-1)*0.95)].connectMs;
        controlP95Ms=($samples.controlMs | Sort-Object)[[int][Math]::Floor(($samples.Count-1)*0.95)];
        first=$samples[0]; last=$samples[-1]; maxHostMiB=($samples.hostPrivateMiB | Measure-Object -Maximum).Maximum }
    $result | ConvertTo-Json -Depth 4 | Tee-Object -FilePath "$root\result.json"
} finally {
    if ((Test-Path "$state\endpoint.json") -and $ui.HasExited) {
        $recoveredId = [int]([IO.File]::ReadAllText("$state\endpoint.json") | ConvertFrom-Json).pid
        if ($recoveredId -gt 0) { [void][OverShellSelfTest.Desktop]::CloseWindows($tag,$recoveredId,[string[]]@()) }
    }
    if ($ui -and !$ui.HasExited) {
        [void][OverShellSelfTest.Desktop]::CloseWindows($tag,$ui.Id,[string[]]@())
        if (!$ui.WaitForExit(10000)) { $ui.Kill() }
    }
    if ($owner -and !$owner.HasExited -and $owner.Path -eq $Exe -and $owner.StartTime -ge $started) {
        $owner.Kill()
        [void]$owner.WaitForExit(10000)
    }
    [OverShellSelfTest.Desktop]::Close($desktop)
}
