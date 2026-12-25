#Requires -Version 7.0
# Shared by update discovery and release packaging. Never execute anything in an
# upstream package; verify the archive and inspect only the two host binaries.

function Get-ConPtyPin([string] $File) {
    $xml = [xml][IO.File]::ReadAllText($File)
    $groups = $xml.SelectNodes('/Project/*[@Label="ConPTY"]')
    if ($groups.Count -ne 1) { throw 'Expected one ConPTY group in Directory.Packages.props' }
    $group = $groups[0]
    $pin = if ($group.Name -eq 'PropertyGroup') {
        if ($group.ConPtyRelease -cnotmatch '\Av[0-9]+(\.[0-9]+){3}\z' -or $group.ConPtySha256 -notmatch '\A[0-9a-f]{64}\z') {
            throw 'Invalid ConPTY GitHub release tag or SHA-256'
        }
        [pscustomobject]@{ Source = 'GitHub'; Version = $group.ConPtyVersion; Tag = $group.ConPtyRelease; Sha256 = $group.ConPtySha256 }
    } else {
        $package = $group.SelectSingleNode('PackageVersion[@Include="Microsoft.Windows.Console.ConPTY"]')
        [pscustomobject]@{ Source = 'NuGet'; Version = $package.Version; Tag = ''; Sha256 = '' }
    }
    if ($pin.Version -notmatch '\A[0-9]+(\.[0-9]+){2}\z') { throw 'Expected a stable ConPTY version' }
    return $pin
}

function Get-ConPtyPackageHashes([string] $Path, [string] $Version, [string] $Sha256) {
    if ($Sha256 -and (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Sha256) {
        throw "ConPTY archive SHA-256 mismatch: $Path"
    }

    # NuGet verifies the signed content, certificate chain and timestamp. Require
    # Microsoft's primary signature as well: a repository signature alone won't do.
    $verification = dotnet nuget verify $Path --all
    if ($LASTEXITCODE) { throw "ConPTY signature verification failed: $verification" }
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    $scratch = Join-Path ([IO.Path]::GetTempPath()) "overshell-conpty-$([guid]::NewGuid())"
    try {
        $reader = [IO.BinaryReader]::new($archive.GetEntry('.signature.p7s').Open())
        $cms = [Security.Cryptography.Pkcs.SignedCms]::new()
        try { $cms.Decode($reader.ReadBytes($archive.GetEntry('.signature.p7s').Length)) }
        finally { $reader.Dispose() }
        $publisher = '^CN=Microsoft Corporation, O=Microsoft Corporation,'
        if ($cms.SignerInfos.Count -ne 1 -or $cms.SignerInfos[0].Certificate.Subject -notmatch $publisher) {
            throw 'ConPTY package was not signed by Microsoft Corporation'
        }

        $stream = $archive.GetEntry('Microsoft.Windows.Console.ConPTY.nuspec').Open()
        $spec = [xml]::new()
        try { $spec.Load($stream) } finally { $stream.Dispose() }
        if ($spec.package.metadata.id -cne 'Microsoft.Windows.Console.ConPTY' -or $spec.package.metadata.version -cne $Version) {
            throw "Unexpected ConPTY package identity, expected Microsoft.Windows.Console.ConPTY $Version"
        }

        # NuGet.org countersigns the .nupkg, so compare all payloads by name and
        # hash, excluding only the signature already verified above.
        $hashes = @{}
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName -ceq '.signature.p7s') { continue }
            $stream = $entry.Open()
            try { $hashes.Add($entry.FullName, (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash) }
            finally { $stream.Dispose() }
        }
        [void][IO.Directory]::CreateDirectory($scratch)
        foreach ($name in 'runtimes/win-x64/native/conpty.dll', 'build/native/runtimes/x64/OpenConsole.exe',
                          'runtimes/win-arm64/native/conpty.dll', 'build/native/runtimes/arm64/OpenConsole.exe') {
            $file = Join-Path $scratch (Split-Path $name -Leaf)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($name), $file, $true)
            $signature = Get-AuthenticodeSignature -LiteralPath $file
            if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or $signature.SignerCertificate.Subject -notmatch $publisher) {
                throw "Invalid Microsoft signature on $name"
            }
        }
        return $hashes
    } finally {
        $archive.Dispose()
        if (Test-Path -LiteralPath $scratch) { Remove-Item -LiteralPath $scratch -Recurse -Force }
    }
}

function Get-ConPtyArchive([string] $Root, $Pin) {
    $id = 'Microsoft.Windows.Console.ConPTY'
    $name = "$id.$($Pin.Version).nupkg"
    if ($Pin.Source -eq 'GitHub') { return Join-Path $Root "artifacts/conpty/$name" }

    # Follow the actual restore, including NUGET_PACKAGES and custom package roots.
    $assets = Get-Content -LiteralPath (Join-Path $Root 'artifacts/obj/OverShell.App/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
    $library = $assets.libraries["$id/$($Pin.Version)"]
    if (!$library) { throw "Restore did not resolve $id $($Pin.Version)" }
    foreach ($folder in $assets.packageFolders.Keys) {
        $path = Join-Path $folder $library.path $name.ToLowerInvariant()
        if (Test-Path -LiteralPath $path -PathType Leaf) { return $path }
    }
    throw "Missing restored package: $name"
}
