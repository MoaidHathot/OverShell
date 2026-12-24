#Requires -Version 7.0
# Captures a deterministic trip through the sample without touching the input desktop.
[CmdletBinding()]
param(
    [string] $Exe = (Join-Path $PSScriptRoot '../artifacts/bin/OverShell.App/release_win-x64/OverShell.exe'),
    [string] $Output = (Join-Path $PSScriptRoot '../artifacts/brewday'),
    [switch] $KeepPrice
)
$ErrorActionPreference = 'Stop'
$exePath = (Resolve-Path -LiteralPath $Exe).Path
$dir = [IO.Path]::GetFullPath($Output)
$root = Join-Path $dir ([guid]::NewGuid().ToString('N'))
$oldTemp, $oldTmp = $env:TEMP, $env:TMP
try {
    $entry = ([uri](Join-Path (Split-Path $exePath) 'examples/brewday/start.mjs')).AbsoluteUri
    node --input-type=module -e 'const {prepare}=await import(process.argv[1]);prepare(process.argv[2],process.argv[3])' $entry $root $exePath
    if ($LASTEXITCODE) { throw 'Brewday setup failed' }
    $env:TEMP = $env:TMP = $root
    $vars = @{ OVERSHELL_WT_SETTINGS = "$root/profiles.json"; OVERSHELL_BREWDAY_KEEP = [int]$KeepPrice.IsPresent }
    # Tool-store executables normally hand off to a detached window. The runner
    # needs the lifetime of the actual UI, including for a staged NuGet tool.
    & "$PSScriptRoot/Invoke-SelfTest.ps1" -Mode brewday -Exe $exePath -Arguments @('--no-detach') -ConfigDir "$root/config" -StateDir "$root/state" -Desktop "brewday-$([guid]::NewGuid())" -Env $vars
    if ($LASTEXITCODE) { throw "See $root/overshell-selftest.log" }
    Get-ChildItem -LiteralPath $root -Filter '0?-*.png' | Copy-Item -Destination $dir -Force
} finally { $env:TEMP = $oldTemp; $env:TMP = $oldTmp }
