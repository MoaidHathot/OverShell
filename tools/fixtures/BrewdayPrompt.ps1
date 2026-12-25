# Private capture profile. Give the real temporary project a short drive name
# and keep the demonstration out of the user's PSReadLine history.
param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference = 'Stop'
Set-PSReadLineOption -HistorySaveStyle SaveNothing -PredictionSource None -Colors @{
    Command = $PSStyle.Foreground.FromRgb(0x61e6bd)
    Parameter = $PSStyle.Foreground.FromRgb(0xaab8ff)
}
$PSStyle.Formatting.TableHeader = $PSStyle.Foreground.FromRgb(0xaab8ff)
$env:PATH = (Split-Path $Exe) + ';' + $env:PATH
if ((Get-Command overshell -CommandType Application).Source -ne $Exe) { throw 'Expected the build under test' }
New-PSDrive -Name Dev -PSProvider FileSystem -Root (Split-Path $PWD.Path) -Scope Global | Out-Null
Set-Location 'Dev:\Brewday'
Clear-Host
