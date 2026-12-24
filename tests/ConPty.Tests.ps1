#Requires -Version 7.0
# Run after dotnet build. Exercise the updater without accessing either online service.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = Split-Path $PSScriptRoot
. (Join-Path $repo 'build/Update-ConPty.ps1')

function Check([bool] $Ok, [string] $Name) {
    if (!$Ok) { throw "FAIL: $Name" }
    Write-Host "PASS: $Name"
}

function Reject([string] $Message, [scriptblock] $Run) {
    try { & $Run } catch {
        if ($_.Exception.Message -notlike "*$Message*") { throw }
        Write-Host "PASS: rejected $Message"
        return
    }
    throw "Expected failure: $Message"
}

function Release {
    $name = 'Microsoft.Windows.Console.ConPTY.1.25.100.nupkg'
    return @{
        tag_name = 'v1.25.3551.0'; draft = $false; prerelease = $false
        assets = @(@{ name = 'unrelated.zip' }, @{
            name = $name; state = 'uploaded'; digest = 'sha256:' + ('a' * 64)
            browser_download_url = "https://github.com/microsoft/terminal/releases/download/v1.25.3551.0/$name"
        })
    }
}

$asset = Get-StableConPtyAsset (Release)
Check ($asset.Version -eq '1.25.100' -and $asset.Sha256 -eq ('a' * 64)) 'stable asset from the official release'
foreach ($field in 'prerelease', 'draft') {
    $release = Release
    $release[$field] = $true
    Reject 'published, stable' { Get-StableConPtyAsset $release }
}
$release = Release
$release.assets[1].name = 'Microsoft.Windows.Console.ConPTY.1.25.100-preview.nupkg'
Reject 'exactly one stable' { Get-StableConPtyAsset $release }
$release = Release
$release.assets += $release.assets[1]
Reject 'exactly one stable' { Get-StableConPtyAsset $release }
foreach ($field in 'digest', 'browser_download_url', 'state') {
    $release = Release
    $release.assets[1][$field] = 'unexpected'
    Reject 'Unexpected ConPTY release' { Get-StableConPtyAsset $release }
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) "conpty-test-$([guid]::NewGuid())"
[void][IO.Directory]::CreateDirectory($tmp)
try {
    $file = Join-Path $tmp 'Directory.Packages.props'
    $initial = @'
<Project>
  <!-- Keep other pins intact. -->
  <ItemGroup Label="ConPTY">
    <PackageVersion Include="Microsoft.Windows.Console.ConPTY" Version="1.25.99" />
  </ItemGroup>
  <ItemGroup><PackageVersion Include="Other" Version="1.25.99" /></ItemGroup>
</Project>
'@
    [IO.File]::WriteAllText($file, $initial)
    $pin = Get-ConPtyPin $file
    Check ((Get-ConPtyDecision $pin $asset $true) -eq 'Dependabot') 'ordinary NuGet bumps belong to Dependabot'
    $update = [pscustomobject]@{
        Action = Get-ConPtyDecision $pin $asset $false
        Previous = $pin.Version; Source = 'GitHub'; Tag = $asset.Tag; Version = $asset.Version; Sha256 = $asset.Sha256
    }
    Write-ConPtyPin $file $update
    $pin = Get-ConPtyPin $file
    Check ($pin.Version -eq '1.25.100' -and $pin.Source -eq 'GitHub' -and $pin.Tag -eq $asset.Tag -and $pin.Sha256 -eq $asset.Sha256) 'numeric upgrade updates the three GitHub pins together'
    Check ((Get-ConPtyDecision $pin $asset $false) -eq 'Current') 'no duplicate GitHub update'
    Check ((Get-ConPtyDecision $pin @{ Version = '1.25.99' } $true) -eq 'Older') 'no downgrade even when NuGet lags'
    Reject 'changed since verification' { Write-ConPtyPin $file $update }
    Reject 'without a ConPTY version bump' { Get-ConPtyDecision $pin @{ Version = $pin.Version; Sha256 = 'b' * 64 } $true }

    $update.Action = Get-ConPtyDecision $pin $asset $true
    $update.Previous = $pin.Version
    $update.Source = 'NuGet'
    Write-ConPtyPin $file $update
    $expected = $initial.Replace('ConPTY" Version="1.25.99', 'ConPTY" Version="1.25.100')
    Check ([IO.File]::ReadAllText($file) -ceq $expected) 'same-version handoff restores a literal NuGet pin and preserves surrounding XML'
    Check ((Get-ConPtyDecision (Get-ConPtyPin $file) $asset $true) -eq 'Current') 'no recurring handoff'

    # Use a copy of what CI restored, never mutate the NuGet cache.
    $real = Get-ConPtyPin (Join-Path $repo 'Directory.Packages.props')
    $copy = Join-Path $tmp 'sample.nupkg'
    $source = Get-ConPtyArchive $repo $real
    Copy-Item -LiteralPath $source -Destination $copy
    Reject 'SHA-256 mismatch' { Get-ConPtyPackageHashes $copy $real.Version ('0' * 64) }
    Reject 'Unexpected ConPTY package identity' { Get-ConPtyPackageHashes $copy '0.0.0' }
    $archive = [IO.Compression.ZipFile]::Open($copy, 'Update')
    try { $archive.GetEntry('runtimes/win-x64/native/conpty.dll').Delete() } finally { $archive.Dispose() }
    Reject 'signature verification failed' { Get-ConPtyPackageHashes $copy $real.Version (Get-FileHash $copy).Hash }

    # Simulate publication of that same signed package without depending on when
    # Microsoft publishes it, or on NuGet.org being reachable from the test host.
    $sample = @{ Name = 'sample.nupkg'; Version = $real.Version }
    function Invoke-WebRequest([string] $Uri, [string] $OutFile, [switch] $SkipHttpErrorCheck, [int] $TimeoutSec) {
        if ($OutFile) { Copy-Item -LiteralPath $source -Destination $OutFile; return }
        return @{ StatusCode = $code; Content = @"
<entry><properties><Id>Microsoft.Windows.Console.ConPTY</Id><Version>$($sample.Version)</Version>
<IsPrerelease type="boolean">false</IsPrerelease><Published type="datetime">$published</Published>
<PackageHashAlgorithm>SHA512</PackageHashAlgorithm><PackageHash>$digest</PackageHash></properties></entry>
"@ }
    }
    $published = '2026-01-01'
    $digest = 'bad'
    $code = 404
    Check (!(Test-ConPtyOnNuGet $sample @{} $tmp)) 'an exact NuGet 404 allows GitHub fallback'
    $code = 503
    Reject 'HTTP 503' { Test-ConPtyOnNuGet $sample @{} $tmp }
    $code = 200
    Reject 'Unexpected NuGet.org SHA-512' { Test-ConPtyOnNuGet $sample @{} $tmp }
    $published = '1900-01-01'
    Reject 'unlisted NuGet.org package' { Test-ConPtyOnNuGet $sample @{} $tmp }
    $published = '2026-01-01'
    $digest = [Convert]::ToBase64String([Convert]::FromHexString((Get-FileHash $source -Algorithm SHA512).Hash))
    $payload = Get-ConPtyPackageHashes $source $real.Version $real.Sha256
    Check (Test-ConPtyOnNuGet $sample $payload $tmp) 'matching verified payload enables NuGet handoff'
    $payload['runtimes/win-x64/native/conpty.dll'] = 'mismatch'
    Reject 'payloads differ' { Test-ConPtyOnNuGet $sample $payload $tmp }
} finally { Remove-Item -LiteralPath $tmp -Recurse -Force }

# A negative CLI test can leave LASTEXITCODE set in GitHub's pwsh wrapper.
exit 0
