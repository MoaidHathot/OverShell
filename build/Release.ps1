<#
.SYNOPSIS
  Builds every release artifact of OverShell (DESIGN.md §13), in two phases so the
  binaries can be signed in between.

.DESCRIPTION
  Phase "build":   publish framework-dependent and self-contained x64 and Arm64, pack the .NET tool,
                   unpack the tool package - everything lands under artifacts/release/stage/ -
                   and write stage/signing-catalog.txt, the exact list of binaries we sign:
                   our own (OverShell*.exe, OverShell*.dll) and the terminal control's two when
                   they arrive unsigned (our fork of microsoft/terminal signs them since
                   1.26.260930.2; a signed file is left alone). The ConPTY binaries keep their
                   Microsoft signatures and are left alone.
  Phase "package": repack the tool package from the (signed) staging copy, zip both publish
                   flavours, write SHA-256 sums, render the winget manifests from winget/templates.
  Phase "all":     both, unsigned - what a local run does.

  No elevation is needed. Restore may also fetch a pinned Microsoft release asset.

.PARAMETER Version
  Package version, e.g. 0.1.0. The release workflow passes the tag without its "v".

.PARAMETER RequireSigned
  Fail the package phase if any catalogued binary lacks a valid Authenticode signature.
  The release workflow passes it whenever signing ran, so a silent signing failure cannot
  ship unsigned bits under a signed-looking release.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')] [string] $Version,
    [ValidateSet('build', 'package', 'all')] [string] $Phase = 'all',
    [string] $Repository = 'MoaidHathot/OverShell',
    [switch] $RequireSigned
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ConPty.ps1')

$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts\release'
$stage = Join-Path $out 'stage'
$catalog = Join-Path $stage 'signing-catalog.txt'
$project = Join-Path $root 'src\OverShell.App\OverShell.App.csproj'
$common = @('-c', 'Release', "-p:Version=$Version", '-nologo', '-v:m', '-m:1')
$architectures = @('x64', 'arm64')
$utf8 = [Text.UTF8Encoding]::new($false)

function Step([string] $text) { Write-Host "==> $text" -ForegroundColor Cyan }

function Invoke-Dotnet([string[]] $arguments) {
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($arguments -join ' ') failed with exit code $LASTEXITCODE" }
}

function Get-Signable {
    # Our own assemblies, and the two terminal-control binaries only when they arrive unsigned:
    # they are built by our fork of microsoft/terminal, whose release signs them with the same
    # certificate since 1.26.260930.2 - then they are left as they are (a second signature would
    # be noise), while an older or locally built package still gets covered here. The ConPTY
    # binaries keep their Microsoft signatures.
    Get-ChildItem $stage -Recurse -File | Where-Object {
        if ($_.Name -like 'OverShell*.exe' -or $_.Name -like 'OverShell*.dll') { return $true }
        if ($_.Name -in 'Microsoft.Terminal.Wpf.dll', 'Microsoft.Terminal.Control.dll') { return (Get-AuthenticodeSignature $_.FullName).Status -ne 'Valid' }
        return $false
    }
}

if ($Phase -in 'build', 'all') {
    Step "Clean $out"
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    New-Item -ItemType Directory -Path $stage | Out-Null

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($arch in $architectures) {
        $platform = if ($arch -eq 'arm64') { 'ARM64' } else { 'x64' }
        $options = $common + @("-p:Platform=$platform", '-r', "win-$arch")
        Step "Publish win-$arch (framework dependent and self-contained)"
        Invoke-Dotnet (@('publish', $project) + $options + @('--self-contained', 'false', '-o', (Join-Path $stage "$arch/fd")))
        Invoke-Dotnet (@('publish', $project) + $options + @('--self-contained', 'true', '-o', (Join-Path $stage "$arch/sc")))
        Step "Pack win-$arch tool payload"
        $packDir = Join-Path $out "nupkg-unsigned/$arch"
        Invoke-Dotnet (@('pack', $project) + $options + @('-o', $packDir))
        $unpacked = if ($arch -eq 'x64') { Join-Path $stage 'nupkg' } else { Join-Path $packDir 'unpacked' }
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $packDir "OverShell.$Version.nupkg"), $unpacked)
        if ($arch -ne 'x64') {
            Move-Item -LiteralPath (Join-Path $unpacked "tools/net10.0/win-$arch") -Destination (Join-Path $stage 'nupkg/tools/net10.0')
        }
    }

    Step 'Signing catalog'
    # Paths relative to the catalog's own directory, one per line - the shape
    # azure/artifact-signing-action's files-catalog input expects.
    $signable = @(Get-Signable)
    $lines = $signable | ForEach-Object { $_.FullName.Substring($stage.Length + 1) }
    [IO.File]::WriteAllText($catalog, (($lines -join "`n") + "`n"), $utf8)
    Write-Host "Catalogued $($signable.Count) file(s) for signing in $catalog"
    $lines | ForEach-Object { "  $_" }
}

if ($Phase -in 'package', 'all') {
    if (-not (Test-Path $stage)) { throw "Nothing staged: run -Phase build first ($stage is missing)" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $dist = Join-Path $out 'dist'
    New-Item -ItemType Directory -Path $dist -Force | Out-Null

    Step 'Verify the gallery README, icon and runnable Brewday sample'
    $metadata = ([xml](Get-Content -Raw -LiteralPath (Join-Path $stage 'nupkg/OverShell.nuspec'))).package.metadata
    foreach ($entry in @('icon', 'readme')) {
        $source = if ($entry -eq 'icon') { 'brand/overshell.png' } else { 'build/nuget/README.md' }
        $file = Join-Path $stage 'nupkg' $metadata.$entry
        if ((Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath (Join-Path $root $source)).Hash) {
            throw "Unexpected NuGet $entry in $file"
        }
    }
    foreach ($sample in Get-ChildItem -LiteralPath (Join-Path $root 'examples/brewday') -File) {
        $expected = (Get-FileHash -LiteralPath $sample.FullName).Hash
        foreach ($layout in 'x64/fd', 'x64/sc', 'arm64/fd', 'arm64/sc', 'nupkg/tools/net10.0/win-x64', 'nupkg/tools/net10.0/win-arm64') {
            $path = Join-Path $stage $layout 'examples/brewday' $sample.Name
            if ((Get-FileHash -LiteralPath $path).Hash -ne $expected) { throw "Wrong sample file: $path" }
        }
    }

    Step 'Verify ConPTY payloads against the pinned Microsoft package'
    $pin = Get-ConPtyPin (Join-Path $root 'Directory.Packages.props')
    $hashes = Get-ConPtyPackageHashes (Get-ConPtyArchive $root $pin) $pin.Version $pin.Sha256
    foreach ($arch in $architectures) {
        $binaries = @{
            'conpty.dll' = "runtimes/win-$arch/native/conpty.dll"
            "$arch/OpenConsole.exe" = "build/native/runtimes/$arch/OpenConsole.exe"
        }
        foreach ($layout in "$arch/fd", "$arch/sc", "nupkg/tools/net10.0/win-$arch") {
            foreach ($name in $binaries.Keys) {
                $path = Join-Path $stage "$layout/$name"
                if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hashes[$binaries[$name]]) { throw "Wrong ConPTY binary: $path" }
            }
            $machine = if ($arch -eq 'arm64') { 0xaa64 } else { 0x8664 }
            foreach ($file in 'OverShell.exe', 'Microsoft.Terminal.Control.dll', 'conpty.dll', 'WebView2Loader.dll', 'e_sqlite3.dll') {
                $path = Join-Path $stage "$layout/$file"
                $bytes = [IO.File]::ReadAllBytes($path)
                if ([BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes, 60) + 4) -ne $machine) { throw "Wrong architecture: $path" }
            }
        }
    }

    Step 'Signature check'
    $states = Get-Signable | ForEach-Object {
        $s = Get-AuthenticodeSignature $_.FullName
        # SignerCertificate is null on an unsigned file; strict mode makes that a hard error.
        $signer = if ($null -ne $s.SignerCertificate) { $s.SignerCertificate.Subject -replace ',.*', '' } else { '-' }
        [pscustomobject]@{ File = $_.FullName.Substring($stage.Length + 1); Status = $s.Status; Signer = $signer }
    }
    $states | ForEach-Object { "  {0,-10} {1,-52} {2}" -f $_.Status, $_.File, $_.Signer }
    $unsigned = @($states | Where-Object Status -ne 'Valid')
    if ($RequireSigned -and $unsigned.Count -gt 0) {
        throw "RequireSigned: $($unsigned.Count) catalogued file(s) are not validly signed: $(($unsigned.File) -join ', ')"
    }
    if (-not $RequireSigned -and $unsigned.Count -gt 0) { Write-Host "  (unsigned build - fine locally; the release workflow signs before this phase)" }

    Step 'Repack the tool package'
    # Entry names must use forward slashes and the OPC parts must stay where they were; .NET's
    # ZipFile writes '/' separators on every platform since .NET Core 3.
    $nupkgOut = Join-Path $dist "OverShell.$Version.nupkg"
    if (Test-Path $nupkgOut) { Remove-Item $nupkgOut }
    [IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $stage 'nupkg'), $nupkgOut, [IO.Compression.CompressionLevel]::Optimal, $false)

    Step 'Zip the publish flavours'
    $fdZip = Join-Path $dist "OverShell-$Version-win-x64.zip"
    foreach ($arch in $architectures) {
        foreach ($layout in 'fd', 'sc') {
            $suffix = if ($layout -eq 'sc') { '-selfcontained' } else { '' }
            $zip = Join-Path $dist "OverShell-$Version-win-$arch$suffix.zip"
            if (Test-Path $zip) { Remove-Item $zip }
            [IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $stage "$arch/$layout"), $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
        }
    }

    Step 'Checksums'
    $sums = Get-ChildItem $dist -File | Where-Object { $_.Extension -in '.zip', '.nupkg' } | ForEach-Object {
        "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)"
    }
    [IO.File]::WriteAllText((Join-Path $dist 'SHA256SUMS.txt'), (($sums -join "`n") + "`n"), $utf8)

    Step 'winget manifests'
    $fdHash = (Get-FileHash $fdZip -Algorithm SHA256).Hash.ToUpperInvariant()
    $manifestDir = Join-Path $dist "winget\manifests\m\MoaidHathot\OverShell\$Version"
    New-Item -ItemType Directory -Path $manifestDir -Force | Out-Null
    $values = @{
        '{{VERSION}}'      = $Version
        '{{SHA256}}'       = $fdHash
        '{{RELEASE_DATE}}' = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
        '{{ZIP_URL}}'      = "https://github.com/$Repository/releases/download/v$Version/$([IO.Path]::GetFileName($fdZip))"
        '{{NOTES_URL}}'    = "https://github.com/$Repository/releases/tag/v$Version"
    }
    foreach ($template in Get-ChildItem (Join-Path $root 'winget\templates') -Filter '*.yaml') {
        $text = [IO.File]::ReadAllText($template.FullName)
        foreach ($key in $values.Keys) { $text = $text.Replace($key, $values[$key]) }
        if ($text -match '\{\{[A-Z_]+\}\}') { throw "Unrendered placeholder in $($template.Name): $($Matches[0])" }
        [IO.File]::WriteAllText((Join-Path $manifestDir $template.Name), $text, $utf8)
    }

    Step 'Done'
    Get-ChildItem $dist -File | ForEach-Object { "{0,10:N0} KB  {1}" -f ($_.Length / 1KB), $_.Name }
    Get-Content (Join-Path $dist 'SHA256SUMS.txt')
}
