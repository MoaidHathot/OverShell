# OverShell 0.8.0

OverShell has a new look, and its colours are yours to choose: a modern style by default,
twelve colour palettes, and palettes of your own that apply while OverShell runs.

## A new look

The modern style is the new default:

- Tabs are rounded, and each tab's key hint sits under its state dot.
- The active tab joins the terminal below it: it takes the terminal's own background and curves
  into it, even with a translucent terminal.
- The caption shows the logo and a quieter view switch, with the number of tabs that need you
  on the Herd button.
- The Herd sidebar groups projects under small capitals and has a *Send to agents…* box that
  opens the prompt bar.
- The status bar starts with the active tab's context: its name, project, branch, agent and
  how long ago it last moved.

The previous look is still there as the classic style.

## Palettes

Twelve palettes are built in. Rosé is the default in dark mode and Porcelain in light mode.

| Palette | Kind | |
|---|---|---|
| Rosé | dark | Warm aubergine with a rose accent |
| Indigo Dusk | dark | Deep indigo-navy with a periwinkle accent |
| Graphite | dark | Monochrome charcoal; only an agent's state adds colour |
| Frost | dark | Calm slate with a frost-cyan accent |
| Porcelain | light | Warm paper-white with a cobalt accent |
| Mocha | dark | Soft pastels on deep blue-grey, with a mauve accent |
| Evergreen | dark | Green-grey forest shades with a moss accent |
| Ember | dark | Warm charcoal with an ember-orange accent |
| Solstice | light | Sunlit parchment with a deep teal accent |
| Sakura | light | Cherry-blossom white with a raspberry accent |
| Classic | dark | The colours OverShell had before palettes |
| Classic Light | light | The light colours OverShell had before palettes |

**Palette: Choose…** in the command palette lists them and previews each one on the whole window
as you move. `Enter` keeps it and `Esc` goes back. Each palette is also a command of its own
(**Palette: Mocha**), and **Palette: Next** steps through them. In every palette, amber means a
tab needs you and green means it finished.

## Palettes of your own

Put a `.jsonc` file in the `palettes` folder next to `settings.jsonc`, and OverShell picks it
up while it runs. Saving the file repaints the window. Three colours make a whole palette:

```jsonc
// palettes\dusk.jsonc
{ "colors": { "background": "#1B1D2A", "foreground": "#E6E6F0", "accent": "#FF9E64" } }
```

Two ways to start from an existing palette:

- **Palette: Customize current…** writes your own version of the palette you're using, with
  every colour listed, and opens it. Uncomment a line, change it, and save.
- `OverShell palettes new "My Rose" --from rose` writes a new palette that starts from Rosé.

`OverShell palettes list` shows every palette, which one is showing, and any mistakes in your
files. The [guide](GUIDE.md#13-appearance-styles-palettes-and-skins) describes the whole format.

## Settings

All of these apply as soon as you save, and they're also in **Change a setting…** in the command
palette:

```jsonc
"style": "modern",                                    // modern | classic
"palette": { "dark": "rose", "light": "porcelain" },  // or one name for both modes
"accent": "palette",                                  // palette | system | "#RRGGBB"
"terminalColors": "profile",                          // profile | palette
"density": "comfortable",                             // comfortable | compact
"contextBar": { "visible": true, "placement": "bottom" }   // bottom | top
```

With `"terminalColors": "palette"`, every terminal uses the palette's colours instead of its
profile's Windows Terminal scheme.

## What changes when you update

The modern style and the Rosé and Porcelain palettes are the new defaults. The accent is now the
palette's own rather than the Windows accent colour. To keep the previous look exactly, add this
to `settings.jsonc`:

```jsonc
"style": "classic",
"palette": { "dark": "classic", "light": "classic-light" },
"accent": "system",
"contextBar": { "visible": false }
```

## Upgrade

Close the running OverShell window, then launch `dnx OverShell@0.8.0`. To check the
resolved version without opening a window, run `dnx OverShell@0.8.0 -- version`.
For a global tool installation, run `dotnet tool update -g OverShell --version 0.8.0`.
