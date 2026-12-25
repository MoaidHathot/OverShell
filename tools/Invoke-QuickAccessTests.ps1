<#
.SYNOPSIS
Runs quick-access and related regressions on isolated private Win32 desktops.
.DESCRIPTION
Each mode has its own TEMP, config and state. quickrestore1/quickrestore2, details1/details2
and signout1/signout2 share their own restart fixtures (details1 and signout1 are terminated
abruptly). Logs, WPF captures and a machine-readable summary are retained under Output.
Separate invocations with distinct Output/Tag can run concurrently without taking focus.
#>
[CmdletBinding()]
param(
    [string[]] $Modes = @('quicknav', 'aliases', 'floats', 'scratch', 'quickrestore1', 'quickrestore2'),
    [string] $Exe = (Join-Path $PSScriptRoot '..\artifacts\bin\OverShell.App\debug_win-x64\OverShell.exe'),
    [string] $Output = (Join-Path $PSScriptRoot '..\artifacts\selftest\quick-access\final'),
    [string] $TempRoot = (Join-Path ([IO.Path]::GetTempPath()) 'overshell-quick-access'),
    [string] $Tag = 'final',
    [hashtable] $Env = @{},
    [switch] $PlainPowerShell,
    [switch] $TraceShellHook,
    [ValidateSet('adaptive','system','software')] [string] $WpfRendering = 'adaptive'
)
$ErrorActionPreference = 'Stop'
$Output = [IO.Path]::GetFullPath($Output)
$Exe = [IO.Path]::GetFullPath($Exe)
[IO.Directory]::CreateDirectory($Output) | Out-Null
$fixture = Join-Path $Output 'profiles.json'
# Windows PowerShell defaults to Restricted on clean machines. Permit only this
# fixture process to load the generated prompt hook; the user's policy is untouched.
[IO.File]::WriteAllText($fixture, '{"defaultProfile":"QA PowerShell","profiles":{"list":[{"guid":"302a0b80-f71f-49ed-83d2-057c26d389db","name":"QA PowerShell","commandline":"powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass"}]}}')
if ($PlainPowerShell) {
    # Control: same shell, only the two markers needed to time an interactive prompt.
    $name = 'Plain PowerShell control'
    $command = 'powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -NoExit -Command "function global:prompt { [string][char]27 + '']133;A'' + [char]7 + ''PS> '' + [char]27 + '']133;B'' + [char]7 }"'
    $profileFixture = @{defaultProfile=$name; profiles=@{list=@(@{name=$name; commandline=$command})}}
    [IO.File]::WriteAllText($fixture, ($profileFixture | ConvertTo-Json -Depth 6 -Compress))
}
if ($TraceShellHook) {
    # Profile the real hook on a clean Windows PowerShell module cache. Mark
    # phases in a fixture copy; the shipping script has no diagnostics code.
    $name = 'Timed PowerShell hook'
    $path = Join-Path $Output 'timed-hook.ps1'
    $logFile = (Join-Path $Output 'hook-times.log').Replace("'", "''")
    $source = Get-Content -Raw (Join-Path $PSScriptRoot '../src/OverShell.Core/Resources/integrations/shell-overshell-prompt.ps1')
    $mark = '[IO.File]::AppendAllText(''' + $logFile + ''', (''{0} ms  PHASE'' -f $watch.ElapsedMilliseconds) + [char]10)'
    foreach ($step in 'if (($env:OVERSHELL_TAB_ID', '$global:__OverShellCommandMarks =', '$global:__OverShellPromptWrapped =', 'function global:PSConsoleHostReadLine', 'function global:prompt') {
        $source = $source.Replace($step, $mark.Replace('PHASE', $step) + "`n" + $step)
    }
    [IO.File]::WriteAllText($path, $source)
    $command = 'powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -NoExit -Command "$watch = [Diagnostics.Stopwatch]::StartNew(); . ''' + $path.Replace("'", "''") + '''; ' + $mark.Replace('PHASE','hook finished') + '"'
    $profileFixture = @{defaultProfile=$name; profiles=@{list=@(@{name=$name; commandline=$command})}}
    [IO.File]::WriteAllText($fixture, ($profileFixture | ConvertTo-Json -Depth 6 -Compress))
}
$results = @()
$originalTemp = $env:TEMP
$originalTmp = $env:TMP
try {
    foreach ($mode in $Modes) {
        $group = if ($mode -in @('quickrestore1', 'quickrestore2')) { 'restart' } elseif ($mode -in @('details1', 'details2')) { 'details-restart' } elseif ($mode -in @('signout1', 'signout2')) { 'signout-restart' } elseif ($mode -in @('blockrestore1', 'blockrestore2')) { 'blocks-restart' } else { $mode }
        $root = Join-Path $Output $group
        $state = Join-Path $root 'state'
        $temp = Join-Path $TempRoot "$Tag-$group"
        $config = Join-Path $temp 'config'
        foreach ($directory in @($root, $config, $temp)) { [IO.Directory]::CreateDirectory($directory) | Out-Null }
        $keep = $mode -in @('quickrestore2', 'details2', 'signout2', 'blockrestore2')
        if (-not $keep) {
            $settings = @{ protocol = @{ register = $false }; session = @{ confirmCloseWithAgents = ($mode -eq 'resilience') }; extensions = @{ summon = @{ enabled = ($mode -eq 'summon') } }; notifications = @{ sinks = @{ sound = @{ enabled = $false }; toast = @{ enabled = $false }; palantir = @{ enabled = $false } } } }
            $settings.session.onWindowClose = 'terminate'
            $settings.window = @{ wpfRendering = $WpfRendering }
            [IO.File]::WriteAllText((Join-Path $config 'settings.jsonc'), (ConvertTo-Json $settings -Depth 6).Replace("`r`n", "`n"))
        }
        $env:TEMP = $temp
        $env:TMP = $temp
        $environment = @{ OVERSHELL_WT_SETTINGS = $fixture; OVERSHELL_TEST_NVIM_BRIDGE = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../docs/blocks/overshell.nvim.lua')) }
        if ($mode -eq 'programs') {
            $environment.OVERSHELL_TEST_PYTHON = (Get-Command python.exe -CommandType Application | Select-Object -First 1).Source
            $environment.OVERSHELL_TEST_PROGRAM = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../tests/program-status.py'))
        }
        foreach ($key in $Env.Keys) { $environment[$key] = $Env[$key] }
        $end = if ($mode -in @('details1', 'signout1')) { 'kill' } else { 'close' }
        & (Join-Path $PSScriptRoot 'Invoke-SelfTest.ps1') -Mode $mode -Exe $Exe -ConfigDir $config -StateDir $state -KeepState:$keep -Desktop "overshell-$Tag-$group" -Env $environment -End $end
        $passed = $LASTEXITCODE -eq 0
        $log = Join-Path $temp 'overshell-selftest.log'
        $tally = if (Test-Path -LiteralPath $log) { (Select-String -LiteralPath $log -Pattern '=== selftest tally:' | Select-Object -Last 1).Line } else { $null }
        foreach ($name in @('overshell-selftest.log', 'overshell-agents.log', 'overshell-crash.log')) {
            $path = Join-Path $temp $name
            if (Test-Path -LiteralPath $path) { Copy-Item -LiteralPath $path -Destination (Join-Path $root "$mode-$name") }
        }
        Get-ChildItem -LiteralPath $temp -Filter '*.png' -File | Copy-Item -Destination $root -Force
        $savedConfig = Join-Path $root "$mode-configuration"
        [IO.Directory]::CreateDirectory($savedConfig) | Out-Null
        Copy-Item -Path (Join-Path $config '*') -Destination $savedConfig -Recurse -Force
        $results += [pscustomobject]@{ mode = $mode; passed = $passed; tally = $tally; directory = $root }
    }
}
finally {
    $env:TEMP = $originalTemp
    $env:TMP = $originalTmp
    [IO.File]::WriteAllText((Join-Path $Output 'summary.json'), (ConvertTo-Json -InputObject @($results) -Depth 5).Replace("`r`n", "`n"))
}
if (@($results | Where-Object { -not $_.passed }).Count -gt 0) { exit 1 }
exit 0
