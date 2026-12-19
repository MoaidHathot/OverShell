<#
.SYNOPSIS
Measures actual WPF interactions on a private desktop. Budget failures are
reported as data by default; -EnforceBudgets makes them a failing exit code.
#>
[CmdletBinding()]
param(
    [string] $Exe = (Join-Path $PSScriptRoot '..\artifacts\bin\OverShell.App\release_win-x64\OverShell.exe'),
    [ValidateRange(3,50)] [int] $Tabs = 12,
    [ValidateRange(3,100)] [int] $Rounds = 20,
    [string] $Output = (Join-Path $PSScriptRoot '..\artifacts\selftest\interactions'),
    [switch] $EnforceBudgets,
    [ValidateSet('adaptive','system','software')] [string] $WpfRendering = 'adaptive'
)
$ErrorActionPreference = 'Stop'
$tag = 'bench-' + [guid]::NewGuid().ToString('N')
$root = [IO.Directory]::CreateDirectory((Join-Path $Output $tag)).FullName
$temp = Join-Path $env:LOCALAPPDATA 'Temp\opencode\overshell-interactions'
& "$PSScriptRoot\Invoke-QuickAccessTests.ps1" -Modes interactions -Exe $Exe -Tag $tag -TempRoot $temp -Output $root -WpfRendering $WpfRendering `
    -Env @{ OVERSHELL_BENCH_TABS = "$Tabs"; OVERSHELL_BENCH_ROUNDS = "$Rounds" }
if ($LASTEXITCODE -ne 0) { throw "Interaction fixture failed: $root" }
$file = Join-Path $root 'interactions\state\interactions.json'
$result = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json
Write-Host "WPF rendering: $($result.rendering)"
Write-Host ("Per round: {0:F1} ms elapsed, {1:F1} ms UI process CPU" -f $result.elapsedMsPerRound,$result.uiCpuMsPerRound)
$table = foreach ($sample in $result.warm) {
    $latency = if ($sample.interaction -eq 'DispatcherDelay') { $sample.work } else { $sample.toFrame }
    [pscustomobject]@{
        Metric=$sample.interaction; Count=$latency.count; WorkP95=$sample.work.p95Ms; P50=$latency.medianMs; P95=$latency.p95Ms;
        Max=$latency.maximumMs; Budget=$sample.budgetMs; Late=$latency.overBudget; Missing=$sample.missingFrames
    }
}
$table | Format-Table -AutoSize
Write-Host ("Idle host CPU: {0:F2}% of one core. Measurements: {1}" -f $result.idlePercent,$file)
if ($EnforceBudgets -and ($result.idlePercent -ge 1 -or ($table | Where-Object {
    $_.Missing -gt 0 -or $_.P95 -gt $_.Budget -or ($_.Metric -eq 'DispatcherDelay' -and $_.Late -gt 0)
}))) { throw 'Interaction budgets exceeded' }
