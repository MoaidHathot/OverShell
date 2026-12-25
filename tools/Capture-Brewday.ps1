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
# Keep the scratch project outside any enclosing checkout so the tab caption
# shows Brewday rather than the name of the repository running this script.
$root = Join-Path ([IO.Path]::GetTempPath()) "OverShell-Brewday-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($dir)
$oldTemp, $oldTmp = $env:TEMP, $env:TMP
try {
    $entry = ([uri](Join-Path (Split-Path $exePath) 'examples/brewday/start.mjs')).AbsoluteUri
    node --input-type=module -e 'const {prepare}=await import(process.argv[1]);prepare(process.argv[2],process.argv[3])' $entry $root $exePath
    if ($LASTEXITCODE) { throw 'Brewday setup failed' }
    $env:TEMP = $env:TMP = $root
    # Tool-store executables normally hand off to a detached window. The runner
    # needs the lifetime of the actual UI, including for a staged NuGet tool.
    function Capture([string]$mode, [string]$profiles) {
        $vars = @{ OVERSHELL_WT_SETTINGS = $profiles; OVERSHELL_BREWDAY_KEEP = [int]$KeepPrice.IsPresent }
        & "$PSScriptRoot/Invoke-SelfTest.ps1" -Mode $mode -Exe $exePath -Arguments @('--no-detach') -ConfigDir "$root/config" -StateDir "$root/$mode-state" -Desktop "brewday-$([guid]::NewGuid())" -Env $vars
        if ($LASTEXITCODE) { throw "See $root/overshell-selftest.log" }
        Copy-Item -LiteralPath "$root/overshell-selftest.log" -Destination "$dir/$mode.log" -Force
    }
    $pwsh = Join-Path $PSHOME 'pwsh.exe'
    $intro = @{
        defaultProfile = 'PowerShell'
        profiles = @{ list = @(@{
            name = 'PowerShell'; guid = '89476137-05b2-457f-b569-8ad78559ec55'; startingDirectory = "$root/Brewday"
            commandline = "`"$pwsh`" -NoLogo -NoProfile -NoExit -File `"$PSScriptRoot/fixtures/BrewdayPrompt.ps1`" `"$exePath`""
            font = @{ face = 'Consolas'; size = 20 }
        }) }
    }
    $intro | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$root/prompt.json" -Encoding utf8NoBOM
    Capture 'brewday-prompt' "$root/prompt.json"
    Capture 'brewday' "$root/profiles.json"
    foreach ($pattern in '0?-*.png','typing-*.png') {
        Get-ChildItem -LiteralPath $root -Filter $pattern | Copy-Item -Destination $dir -Force
    }
} finally { $env:TEMP = $oldTemp; $env:TMP = $oldTmp }
