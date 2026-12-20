<#
.SYNOPSIS
Checks workspace choices on a private desktop. Dialog decisions run in the fixture UI;
the launcher verifies the actual process and live terminal state across window exits.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [string] $Output = (Join-Path $PSScriptRoot '..\artifacts\selftest\workspace-lifecycle')
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path -LiteralPath $Exe).Path
& "$PSScriptRoot\Invoke-SelfTest.ps1" -LoadDesktopOnly
$tag = 'workspace-' + [Guid]::NewGuid().ToString('N')
$root = [IO.Directory]::CreateDirectory((Join-Path $Output $tag)).FullName
$state = [IO.Directory]::CreateDirectory((Join-Path $root 'state')).FullName
$config = [IO.Directory]::CreateDirectory((Join-Path $root 'config')).FullName
$fixture = Join-Path $root 'profiles.json'
[IO.File]::WriteAllText($fixture, '{"defaultProfile":"QA","profiles":{"list":[{"guid":"302a0b80-f71f-49ed-83d2-057c26d389db","name":"QA","commandline":"powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass"}]}}')
$settings = '{"instances":{"onLaunch":"ask"},"protocol":{"register":false},"extensions":{"summon":{"enabled":false}},"notifications":{"sinks":{"sound":{"enabled":false},"toast":{"enabled":false}}}}'
$environment = @{ OVERSHELL_CONFIG_DIR=$config; OVERSHELL_STATE_DIR=$state; OVERSHELL_WT_SETTINGS=$fixture;
    OVERSHELL_SELFTEST_INSTANCE=$tag; OVERSHELL_TRACE_AGENTS='1'; TEMP=$root; TMP=$root }
$desktop = [OverShellSelfTest.Desktop]::Create($tag)
$started = Get-Date
$processes = [Collections.Generic.List[Diagnostics.Process]]::new()
function Window([string[]]$Options = @(), [string]$Mode = '') {
    $environment.OVERSHELL_SELFTEST = $Mode
    $child = [OverShellSelfTest.Desktop]::Start($tag, $Exe, [string[]](@('--no-detach') + $Options), $environment)
    $p = [Diagnostics.Process]::GetProcessById($child)
    [void]$p.Handle
    $processes.Add($p)
    return $p
}
function Check($condition, $label) {
    if (!$condition) { throw "FAIL: $label" }
    [IO.File]::AppendAllText("$root\checks.log", "PASS: $label`n")
    Write-Host "PASS: $label"
}
function Wait-Check([scriptblock]$condition, $label) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt 20) {
        try { if (& $condition) { Check $true $label; return } }
        catch { $lastError = $_.Exception.Message }
        Start-Sleep -Milliseconds 120
    }
    throw "FAIL: $label ($lastError)"
}
function ReadJson($file) { [IO.File]::ReadAllText($file) | ConvertFrom-Json }
function Tabs($path = $state) {
    $e = ReadJson "$path\endpoint.json"
    (Invoke-RestMethod -Uri "$($e.url)/v1/tabs" -Headers @{Authorization='Bearer '+$e.token} -TimeoutSec 5 -NoProxy).tabs
}
function CloseWindow($p) {
    if ([OverShellSelfTest.Desktop]::CloseWindows($tag, $p.Id, @()) -lt 1) { throw 'No fixture window to close' }
    if (!$p.WaitForExit(12000) -or $p.ExitCode -ne 0) { throw "UI $($p.Id) did not close normally" }
}
function Workers {
    $ids = @($processes | ForEach-Object { $_.Id })
    Get-CimInstance Win32_Process -Filter "name='OverShell.exe'" | Where-Object {
        $_.CreationDate -ge $started -and $_.ParentProcessId -in $ids -and $_.ExecutablePath -eq $Exe -and $_.CommandLine -match '--session-host'
    }
}
Write-Host "Evidence: $root"
try {
    [IO.File]::WriteAllText("$config\settings.jsonc", $settings)
    $picker = Window
    Wait-Check { [OverShellSelfTest.Desktop]::Windows($tag, $picker.Id) -match 'Open workspace' } 'Ask presents the startup picker before allocating a session'
    CloseWindow $picker
    Check (!(Workers) -and !(Test-Path "$state\endpoint.json")) 'cancelling Ask exits cleanly with no host or window'

    [IO.File]::WriteAllText("$config\settings.jsonc", $settings.Replace('"ask"','"smart"'))
    $hide = Window -Mode rememberhide
    Check ($hide.WaitForExit(18000) -and $hide.ExitCode -eq 0) 'default X offers Hide and closes the UI after remembering it'
    $first = ReadJson "$state\fixture.json"
    $shell = [Diagnostics.Process]::GetProcessById($first.processId)
    Check ((ReadJson "$config\settings.jsonc").instances.profiles.'default/main'.onWindowClose -eq 'disconnect' -and !$shell.HasExited) 'Hide stores a local policy and the original shell survives'
    $main = Window
    Wait-Check { (Tabs)[0].id -eq $first.id -and (Tabs)[0].acceptsInput } 'a plain launch after Hide reclaims the original terminal'
    CloseWindow $main
    Check (!$shell.HasExited) 'remembered Hide on the next X needs no answer'

    $work = "$state\instances\id-review"
    $end = Window @('--instance','review') rememberend
    Check ($end.WaitForExit(18000) -and $end.ExitCode -eq 0) 'a different workspace asks independently and accepts End'
    $other = ReadJson "$work\fixture.json"
    $profiles = (ReadJson "$config\settings.jsonc").instances.profiles
    Check ($profiles.'default/main'.onWindowClose -eq 'disconnect' -and $profiles.'default/review'.onWindowClose -eq 'terminate') 'both remembered decisions coexist'
    Wait-Check { !(Get-Process -Id $other.processId -ErrorAction SilentlyContinue) -and !$shell.HasExited } 'End stops only the selected workspace processes'
    $again = Window @('--instance','review')
    Wait-Check { (Tabs $work)[0].id -ne $other.id -and (Tabs $work)[0].acceptsInput } 'a later open of an ended workspace has a fresh terminal'
    CloseWindow $again
    $probe = Window @('--attach','review')
    Check ($probe.WaitForExit(10000) -and $probe.ExitCode -eq 2 -and !$shell.HasExited) 'remembered End closes without prompting and leaves nothing live to attach'
    [IO.File]::WriteAllText("$config\settings.jsonc", [IO.File]::ReadAllText("$config\settings.jsonc").Replace('"disconnect"','"terminate"'))
    $cleanup = Window @('--attach','main')
    Wait-Check { (Tabs)[0].id -eq $first.id -and (Tabs)[0].acceptsInput } 'Main still owns the original shell after the other workspace ends'
    CloseWindow $cleanup
    Wait-Check { $shell.HasExited -and !(Workers) } 'changing the profile back to End permits a clean shutdown'
}
finally {
    foreach ($p in $processes) { if (!$p.HasExited) { $p.Kill() } }
    foreach ($child in Workers) {
        $worker = Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue
        if ($worker) { $worker.Kill() }
    }
    [OverShellSelfTest.Desktop]::Close($desktop)
}
