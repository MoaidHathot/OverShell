<#
.SYNOPSIS
    Refreshes the vendored MIT-licensed diagram renderer. Normal builds and previews
    are offline. Review the upstream changes and license before changing these pins.
#>
[CmdletBinding()]
param([string] $Source)
$ErrorActionPreference = 'Stop'
$version = '11.17.2'
# https://data.jsdelivr.com/v1/package/npm/mermaid@11.17.2/flat · /dist/mermaid.min.js
$expected = 'WB7X10vZBI0OOpE2OSfXLvIpQtdyJUayf3zCnjU5Drg='
$asset = Join-Path $PSScriptRoot '../src/OverShell.App/Assets/mermaid.min.js.br'
if ($Source) {
    $script = [IO.File]::ReadAllBytes((Resolve-Path $Source).Path)
} else {
    $client = [Net.Http.HttpClient]::new()
    try { $script = $client.GetByteArrayAsync("https://cdn.jsdelivr.net/npm/mermaid@$version/dist/mermaid.min.js").GetAwaiter().GetResult() }
    finally { $client.Dispose() }
}
if ([Convert]::ToBase64String([Security.Cryptography.SHA256]::HashData($script)) -cne $expected) { throw 'Unexpected Mermaid distribution hash' }
$output = [IO.File]::Create($asset)
try {
    $stream = [IO.Compression.BrotliStream]::new($output, [IO.Compression.CompressionLevel]::SmallestSize)
    try { $stream.Write($script, 0, $script.Length) }
    finally { $stream.Dispose() }
} finally { $output.Dispose() }
Write-Host "Mermaid $version · $($script.Length) bytes → $((Get-Item $asset).Length) bytes"
