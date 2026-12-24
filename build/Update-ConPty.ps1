#Requires -Version 7.0
<#
.SYNOPSIS
    Check the latest stable Windows Terminal release for a verified ConPTY update.
.PARAMETER Apply
    Write the proposed pin to Directory.Packages.props. Without this switch the
    script only reports the decision. Neither mode commits or publishes anything.
#>
[CmdletBinding()]
param([switch] $Apply)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'ConPty.ps1')

function Get-StableConPtyAsset($Release) {
    $tag = $Release.tag_name
    if ($Release.draft -ne $false -or $Release.prerelease -ne $false -or $tag -cnotmatch '\Av[0-9]+(\.[0-9]+){3}\z') {
        throw 'Expected a published, stable Windows Terminal release'
    }
    $pattern = '\AMicrosoft\.Windows\.Console\.ConPTY\.([0-9]+\.[0-9]+\.[0-9]+)\.nupkg\z'
    $assets = @($Release.assets | Where-Object { $_.name -cmatch $pattern })
    if ($assets.Count -ne 1) { throw "Expected exactly one stable ConPTY package in $tag" }
    $asset = $assets[0]
    $version = [regex]::Match($asset.name, $pattern).Groups[1].Value
    $url = "https://github.com/microsoft/terminal/releases/download/$tag/$($asset.name)"
    if (!$tag.StartsWith("v$(([version]$version).ToString(2)).") -or $asset.state -cne 'uploaded' -or
        $asset.browser_download_url -cne $url -or $asset.digest -cnotmatch '\Asha256:([a-f0-9]{64})\z') {
        throw "Unexpected ConPTY release line, asset URL, state or digest in $tag"
    }
    return [pscustomobject]@{ Version = $version; Tag = $tag; Url = $url; Name = $asset.name; Sha256 = $Matches[1] }
}

function Test-ConPtyOnNuGet($Asset, $GitHubHashes, [string] $Directory) {
    $id = 'Microsoft.Windows.Console.ConPTY'
    $version = $Asset.Version
    # A gallery page may redirect to an older build. Query the exact package;
    # only a real 404 means the GitHub-only restore path is needed.
    $response = Invoke-WebRequest "https://www.nuget.org/api/v2/Packages(Id='$id',Version='$version')" -SkipHttpErrorCheck -TimeoutSec 30
    if ($response.StatusCode -eq 404) { return $false }
    if ($response.StatusCode -ne 200) { throw "NuGet.org lookup failed (HTTP $($response.StatusCode))" }
    $metadata = ([xml]$response.Content).entry.properties
    if ($metadata.Id -cne $id -or $metadata.Version -cne $version -or $metadata.IsPrerelease.'#text' -ne 'false' -or
        ([datetimeoffset]$metadata.Published.'#text').Year -le 1900 -or $metadata.PackageHashAlgorithm -ne 'SHA512') {
        throw "Unexpected or unlisted NuGet.org package for $id $version"
    }

    $path = Join-Path $Directory "nuget-$($Asset.Name)"
    Invoke-WebRequest "https://www.nuget.org/api/v2/package/$id/$version" -OutFile $path -TimeoutSec 60
    $sha512 = (Get-FileHash -LiteralPath $path -Algorithm SHA512).Hash
    if ([Convert]::ToBase64String([Convert]::FromHexString($sha512)) -cne $metadata.PackageHash) {
        throw "Unexpected NuGet.org SHA-512 for $id $version"
    }
    $hashes = Get-ConPtyPackageHashes $path $version
    if ($hashes.Count -ne $GitHubHashes.Count -or ($hashes.Keys | Where-Object { $hashes[$_] -ne $GitHubHashes[$_] })) {
        throw "GitHub and NuGet.org payloads differ for $id $version"
    }
    return $true
}

function Get-ConPtyDecision($Pin, $Asset, [bool] $Listed) {
    $current = [version]$Pin.Version
    $candidate = [version]$Asset.Version
    if ($candidate -lt $current) { return 'Older' }
    if ($candidate -eq $current) {
        if ($Pin.Source -eq 'GitHub' -and $Pin.Sha256 -ne $Asset.Sha256) {
            throw "Microsoft's asset changed without a ConPTY version bump ($candidate)"
        }
        if ($Pin.Source -eq 'NuGet' -and !$Listed) { throw "NuGet.org no longer lists the pinned version $current" }
        if ($Pin.Source -eq 'NuGet' -or (!$Listed -and $Pin.Tag -eq $Asset.Tag)) { return 'Current' }
    }
    if ($Pin.Source -eq 'NuGet' -and $Listed) { return 'Dependabot' }
    return 'Update'
}

function Find-ConPtyUpdate($Pin, $Release) {
    $asset = Get-StableConPtyAsset $Release
    $dir = Join-Path ([IO.Path]::GetTempPath()) "overshell-update-$([guid]::NewGuid())"
    [void][IO.Directory]::CreateDirectory($dir)
    try {
        $path = Join-Path $dir $asset.Name
        Invoke-WebRequest $asset.Url -OutFile $path -TimeoutSec 60
        $hashes = Get-ConPtyPackageHashes $path $asset.Version $asset.Sha256
        $listed = Test-ConPtyOnNuGet $asset $hashes $dir
        return [pscustomobject]@{
            Action = Get-ConPtyDecision $Pin $asset $listed
            Previous = $Pin.Version
            Version = $asset.Version
            Source = if ($listed) { 'NuGet' } else { 'GitHub' }
            Tag = $asset.Tag
            Sha256 = $asset.Sha256
        }
    } finally { Remove-Item -LiteralPath $dir -Recurse -Force }
}

function Write-ConPtyPin([string] $File, $Update) {
    if ($Update.Action -ne 'Update' -or $Update.Source -notin 'GitHub', 'NuGet' -or
        $Update.Version -notmatch '\A[0-9]+(\.[0-9]+){2}\z' -or $Update.Tag -cnotmatch '\Av[0-9]+(\.[0-9]+){3}\z' -or
        $Update.Sha256 -cnotmatch '\A[0-9a-f]{64}\z') { throw 'Invalid ConPTY update' }
    $pin = Get-ConPtyPin $File
    if ($pin.Version -ne $Update.Previous -or (Get-ConPtyDecision $pin $Update ($Update.Source -eq 'NuGet')) -ne 'Update') {
        throw 'ConPTY pin changed since verification'
    }
    $xml = [xml]::new()
    $xml.PreserveWhitespace = $true
    $xml.Load($File)
    $group = $xml.SelectSingleNode('/Project/*[@Label="ConPTY"]')
    $replacement = $xml.CreateDocumentFragment()
    $replacement.InnerXml = if ($Update.Source -eq 'NuGet') {
        @"
<ItemGroup Label="ConPTY">
    <PackageVersion Include="Microsoft.Windows.Console.ConPTY" Version="$($Update.Version)" />
  </ItemGroup>
"@
    } else {
        @"
<PropertyGroup Label="ConPTY">
    <ConPtyVersion>$($Update.Version)</ConPtyVersion>
    <ConPtyRelease>$($Update.Tag)</ConPtyRelease>
    <ConPtySha256>$($Update.Sha256)</ConPtySha256>
  </PropertyGroup>
"@
    }
    [void]$group.ParentNode.ReplaceChild($replacement, $group)
    [IO.File]::WriteAllText($File, $xml.OuterXml.ReplaceLineEndings("`n"), [Text.UTF8Encoding]::new($false))
}

if ($MyInvocation.InvocationName -ne '.') {
    $file = Join-Path (Split-Path $PSScriptRoot) 'Directory.Packages.props'
    $latest = Invoke-RestMethod 'https://api.github.com/repos/microsoft/terminal/releases/latest' -TimeoutSec 30
    $update = Find-ConPtyUpdate (Get-ConPtyPin $file) $latest
    if ($Apply -and $update.Action -eq 'Update') { Write-ConPtyPin $file $update }
    $update
}
