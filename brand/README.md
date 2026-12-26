# Orbit · OverShell media kit

**A terminal your AI knows how to use.**

Orbit is the **O** of OverShell over a shell prompt. The mint dot sits on the
same circle and echoes the indicators in the product. Keep the symbol upright
and leave at least one dot's diameter clear on all sides. Use the wordmark down
to 124 px, then switch to the standalone symbol.

| Asset | Use |
|---|---|
| [Orbit](orbit.svg) · [single colour](orbit-mono.svg) | App, favicon and small placements. The mono SVG inherits `currentColor` inline. |
| [Wordmark on light](wordmark.svg) · [on dark](wordmark-on-dark.svg) | Header, slides and editorial use |
| [128 px PNG](overshell.png) · [multi-size ICO](../src/OverShell.App/Assets/OverShell.ico) | NuGet and Windows |
| [Social card](social.png) | GitHub repository social preview, 1280 × 640 |
| [42-second walkthrough](../site/public/brewday.mp4) · [captions](../site/public/brewday.vtt) · [short GIF](../docs/images/brewday/tour.gif) | From a PowerShell prompt to the Brewday example, captured on Windows |
| [Terminal captures](../docs/GALLERY.md#find-a-result) · [interactive gallery](https://moaidhathot.github.io/OverShell/generated/gallery.html) | Search, command blocks, program status, busy close, reviewed resume and client input |

Ink `#141629`, paper `#fcfbf5`, orbit `#8297ff`, signal `#61e6bd`. Use ink on
the two accent colours. Manrope for titles and prose, JetBrains Mono for commands
and labels. The fonts are distributed under the SIL Open Font License via
Fontsource. See [positioning](../docs/POSITIONING.md) for voice and shot selection.

## Refresh from source

On Windows with PowerShell 7, .NET 10, Node 24, WebView2, FFmpeg, and Python 3
with Pillow, fonttools and brotli, run from the repository root:

```powershell
./build/Make-Icon.ps1 -PreviewPng "$env:TEMP/Orbit-sizes.png"
dotnet build src/OverShell.App/OverShell.App.csproj -c Release -p:Platform=x64
./tools/Capture-Brewday.ps1
npm ci --prefix site
python tools/Make-Story.py artifacts/brewday
```

The first private-desktop pass opens PowerShell with a temporary `Dev:` drive,
lists the sample files, reads the brief and captures the prompt and each character
of `overshell --demo` as PowerShell echoes it. Cut at Enter: the second pass uses
the sample launcher's `prepare()` function to open the separate demo workspace.
It checks the checkout and test report and captures WPF controls, the actual
styled terminal buffer and WebView2's own preview at their layout coordinates.
Use `-KeepPrice` with a different `-Output` directory to check the alternative.
The film is an edited sequence with camera moves, captions and a click indicator.
It shows a scripted MCP client. The bottom status path is cropped for sharing.
Review the eight stills and the social card before updating the site.

For the additional terminal captures, run the [private-desktop checks](../docs/REFERENCE.md#build--run)
with `programs`, `output` and `mcp`. Review the generated PNGs under
`artifacts/selftest/` before selecting images for `docs/images/`. Keep the
captions in [the illustrated guide](../docs/GALLERY.md) and [the slideshow](../docs/gallery.html)
in sync. The [media page](https://moaidhathot.github.io/OverShell/media/#terminal-workflows)
links to the full-size originals.
