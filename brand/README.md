# Orbit · OverShell media kit

The prompt is where you start. The open **O** is the workspace around it. A mint
point of activity echoes the indicators in the product. Keep the symbol upright
and leave at least one dot's diameter clear on all sides. Use the wordmark down
to 124 px, then switch to the standalone symbol.

| Asset | Use |
|---|---|
| [Orbit](orbit.svg) · [single colour](orbit-mono.svg) | App, favicon and small placements. The mono SVG inherits `currentColor` inline. |
| [Wordmark on light](wordmark.svg) · [on dark](wordmark-on-dark.svg) | Header, slides and editorial use |
| [128 px PNG](overshell.png) · [multi-size ICO](../src/OverShell.App/Assets/OverShell.ico) | NuGet and Windows |
| [Social card](social.png) | GitHub repository social preview, 1280 × 640 |
| [37-second walkthrough](../site/public/brewday.mp4) · [captions](../site/public/brewday.vtt) · [short GIF](../docs/images/brewday/tour.gif) | The Brewday example, captured from OverShell on Windows |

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

The private-desktop fixture operates the sample, checks the checkout and report,
and captures WPF controls, the actual styled terminal buffer and WebView2's own
preview at their layout coordinates. `-KeepPrice` exercises the alternative outcome;
give it a different `-Output` directory. The film is an edited sequence of these
captures with camera moves, captions and a click indicator. It shows a scripted
MCP client, not a live model session. The bottom status path is cropped for sharing.
Review the six stills and the social card before updating the site.
