# OverShell — user guide

OverShell is a programmable terminal and local multiplexer for Windows, built on
Microsoft's Windows Terminal engine. Start with the shell you already use.
Split a tab, search command output and reconnect to jobs you leave running.
If you use coding agents, the same window shows which ones need an answer.

In the command palette, **Help: Tutorial** opens [Your first workspace](https://moaidhathot.github.io/OverShell/start/).
For a longer tour, follow the [hands-on tutorial](TUTORIAL.md) or [browse the screenshots](GALLERY.md).

**[Find and copy output](OUTPUT.md)** — search every open terminal, copy with
the keyboard and inspect a failed command. Start with **Ctrl+Shift+L**.

**[Automate a terminal](AUTOMATION.md)** — run a command in a second PowerShell
tab, collect its result after a timeout and see which client sent input.

**[Customize with Lua](LUA.md)** — choose where tabs open, bind your own commands,
inspect panes and agents, and build native panels. Press **Ctrl+Shift+P** and choose
**Install a Lua example…** to read an example before installing it.

**[Apps, nested panes and companions](BLOCKS.md)** — configure a ToggleTerm-style
shortcut, open a web preview, connect Yazi to a file viewer, create UI from JSONC,
and use the block CLI, HTTP and MCP APIs. Start with **Ctrl+Shift+;** then **A**.

**[Programmable modes](MODES.md)** — after **Ctrl+Shift+;**, use **M** to pick a
mode, **E** to review the current conversation, **X** to toggle its companion
stack, or **Shift+A** to manage apps, edit a mode and create another one. A new
mode can be a Lua file, a Lua package or a short list of JSONC open requests.

**[Install plugins](PLUGINS.md)** — review, pin and update Lua and JSONC packages
with **Manage plugins…**. See the [configuration reference](REFERENCE.md) and
[design notes](../DESIGN.md) for the build and implementation.

Contents

1. [Install, or build and run](#1-install-or-build-and-run)
2. [Where configuration lives](#2-where-configuration-lives)
3. [`settings.jsonc`](#3-settingsjsonc)
4. [Keys and the command palette](#4-keys-and-the-command-palette) · [Herd mode](#herd-mode-the-keyboard-way-around-many-tabs) · [Search and copy](#search-output-and-copy-mode) · [Shell commands](#shell-commands)
5. [Tabs, groups, reorder, tear-off windows](#5-tabs-groups-reorder-tear-off-windows) · [Live program status](#live-program-status)
6. [Views and layouts](#6-views-and-layouts)
7. [Agents: what OverShell sees and how](#7-agents-what-overshell-sees-and-how)
8. [Harness integrations](#8-harness-integrations)
9. [Notifications](#9-notifications)
10. [The prompt bar and snippets](#10-the-prompt-bar-and-snippets)
11. [Sessions: restore, resume and history](#11-sessions-restore-resume-and-history)
12. [`overshell://` and toast clicks](#12-overshell-and-toast-clicks)
13. [Appearance: styles, palettes and skins](#13-appearance-styles-palettes-and-skins)
14. [Command line](#14-command-line) · [Terminal automation](#terminal-automation)
15. [Diagnostics and troubleshooting](#15-diagnostics-and-troubleshooting)

---

## 1. Install, or build and run

Windows 10 19041 or later (Windows 11 22621+ for the system backdrop), **x64 or Arm64**.
Pick one:

| | |
|---|---|
| **.NET tool** | With the .NET 10 SDK and Desktop Runtime: `dotnet tool install -g OverShell`, then `overshell`. Or without installing: `dotnet dnx OverShell`. Update with `dotnet tool update -g OverShell`. |
| **Zip** | From the [releases page](https://github.com/MoaidHathot/OverShell/releases), choose `win-x64` or `win-arm64`. The smaller ZIP needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0); `-selfcontained.zip` includes it. Unzip anywhere, run `OverShell.exe`. `SHA256SUMS.txt` lists every asset. |

**Try a complete workspace.** With Node.js 22+ and WebView2 installed, run
`overshell --demo` or `dotnet dnx OverShell -- --demo`. Choose a delivery rule
in a native tab, then inspect the checkout and three boundary tests. The
[Brewday walkthrough](https://moaidhathot.github.io/OverShell/brewday/) uses a
scripted MCP client, JSONC and Lua. Close the separate sample window to stop it.

Started from a tool wrapper (`overshell`, `dnx`), the prompt returns once the window
loads, the session host accepts a route to an existing window, or a replacement UI
takes ownership. `overshell --no-detach` keeps it attached. `overshell version`
prints the version and the path it runs from — useful when more than one copy is around.

For scripts use **`dotnet dnx`**: `dotnet dnx OverShell -- --attach work` prints a
diagnostic and exits with code 2 if `work` isn't live. Some Windows SDK `dnx.cmd`
wrappers display the same error but return 0. If startup can't be confirmed within
60 seconds, check `--instances` before retrying; a slow window may still be starting.

**Which version is this window running?** Right-click the OverShell logo at the top left →
**About OverShell**, or press `Ctrl+Shift+P` and search **About**. The app menu
shows the version; the persistent About window shows the full build identifier,
executable path, runtime, renderer, preview mode, and configuration/state locations.
The details are selectable, and **Copy details** copies them together. **Esc** or
**Close** returns to the terminal.

`dnx OverShell -- version` reports the package DNX selects. By default, a plain
launch returns to your preferred or sole workspace. Use `--new-instance` for a
separate window. [Live UI replacement](#live-instances-and-upgrades) lets you try
a new build first, then switch a running workspace to it. Pin a build with
`dnx OverShell@<version>` when testing two versions.
If DNX still selects an older cached package, use
`dnx OverShell --no-http-cache -- version` to refresh and inspect the resolution.

Your existing Windows Terminal `settings.json` is read for profiles, colour schemes and
fonts; OverShell never writes to it.

To build from source instead (.NET 10 SDK):

```powershell
dotnet build OverShell.slnx -c Debug -p:Platform=x64
.\artifacts\bin\OverShell.App\debug_win-x64\OverShell.exe
dotnet test OverShell.slnx -c Debug -p:Platform=x64     # the unit tests
```

For Windows on Arm use `-p:Platform=ARM64` and `debug_win-arm64`. Pass `--dev`
to the executable to try a build with a separate host pool and configuration.
`build\Release.ps1 -Version 0.18.0-local.1` builds four ZIPs, the combined
.NET tool, checksums and WinGet manifests locally in `artifacts\release\dist`.

## 2. Where configuration lives

OverShell keeps **configuration** (things you edit, worth syncing) and **state** (labels
you gave tabs, the last session — machine-local) in two roots. Each is the first that
applies:

| Order | Configuration | State |
|---|---|---|
| 1 | `OVERSHELL_CONFIG_DIR` | `OVERSHELL_STATE_DIR` |
| 2 | `$XDG_CONFIG_HOME\overshell` | `$XDG_STATE_HOME\overshell` |
| 3 | `%APPDATA%\OverShell` | `%LOCALAPPDATA%\OverShell` |

So if you keep your dotfiles in one place and set `XDG_CONFIG_HOME` (as OpenCode, Neovim
and git honour it on Windows), OverShell's files go to `…\overshell` under it; nothing
else is required. A relative `XDG_*` value is ignored, as the specification asks.

```powershell
OverShell settings path    # prints both roots, which variable chose them, and every file
OverShell settings init    # writes settings.jsonc + keybindings.jsonc from the defaults (never over existing files)
OverShell settings open    # Explorer on the configuration root
```

The palette (`Ctrl+Shift+P`) has the same and more: **Open settings.jsonc** and **Open
keybindings.jsonc** open the file in your editor, writing it from the commented defaults first
when it does not exist; **Change a setting…** lists the settings people turn - theme, accent,
backdrop, terminal opacity, the view at start, what comes back after a restart, notification
sinks, the summon key and more - each with its current value, and choosing one shows the values
it takes; and every one of them is also a command of its own (**Setting: Terminal body
opacity**), so typing `opacity` lands on it. A change from the palette is one line written
into `settings.jsonc` - the rest of the file, comments included, stays as it was - and
applies the way a hand edit does, live. Files under the configuration root:

| File | What |
|---|---|
| `settings.jsonc` | Everything in [§3](#3-settingsjsonc) |
| `keybindings.jsonc` | Key → command, Windows Terminal's shape ([§4](#4-keys-and-the-command-palette)) |
| `snippets.jsonc` | Reusable prompts ([§10](#10-the-prompt-bar-and-snippets)) |
| `agents\*.jsonc` | Per-harness detection rules ([§7](#7-agents-what-overshell-sees-and-how)) |
| `layouts\*.jsonc` | Chrome arrangements ([§6](#6-views-and-layouts)) |
| `palettes\*.jsonc` | Colour palettes of your own, or your versions of the built-ins ([§13](#13-appearance-styles-palettes-and-skins)) |
| `skins\*.xaml` | XAML overrides over the style and palette ([§13](#13-appearance-styles-palettes-and-skins)) |
| `workspaces\*.jsonc` | Named sets of tabs to open together ([§11](#11-sessions-restore-resume-and-history)) |
| `apps\*.jsonc`, `intents\*.jsonc`, `companions.jsonc` | [Providers, new intents and file-follow rules](BLOCKS.md#configure) |
| `modes\*.lua`, `modes\*\init.lua`, `modes\*.jsonc` | [Lua customization](LUA.md), [mode packages and commands](MODES.md) |
| `plugins\*.jsonc`, `plugins.lock.json` | [Plugins](PLUGINS.md): your declarations and their exact revisions. Approved copies stay in local state. |

**Every one of them reloads live** when saved (a 400 ms debounce lets editors finish
writing). A broken file is reported in the status bar and the trace log and the
previous or default values stay in force — a typo never leaves you without a working
terminal. JSONC allows comments and trailing commas. `overshell settings sdk` writes
editor support files under `sdk\`. Project-local `.overshell\` recipes use
[explicit revision-bound trust](MODES.md#project-configuration).

## 3. `settings.jsonc`

You only write what you change. Objects merge key by key with the built-in defaults,
arrays replace as a whole, and setting a key to `null` removes it. `OverShell settings
init` gives you the full default file, commented, as a starting point.

```jsonc
{
  // The view shown at start: terminal | herd | dashboard | zen.
  "view": "terminal",

  "dashboard": {
    "previewMode": "auto",          // auto | styled | text
    "previewFraming": "smart",      // smart | fit | readable
    "snapshotIntervalMs": 1000,      // changed styled snapshots; live mirrors share renderer frames
    "hoverPreview": true,
    "hoverDelayMs": 500
  },

  "profiles": {
    "source": "auto",               // auto | stable | preview | unpackaged
    "settingsPath": null,           // explicit Windows Terminal file, overriding source
    "defaultProfile": null          // name or GUID; null follows the imported default
  },

  // A view is a layout (a preset name or a file under layouts\) plus what the middle
  // shows: "terminal" (the live tab) or "dashboard" (one card per tab).
  "views": {
    "terminal":  { "layout": "top",       "content": "terminal",  "title": "Terminal" },
    "herd":      { "layout": "herd",      "content": "terminal",  "title": "Herd" },
    "dashboard": { "layout": "dashboard", "content": "dashboard", "title": "Dashboard" },
    "zen":       { "layout": "zen",       "content": "terminal",  "title": "Zen" }
  },

  // The look (§13), all live: shapes and sizes, the colours (a pair "theme" picks from, or one
  // name), the accent, the terminals' colours, density and the active tab's context line.
  "style": "modern",                 // modern | classic
  "palette": { "dark": "rose", "light": "porcelain" },
  "theme": "system",                 // system | dark | light
  "accent": "palette",               // palette | system | "#RRGGBB"
  "terminalColors": "profile",       // profile (each profile's scheme) | palette
  "terminal": { "commandBlocks": true }, // remember recent marked results in this window (§4)
  "density": "comfortable",          // comfortable | compact | adaptive
  "contextBar": { "visible": true, "placement": "bottom" },   // bottom | top

  // A ResourceDictionary under skins\<name>.xaml over all of the above; null for none.
  "skin": null,

  "detection": {
    "snapshotDebounceMs": 300,       // wait for output to settle before reading the screen
    "snapshotMinIntervalMs": 300,    // never read one tab's screen more often than this
    "processProbeIntervalMs": 2500,  // how often the process tree below a shell is checked
    "treatUnknownAsAgent": false,    // true: every tab is an agent even when nothing is recognised
    "injectShellIntegration": true,  // a plain PowerShell profile announces its directory, no profile edit (§7)
    "cwdFromProcess": true           // learn the directory from the shell process / prompt line when it emits no OSC 9;9 (§15)
  },

  "compatibility": {
    "reloadEnvironmentVariables": true   // every tab's environment from the registry, as Windows Terminal does (§7)
  },

  "attention": { "order": "age" },     // which waiting tab a jump goes to: age (waited longest) | strip (next in order)
  "keys": { "leader": "ctrl+shift+semicolon", "sequenceTimeoutMs": 3000, "hints": true,
            "altFree": false, "vimNavigation": false },    // keyboard shortcuts (§4)
  "prompts": { "delivery": "whenReady", "waitMinutes": 30 }, // message composer (§10)

  // Features built on top of the shell, each under its id: "enabled" turns one off, the rest
  // is its own (§4). herd.mode: { leader }; tabs.mru: { switcherMode }; summon: { keys, toggle, to }.
  "extensions": {
    "summon": { "keys": "win+backtick", "toggle": true, "to": "attention" }
  },

  "git": {
    "branch": true,                  // from .git/HEAD, no process spawned
    "dirty": false,                  // `git status --porcelain` per repository for a "*" marker
    "statusIntervalMs": 10000
  },

  "session": {
    "restore": true,                 // reopen last run's tabs, view and windows - also after a crash
    "resumeAgents": true,            // bring a tab's agent back: by session id when one is known
    "programResume": true,           // review a local program's restart proposal (OSC 7577)
    "resumeWithoutId": true,         // ...else the tool's "most recent session" form (opencode --continue)
    "restoreWindows": true,          // main window and tear-offs back where they were
    "showPreviousScreen": "interrupted", // after a crash, the last screen as a dim preamble: interrupted | always | never
    "recoveryRows": 200,               // 1–2000 lines, up to 64K characters per tab
    "onWindowClose": "ask",         // ask | disconnect | terminate
    "confirmTerminate": true,        // explicit end-instance command
    "confirmCloseWithAgents": true,  // before ending a workspace with active jobs
    "confirmCloseBusyTabs": true,    // before closing a busy terminal or unseen result
    "restartWithWindows": false      // ask Windows to start OverShell again after a restart or sign-out
  },

  "protocol": { "register": true },  // overshell:// for this user (HKCU), so toast clicks find their tab
  "endpoint": { "control": true, "confirmInput": true, "recordActivity": true }, // control API, input review and local activity (§7)
  "window": { "backdrop": "acrylic", "terminalOpacity": 0.85, "terminalOpacityUnfocused": null }, // acrylic | mica | micaalt | none; the body's opacity, and its opacity while the window is not the active one (null: the same; see 13)

  "notifications": { "sinks": { /* see §9 */ } },

  "tabs": { "newTabPosition": "end", "labelMode": "session", "twoLine": true, "showHarnessGlyph": true }
}
```

Commands and DLLs can also be hosted from your configuration directory through
`extensions.<id>.process` or `extensions.<id>.assembly`. See
[User extensions](EXTENSIONS.md) for PowerShell and file-based C# examples, the
change-driven stdin protocol, lifecycle, and DLL API.

### 3.1 Profile source and default

OverShell can import **Windows Terminal Stable**, **Windows Terminal Preview**, an
**unpackaged** installation, or a file you select. To use Preview and give OverShell its
own default profile, put this in `settings.jsonc` under your [configuration root](#2-where-configuration-lives):

```jsonc
{
  "profiles": {
    "source": "preview",
    "defaultProfile": "PowerShell"
  }
}
```

`source: "auto"` is the default: the first existing settings file in this order wins:

1. `%LOCALAPPDATA%\Packages\Microsoft.WindowsTerminal_8wekyb3d8bbwe\LocalState\settings.json`
2. `%LOCALAPPDATA%\Packages\Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe\LocalState\settings.json`
3. `%LOCALAPPDATA%\Microsoft\Windows Terminal\settings.json`

Choose `stable`, `preview`, or `unpackaged` to select that channel explicitly. Profiles,
font settings, colour schemes and copy-on-select all come from the selected file.

For a portable installation or a shared file, set `profiles.settingsPath`:

```jsonc
{ "profiles": { "settingsPath": "terminal/settings.json" } }
```

Relative paths are based on OverShell's configuration directory; `%VARIABLE%` and a
leading `~/` expand. Source precedence is **`OVERSHELL_WT_SETTINGS` →
`profiles.settingsPath` → `profiles.source`**. Clearing `settingsPath` to `null` follows
`source` again. The environment variable is an explicit override too: a missing file is
reported, rather than importing another installation's file.

`profiles.defaultProfile` accepts a profile **name or ID**, case-insensitively; GUIDs
with braces also work. `null` follows the imported Windows Terminal default. A missing
or ambiguous configured default produces a diagnostic and uses the imported default,
then PowerShell Core or the first available profile. Duplicate names
can be selected precisely by ID. The default affects fresh tabs and an empty startup;
session restoration uses saved profile identities, then unique saved names when IDs
have changed, with a recorded default-profile fallback if the saved profile is gone.

Windows Terminal profiles that require administrator rights (`elevate: true`,
including an inherited value) are skipped. **Profiles: show source and diagnostics**
names them. Use Windows Terminal for that profile or choose a non-elevated one.
A saved administrator profile never silently resumes in a different shell.

**OpenSSH.** If Windows OpenSSH is installed, explicit `Host` aliases in
`%USERPROFILE%\.ssh\config` and `%ProgramData%\ssh\ssh_config` appear as
`SSH - name`. Discovery matches Windows Terminal's `Windows.Terminal.SSH`
profiles, reads up to 256 aliases, skips wildcard patterns and leaves `Include`,
`Match` and connection options to OpenSSH. Choose **Reload configuration** after
editing a config. Windows Terminal's `disabledProfileSources` can disable this
generator. A generated SSH entry is never chosen as an implicit local fallback.

**Open in OverShell.** Run `overshell explorer register` to add a per-user
Explorer command for a selected folder or the folder background. On Windows 11
look under **Show more options**. It opens the default profile in that folder,
using a live workspace when available. Check `overshell explorer status`, repeat
registration after moving the executable or changing a versioned tool path,
and use `overshell explorer unregister` to remove both entries. For a one-off
launch, `overshell --open-directory "$HOME"` takes an existing absolute folder
as a literal path. It starts there without typing a `cd` command.

All three preferences are available from the command palette as **Setting: Profile
source**, **Setting: Profile settings file**, and **Setting: Default profile**. The
profile picker displays the effective source file and default. **Profiles: show source
and diagnostics** also reports discovery and import problems.

Settings changes and edits to the selected imported file reload for subsequent tab
launches. A failed live import retains the last loaded profiles and reports the error;
fixing or creating the selected file retries automatically. **Reload configuration**
also refreshes profiles. At startup, when no usable source is available, generated
profiles provide a working shell with the problem recorded in the picker.

### 3.2 Open a specific profile with the keyboard

- **Ctrl+Shift+T** opens the effective default profile.
- **Ctrl+Shift+N** (`tab.newWithProfile`) opens the searchable profile picker.
  Type a name, command line or ID, use **↑/↓**, and press **Enter** to open it. **Esc**
  returns to the originating terminal. This works from every view and detached windows.
- **Ctrl+Shift+P** → **New tab with profile…** opens the same picker. Individual
  **New tab: &lt;profile&gt;** commands appear in the command palette too.

**Mouse controls and small windows.** Click **+** to open the default profile or **⌄**
to choose a profile from the dropdown. These controls have a fixed slot beside the
horizontal tab scroller, so they remain reachable when the window is small or many
tabs are open. In vertical list/rail layouts they sit below the scrolling list.

When tabs overflow, **…** opens a menu containing **Switch tab…**, **New tab**, and
**New tab with profile…**. The last entry opens the searchable profile picker. Button
tooltips and menu shortcut hints follow changes to `keybindings.jsonc`. Long labels
and group headers share the available width before the strip starts scrolling.

To give a favourite profile its own shortcut, use its ID from the picker details or
the imported file's `guid`, without braces, in `keybindings.jsonc`:

```jsonc
[
  { "keys": "ctrl+alt+9", "command": "tab.newProfile.<profile-id>" },
  { "keys": "ctrl+alt+n", "command": "tab.newWithProfile" },
  { "keys": "ctrl+shift+n", "command": "unbound" }
]
```

Replace `<profile-id>` with the actual ID. IDs keep shortcuts tied to the same profile
when names or ordering change. A shortcut for a removed profile reports its absence.
Workspaces, extensions, the HTTP/MCP control API and `overshell://new?profile=…` use the
same name/ID resolution: an explicit missing or ambiguous profile produces an error.

## 4. Keys and the command palette

Press **Ctrl+Shift+/** (the slash key) or right-click the OverShell logo and choose
**Keyboard shortcuts**. You can also search for `help.keys` in **Ctrl+Shift+P**.
The map reads the shortcuts in this window, including apps, modes, extensions,
live tab shortcuts and global summon. It updates when you save your files.

![Keyboard shortcuts filtered to pane focus commands, showing both arrow and Vim keys](images/shortcuts.png)

* Search for a key, title or command ID. Try `Ctrl+Shift+;`, `<leader>lg`,
  `block.focus` or `mode.review`. Each keycap is one press; release it before
  the next. **Repeat** means the prefix stays active until **Esc** or timeout.
* Use **Workspace** or **Herd** to see one leader, **Custom** to find contributed
  bindings, **Uses Alt** to check for window manager conflicts and **Issues** to
  find missing commands, invalid keys and unreachable sequences.
* **↑/↓** browse from search, **Enter** copies the selected keys, **Ctrl+F** returns
  to search, **Edit bindings…** opens `keybindings.jsonc`. **Esc** closes the map.
  To **run** a command use the command palette, or the workspace leader then `/`
  for the pane shortcut picker.

### Leaders, Alt-free shortcuts and Vim motions

A leader is a shortcut you press once, followed by another key. **Ctrl+Shift+;**
is the workspace leader (`<leader>`); **Ctrl+Shift+K** is the Herd leader (`<herd>`).
Keeping them separate lets `j` move **down a pane** in one and **to the next tab**
in the other. Neither uses a bare typing key. Press a leader to see what comes next.
Change either leader with the buttons at the bottom of the map. Choose a free Ctrl
chord or function key; an invalid choice in a file is reported under **Issues**.

For a tiling manager that owns Alt and a Vim setup that uses Space, check **Alt-free**
and **Vim motions** in the map. Both choices are optional and saved immediately.
The equivalent `settings.jsonc` fragment is:

```jsonc
{
  "keys": {
    "leader": "ctrl+shift+semicolon",
    "altFree": true,
    "vimNavigation": true,
    "hints": true,
    "sequenceTimeoutMs": 3000
  },
  "extensions": { "herd.mode": { "leader": "ctrl+shift+k" } }
}
```

**Vim motions** add `h` / `j` / `k` / `l` (left, down, up, right) after the
workspace leader. Add **Shift** to swap panes. For example, press `Ctrl+Shift+;`,
release, then `h`, `j`, `Shift+l`, `Esc` to focus left, focus down, swap right and
return to typing. Arrows still work. LazyGit moves from `l g` to `g` in this profile
because `l` now completes a motion. [All workspace actions](BLOCKS.md#keyboard-and-mouse).

Neither bare Space, `h j k l` nor `Ctrl+h/j/k/l` starts a motion. With Vim motions
enabled, a **focused Vim or Neovim terminal** receives both leaders, `Ctrl+V` (visual
block) and `Shift+Enter` instead of the built-in actions. Entering that pane ends
repetition. Use `Ctrl+Shift+V` for terminal paste or `Ctrl+Shift+P` for commands.
Detection uses the Neovim app, the launched program and a background check of local
child processes. Allow a moment after starting or exiting a nested editor. A remote
editor behind SSH or WSL may not be visible to Windows; its bare Space still belongs
to it. [Neovim can also call OverShell directly](MODES.md#neovim).

**Alt-free** moves all 18 stock Alt bindings. Press the **workspace leader** before
the keys in the last column:

| Action | Default | After the leader, Alt-free |
|---|---|---|
| Switch to tab 1–9 | `Alt+1` … `Alt+9` | `1` … `9` |
| Move tab left / right | `Alt+Shift+Left` / `Alt+Shift+Right` | `[` / `]` |
| Float a waiting terminal | `Ctrl+Alt+Shift+J` | `y` |
| New scratch terminal | `Ctrl+Alt+Shift+T` | `Shift+n` |
| Switch workspace | `Ctrl+Alt+Shift+Space` | `Space` |
| Current workspace | `Ctrl+Alt+Shift+I` | `i` |
| Workspace Hub | `Ctrl+Alt+Shift+D` | `Shift+d` |
| Save for later | `Ctrl+Alt+Shift+S` | `Shift+s` |
| Saved for later | `Ctrl+Alt+Shift+L` | `Shift+b` |

In the Hub, use `Ctrl+Shift+1`–`7` for filters, `Ctrl+Shift+F` for saved collections
and `Esc` for Back. The quick switcher and Hub accept leader sequences for workspace
navigation, leaving terminal actions out of their search fields. Automatic Alt tab
hints are suppressed. Explicit personal, app, mode and global shortcuts still apply;
**Uses Alt** shows any that remain. The map cannot detect OS-wide reservations in
another program.

### Default commands

`Ctrl+Shift+P` searches titles, categories and command IDs. The bound chord is
shown on the right. These defaults assume both optional profiles are off:

| Chord | Command | What |
|---|---|---|
| `Ctrl+Shift+/` | `help.keys` | Open the live keyboard map |
| `Ctrl+Shift+;` then a key | workspace | [Apps, modes, panes and companions](BLOCKS.md#keyboard-and-mouse) |
| `Ctrl+Shift+T` | `tab.new` | New tab, default profile (`Ctrl+T` stays with the shell — PSReadLine uses it) |
| Right-click **+** | `tab.new.STRATEGY` | Use a [one-off position](#where-new-tabs-open), e.g. `tab.new.afterCurrent` |
| Palette | `settings.set.tabs.newTabPosition` | Choose and save a default with insertion previews |
| Palette | `tab.move` | Move the complete live page before or after another tab |
| Palette | `modes.examples` | Preview and install a [Lua example](LUA.md#try-a-working-example) |
| `Ctrl+Shift+N` | `tab.newWithProfile` | Search profiles, then open the selected one with Enter |
| `Ctrl+Shift+O` | `tab.preview` | Read-only enlarged preview of the current terminal |
| `Ctrl+Shift+Y` | `tab.float.toggle` | Show/hide the current tab's interactive float |
| `Ctrl+Alt+Shift+J` | `tab.float.attention` | Interact with a waiting tab in a float |
| `Ctrl+Shift+H` | `navigation.return` | Return from a float or attention chain to the original work |
| `Ctrl+Alt+Shift+T` | `tab.scratch.new` | New scratch floating terminal |
| `Shift+Enter` in the tab picker | `palette.openFloating` | Float the selected tab; elsewhere the chord reaches the application |
| `Ctrl+Shift+W` | `tab.close` | Close the focused terminal or block; review busy terminals first |
| `Ctrl+Shift+D` | `tab.duplicate` | Another tab like this one: same profile, directory and group, next to it |
| `Ctrl+Shift+Z` | `tab.reopenClosed` | Reopen the most recently closed tab or panel. Repeat to go further back. |
| `Ctrl+Shift+;` then `Shift+Z` | `session.history` | Search [History](HISTORY.md), check multiple rows or choose tabs inside an earlier window. |
| `Ctrl+Alt+Shift+S` | `shelf.save` | Save the current tab for later |
| `Ctrl+Alt+Shift+L` | `shelf.manage` | Workspace Hub → Saved for later |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | `tab.next` / `tab.previous` | The tab to the right / to the left as the strip shows them, wrapping at the ends (`switcherMode` below picks the most-recently-used switcher instead) |
| `Ctrl+PgDn` / `Ctrl+PgUp` | `tab.next` / `tab.previous` | The same walk |
| `Ctrl+Shift+K` then a key | herd mode | One leader, then single keys for everything you do to the herd (below) |
| `` Win+` `` | `window.summon` | From any application: OverShell to the front, on the tab that needs you; again puts it away |
| `Ctrl+Shift+I` | `inbox.open` | Review waiting tabs, jump to a terminal or reply to a supported agent (§9) |
| `Alt+1` … `Alt+9` | `tab.switchTo.N` | Jump to the Nth tab as the strip shows them, groups included |
| `Ctrl+Shift+J` | `tab.jumpToAttention` | The tab that needs you: blocked first, then finished-unseen; the one that has waited longest (`attention.order`) |
| `Ctrl+Shift+R` | `tab.rename` | Name this tab (restored and reopened with this tab only) |
| `Ctrl+Shift+G` | `tab.moveToGroup` | Put the tab under a named header; empty removes |
| `Alt+Shift+←` / `→` | `tab.moveLeft` / `tab.moveRight` | Reorder |
| `Ctrl+Shift+E` | `tab.explain` | Why is this tab in this state |
| `Ctrl+Shift+X` / `Ctrl+Shift+A` | `tab.detach` / `tab.attach` | Tear the tab off into its own window / bring it back |
| `Ctrl+Shift+Space` | `palette.tabs` | Tab switcher with screen preview |
| `Ctrl+Alt+Shift+Space` | `instance.switch` | Open the quick workspace switcher |
| `Ctrl+Alt+Shift+D` | `instances.dashboard` | Workspace Hub → All terminals |
| `Ctrl+Alt+Shift+I` | `instances.manage` | Workspace Hub → Current workspace |
| `Ctrl+Shift+Q`, then a hint | `tab.hints.pick` | Pick by the small marker below a tab's status dot; Esc cancels |
| `Ctrl+Shift+P` | `palette.commands` | Command palette |
| `Ctrl+Shift+F` | `terminal.find` | Find in this tab's buffer, scrollback included (below) |
| `Ctrl+Shift+U` | `terminal.findAll` | Search output across terminals, with optional regular expressions |
| `Ctrl+Shift+M` | `terminal.copyMode` | Select and copy from a stable scrollback snapshot |
| `Ctrl+Shift+L` | `terminal.commandBlocks` | Browse recent command blocks in this terminal |
| Palette | `terminal.history` | Open command blocks with **All terminals** selected |
| Palette | `terminal.activity` | Find input from a CLI or MCP client in this window |
| Leader, `Shift+E` | `terminal.askFailure` | Prepare a question about the most recent failure |
| `Ctrl+Shift+↑` / `↓` | `terminal.scrollUp` / `terminal.scrollDown` | Scroll a row |
| `Ctrl+Shift+PgUp` / `PgDn` | `terminal.pageUp` / `terminal.pageDown` | Scroll a page |
| `Ctrl+Shift+Home` / `End` | `terminal.scrollTop` / `terminal.scrollBottom` | Top or bottom of scrollback |
| `Ctrl+=`, `Ctrl++`, `Ctrl+NumPad+` | `terminal.zoomIn` | Increase the focused terminal's font size |
| `Ctrl+-`, `Ctrl+NumPad-` | `terminal.zoomOut` | Decrease the focused terminal's font size |
| `Ctrl+0` | `terminal.zoomReset` | Reset to this tab's profile font size |
| Command palette | `terminal.redraw` | **Terminal: Redraw screen** asks a full-screen app to repaint using a brief, one-row resize |
| `Ctrl+Shift+1` … `4` | `view.terminal` / `view.herd` / `view.dashboard` / `view.zen` | Views; Herd, Dashboard and Zen again return to the view before |
| `` Ctrl+Shift+` `` | `view.toggle` | Back to the previous view |
| `Ctrl+Shift+Enter` | `prompt.toggle` | Show or hide the message composer |
| `Ctrl+Shift+B` | `prompt.broadcast` | Compose for eligible agents using the configured default delivery mode |
| `Ctrl+C` | `clipboard.copyIfSelection` | Copies when something is selected, else reaches the shell as an interrupt |
| `Ctrl+V`, `Ctrl+Shift+V`, `Shift+Insert` | `clipboard.paste` | Paste text, files or media (text is bracketed when the application asked for it) |
| `Ctrl+Shift+C` | `clipboard.copy` | Copy |

**Terminal font size.** Zoom changes the renderer's actual font size and reflows the
terminal grid. Each open tab keeps its own size while floating, hiding or detaching.
New and restored tabs start at their profile's size. The increment is one point by
default; `"terminal": { "fontSizeStep": 2 }` changes it live (1–16 points), also available
as **Setting: Terminal font size step**. All zoom bindings can be replaced or unbound.
In keybindings, `plus` means the main `=`/`+` key, `add` the numpad `+`, and `subtract`
the numpad `-`.

For a specific size, use the parameterized command
`{ "action": "terminal.setFontSize", "size": 16, "target": { "alias": "build" } }`.
Omit `target` for the focused terminal, or select a tab by `id`. Sizes are 1–128 points,
rounded to the nearest whole point; `"size": null` resets to the profile default.

Right-click in the terminal copies a selection, else pastes. Applications that request
mouse reporting receive right-clicks themselves; **Shift+right-click** copies/pastes in
that case. Right-click on a tab (in
the strip, the list, the rail, the sidebar) opens a menu with rename / agent or shell /
explain / group / detach / close.

OverShell asks before pasting line breaks into a program without bracketed paste.
Review also appears for more than 5,120 characters or unexpected control characters.
Read the preview and choose **Paste** or **Cancel**. This applies to clipboard text
and text dropped into a terminal. A normal text field keeps its editing behavior.

**Pasting images.** Copy an image or take a screenshot, then press `Ctrl+V` or
`Ctrl+Shift+V` (or `Shift+Insert`) in an application such as OpenCode. For clipboard images, OverShell sends
`Ctrl+V` to the application so it can read and attach the image itself; right-click paste
does the same. Images take precedence when the clipboard also offers text.
Copy/paste bindings edit the focused prompt, search or other text field when one has
focus, including custom bindings; terminal input is used when the terminal has focus.

**Files and other media.** Copy files or folders in Explorer and paste in the terminal:
their paths are inserted together, quoted for the target shell. Multiple selections and
every file extension are accepted, including PDFs, audio, video, archives and unknown
formats. A file copied in Explorer retains its original path and contents.
Applications that supply virtual files (such as mail attachments or archive entries)
are supported too: OverShell saves their indexed file contents, names and folder hierarchy
before delivering the resulting paths.

The palette command **Paste clipboard as file paths** (`clipboard.pasteFiles`) also
saves clipboard-only images, audio, HTML/RTF, text and raw binary data as files. Standard
media formats keep a suitable extension; an unknown binary payload gets `.bin`. This
lets programs use a path even when they have no native image-paste command. Normal
text paste uses plain text when rich text offers it. Clipboard contention is retried;
a provider that still fails produces a status message.
HTML file export extracts the document or fragment from the clipboard envelope and
preserves its UTF-8 encoding, so clipboard headers do not appear in the saved document.

**Drag-and-drop.** Drop files, folders, text or clipboard-style media onto a terminal,
including a detached or floating tab. Files use the same quoted-path delivery as paste; bitmap and
raw-media drops are saved as files, and text is pasted as text. Dropping creates
references to the originals and does not move or delete them.

Exports live under the state directory's `clipboard\` folder and remain available after
a restart, so delayed reads and prompt history can still use them. **Open clipboard
files folder** (`clipboard.openFiles`) opens that directory for managing these files.

Commands with no default chord of their own, for the palette or your own bindings:
`tab.hints.toggle`, `tab.resume`, `tab.markAgent`, `tab.markShell`, `tab.last`, `tab.nextBlocked`,
`tab.previousBlocked`, `tab.nextDone`, `sidebar.focus`, `dashboard.focus`, `prompt.blocked`,
`layout.<name>`, `settings.reload`, `settings.open`, `settings.init`, `session.save`,
`session.history`, `workspace.save`, `workspace.open.<name>`, `terminal.findUp`,
`terminal.findDown`, `protocol.register`, `integrations.status`,
`integrations.install.<id>`, `integrations.uninstall.<id>`, `snippet.<name>` (most of them
have a key in herd mode).

`keybindings.jsonc` is an array; later entries win, `"unbound"` removes a default. Keys
may be a **sequence** — chords separated by spaces — and `"stay": true` keeps the sequence
open after the command so the last key repeats:

```jsonc
[
  { "keys": "ctrl+shift+n", "command": "tab.new" },
  { "keys": "ctrl+shift+t", "command": "unbound" },
  { "keys": "<leader> v h", "command": "view.herd" },
  { "keys": "<leader> v s", "command": "workspace.save" },
  { "keys": "<herd> j", "command": "tab.mruNext", "stay": true }
]
```

Use `<leader>` and `<herd>` in `keybindings.jsonc`, `blocks.shortcuts`, modes or
extension defaults to follow leader changes. A literal chord stays literal. The
commented starter file inherits unedited bindings. Add your overrides at the end
or use a small file containing just your changes.

While a sequence is pending every key is OverShell's: one that completes a binding runs
it, one that is not in the sequence ends it without reaching the shell, Esc cancels, and
after `keys.sequenceTimeoutMs` (3 s) it lapses. A chord that is both bound and the start
of a longer sequence is reported as a problem — the longer one could never fire.

Key names follow Windows Terminal: `ctrl`, `shift`, `alt`, `win`; letters, digits,
`f1`–`f24`, `tab`, `esc`, `enter`, `space`, `backspace`, `del`, `ins`, `home`, `end`,
`pgup`, `pgdn`, arrows, `plus`, `minus`, `comma`, `period`, `slash`, `backslash`,
`semicolon`, `quote`, `backtick`, `[`, `]`. A name that is not a key is reported, not
guessed. The Windows Terminal object shape (`{ "keybindings": [ { "command": { "action":
"…" }, "keys": "…" } ] }`) is accepted too.

### Tab hints: pick a tab without searching

The small monospaced marker below a tab's status dot is its **tab hint**. Hints are
assigned in grouped tab-strip order: `1`–`9`, then `A`–`Z` excluding `I` and `O`, which
can resemble digits. The first 33 tabs use one key. Additional tabs use a leading
`0`, such as `01`, `02`, …; larger sets get longer, unambiguous hints. The first nine
still match the existing `Alt+1`–`Alt+9` positions. Sidebar rows and dashboard cards
show the same hints even when their visual sorting differs from the strip.

In the command palette (`Ctrl+Shift+P`), type a complete hint and press `Enter`.
For example, `a` or `A` puts **Switch to tab A — Backend API** first if the tenth
tab is named Backend API. This works for digits and longer hints like `01` too.
Keep typing a command like `about` to return to ordinary search. The palette uses
the hints from when it opened, so reordering tabs cannot redirect your selection.

Address other instances with `work:a`, `work:backend`, `*:backend` or
`development/dev:3` (pool/name:hint). Shift+Enter floats the terminal in its
owning UI. Addresses do not transfer ownership or open a fresh shell when stale.
`instances.globalAddresses` controls this syntax. Unqualified hints stay local.

Press **Ctrl+Shift+Q**, release Ctrl/Shift, then type the hint. Letters work with or
without Shift; keypad digits and shifted number keys work too. There is no Enter step. A compact, scrollable
bar lists hint/name pairs, including off-screen tabs and in Zen or detached windows.
Hints become more prominent while picking. Escape, an invalid key, clicking away,
focus loss, configuration reload or the ten-second timeout ends selection. A held
selection key's repeat is consumed until release.

Hints normally update when tabs are added, closed, regrouped or reordered. A pending
pick holds its mapping to the original runtime IDs; a disappearing target cannot
redirect the selection to its replacement. Hints are regenerated after a restart
and do not modify names, aliases, session IDs or prompt addresses (`@number` remains
a numeric position, and `@alias` remains an alias).

Use **Setting: Tab hints** for a persistent visibility preference, or **Toggle tab
hints** (`tab.hints.toggle`) for a temporary toggle:

```jsonc
{
  "extensions": {
    "tabs.hints": {
      "display": "onDemand", // "always" is the default
      "timeoutMs": 10000,
      "directModifiers": null // optional: "alt" for automatically generated Alt+hint
    }
  }
}
```

Direct bindings use unoccupied keys, preserving existing commands and leader
prefixes. Your explicit bindings and `unbound` entries take priority. For a hint
such as `01`, a direct Alt binding is `Alt+0`, release Alt, then `1`. Tooltips show
the available shortcuts. **Setting: Direct tab hint shortcuts** changes this live.
`"enabled": false` disables the extension; reenabling an extension that was disabled
at startup takes a restart, as with other built-ins.

Rebind the picker through ordinary `keybindings.jsonc`:

```jsonc
[
  { "keys": "ctrl+shift+q", "command": "unbound" },
  { "keys": "ctrl+shift+f10", "command": "tab.hints.pick" }
]
```

The built-in extension uses the same public APIs available to extension authors:
display order/change events, owned runtime badge layers, replaceable default-key
layers and scoped one-shot key modes. See [the API notes and evidence](TAB-HINTS-AND-RESTORE.md).

### Herd mode: the keyboard way around many tabs

Press `Ctrl+Shift+K` (or your Herd leader), then one key. A hint bar under the terminal lists what the next key
can be (your own sequences included); keys marked ↻ *repeat* - the mode stays on, so
`Ctrl+Shift+K j j j` walks three tabs - the others leave it.

| Key | What |
|---|---|
| `j` / `k` ↻ | next / previous tab |
| `J` / `K` ↻ | move the tab right / left |
| `b` / `B` ↻ | next / previous tab **waiting for you** - the one that has waited longest first |
| `d` ↻ | next tab that finished unseen |
| `1`-`9` | jump to a tab |
| `l` | the last tab you were in (bounce between two) |
| `n` `x` `r` `g` `e` | new, close, rename, group, explain |
| `p` `f` `/` | prompt bar, find, tab switcher |
| `t` / `a` | detach into a window / bring back |
| `s` / `c` | move the **cursor** into the sidebar / the dashboard cards |
| `i` | the **inbox** (§9) |
| `m` / `w` | **mute** this tab's notifications / **watch** it for a pattern (§9) |
| `N` / `W` | **spawn an agent** in a new tab / in a fresh git worktree, with a first prompt (§7) |
| `Shift+L` | the **herd log**: what happened this run, newest first (§9) |
| `Shift+D` | the files an agent **changed while you were away** (§9) |
| `?` | show the keys |

**Ctrl+Tab.** The tab to the right; `Ctrl+Shift+Tab` the one to the left; past the last tab
comes the first, like Windows Terminal. "Right" and "left" are what the strip shows, groups
included: a grouped strip is walked as you read it, and `Alt+N` counts the same way.
`"extensions": { "tabs.mru": { "switcherMode": "mru" } }` (from the palette: *Ctrl+Tab
order*; takes effect at the next start) makes `Ctrl+Tab` the most-recently-used switcher
instead: hold Ctrl, tap Tab to walk the tabs in the order you last used them (an overlay shows
the list with the selected tab's screen), release Ctrl to land; Shift+Tab walks back, Esc
cancels. Every open tab is in that list: the ones you have visited first, most recent on top,
then the ones you have not (a restored session's, a workspace's, one spawned in the background)
in the order they opened - so `Ctrl+Shift+Tab` from the top goes to the tab you have been away
from longest, and a quick `Ctrl+Tab` bounces to the previous tab. The MRU commands
(`tab.mruNext`, `tab.mruPrevious`) are in the palette in either mode, for bindings of your own.

**Summon.** `` Win+` `` from anywhere brings OverShell to the front on the tab that has
waited longest; pressed while it is in front, it goes away. `"extensions": { "summon":
{ "keys": "ctrl+alt+t", "to": "current", "toggle": false } }` changes the key (any chord;
empty for none), lands on the current tab instead, and never minimizes. A key another
program already holds is reported in the status bar.

**The cursor.** In the Herd view, press herd mode `s` (`Ctrl+Shift+K`, then `s`): a cursor
outline appears on the active tab's row; `↑`/`↓` or `j`/`k` move it, Home/End jump,
**Enter** switches to that tab, **Space** switches but keeps the cursor, **Esc** returns to
the terminal. On the Dashboard, herd mode `c` places the cursor on a card; **Space**
enlarges its preview, and **Enter** opens the tab in the terminal view. A chord pressed
with the cursor up leaves it and runs.

**Addressing a prompt.** In the prompt bar, start with where it should go: `@3 run the
tests` (tab 3), `@api ...` (a tab by label, a prefix is enough), `#backend ...` (a group),
`@blocked ...` / `@working ...` / `@done ...` (by state), `@agents` / `@all`. Several
combine: `@2 #backend ...`. Preview the recipients before you press Enter. If any
address is unmatched, nothing is sent. Without an address, the selected target
applies, including *This tab’s group*. [Delivery and the outbox](#10-the-prompt-bar-and-snippets).

**Waiting tabs by age.** `Ctrl+Shift+J`, herd mode `b`, and the summon pick the tab that
has waited longest; `"attention": { "order": "strip" }` goes back to the next in tab
order.

**The tab switcher** (`Ctrl+Shift+Space`) searches label, title, project, directory,
harness and state. `@blocked`, `@working`, `@done` filter by state; `#repo` filters by
project; `>` switches to commands. The pane on the right mirrors the selected tab's
output. Press **F6** to change framing while keeping search focus. The MRU
switcher uses the same preview. Both follow `dashboard.previewMode`: automatic live
mirrors, styled snapshots when live rendering is unavailable, or explicit legacy text.
Only the selected tab needs preview work; browsing never activates or resizes it.
Tabs needing you come first when the box is empty.

**Find in the tab** (`Ctrl+Shift+F`) opens a search box under the terminal. It searches
the whole buffer, scrollback included, as you type: the match nearest the bottom of what
you see is selected — it is the terminal's own selection, so `Ctrl+Shift+C` copies it —
and the other matches on screen are tinted. **Enter** or **F3** goes to the previous match
upwards, through older text, scrolling to it when needed; **Shift+Enter** / **Shift+F3**
downwards; both wrap. `Aa` matches case; the counter reads *3 of 5*, *No matches*, or
*500+*. **Esc** gives the keyboard back to the terminal and leaves the selection where it
is. The box follows the active tab, and a tear-off window has one of its own.
Choose `.*` (`Ctrl+R` in the box) for a regular expression or **All** to
carry the query into a snapshot of all the terminals in this workspace.

### Search output and copy mode

**Ctrl+Shift+U** searches the open terminals in this window. Try `error \d+`
with **Regex** on, or [follow a two-tab example](OUTPUT.md).
Browse with ↑/↓, F3 and Shift+F3. Select a result to see it in context. **Go to
tab** visits the live terminal. The selection stays in the read-only preview so
you can copy the exact text you saw even as the live screen changes. **F5**
refreshes the snapshot. Use Ctrl+F for the search box and F6 for the text.

![A regular expression matches rows from two PowerShell terminals](images/search-output.png)

**Ctrl+Shift+M** opens the same view on the current terminal and places the
cursor at the end. Use Shift+arrows to select, or press `v` then `h`, `j`, `k`,
`l`, `b` or `w` to extend by character, row or word. Press `y` or Enter to copy
the selection and Esc to leave. In the live terminal, Ctrl+Shift with the
vertical arrows, Page Up/Down or Home/End moves the viewport. These default
scroll keys yield to text fields, full-screen applications and Vim navigation.

Output is captured on request, including retained scrollback. The limit is
1,048,576 UTF-16 code units per terminal with an 8 Mi-unit shared target. The
view flags trimmed history. Searches show up to 500 non-empty matches. Regex
uses .NET's non-backtracking syntax, with a timeout and a 512-character pattern
limit. Backreferences and lookarounds are not supported.

### Shell commands

Open a new PowerShell tab and run a command. In **Ctrl+Shift+P** choose:

| Command | Keybinding ID |
|---|---|
| Jump to previous prompt | `terminal.previousPrompt` |
| Jump to next prompt | `terminal.nextPrompt` |
| Copy last command | `terminal.copyCommand` |
| Copy last command output | `terminal.copyOutput` |
| Command blocks | `terminal.commandBlocks` |
| Command history: all terminals | `terminal.history` |
| Clear command blocks in this window | `terminal.clearHistory` |
| Ask an agent about the last failure | `terminal.askFailure` |

Jumps move the viewport through prompt marks. Copy uses the last complete marked
command retained by the terminal. Soft wraps are joined. The copy contains visible
text, including scrollback, without ANSI formatting. Overwritten or evicted rows
cannot be recovered. Each field is bounded at 2 Mi UTF-16 code units. If there is
no result the clipboard stays as it was.

The shell supplies `OSC 133` marks: prompt start (A), ready for input (B),
output start (C), finish and status (D). A nonzero exit in the background shows
**error** and the exit code, even for a short command. Successful commands and
those with unknown status can notify after five seconds. Visit the tab to clear
the mark. The [Lua event](LUA.md#events-and-safety-boundaries)
`command.finished` works for shorter commands too. A shell stays a shell.

**Ctrl+Shift+L** opens the **Command blocks** view. Each block shows one marked
command, its folder, start time, duration, result and retained output. Filter by
text, folder, exit status (`exit 17`), failure or duration. Select **All terminals**
to look across this window. The separate view leaves the terminal buffer intact.

![Command blocks with a failed delivery check and its output](images/command-blocks.png)

For a failed command choose **Ask an agent…** and select an open conversation.
Review the folder, command, exit code and retained output in the draft. Remove
anything private before sending it from the prompt bar.
Changing tabs or conversations cannot redirect this draft. Clear the text to
release the recipient. The action also works from the palette or Leader, `Shift+E`.

The list is kept in this window's memory. It includes only new, complete,
readable marks in terminals with history enabled. It skips command lines over
8,192 characters and holds at most 200 commands or 2 Mi UTF-16 code units total.
It keeps the last 48 Ki units of output per command and flags trimmed output.
It doesn't import shell history. Closing or transferring a terminal to another
workspace removes its entries. **Clear all** forgets the list;
`terminal.commandBlocks: false` also stops collecting it.
This is separate from [closed-tab History](HISTORY.md), [client activity](AUTOMATION.md#review-client-activity)
and the [herd log](#coming-back-the-herd-log-and-what-changed).

PowerShell uses the active PSReadLine function and preserves the prompt from
your profile. This is automatic for plain interactive launches that permit the
integration script. Update an explicitly installed snippet with `overshell
integrations install shell`. A script or command profile is left alone. If an
existing shell predates this integration, use a **new tab**.

For Bash 4.4+ or Zsh in WSL, put the matching line at the end of `.bashrc` or
`.zshrc`, after the prompt setup. `overshell.exe` must be available from WSL;
substitute the installed executable's WSL path if needed. Use just one source of
command marks. A shell that already supplies A/B/C/D can use them directly.

```sh
# Bash: ~/.bashrc
if [[ -n ${OVERSHELL_TAB_ID-} ]]; then source <(overshell.exe integrations show bash); fi

# Zsh: ~/.zshrc
if [[ -n ${OVERSHELL_TAB_ID-} ]]; then source <(overshell.exe integrations show zsh); fi
```

Open a fresh tab to try it. Remove the corresponding line to turn it off.
The helpers live in the executable; `integrations show bash` and `show zsh`
print them without editing the Linux file system.

## 5. Tabs, groups, reorder, tear-off windows

### Live program status

Run this at a normal PowerShell prompt. Switch tabs during the five-second
pause. Look for progress, then a request in the tab strip and **Ctrl+Shift+I**
Inbox. Visit the terminal and press **Enter** at the `Read-Host` prompt.

```powershell
function Show-JobStatus($fields) {
    [Console]::Write("$([char]27)]7501;app=checkout:$fields$([char]7)")
}
Show-JobStatus 'state=working:progress=63'; Start-Sleep 5; Show-JobStatus 'state=blocked:kind=question:progress=80'; Read-Host 'Press Enter to finish'; Show-JobStatus 'state=done'
```

![A checkout waiting for approval beside PowerShell](images/program-status.png)

Programs using [OSC 7501](https://www.superlogical.com/rex/docs/build/program-status)
report idle, working, waiting, done or error. They can supply a task name, a
percentage and a one-line message. A waiting task can ask for approval, an answer
or sign-in. A waiting worker surfaces even when its parent is idle. **Ctrl+Shift+E**
shows the source, task and progress. Answer in the terminal: these reports alone
cannot authorize replies. An active harness integration takes precedence.

Background shells can also send one-off OSC 9, 99 and 777 notifications. The
terminal stays a shell. The host responds to status probes once and keeps the
current records through a live reconnect. Replaying output sends no new notices.
A UI connected to an older host can display unsolicited live reports; programs
that probe first need a 0.16 or newer host.

### Where new tabs open

Right-click **+** to open once at a specific position. For a lasting preference,
choose **Change new tab position…** from the same menu or search for **Setting:
New tab position** with **Ctrl+Shift+P**. Type to filter, use the arrow keys and
press **Enter** to save. **Esc** cancels. The setting applies live.

![Position picker with After current tab highlighted and At the end marked current](images/tab-position-picker.png)

For the Neovim-style choice, merge `"newTabPosition": "afterCurrent"` into your
existing `tabs` object in `settings.jsonc`. The options are `start`, `beforeCurrent`,
`afterCurrent`, `groupStart`, `groupEnd`, `projectEnd` and `end` (default).
The group options use the selected or requested group. `projectEnd` uses a Git
worktree root, or the working directory outside Git. A duplicate normally stays
next to its source, and opening a recipe or restoring a session preserves its order.

**A tab is a page.** Splitting a tab adds a pane to that page. Dragging the header,
using **Move tab to position…**, or pressing the reorder keys moves all its panes,
including live agent terminals. **Move beside…** on a pane moves just that block.
With [Alt-free](#leaders-alt-free-shortcuts-and-vim-motions), use the leader then
`[` or `]` to move the tab left or right.

For per-project rules, a background sidecar or stable before/after IDs, see
[the Lua guide](LUA.md#choose-where-a-new-tab-goes). An explicit placement takes
priority over a Lua rule, which can fall back to this setting.

### Labels, status and groups

A tab has a **label** (your name for it, else its session/task name) and a
**detail** line, also called the **subtitle**. In the tab strip and Herd, active
states come first: `working · Storefront…` keeps the state visible even when a
long project or branch name gets cut short. Idle sessions put the project first
in the default label mode. The harness icon identifies the program.

![An idle tab, a waiting agent with a closed ring, a working agent with an open arc and an unread result](images/agent-indicators.png)

Look at the dot beside the label, even in a narrow window or with `tabs.twoLine`
off. A plain shell uses its profile colour. Agent colours follow your theme:

- **Open arc** around the dot: **working**. The arc rotates clockwise once every
  2.4 seconds throughout the turn. It stays still with Windows animations off
  or in high contrast. [Watch a turn of the activity ring](images/agent-indicators.gif).
- **Closed ring**: **needs you**. Open the tab to answer a question or permission request.
- **Plain dot**: **done** (usually green until you view the tab), **error**
  (red), **idle** or **exited**. A small badge by the title marks an unread state.

**The thin line under a tab** shows progress from `OSC 9;4` or a
[program status report](#live-program-status) (`OSC 7501`).
A moving segment means work is under way with no percentage yet. A filled line
shows the reported fraction. An agent can be working without reporting progress,
so the rotating arc can appear on its own.

![Tab 3 shows a moving progress segment and tab 4 shows 63 percent](images/agent-progress.png)

The line follows a running terminal through live UI upgrades, reconnects and
moves between windows. Hosts from 0.12.4 keep the current `OSC 9;4` value even
when the signal has left scrollback. With an older host the UI can recover a
retained signal or wait for a new one. Program status records need a 0.16 or
newer host for live recovery. Clearing progress removes the line even if the
agent is still working.

Press `Ctrl+Shift+E` and read **progress** to see the value and its source:

| Source | Meaning |
|---|---|
| `live output` | This UI received an `OSC 9;4` update. |
| `program status` | A live `OSC 7501` report supplied progress or a waiting state. |
| `session host` | The host supplied its current value on attachment. |
| `retained history` | The UI recovered the last progress signal in scrollback. |

A reported agent-session
directory owns its project context while that integration is active. Shell
announcements are remembered separately for returning to the shell, and background
tool processes cannot replace the selected session's project. During OpenCode
startup the bridge waits for the selected session's own location instead of using
another project's fallback. Update the installed bridge with
`OverShell integrations install opencode` and use `/reload` in the clients to pick up the updated integration.

Choose **Setting: Tab labels** in the palette, or set this in `settings.jsonc`:

```jsonc
{ "tabs": { "labelMode": "session" } }
```

| Mode | Automatic primary label |
|---|---|
| `session` (default) | Session/task title, meaningful application title, project, then harness |
| `project` | Project followed by the session/task title |
| `harness` | Harness name, with project context where useful |

Changes apply live. Custom names always win. Automatic duplicates use project context
when it distinguishes them. Otherwise their everyday names remain clean; tab selectors
show small numbers in tab-strip order. Type `@3`, for example, to select tab 3. Numbers
are selection addresses, not persistent identities, and are held stable while a picker
is open. `tabs.showPickerNumbers` controls their display. **Show this tab's number and
ID** (`tab.identify`) reveals its runtime address explicitly. If desired,
`tabs.showDuplicateIds: true` enables the older persistent-ID prefixes.
Tooltips show full names, directory and session identity; the tab switcher and
history search session names as well as custom names. Ordinary shell tabs keep their
application/profile titles, with the same duplicate handling.

- **Rename** (`Ctrl+Shift+R`): the name belongs to this tab and comes back on restore or
  reopen. A fresh tab in the same directory gets its own automatic name. Clear the name
  to return to automatic naming. Existing saved-tab names are preserved; the older
  folder-wide `state.json` label cache is retained but no longer applied to new tabs.
- **Groups** (`Ctrl+Shift+G`): tabs under a named header in the strip and the list.
  Dragging a tab onto another group's tab joins that group; so does `Alt+Shift+←/→`.
- **Reorder**: drag a tab along the strip — it changes place as the pointer crosses its
  neighbours. `Alt+N` and `Ctrl+Tab` always mean what you see, groups included.
- **Duplicate** (`Ctrl+Shift+D`): another tab of the same profile in the same directory,
  in the same group, right next to this one.
- **Tear-off** (`Ctrl+Shift+X`): the live terminal moves into a window of its own — with
  the same chrome as the main window and the tab's state in its caption; nothing restarts,
  the scrollback stays, keys and clicks work there, and the tab keeps its place in the
  sidebar, the dashboard and notifications (a small window glyph marks it). `Ctrl+Shift+A`
  in either window, or the tear-off's close button, brings it back. Chords pressed in a
  tear-off act on its tab. After a restart a tear-off comes back as a tear-off, where it
  was.
- **Many tabs**: the strip keeps every tab at least readable, scrolls with the wheel,
  fades at the edges where more are hiding, and the `…` menu offers switching and
  profile creation. The `+` and profile arrow follow the last tab and stay pinned at
  the right edge when the tabs need to scroll.
- **Explain** (`Ctrl+Shift+E`): state, why, who decided (detector or which integration),
  progress value and source, harness, session id, resume command, processes below
  the shell and the last transitions.

### 5.1 Aliases, floating terminals, and returning

**Set tab alias…** (`tab.alias`, herd mode **Shift+R**) gives the current tab a short
runtime address such as `build`. Right-click any tab for **Set alias…**, **Assign
shortcut…**, **Show floating**, and **Keep this tab** when its retention is temporary.
Aliases use 1–64 letters/digits/dots/underscores/hyphens, starting with a letter. They are
case-insensitive and unique across the instance, including detached windows. Built-in
selectors such as `blocked`, `active`, `agents`, and `all` are reserved.

The tab picker searches aliases and prioritizes an exact match. `@build` selects the
alias; `@alias:build` explicitly requires an alias. The prompt bar accepts the same
addresses: `@alias:build explain the failure`. `tabs.aliasDisplay` chooses `badge`
(default), `primary`, or `hidden`; aliases remain addressable in every display mode.
Custom display names from **Rename tab** are independent and still restore normally.

| Event | Runtime alias and assigned shortcuts |
|---|---|
| Hide/show, regroup, reorder, detach/attach, title/session changes, configuration reload | Retained |
| Process exits while its tab remains open | Retained for inspecting output |
| Tab closes | Released, including global hotkeys |
| Live reconnect, UI replacement, moving a terminal | Same runtime ID and bindings. Conflicting moves are refused as a batch. |
| Duplicate, reopen, or cold restart after host shutdown | New runtime identity, no inherited alias or temporary shortcut |

**Assign shortcut…** chooses Activate or Toggle floating, then an OverShell-only chord/
sequence or a global hotkey. Conflicting chords and sequence prefixes are reported.
These registrations target the tab's ID, so changing its alias does not break them.
They form a runtime layer above the file bindings. **Remove tab shortcuts** releases
them and reveals the configured bindings underneath.

The session host keeps these shortcuts in memory. The window releases global
hotkeys while disconnected and registers them again when it reconnects. If another
application has taken one, the tab reports it as unavailable. This requires a
host and UI that support live shortcuts; switching only the UI cannot add this
capability to an older host. `shortcutHint` in tab descriptions shows current bindings.

A permanent binding can instead target whichever open tab currently owns an alias:

```jsonc
[
  { "keys": "ctrl+alt+b", "command": {
      "action": "tab.activate", "target": { "alias": "build" }
  } },
  { "keys": "ctrl+alt+shift+b", "command": {
      "action": "tab.float.toggle", "target": { "alias": "build" }
  } }
]
```

An absent alias produces a status message. It never implicitly creates or substitutes
another tab. Parameterized commands also accept `target: { "id": "..." }` or a unique
`target: { "label": "..." }`.

**Interactive floats.** `Ctrl+Shift+Y` toggles the current terminal; `Shift+Enter` in
the tab picker floats its selected tab. **Show a tab floating…** opens a picker whose
Enter action floats. `Ctrl+Alt+Shift+J` floats a tab needing attention. Every tab can
float, including the only tab and a detached terminal. A `◇` marks the floating tab.
One quick float is visible per owning window, as an inset panel within that window.
It creates no top-level window for a Windows tiling manager to tile. Switching its
target retains the original return context. Drag its caption to move it, resize from
its lower-right corner, or expand it within the owner's content area. The same terminal,
process and scrollback move. Its grid may resize, so terminal applications can reflow
normally, while font size, colours and configured transparency stay the same. A
different underlying terminal is shown as a read-only preview at its original pixel
scale until the panel closes; clicking that backdrop returns to it. Floating the current
tab leaves a tinted backdrop. The header's **…** menu contains **Open in regular view**,
**Expand within this window** and **Terminate tab and session**; double-clicking the
caption also expands/restores the panel.

- **X / Hide floating terminal:** dismiss the presentation and return to the original
  work; the process continues and the tab remains listed.
- **Open in regular view:** put the terminal in its regular host for continued work.
- **Terminate tab / Ctrl+Shift+W:** close the terminal session and remove its tab.
- **Escape:** reaches the terminal application unless you explicitly bind it.

Floating terminals have their own find and prompt bars. Unsent floating prompt drafts
survive hide/show; the underlying view's draft is independent. A focused interactive
float acknowledges unread completion. Read-only hover previews do not acknowledge the
previewed tab. Native and in-window notifications offer **Open floating**.

Live reconnect and UI replacement restore floating panels in the same workspace,
including their owning windows and Return targets. A host that supports panel
geometry also remembers custom bounds and the expanded state. The panel stays
inside the new owner even if it is smaller. An explicit focus link or new
tab takes priority. A cold restart, clone or move to another workspace opens the
terminal in regular view. Unsent drafts stay with the old UI.

**Return to interrupted work.** `Ctrl+Shift+H` (`navigation.return`) dismisses a current
float, or returns to the tab/view/input context before an attention chain. For
`A → attention B → attention C`, Return goes to A. `Ctrl+Shift+K, L` (`tab.last`) goes
to the last-used tab instead. Ordinary tab navigation ends an attention chain. A closed
origin falls back to an available tab.

```jsonc
{
  "floating": { "widthRatio": 0.8, "heightRatio": 0.75,
                "maxWidth": 1200, "maxHeight": 800,
                "position": "center", "hideOnFocusLoss": false },
  "attention": { "presentation": "tab" },
  "notifications": { "openMode": "floating" }
}
```

Position is `center`, `topRight`, or `bottomRight`, clamped to the owner's content area.
Initial dimensions use the ratios, capped at `maxWidth`/`maxHeight` in DIPs; `0` removes
that limit. Drag-resizing and expansion can use more of the window.
Focus-loss dismissal treats owned pickers as part of the float. Attention presentation
is `tab` or `floating`; notification activation is `tab`, `floating`, or `preview`.
These settings apply live and are available in **Change a setting…**.

### 5.2 Scratch and one-shot terminals

**New floating tab** (`tab.newFloating`, herd mode **Shift+F**) creates a normal,
restorable tab. **New scratch floating terminal** (`tab.scratch.new`,
`Ctrl+Alt+Shift+T`, herd mode **Shift+T**) uses temporary retention and the invoking
directory. `[scratch]` identifies it in the tab list.

```jsonc
{
  "scratch": {
    "profile": null,
    "inheritDirectory": true,
    "restore": false,
    "history": false,
    "onExit": "keep",
    "commandShell": "powershell.exe",
    "commandArguments": ["-NoLogo", "-NoProfile", "-Command"]
  }
}
```

Hide and Terminate have the same meanings for scratch and normal floats. **Keep this
tab** enables restoration/history and retains output on exit, while preserving its
runtime ID, alias and presentation. Retention preferences apply to newly created tabs;
the lifetime API can change an existing tab explicitly.

**Run a command in a scratch float…** (`tab.scratch.command`) appends the entered command
as one argument to the configured command-shell invocation. Its root process runs once.
Exit policies are `keep`, `closeOnSuccess` (exit code 0 only), or `closeAlways`.
`keep` is the default; errors and failed launches remain inspectable with
`closeOnSuccess`. Restoring or duplicating a kept one-shot tab opens its profile rather
than replaying the command.

For a precise executable/argument list, use a parameterized binding or the control API:

```jsonc
{ "keys": "ctrl+alt+f9", "command": {
    "action": "tab.scratch.new",
    "profile": "PowerShell",
    "alias": "build",
    "process": { "executable": "dotnet.exe", "arguments": ["build"] },
    "onExit": "closeOnSuccess"
} }
```

`process` launches an actual root process; `command` types into a continuing shell.
Choose one. Exit policy follows the root process, not silence or completion inferred
from terminal text. Explicit directories must exist. See the
[architecture and verification record](TAB-QUICK-ACCESS.md) for API contracts and tests.

## 6. Views and layouts

Four views, one key each, and a switch at the right of the tab strip whose badge counts
the tabs needing you:

| View | Middle | Chrome |
|---|---|---|
| **Terminal** `Ctrl+Shift+1` | the live tab | tab strip in the caption bar |
| **Herd** `Ctrl+Shift+2` | the live tab | plus a sidebar: every tab grouped by project, the ones needing you first, with activity age |
| **Dashboard** `Ctrl+Shift+3` | one **card per tab** | header (state, label, project · branch), body = a faithful read-only terminal preview, footer (state, framing, summary, activity). A single click on a card or its open button opens the terminal and dismisses its enlarged preview |
| **Zen** `Ctrl+Shift+4` | the live tab | no tabs, no status bar, slim caption |

**Herd stays put while agents stream.** Blocked and error rows lead, followed by
unseen completions and working agents. Within a priority, the most recent state
change wins; a project's first row determines its place. Output updates the activity
age without moving two working projects back and forth. A new request still rises.

**Views and layouts are toggles.** A view's key, or its **View:** command in the palette,
run again returns to the view you came from, and several unwind in order. Terminal is
home: its command again stays. Zen is focus mode; type `zen` or `focus` in the palette.
Typing a view's name lists the view ahead of the **Layout:** command of the same name,
which changes the current view's layout instead; run again, it gives the view back its
own.

### Faithful and enlarged previews

`dashboard.previewMode` selects the preview backend for dashboard cards, the tab and
MRU switchers, and enlarged previews:

- **auto** (default): share the terminal's rendered GPU surface when the composed
  renderer supports the preview API. Opaque terminals use styled snapshots.
- **styled**: a full-viewport drawing of terminal cells, preserving foreground and
  background colours, bold, italic, underline, strikethrough and Unicode text.
- **text**: plain screen rows. It is also the compatibility fallback when
  the terminal surface has no preview API.

**Setting: Preview framing** (`dashboard.previewFraming`) is independent of that backend:

- **smart** (default): fit the output rather than all the unused rows and columns.
  Preserve the whole grid for alternate screens, mouse-tracking programs and broad
  background-color bands. Dense output can still be small when all of it must fit.
- **readable**: favor larger text and the most recent rows. Older rows and the ends
  of long lines may be clipped; **Fit grid** brings them back.
- **fit**: always scale the complete viewport to the preview, including blank space.

Press **F6** in the tab picker, MRU switcher or enlarged keyboard preview for a
temporary change. Dashboard cards and enlarged windows have a **Read** / **Fit grid**
button. Hover over a card's framing label to see the backend. The terminal grid and
font size never change when you adjust the preview. Live mirrors reuse rendered frames;
smart/readable framing samples the occupied cell bounds on changes. Styled consumers
also share a frozen drawing. Samples are limited by `snapshotIntervalMs` (default
1000, configurable from 250 to 10000) and released when offscreen, hidden or minimized.

Hover over a card for `hoverDelayMs` (default 500) to open an enlarged preview without
taking keyboard focus. Move into that window to keep it open; leave both it and the
card to dismiss it. A single click on the card, the enlarged preview's body or its
open button closes the preview and opens that terminal.

For keyboard use, press **Ctrl+Shift+K**, then **c**, choose a card with arrows and press
**Space**. **Ctrl+Shift+O** (`tab.preview`) or **Preview terminal…** in the palette also
opens a keyboard preview. There, arrow keys change tab, **Enter** opens it, and
**Esc** or **Space** returns to the originating window. Closing the source tab closes
its enlarged preview. `dashboard.hoverPreview: false` disables hover while retaining
the keyboard command. These settings are available through **Setting: Dashboard
previews**, **Preview snapshot interval**, **Enlarge previews on hover**, and
**Preview hover delay**.

Preview-capable native builds and validation details are documented in
[DASHBOARD-PREVIEWS.md](DASHBOARD-PREVIEWS.md).

### Layout files

A view = a **layout** + what the middle shows. Layouts are five-line JSONC files that say
where the tabs go and how they look, whether the sidebar shows, whether the status bar
shows:

```jsonc
{
  "description": "Tab list on the left with the herd beside the terminal",
  "tabs":    { "placement": "left", "style": "list", "width": 240 },   // top|bottom|left|right|hidden; strip|list|rail
  "sidebar": { "placement": "right", "width": 320 },                   // hidden|left|right
  "status":  { "visible": true }
}
```

Presets: `top`, `bottom`, `left-rail`, `left-list`, `right-list`, `zen`, `herd`,
`dashboard`. Save a file with a preset's name under `layouts\` to replace it; save any
other name and point a view at it in `settings.jsonc` (`"views": { "terminal": { "layout":
"mine" } }`), or pick one for the current view from the palette (`Layout: …`, lasts the
session and is remembered in the session file; the same command again restores the view's
own layout). The terminal never re-parents when the
layout changes — only its neighbours move.

Tabs in a git repository show the branch (from `.git/HEAD`, worktrees included) in the
status bar, the card header and the sidebar; `"git": { "dirty": true }` adds `*` from
`git status`.

## 7. Agents: what OverShell sees and how

Every tab is watched for the program inside it. The **harness** (OpenCode, Copilot CLI,
Claude Code, Codex, or `generic`) is recognised from the launch command line, from a
known process below the shell (checked every 2.5 s while output changes), from the
title, or from an integration's own report. The **state** is one of:

| State | Meaning | Comes from |
|---|---|---|
| working | work in progress | integration, program status, agent output, title spinner or progress |
| **needs you** (blocked) | approval, a question or sign-in | an explicit report, a screen match or a notification, **never silence** |
| **done** | an unseen result | a report, an agent turn ending or a background [shell command](#shell-commands) lasting at least five seconds |
| idle | no current work reported | an idle signal or acknowledgement of an agent result |
| error | a failure | an integration, program status or a nonzero background command exit, even for a short command |
| exited | the process ended | terminal process exit |
| unknown | no current activity signal | normal for a plain shell, even at a ready prompt |

Press **Ctrl+Shift+E** to see the evidence. An active **integration** has
priority. Otherwise a current **program status** report (OSC 7501) takes
precedence over the **detector**, which uses terminal and process signals.
Advisory reports, such as Codex's turn-complete hook, don't take ownership
of the tab. A program can show a waiting state without being an agent or
gaining a reply channel. A viewed tab is active in a focused window or
focused tear-off; visiting it acknowledges unseen results.

**The working directory** shown in the status bar, the cards and the sidebar is what the
shell announces (OSC 9;9 / OSC 7, as Windows Terminal reads them). A plain PowerShell
profile announces it from its first prompt without any setup: OverShell starts it with
`-NoExit -Command ". '<script>'"` — the same way VS Code's terminal does — so a small
script runs after your profile and wraps your prompt (starship, oh-my-posh, the default,
whichever you ended up with). One visible difference: the tab starts at the prompt, without
the "PowerShell 7.x" banner. A profile that runs its own command or file is left exactly as
it is, and so is every other shell; `"detection": { "injectShellIntegration": false }` turns
it off. A shell that announces nothing is still not left at its starting directory: for cmd
and bash the directory is read from the shell process itself; for PowerShell, whose
`Set-Location` does not move the process, from the prompt line on screen (`PS C:\path>`).
`OverShell integrations install shell` (§8) is the fallback for those wrapped profiles.
`Ctrl+Shift+E` shows whether the integration is injected and where the directory comes from.

**The environment** of every tab is built from the registry — system and user variables,
PATH as system;user — the way Windows Terminal builds it, not inherited from whatever
started OverShell. So a tool installed after OverShell (or after the browser you clicked an
`overshell://` link in) is on PATH in the next tab, and a variable that existed only in the
shell you started OverShell from is not. `"compatibility": { "reloadEnvironmentVariables":
false }` inherits OverShell's own environment instead, like Terminal's setting of the same
name. `Ctrl+Shift+E` shows which. Inside WSL, `WSLENV` carries `WT_SESSION`, `WT_PROFILE_ID`
and the `OVERSHELL_*` variables across.

Evidence the detector reads without any integration: the OSC 0/2 title, OSC 9;4
progress, OSC 9/99/777 notifications, the bell, OSC 133 shell-integration marks, and
the last rows of the screen (read through UI Automation, hidden tabs included). Rules
per harness live in `agents\<id>.jsonc`; a bundled file with the same id is replaced
wholesale by yours. Shape:

```jsonc
{
  "id": "myagent", "displayName": "My Agent", "icon": "M8,0 L16,8 L8,16 L0,8 Z", "glyph": "◆",
  "detect": { "commandline": ["\\bmyagent\\b"], "title": ["My Agent"], "process": ["myagent"] },
  "title":  { "working": ["^⠋|^⠙"], "idle": ["^✳"] },
  "screen": { "blocked": ["Do you want to proceed", "\\(y/n\\)"], "working": ["Esc to interrupt"], "idle": ["\\? for shortcuts"] },
  "notification": { "blocked": ["permission", "approval"], "done": ["finished"] },
  "progress": { "1": "Working", "2": "Error", "3": "Working" },
  "summary": "^✻\\s+(.+)$",          // one capture group: the status line shown as the tab's summary
  "idleAfterMs": 1500, "screenRows": 12,
  "resumeCommand": "myagent --resume {sessionId}",
  "launch": "myagent",                                  // what starts it in a shell (spawning a new agent tab)
  "answers": { "approve": "y\\r", "deny": "n\\r" }      // keys that answer its permission prompt from the inbox or a toast
}
```

`tab.markAgent` / `tab.markShell` override detection for one tab; `"detection":
{ "treatUnknownAsAgent": true }` makes every tab an agent.

An `icon` is WPF path data drawn with the brush of the text beside it, at a whole number
of screen pixels. Draw it on a 16-unit grid as a solid shape (thin outlines turn to grey
fuzz at that size), or - for a blocky mark - on a grid of at most 8 units, where every
unit becomes whole pixels and the edges stay exact at any scale; OpenCode's own mark is
drawn that way.

### Spawning agents

`agent.new` (herd mode `N`) opens a tab that *starts* an agent: it asks which harness (the
rule files with a `launch` command - opencode, copilot, claude, codex), in which directory,
and for a **first prompt**. The tab opens, the launch command is typed at the shell's
prompt, and the prompt is delivered once the agent is up and waiting - through its
integration when the plugin listens, else pasted with Enter. `agent.newWorktree` (`W`) does
the same in a fresh **git worktree**: a branch name you give, checked out beside the
repository as `<repo>-<branch>` (`-2`, `-3` when taken), so several agents can work on one
repository without touching each other's files. A workspace file (§11) can carry a
`"prompt"` per tab for the same effect at open.

What counts as "waiting" is the rule file's idle marker (`screen.idle`) seen anywhere on the
screen - OpenCode's composer placeholder, Copilot's `? for shortcuts` - or the integration's
own report; not silence, because a starting TUI is silent in places too. A harness with no
idle marker falls back to two quiet seconds. If the agent never settles, the prompt is given
up after 90 s and the status bar says so.

### The control API and `OverShell mcp`

For a script, start with the [two-terminal CLI walkthrough](AUTOMATION.md).
For a trusted MCP client, choose **Ctrl+Shift+P → Connect your AI**. Both
use the local control API. Each terminal has its own stable
loopback endpoint (`OVERSHELL_ENDPOINT`, bearer `OVERSHELL_TOKEN`) that forwards
control requests to its current window. Outside a tab, use the window's separate
`endpoint.json` in its state directory, or `OverShell mcp --instance NAME`.
A tab is its runtime id, an exact alias (`alias:build` is explicit), or a unique label:

| Call | Does |
|---|---|
| `GET /v1/tabs` | accessible terminals: id, alias, label, harness, state, promptReady, needsAttention, cwd, request and reply channel |
| `GET /v1/tabs/{tab}` | one tab |
| `GET /v1/tabs/{tab}/screen` | the visible rows |
| `GET /v1/tabs/{tab}/wait?states=idle,done&timeout=60` | holds until the state is one of those, the tab closes, or the timeout (max 120 s) |
| `POST /v1/tabs` `{ "profile": "PowerShell", "alias": "build" }` | opens a terminal; use `harness`, `cwd`, `label`, `group` and `prompt` to start an agent with a first task |
| `POST /v1/tabs/{tab}/input` `{ "text": "Get-Date", "enter": true }` | requests input in the tab; confirmation for user-owned tabs |
| `POST /v1/tabs/{tab}/run` `{ "command": "Get-Date", "timeoutSeconds": 60 }` | submit one line at a fresh integrated prompt; returns `tab`, `runId`, `completed` and, on completion, `exitCode`, `durationMs` and `output` |
| `POST /v1/tabs/{tab}/result` `{ "runId": "<returned ID>", "timeoutSeconds": 0 }` | retrieve the original command result or wait up to 115 seconds for it |
| `GET /v1/events?after=0&timeout=0` | read recent terminal event metadata or wait up to 30 seconds for more |
| `POST /v1/tabs/{tab}/reply` `{ "answer": "approve" }` or `{ "text": "..." }` | answers the open request the way the inbox does (409 when the tab has no such channel) |
| `DELETE /v1/tabs/{tab}` | closes a terminal; refuses the last one and terminals that require close review |
| `POST /v1/tabs/{tab}/alias` `{ "alias": "build" }` | assigns an alias; null/empty clears it |
| `POST /v1/tabs/{tab}/presentation` `{ "mode": "floating" }` | `floating`, `toggle`, `hide`, or `regular`; Hide keeps the process alive |
| `POST /v1/tabs/{tab}/shortcut` `{ "keys": "ctrl+alt+b", "action": "tab.float.toggle" }` | temporary binding; optional `global: true`; `remove: true` removes this tab's registrations |
| `POST /v1/tabs/{tab}/lifetime` `{ "scratch": false, "restore": true, "history": true, "onExit": "keep" }` | changes retention/exit policy; omitted fields retain their values |
| `POST /v1/navigation/return` `{}` | returns from the current float or attention chain |

**Review input.** By default OverShell asks before a CLI or MCP client uses
`send` or `run` to write to your terminal. Inspect the destination and text. **Allow once** permits that
request only. **Cancel** refuses it. To give the review window keyboard focus,
choose **Review pending terminal input…**. A client can type in a terminal it
created until you type there, it moves to another UI or the client reconnects.
The next local keystroke cancels pending input or a wait; a command already sent
can continue to run. OpenCode conversations with distinct session metadata have
separate grants within one connection. This review covers terminal input, not all
MCP tools: spawning a new process and answering agent prompts are separate.
For trusted unattended scripts only, `endpoint.confirmInput: false` turns off
these confirmations. The default is `true`.

![Reviewing a proposed test command in a PowerShell tab](images/command-review.png)

Use `overshell_wait` with `untilPrompt: true` (`GET /v1/tabs/{tab}/wait?prompt=1`)
to wait for `promptReady` independently of agent state. After reconnecting to a
running shell, press Enter at an empty prompt for a fresh mark.
`overshell_run` uses `tab` and `command`. The command is a single line, up to
8,192 characters. Include `timeoutSeconds` (1–115) for a different deadline;
the clock starts before approval. The tool verifies the marked text and status
and reports if it cannot confirm the result. Inspect the terminal before retrying.
If a submitted command outlasts the wait, the response contains `completed: false`,
`submitted: true`, `tab` and `runId`. Pass those last two values to `overshell_wait`
from the same MCP connection and conversation. A new wait never resubmits input.
The window tracks a submitted command for up to 24 hours. Completed results remain
available for up to 30 minutes, 64 results or 4 Mi UTF-16 code units in total,
whichever comes first. Closing, moving or replacing the window can end tracking.
Local typing interrupts tracking. Check the tab when a receipt is unavailable.
For preview interaction see [private browser automation](BLOCKS.md#private-browser-automation).

**AI and client activity…** (`terminal.activity`) lists up to 150 recent external
terminal opens, submitted commands, typed input and replies in this window. Select
an entry to see its input preview. Names come from the client. Common credential
labels hide a preview, but this is not a general secret detector. **Clear** empties
the list. `endpoint.recordActivity: false` clears it and stops collection. Command
blocks are separate (`terminal.commandBlocks`).

![Client activity showing PowerShell requests from a CLI and an MCP client](images/client-activity.png)

If the UI loses the session host, its last screen is read-only. A persistent banner
shows the live attach command. Clients that cached the old endpoint see
`state: "Disconnected"`, `isConnected: false` and `isRunning: false` until the
old window closes. Input, replies and other control operations return HTTP 503;
MCP reports a tool error. This is a transport failure, not an exit code. Reconnect
before sending anything else; commands are not automatically replayed.

During a live transfer the destination can display a running tab before it owns
input. Check `acceptsInput` as well as `isRunning`; a read-only view refuses
input and agent replies with HTTP 409 until the host grants ownership.

Creation also accepts `alias`, `presentation: "floating"`, `scratch`, `restore`,
`history`, `onExit`, and `process: { "executable", "arguments": [...] }`. `activate`
defaults to false in the control API. A non-activating float cannot replace a currently
focused float; that request is refused before launching a process. Descriptions include
`alias`, `floating`, `detached`, `isFocused`, retention flags, `isOneShot`, and `exitCode`.
Screen reads and waits retain their resolved runtime ID across asynchronous work.

`"endpoint": { "control": false }` turns the control routes off (the integrations keep
working) and removes this run's `endpoint.json`. The switch applies live.

**`overshell mcp`** is a [Model Context Protocol](https://modelcontextprotocol.io)
server over stdio. [Connect your AI](https://moaidhathot.github.io/OverShell/mcp/)
shows how to register and verify the server. For OpenCode V2, use `/reload`
and check `/mcps`. To configure it by hand, merge this into `opencode.jsonc`:

```jsonc
{
  "mcp": { "servers": {
    "overshell": { "type": "local", "command": ["overshell", "mcp"] }
  } }
}
```

This uses the .NET tool on PATH. For a ZIP, replace `"overshell"` in `command`
with the full path, e.g. `"C:\\Tools\\OverShell\\OverShell.exe"`.
The terminal tools: `overshell_list_tabs`, `overshell_read_screen`, `overshell_send`, `overshell_run`,
`overshell_reply`, `overshell_spawn` (harness, cwd, label, prompt), `overshell_wait`,
`overshell_close`, `overshell_set_alias`, `overshell_present`, `overshell_shortcut`,
`overshell_return`, and `overshell_keep`. The [workspace tools](BLOCKS.md#cli-control-api-and-mcp)
discover providers and modes, open previews, run approved project actions, request
selections, update UI and arrange blocks. `overshell_spawn` accepts the creation fields
above, including one-shot processes and scratch retention. The window must be running; a tool called while it is not says so
instead of failing the host. Run `OverShell mcp` from a console by hand and it explains
itself. For optional saved-work tools, see [MCP and saved work](#mcp-and-saved-work).

## 8. Harness integrations

An integration reports activity and, when available, the session ID for
resume. For an ordinary program use [program status](#live-program-status).
An integration running inside a tab can send JSON to its loopback endpoint.
Here is a one-off advisory report from PowerShell:

```powershell
$report = @{
    tab = $env:OVERSHELL_TAB_ID; source = 'build'; state = 'done'
    summary = 'Tests finished'; advisory = $true
}
Invoke-RestMethod -Method Post -Uri "$env:OVERSHELL_ENDPOINT/v1/report" `
    -Headers @{ Authorization = "Bearer $env:OVERSHELL_TOKEN" } `
    -ContentType 'application/json' -Body ($report | ConvertTo-Json)
```

States: `idle`, `working`, `blocked` (also `waiting`, `permission`, `question`), `done`,
`error`, `exited`. Optional: `seq` (stale numbers from the same source are dropped),
`summary`, `harness`, `session: { id, title, resumeCommand }`, `cwd`, and `"advisory": true` for a
one-shot report that should mark the moment without becoming the tab's authority.
`overshell tabs` lists accessible terminals with their current state and explanation.

Use `session.title` for the stable task name and `summary` for changing activity. A
`"metadataOnly": true` report can rename a session or update its directory without
changing its working/idle state or producing a completion notification. An explicit
`session.id: null` clears the current session; `session.title: null` clears its title.

Install only the integrations you use. The agent hooks report inside OverShell;
the optional PowerShell profile hook also announces directories in Windows Terminal.

| Harness | `OverShell integrations install …` | What is written |
|---|---|---|
| OpenCode V2 | `opencode` | `$XDG_CONFIG_HOME/opencode/plugins/overshell-v2/{index,tui}.ts` (or `~/.config/opencode/plugins/`) — a per-client bridge for the selected session's title, directory, state and requests, with permission/question/prompt replies |
| Copilot CLI | `copilot` | `~/.copilot/hooks/overshell.json` (`COPILOT_HOME` honoured) — hooks for session start/end, prompt, stop, permission and elicitation notifications |
| Claude Code | `claude` | hook entries **merged into** `~/.claude/settings.json` (`CLAUDE_CONFIG_DIR` honoured) under a marker; `uninstall` removes only those. A file with comments is refused, not rewritten — `integrations show claude` prints the entries to add by hand |
| Codex CLI | `codex` | a PowerShell script next to `~/.codex/config.toml` (`CODEX_HOME` honoured) and one marked `notify = […]` line among the top-level keys. A `notify` you wrote is never replaced — `integrations show codex` prints ours to combine |
| PowerShell (the shell itself) | `shell` | **Usually unnecessary.** For a custom launch that loads profiles, a marked block in the PowerShell 7 and Windows PowerShell profiles announces directories (OSC 9;9) and adds [command marks](#shell-commands) in OverShell with PSReadLine. `uninstall shell` removes that block. This requires a policy that allows the profile to run. |

`OverShell integrations status` shows what is installed and whether the harness is on
PATH. For OpenCode V2, use `/reload` after installing or updating the bridge. Codex's hook only
fires when a turn completes, so Codex tabs report **advisory**: the turn's end, the
thread id (`codex resume <id>`) and the last message, while OverShell's own detection
keeps saying when it is working or blocked.

Reinstalling the OpenCode integration migrates OverShell's owned V1 `overshell.ts` file
to the V2 entrypoints; user configuration is preserved. The V2 bridge runs in each
interactive client, so two clients in one repository or connected to a shared server
keep independent selected-session identities. It tracks renames and navigation without
waiting for another turn and works with OpenCode's `terminal.title` disabled. Programs
without an interactive bridge, including headless runs, use terminal/detector fallbacks.

For a single visible form field, replies accept the displayed option label or its value.
Multi-select replies accept comma-separated choices or a JSON string array; use JSON
when a choice contains a comma. Boolean fields accept yes/no, true/false, y/n or 1/0.
Forms with multiple visible fields accept a JSON object keyed by field name.

## 9. Notifications

Events: **blocked**, **done**, **error**, **exited**. Each enabled **sink** in
`settings.jsonc` runs for every event its `when` allows: `notActiveTab`,
`windowUnfocused`, `kinds` (list), `harnesses` (list; `shell` for tabs without one),
`quietHours` (`"22:00-07:00"`).

| Sink | Type | What |
|---|---|---|
| `overlay` | `overlay` | an in-window toast over the terminal for background tabs; click focuses the tab |
| `taskbar` | `taskbar` | badge with the count, amber while one is blocked, red on error; flash when unfocused |
| `sound` | `sound` | `asterisk`, `exclamation`, `hand`, `question`, `beep` or a `.wav`, per kind under `sounds` |
| `toast` | `toast` | a Windows toast, no external program; a click opens the tab. Off by default |
| `palantir` | `command` | any executable with templated arguments — the shipped recipe uses [Palantir](https://github.com/MoaidHathot/Palantir). Off by default |

Placeholders for `command` arguments: `{kind}`, `{title}`, `{message}`, `{detail}`,
`{time}`, `{tab.id}`, `{tab.label}`, `{tab.harness}`, `{tab.harnessName}`, `{tab.project}`,
`{tab.cwd}`; `"stdinJson": true` also writes the event as JSON to stdin.

```jsonc
{ "notifications": { "sinks": {
    "palantir": { "enabled": true },                         // Windows toasts through Palantir, click focuses the tab
    "sound":    { "when": { "windowUnfocused": true, "quietHours": "22:00-07:00" } },
    "overlay":  null                                          // remove a sink entirely
} } }
```

The status bar counts `● working`, `▲ needs you`, `✓ done`; clicking it jumps to the tab
that needs you.

### Answering from where you are

**The Inbox** (`Ctrl+Shift+I`, herd mode `i`) shows blocked tabs first, then
unseen results, with the request and a screen preview. `j`/`k` move, **Enter**
visits the tab and **Esc** closes. For a [program status](#live-program-status)
request, visit the terminal to answer. A status report can draw attention but
can't enable replies from the Inbox, toast, API or composer.

For a supported agent permission, **y** / **n** approve or deny from the
Inbox. **Shift+A** asks before approving all eligible requests. Where a text
reply is available, **i** or **Tab** focuses the reply box; **Enter** sends it.

How a reply reaches the agent depends on the tab, and the inbox says which: *through the
integration* when the harness's plugin is connected (OpenCode with the `opencode`
integration installed - the reply goes through OpenCode's own permission API, exact, never
typed into the dialog); *y / n typed into the tab* when the rule file knows the harness's
keys (`"answers": { "approve": "y\r", "deny": "n\r" }` - Copilot CLI, Claude Code, Codex
have them; a user rule file can add its own); *typed* otherwise, for free text.

**Toasts answer too.** A blocked tab's in-window toast has **Allow** and **Deny** when the
tab can be answered; the Windows toast (the `toast` sink) has the same buttons - they open
`overshell://reply/...` URLs signed for this run of OverShell, so a stray link cannot
approve anything.

**Mute** (`tab.mute`, herd mode `m`) silences a tab: its dot and badge still show, a small
glyph marks it, nothing fires for it; it stays muted across a restart. **Watch**
(`tab.watch`, herd mode `w`) takes a regular expression over the tab's screen and
notifies once when a row starts matching - `BUILD SUCCEEDED` in a plain shell, a word in
an agent's output - and again only after the row has gone. **Auto-advance** -
`"extensions": { "triage": { "autoAdvance": true } }` - jumps to the next waiting tab when
the blocked one you are on moves on, so answering the herd is a chain of keystrokes.

### Coming back: the herd log, and what changed

**The herd log** (`herd.log`, herd mode `L`) is everything that happened this run, newest
first: a tab opened or closed, every state change with its reason (*Working -> Blocked:
"Run git push?"*), every call for attention, the start of the run. Enter goes to the tab.
The same is on disk as one JSON line per event in `%LOCALAPPDATA%\OverShell\logs\<stamp>.jsonl`
- one file per run, written as it happens, the newest 30 kept (`"extensions": { "herd.log":
{ "keep": 30 } }`); any text editor or `jq` reads it.

**Changes while you were away** (`tab.changes`, herd mode `D`). When an agent's turn ends
in a tab you are not looking at, OverShell compares `git status` in that tab's repository
with the status from the last time you looked, and the tab's item says *2 changed*. The
command lists those files with what happened to them (modified, added, untracked, deleted,
renamed; *clean* for one that was committed or reverted in between) - Enter opens one.
Switching to the tab clears the mark; the list stays until the agent's next turn starts a
fresh one. Needs `git` on PATH; one `git status` per finished turn, nothing while agents
work. `"extensions": { "git.changes": { "enabled": false } }` turns it off.

## 10. The prompt bar and snippets

**Ctrl+Shift+Enter** toggles the composer. **Compose message…** in Herd opens it
with the current selection. **Ctrl+Shift+B** targets eligible agents in this
workspace. A program waiting for input via OSC 7501 needs a direct answer in
its terminal. It cannot opt into a broadcast with a status report.

![Message composer with All agents selected, When ready enabled and three waiting recipients](images/composer-broadcast.png)

**F2** chooses **Active tab**, **All agents**, **Agents needing you** (blocked),
**This tab’s group** or **Every tab**. A group or Every tab can include ordinary
shells. An address such as `@api`, `@working` or `#backend` overrides the menu.
Click the recipient summary or press **F6** to see each destination, its state and
how the message will be sent. Check that list before broadcasting.

**F3** sets the mode for this composer. **Enter** applies it, **Shift+Enter** inserts
a newline, **Up/Down** recall history at the edges of the message and **Esc** hides
the bar. Hiding the bar keeps local deliveries running in this window.

| Mode | What happens |
|---|---|
| **When ready** (default) | Each idle or finished agent receives its message immediately. Working, blocked, errored and unknown agents wait locally until idle or done. A ready recipient never waits behind a different recipient. Ordinary shells receive input immediately. |
| **Send now** | With the native OpenCode V2 bridge, steer before the next model call, including mid-turn. Otherwise paste and press Enter immediately. A blocked recipient is refused; use Inbox for questions and permissions. |
| **Queue next** | Send to the supported agent's own inbox even during a turn. OpenCode processes queued messages one at a time after its current work. Other targets use the local When ready rule, shown in the preview. |
| **Draft** | Paste in the terminal without sending Enter. Multiline drafts require bracketed paste. Drafts are refused at known questions or permission prompts. |

**Agents needing you** selects recipients; a composer message does not approve
permissions or answer forms. Use **Herd leader → I** to review those requests.

### Message outbox

Choose **Outbox**, press **F4** while composing, or search `prompt.outbox` in
the command palette. Each row represents one recipient. Herd shows a pending
count beside that agent. Select a row and use **F2** to edit, **Ctrl+Enter** to
save changes, or **Delete** outside the editor to cancel. **Esc** leaves the
editor or closes the outbox. Local editing pauses delivery for that row.

![Message outbox with three pending messages and per-recipient controls](images/composer-outbox.png)

* **Waiting** means OverShell still owns the message. The recipient is captured
  when you send. Closing or moving its tab, ending the agent, or changing the
  reported session cancels a local wait. Without an integration, OverShell can
  only observe the terminal and the agent information it detects.
* **Sending…** awaits a bridge receipt. **Queued · OpenCode** means the agent
  inbox accepted the message. Editing a native item cancels it first. A replacement
  is submitted only if removal is confirmed. If the original won the race, the
  edit is not sent a second time.
* **Delivered** means the message was observed in the conversation. **Sent**
  means terminal input was sent without an agent receipt. **Drafted** means no
  Enter was added. These statuses do not imply the task is finished.
* **Needs attention** shows failed and unconfirmed deliveries. Check the original
  conversation before retrying an unconfirmed message. The composer never retries
  uncertain deliveries automatically.

The outbox is in memory for this UI, with up to 128 pending messages and 100
recent completed entries. Local waits end when this UI closes or is replaced.
A message already accepted by OpenCode belongs to its original conversation.
Choose **Setting: Message delivery** or **Setting: Message wait limit** in the
palette, or merge this into `settings.jsonc`:

```jsonc
"prompts": {
  "delivery": "whenReady", // whenReady | sendNow | queueNext | draft
  "waitMinutes": 30        // local queue, 1–1440
}
```

**Native OpenCode queue.** Use an up-to-date OverShell session host and run
`OverShell integrations install opencode` from the matching build. Use `/reload`
in OpenCode V2. The active client needs a selected session and a compatible
inbox API. The recipient preview shows **OpenCode inbox** or **OpenCode steer**
when available. A UI-only upgrade can leave an older host in place; a new host
pool lets you try the new bridge alongside existing processes.

### Attachments and snippets

Use the paperclip button to select files of any type, or paste/drop files, folders,
images and other media into the bar. Attachments appear as removable chips with their
full paths in tooltips. Clipboard-only media is saved in the clipboard files folder.
Plain text paste replaces the current selection in the text box.

Each target receives the prompt plus its quoted attachment paths. Address prefixes
such as `@3` and `#group` apply to attachments too; a prompt can consist entirely of
attachments. Enter waits for a pending paste to finish. An unavailable file, unmatched
address or failed send leaves the draft in place. History recalls the text and files
together, and walking forward out of history restores the draft you were editing.

`snippets.jsonc` holds reusable prompts; each appears on the bar's snippet menu and as a
`Snippet: …` command:

```jsonc
[
  { "name": "Explain", "text": "Explain what you just changed and why.", "description": "Recap" },
  { "name": "Tests",   "text": "Run the tests and fix any failure before reporting back." }
]
```

## 11. Sessions: restore, resume and history

| What happened? | Where to go |
|---|---|
| I closed the wrong tab. | `Ctrl+Shift+Z` reopens it. Repeat to walk back through earlier closes. |
| I need a tab from an earlier run. | Open [History](HISTORY.md) with the workspace leader then `Shift+Z`. |
| The window went away but the processes are running. | Click the logo, then **Reconnect** to the background workspace. |
| I want to note my next steps and come back tomorrow. | [Saved for later](#saved-for-later) keeps a task, notes and optionally output. |
| I need an earlier layout. | [Session autosaves](#cold-restore-and-history) lists periodic snapshots. |
| I want the same starting point on every project. | Save a [workspace recipe](BLOCKS.md#configure) in your configuration. |

Reconnecting to a live workspace keeps processes and shell variables. Recovering
from disk launches fresh processes. An agent's own resume mechanism can reconnect
it to a conversation. A restored screen is a read-only reminder of earlier output.

### Saved for later

![Saved for later with five tasks, a pinned agent conversation and its next steps](images/saved-work.png)

Right-click a tab → **Save for later…** or use `Ctrl+Alt+Shift+S`. The task
title is filled in for you. Add next steps, comma-separated tags or collections
if useful. `Ctrl+Enter` saves. For several tabs, use **Save tabs for later…**
or **Save project for later…** from the command palette (`Ctrl+Shift+P`).
Bulk edits add notes, tags and collections to the selected items.

| After saving | What happens |
|---|---|
| **Close tab** (default) | Verify the saved copy and close through the normal tab-close path. Active work or partial recovery prompts first by default. |
| **Keep open** | Save a bookmark; continue using the same tab. |
| **Run in background** | Move the live processes into a background workspace. They continue to use CPU and memory. Resume brings them back. Requires a 0.10.0 host. |

Closing a shell loses its running jobs, variables and unsaved application state.
OverShell closes the terminal normally; OpenCode manages its own background
service. A saved conversation references the agent's session ID and depends on
the agent retaining that conversation. Use the integration in [§8](#8-harness-integrations)
so the ID is known. Explicit saved work never falls back to the agent's most
recent conversation. If the profile, directory or ID can't be used, review the
details. F2 lets you correct a moved folder; **More → Open folder in a fresh
shell** opens a plain PowerShell terminal without resuming an agent.

**Your library.** Open **Workspace Hub → Saved for later** with `Ctrl+Alt+Shift+L`,
`dnx OverShell -- --saved` or the quick switcher. **Collections** (`Alt+C`, or `Ctrl+Shift+F` in Alt-free mode) lists
your collections, saved searches and filters. Select **All saved** to reset them.
The **Saved** filter (`Alt+7`, or `Ctrl+Shift+7` in Alt-free mode) in **All terminals** shows only *live* saved terminals.
In the library, use
`Ctrl+F` to search, arrows to navigate, Enter to resume, Space on a row to
preview, `F2` to edit, `Ctrl+D` to pin, `Ctrl+G` to group and `F5` to refresh.
Use Ctrl/Shift selection or **Resume results** (`Ctrl+Enter`) for a group.
**More** offers actions to bring tasks here or into a new workspace. Live tabs
move with their processes. Moving the last tab closes its empty source window.

Search using plain text, `#release`, `@opencode`, `project:OverShell`,
`directory:src`, `branch:main`, `workspace:work`, `collection:"Release one"`
and `status:running`, `background`, `open`, `closed`, `pinned`, `resumable`,
`context`, `snapshot`, `attention`, `recent`, `forgotten` or `archived` (use
`status:` on each status). `Ctrl+S` saves the current search as a smart collection.
Recent means saved within seven days; Forgotten means no save or resume for
30 days. From the command palette, type `saved #release @opencode` for matches.
`--resume-saved ID[,ID...]` accepts IDs copied from **More**. One live match is
focused; closed tasks start in a fresh workspace. Use **Saved for later** for mixed groups.

Saved items survive full shutdown in `<state>/saved-work` independently of
session history. Shared windows in one host pool share the library. Isolated
named windows have private libraries. Explicit saves from temporary windows
go to their pool's persistent library. The index and output use Windows
current-user data protection. They're local, not portable backups or protection
from other programs running as you. Output may contain sensitive text: choose
**None**, **Screen**, **Scrollback** (available buffer) or **Selection**. Saving
again with **None** removes the previous saved transcript. Read saved output
without executing it; F3/Shift+F3 navigate matches. The prompt filter recognizes
PowerShell and cmd prompt lines in this text, never imports global command history.

**Archive** keeps a completed item. **Remove** deletes its saved copy and output,
not the conversation or live process. **Close live terminals** stops the selected
terminals but keeps their last saved copies. Nothing expires automatically.

```jsonc
"shelf": {
  "afterSave": "close", // close | open | background
  "confirmPartial": true,
  "output": "screen",   // none | screen | scrollback | selection
  "outputChars": 131072,
  "mcp": "off", "mcpOutput": false, "mcpDestructive": false
}
```

### MCP and saved work

Saved-work tools are opt-in, additional to the existing live controls. Set
**Setting: Saved for later: MCP access** and refresh the client's tool catalog.
These settings also govern the authenticated `/v1/work/` routes. Disabling
`endpoint.control` disables them. The existing input, spawn and live screen
tools remain separate; only connect clients you trust.

| Access | Additional tools (each prefixed `overshell_`) |
|---|---|
| `read` | `list_saved`, `get_saved`, `list_collections` for the selected workspace |
| `write` | `save_for_later`, `update_saved`, `archive_saved` |
| `manage` | `resume_saved`, `list_workspaces`, `get_workspace`, `get_resource_usage`, `open_workspace`, `move_tabs` in the current shared pool. Isolated windows stay scoped to themselves. |
| `mcpOutput: true` + read access | `read_saved_output` (paged, up to 16,000 characters per call) |
| `mcpDestructive: true` + manage | `stop_saved` for a reviewed parked tab, `close_workspace` for an unchanged background workspace and `remove_saved` for an archived entry with its reviewed revision |

Saving via MCP **always leaves the tab open**. Use **Saved work: Copy agent
handoff request** to copy a prompt for your agent. It can pass `tab`, `title`,
`note`, comma-separated `tags` and `collections`, and `handoff` with `summary`,
`completed`, `remaining`, `files`, `validation` and `next`. The window offers
review and explicit close. Handoffs are text you can copy for another agent;
they never execute commands. From outside a terminal, `OverShell mcp --instance
NAME` also supports authorized read-only lookup without an attached UI. A
terminal's inherited control channel never falls back to another library.

### Live instances and upgrades

Run `dnx OverShell` again to return to the preferred or sole workspace. If its window is open, OverShell
brings it forward. If you hid it, the new window connects to the same running
terminals. If it's no longer running, normal session restore applies. To make a
different workspace your destination, select it in **Workspace Hub** and choose
**Appearance → Make default**, or set `instances.defaultInstance` to a name like
`work` or `lab/work` (pool/name).

Choose **Setting: When launching OverShell** in `Ctrl+Shift+P` to change the
shared `instances.onLaunch` setting:

| Value | Plain launch |
|---|---|
| `smart` (default) | Preferred workspace, otherwise the only workspace, a choice when several are live, or Main when none are live. Parked tabs do not force a choice. |
| `main` | Main even when another workspace is preferred |
| `reuse` | Most recently focused workspace in the default pool, or start one |
| `new` | An independent workspace window |
| `ask` | Search live workspaces or open a new window. Escape cancels before any session starts. |

Explicit options win. With DNX, put `--` before them. `--new-instance` opens an
independent workspace; `--new-window` creates a terminal in a separate tear-off
that still belongs to the existing workspace. Names are case-insensitive, 1–64
ASCII letters, digits, hyphens or underscores, starting with a letter or digit.
`OverShell --instances` shows routing names, versions, tab IDs and process IDs.

```powershell
dnx OverShell                                # return to the preferred workspace or Main
dnx OverShell -- --new-instance              # independent workspace window
dnx OverShell -- --reuse                     # focus the most recent, or launch
dnx OverShell -- --instance work             # open, focus or reconnect work
dnx OverShell -- --new-tab --instance work
dnx OverShell -- --new-window --instance work # a new terminal in its own tear-off
dnx OverShell -- --instance dev --isolated   # seed a private settings copy
dnx OverShell -- --dev                       # isolated dev on the development host
dnx OverShell -- --dev --instances           # inspect only; no host created
dnx OverShell -- --temporary --clone-layout work
dnx OverShell -- --disconnect --instance work
dnx OverShell -- --attach work               # reconnect only if still live
dnx OverShell -- --upgrade --instance work
dnx OverShell -- --rollback work             # previous executable for this live instance
dnx OverShell -- --upgrade-all               # replace connected windows in this pool
```

**Closing a window.** By default **X** or `Alt+F4` on a persistent workspace asks:

* **Hide and keep running** (`H`, or Enter initially) disconnects just the window.
  The host, shells, jobs and agents continue. Use the switcher or tray to reconnect.
* **End workspace** (`E`, then Enter) stops all of this workspace's processes.
  Working or waiting agents require an extra confirmation by default.
* **Cancel** (`Esc`) keeps the window and its terminals as they were.

Leave **Remember my choice for this workspace** unchecked to be asked again.
**Workspace: Close behavior for this workspace…** changes the choice; **Workspace:
Reset close behavior** returns to the default. **Setting: When closing a window**
changes `session.onWindowClose` (`ask`, `disconnect` or `terminate`). An existing
explicit value, including `disconnect` in settings written by 0.9.0, still applies.
Choose **Ask every time** to turn the prompt on. Workspace overrides live at
`instances.profiles["pool/name"].onWindowClose`, keyed by address, not display name.
Temporary windows normally terminate. Closing a single tab still ends that process;
closing a tear-off brings its tab back.

The command palette also offers **Workspace: Hide and keep running** and
**Workspace: End workspace…** directly. **Workspace: Restart UI** replaces only the renderer.
`--attach NAME` refuses to start new processes when no session exists, whereas
`--instance NAME` can restore from disk. A transport interruption triggers a bounded
reconnect to exactly the original live generation. Host loss requires a cold launch.

When disconnected, **Retry live connection** only looks for the original live
workspace. **Inspect hosts** opens the Hub's host diagnostics. **Copy attach command**
includes the original generation when known. **Review saved session** displays
saved labels and a timestamp. Copying its separate startup command does not run
it. Starting from disk can launch new shells or resume agents.

#### The quick switcher

Click the OverShell logo or press `Ctrl+Alt+Shift+Space`. Type a workspace name,
terminal label, project or alias. Click a row or use the arrows and Enter to switch
or reconnect. `Ctrl+N` creates an independent window, `Ctrl+H` opens the Hub,
`F5` refreshes and `Esc` dismisses the switcher. Right-click the logo for workspace
and application commands. Hover to see activity, the address, and UI and host versions.
When those versions differ, the arrows beside the logo open a [host restart review](#restart-the-host-and-restore-workspaces).

**End a workspace without opening its window.** Click **End…** beside the
background row or select it and press `Ctrl+Shift+Delete`. You can also use
**Workspace Hub → Background → End workspace…**. Review the pool/name, terminal
count, labels, states and process IDs. **Cancel** has initial focus. Confirming
stops **every terminal in that workspace**, including running jobs, directly
through its session host. It never reconnects the hidden window. If the workspace
was renamed, attached, replaced or its set of tabs changed, refresh and review it
again. For an attached workspace, **Hide instead** keeps its processes running.
For just one saved terminal, see [Saved for later](#saved-for-later).

#### Workspace Hub

![Workspace Hub with terminals grouped by state, a waiting conversation and its workspace controls](images/workspace-hub.png)

`Ctrl+Alt+Shift+D` opens **All terminals**. `Ctrl+Alt+Shift+I` takes you to the
current workspace and `Ctrl+Alt+Shift+L` to **Saved for later** in the same Hub.
Your local **Dashboard** (`Ctrl+Shift+3`) shows cards for this window's tabs.

* **All terminals** searches across live workspaces by workspace name, project,
  label, alias or state. `work:a` addresses a specific workspace; `*:backend`
  searches all of them. Search ranks matches ahead of grouping. Choose **List**,
  **Compact** or **Cards**. Only surfaces already owned by this UI can supply
  read-only previews. Other windows and hidden workspaces show directory details
  without reconnecting. Set `instances.allPools` to `false` to limit terminal
  search, the switcher and Inbox to this pool.
* **Inbox** includes waiting agents, errors and unseen results. **Background**
  counts workspaces running without a window and groups their terminals by
  workspace. Select a terminal for details or right-click for workspace actions.
* **Workspaces** lists individual workspaces with pinned ones first. **Manage**
  opens the selected terminal's workspace here. Back restores the original
  search, filters, selection and scroll position. In **Appearance**, preview a
  name, environment, icon or initials and a palette swatch or `#RRGGBB` color;
  `Ctrl+S` saves. **Advanced** changes the actual address used by commands.
  Renaming retains the state directory. Main, temporary and parked names are reserved.
* **Hosts** reports versions, compatibility, tray status, paths, PIDs, memory,
  queues and uptime. History usage measures the shared text budget, separately
  from resident memory. **Retire host when idle** blocks new workspaces in that
  pool while running terminals finish.

| Where | Keys |
|---|---|
| Hub | `Ctrl+B` sections and workspaces, `Ctrl+F` search, arrows navigate from search, `Tab` / `Shift+Tab` move focus, `F5` refresh, `Esc` goes back or closes at the root. `Alt+Left` also goes back unless Alt-free is on. |
| Terminal lists | `Alt+1`–`5` All / Waiting / Working / Done / Errors, `Alt+6` Background, `Alt+7` live saved terminals. Substitute `Ctrl+Shift` for `Alt` in Alt-free mode. `Ctrl+G` group, `Ctrl+I` toggle details. |
| Selected terminal | `Enter` open or reconnect, `Shift+Enter` float, `Ctrl+M` manage the workspace, `Shift+F10` workspace actions, `Ctrl+Shift+Delete` review ending the whole workspace |
| Local terminal preview | `Space` on a row in All terminals or Inbox toggles the preview, `F6` changes framing |
| Workspace | `Ctrl+1`–`4` Overview / Terminal / Appearance / Advanced. In a narrow window `Esc` returns to the terminal list. |

In `Ctrl+Shift+P` search **Workspace Hub**, **Manage hosts**, **Jump to next
waiting agent globally** or **Show floating terminal from any workspace**.
Existing `instance.*`, `instances.*` and `shelf.*` keybinding IDs still work.

#### Workspace identity

Main uses the logo alone by default. Numbered windows have a small corner badge.
Numbers can be reused after a workspace ends; **Workspace: Copy attach command**
copies the exact live address. A highlighted chevron indicates background work in
this pool on hosts that report it.

**Yellow arrows beside the logo** mean the UI and session host have different
versions. Hover the logo to see both versions and the working and waiting counts.
After a live upgrade, the new UI connects to the original host so your shells and
agents keep running. The arrows can stay until that host finishes its work.

**Setting: Workspace identity style** uses
`instances.identityStyle`:

| Value | Caption |
|---|---|
| `auto` | Integrated badge, custom names when they fit, environment or **TEMP** and a host-version mismatch indicator when space permits |
| `integrated` | Number or initials on the logo (`icon` is an alias) |
| `minimal` | A slim workspace color accent |
| `separate` | Full-size workspace tile beside the logo |
| `name` / `full` | Include the name, or name and environment, when space permits |
| `hidden` | Just the application icon, as with `instances.showIdentity: false`. Click and right-click still work. |

**Try and upgrade.** The incoming executable supplies the UI version. On a plain
launch, `updates.onNewerLaunch` defaults to `ask` if the selected window is running
an older UI. Keep that window, upgrade it or try a separate temporary host. Keep
and try separately dismiss this offer for this version and live generation.
Remember a choice for future versions or use **Setting: When launching a newer
version** (`ask`, `keep`, `upgrade`, `separate`). No metadata download is needed
to compare the incoming and running versions. Explicit CLI requests win. A named
launch reuses an already attached UI, even when DNX selected a newer version.
Use `--upgrade --instance NAME` or, from the new UI, **Upgrade: Replace a workspace
UI with this build…**. The host stages read-only connections, retaining the old
controller until every new terminal surface is ready. An incompatible or failed
handoff leaves the previous controller in place. The same command from a compatible
older build can switch the UI back.

**Coming from 0.8.0 or earlier?** Those windows own their terminals directly.
`--upgrade` needs an existing session host (introduced in 0.9.0), even when you
run it from inside the old window. Keep the old window open and use
`dnx OverShell -- --new-instance` to start new work alongside it. When you're
finished with its live processes, use **Save session now** in the old window,
close it normally, then use `dnx OverShell -- --instance main` for normal session
restore. That starts new processes; it cannot transfer running jobs or variables.

UI upgrade previews show current and target versions, affected workspaces and
capabilities reported by the live host. **Unverified** means the host predates
that reporting. A UI upgrade cannot install new host features. A longer handoff
shows actual terminal readiness and offers cancellation before ownership changes.

**Which terminal engine gets updated?** The UI loads the embedded Windows Terminal
WPF control (parser, text buffer and renderer). The session host runs Microsoft's
ConPTY binaries (`conpty.dll` and `OpenConsole.exe`). Updating the UI replaces the
control, while a [host restart](#restart-the-host-and-restore-workspaces) starts
new processes with the new ConPTY build. Updating the separate Windows Terminal
application doesn't replace either bundled component.

`--upgrade-all` waits for the results of all attached windows. Each window commits
independently; a failure in one does not undo another's successful replacement.
`--rollback NAME` checks that the previous executable took ownership of that same
live instance. If either command reports a failure, inspect `--instances` for the
current UI version and PID of each workspace.

**Upgrade: Check for updates and release notes** reads NuGet metadata on demand.
Choose a version to see its notes, try a temporary host, apply the version or pin
it for **Upgrade: Apply pinned version**. To use a local feed, set `updates.localFeed`
to the feed root (for example, `"C:\\nuget\\local-feed"`). The picker reads both
flat release directories and NuGet's `overshell/<version>/` folders. Set
`updates.prerelease` to `true` for preview packages. An update pin doesn't
override versions chosen externally by DNX.
The previous UI executable must still exist for rollback. Batch upgrades commit
individually, so one failing window doesn't stop the others from running.

#### Restart the host and restore workspaces

**Use OverShell 0.13.0 or newer for these commands.** A host owns the processes
for every workspace in its pool. Choose which kind of update you need:

| Goal | Command | What happens to a running terminal? |
|---|---|---|
| Update Main's window | `--upgrade --instance main` | Same PID, variables, jobs and conversation. |
| Update all attached windows | `--upgrade-all` | Same host and terminals. Hidden workspaces stay hidden. |
| Update the session host too | `--upgrade-host` | Review the entire pool, save, restart and reopen with **new processes**. |

From a PowerShell window outside that pool, run the **target build**. The default
pool is selected unless you add `--host NAME`. A pool can have several windows,
so `--instance` is deliberately unavailable here.

```powershell
dotnet dnx OverShell@0.18.0 -- --instances                  # check the UI and host versions
dotnet dnx OverShell@0.18.0 -- --upgrade-host --preview     # read-only check; no dialog
dotnet dnx OverShell@0.18.0 -- --upgrade-host               # review an immediate restart
dotnet dnx OverShell@0.18.0 -- --upgrade-host --when-idle   # review a scheduled restart
dotnet dnx OverShell@0.18.0 -- --upgrade-host --host lab --preview
```

With a downloaded build, replace `dotnet dnx OverShell@0.18.0 --` with
`.\OverShell.exe`. If all you need is the new UI, Lua or tab placement, use
`--upgrade --instance main` or `--upgrade-all` and leave the host running.

The preview returns `0` when an immediate restart can be reviewed, `1` for work
or issues to resolve, and `2` if the host cannot be inspected. Read the messages:
an immediate restart can require a manual check even when scheduling is unavailable.

1. **Review the pool.** Click the version arrows, right-click the logo and choose
   **Restart host and restore…**, or use `Ctrl+Shift+P` → **Upgrade: Restart session
   host and restore workspaces…** (`updates.host`). These use the UI's build.
   **Upgrade: Check for updates and release notes** can open the same review from a
   selected package that includes the command. Opening the review starts no restart.
2. **Save your work.** Check every open and background workspace. Finish jobs, save
   edits, clear drafts and finish or cancel pending deliveries in the outbox. A restart
   loses shell variables, running jobs, unsent input, terminal scrollback and temporary
   shortcuts. Press `F5` to refresh. Use **Cancel** or `Esc` to leave.
3. **Choose when.** **Restart and restore…** asks for confirmation. **Wait for agents
   and shells to be idle** changes it to **Schedule restart…**. Confirm, leave the
   review open and watch the three consecutive idle checks. `Esc` cancels until the
   restart begins. Work starting again resets the count. A changed workspace, terminal,
   directory, conversation or launch rule requires a new review.
4. **Check the result.** After saving recovery copies in [History](HISTORY.md),
   OverShell starts the selected host, reopens tabs, restores supported layouts and
   returns previously hidden workspaces to the background. Each resumed integration
   must report the intended conversation ID. A saved ID alone doesn't count.

![Host restart review with an open workspace and a background workspace](images/host-upgrade-review.png)

**When waiting is unavailable.** Automatic waiting needs activity and outbox
reports. A shell with no prompt marks, or a 0.12.4 or 0.12.5 source host without
those reports, requires you to check the shell and outbox yourself before confirming
an immediate restart. PowerShell's built-in prompt integration in 0.13.0 reports
when the prompt returns, including after quiet commands with no child process.
No detector can see every in-memory job or draft inside another program.

![Scheduled restart in its first idle check, with distinct conversations in Main and docs](images/host-upgrade-waiting.png)

**If a tab needs attention.** `session.restore` must be on. For an agent, enable
`session.resumeAgents`, check the integration in `Ctrl+Shift+E` and make sure its
rule resumes a specific `{sessionId}`. Even with `resumeWithoutId`, a host restart
never guesses the latest conversation. Duplicate IDs for the same harness, missing
profiles or directories, non-interactive commands, temporary workspaces, scratch,
one-shot and controlled terminals can block the pool. Keep scratch tabs you need,
collect parked terminals from **Saved for later**, and run **Save session now**.
If a background job or helper is still running, use the live UI upgrade instead.

![Result showing both conversations verified and docs returned to the background](images/host-upgrade-result.png)

**If the restart stops.** Check `--instances` in the same pool before retrying.
During preparation OverShell tries to reattach any original windows it disconnected.
Use `--attach NAME` for a surviving workspace. Once a process has ended, UI rollback
can't bring it back. Check any new tabs first; then use **Workspace Hub → History**
to reopen only missing work from the recovery copy. An unconfirmed launch is never
automatically repeated. [How recovery is checked](HOST-RELIABILITY.md#full-host-replacement).

**Source versions:** the restart review requires a compatible host from 0.12.4 or
later. Check the **host** version in Help → About. For an earlier version, save your
work and sessions, end each workspace when ready and launch the new build normally.
**Hide and keep running** preserves the old host; `--fresh` skips session restore.

#### Move live work

**Move work.** In `Ctrl+Shift+P` choose **Workspace: Move tabs to workspace…**.
The current tab starts checked. Use arrows and Space to toggle rows, `Ctrl+F`
to filter, and `Ctrl+A` in the list to select or clear the visible rows. Filtering
keeps checked tabs even when they're hidden. Press Enter to choose a destination.

* **New workspace window** (`Ctrl+N` in the destination picker) or **New named
  workspace…** starts with only the selected live tabs. No default terminal is
  created. A new name must have no existing workspace or saved state.
* Pick an existing workspace in the same pool to add the tabs to it. A hidden
  destination reconnects first. A 0.9.0 host supports existing destinations only:
  open a window first or use a new host pool for direct moves to new windows.
* For a single tab, use its right-click menu or **Workspace: Move tab to workspace…**.
  **Move project** selects tabs at the same Git root or working directory outside Git.
  **Merge** moves the entire workspace. The source window closes when empty.

These commands transfer live processes, including their aliases, runtime shortcuts
and unanswered agent requests. Duplicate aliases or shortcut conflicts cancel the batch.
For longer moves or upgrades, the receiving window shows the ready count and
**Cancel transfer** until it requests ownership. The original window retains
input during staging. CLI moves wait for the result and report a rejected move;
with an older host or source UI, the launcher warns when it can only confirm
delivery of the request. CLI moves between two attached windows:

```powershell
OverShell --instances
OverShell --instance work --move-tab 0123abcd --to dev
OverShell --instance work --move-project 0123abcd --to dev
OverShell --instance work --merge-into dev
```

**Storage and isolation.** Named state goes under `instances/id-NAME` in the state
root. Settings are shared by default. `--isolated` seeds a private copy on first
use; `--temporary` allocates a new private copy and discards its files on normal
close. These are not Windows sandboxes. `--clone-layout NAME` opens fresh PowerShell
shells with the source labels, groups and directories, without executing the
source commands or resuming its agents. Main owns the global hotkey and jump list.

**Host lifetime.** The first UI starts a background `OverShell.exe --session-host`.
Compatible builds share it; it exits after the last workspace ends. For a separate
host build use `--host lab` consistently, including with `--instances`. This pool
has independent state under `hosts/pool-lab`. Moving running processes across pools
is unsupported. Host loss or a reboot still needs session restore; a UI upgrade
does not hot-patch the running host. Help → About reports both versions.

The host retains up to 8 MiB of terminal text per tab, sharing a 128 MiB history
budget by default. These settings limit journal text, not total process memory.
Optional encrypted compressed disk overflow is local to a running terminal and
never used to send commands or replay historical questions. Disk overflow is off
for temporary instances. Replaying this stream rebuilds the terminal's visible
content and scrollback within that bound.

**Missing rows after a live upgrade?** Full-screen apps often update just the
parts that change. The original frame can fall out of history, leaving a title,
sidebar or prompt missing on reconnect. After it owns the terminal, OverShell
asks affected full-screen apps to redraw by briefly changing the height by one
row. This also works in background tabs. To request another repaint, focus the
tab and choose **Terminal: Redraw screen** in `Ctrl+Shift+P`. This sends no
keystrokes and leaves the font size alone. The application decides how to
respond; a redraw cannot recover scrollback that has already expired.

Agent reporting, command polling and stream/process tracking
continue in the host. Screen-based heuristics and interactive control require
an attached UI. Opt in to `notifications.backgroundToast` for native notifications
while disconnected (respects mute and `notifications.sinks.toast.when`).
**Setting: Session host tray icon** (`notifications.trayIcon`) defaults to on for
new hosts unless the shared configuration explicitly disables it. Windows can
place the icon under the notification area's hidden-icons arrow. Left-click to
focus a waiting tab or reconnect. Right-click for a per-pool menu: show a window,
disconnect it, reconnect a background workspace, or end one after confirmation.
An isolated UI asks before editing this shared setting. **Workspace Hub → Hosts**
shows the host's reported tray status. The menu runs inside the
host, so a UI-only upgrade cannot add it to an earlier host. Native toast activation requires the
`overshell://` handler. Each host watches the shared `settings.jsonc` for history,
checkpoint and notification changes, even when every window is disconnected or
uses isolated preferences. A failed live edit leaves the previous policy active.

```jsonc
{
  "sessionHost": {
    "memoryMiB": 128, "historyMiB": 8, "diskMiB": 0,
    "checkpointSeconds": 5, "heartbeatSeconds": 5,
    "reconnect": true, "reconnectSeconds": 30
  },
  "instances": {
    "onLaunch": "smart", "showIdentity": true, "identityStyle": "auto",
    "defaultInstance": null, "developmentHost": "development", "developmentName": "dev",
    "refreshMs": 2000, "allPools": true, "globalAddresses": true,
    "profiles": { "default/work": { "displayName": "Workbench", "environment": "DEV", "pinned": true, "color": "#76B5FA", "icon": "W", "onWindowClose": "disconnect" } }
  },
  "updates": { "localFeed": null, "prerelease": false, "preferredVersion": null },
  "notifications": { "backgroundToast": false, "trayIcon": true }
}
```

The host's `host-checkpoint.json` and its backup supplement the UI's `session.json`.
They track changes during disconnect, including pending requests. Recovered
questions are informational until an integration supplies a live request. See
[the architecture](LIVE-SESSIONS.md) and [reliability evidence](HOST-RELIABILITY.md).

### Recover a window that stops drawing

If the selected tab and the visible terminal disagree, **pause typing**. Starting
with 0.12.5, tab-number badges use a Windows system font. If a font file disappears
while WPF is measuring text, OverShell switches the interface to system fonts
and tries the layout again. Your terminal profile keeps its own font.

If layout or rendering fails three times within five seconds, OverShell disconnects
the affected window, even when its normal close action is **End workspace**.
The **Reconnect workspace** prompt runs after the damaged window closes. Choose
**Yes** to reconnect to the same live workspace in a safe UI, or **No** to leave
it in the background. UI-only drafts may be lost. Shell processes and running
agents stay with the session host.

To do this manually, run the 0.12.5 or newer executable from a separate PowerShell window:

```powershell
.\OverShell.exe --instances                          # check the current owner
.\OverShell.exe --upgrade --instance main --safe-ui  # replace a broken, attached UI
.\OverShell.exe --attach main --safe-ui              # reconnect a hidden workspace
```

Choose the command that matches the current owner. Add `--host NAME` for a named
pool. Safe UI uses system fonts, skips the skin and renders WPF in software for this
window. It does not edit settings or restart the host. Use **Workspace: Restart UI**
to return to normal rendering once the issue is resolved.

### Measuring responsiveness

If the command palette or Workspace Hub pauses when opening, try **Setting:
WPF rendering** in `Ctrl+Shift+P`. The `window.wpfRendering` choices apply live:

* `adaptive` (default) starts with WPF's normal preference. If three of the last
  four palette, picker or Workspace Hub `Show()` calls each take at least
  100 ms within one minute, the UI switches to software rendering for the rest
  of this run. This decision doesn't require enabling performance recording.
* `system` always leaves the rendering choice to WPF.
* `software` requests software rendering immediately. This can reduce synchronization
  delays on some graphics stacks, but may use more CPU, especially at high DPI.

**Help: About OverShell** shows the configured policy and current WPF preference.
This affects WPF in the current UI process. The native terminal renderer has its
own settings. To reset adaptive mode without restarting, select `system` then
`adaptive`. The choice applies independently in each UI.

In the command palette choose **Setting: Interaction timings** to opt in. Use
**Performance: Export interaction timings** for a rolling numeric snapshot, or
**Performance: Reset interaction timings** to start a fresh measurement window.
The output `interaction-timings.json` is in the instance state directory and
contains timing statistics only. Set `performance.windowSize` (512 by default),
`performance.stallMs` (100) or individual targets in `performance.budgetsMs`.
See [the stability review](STABILITY-REVIEW.md) for interpretation and the
isolated benchmark and mixed-workload scripts.

### Cold restore and history

OverShell keeps `session.json` in the state root current while it runs — every two
seconds, whenever something changed: the open tabs (profile, directory, label, group),
the active tab, the view and layout overrides, where the main window and every tear-off
sit, and for each tab whose agent is running its harness, session id and resume command.
Closing the window writes it one last time with how the run ended.

**After a cold restart**, eligible tabs start new processes in their saved
directories. OverShell restores the active tab, layout, windows and tear-offs
on the monitors you still have. Running jobs and shell variables need a
[live reconnect](#live-instances-and-upgrades). Window-local command blocks,
client activity and run receipts don't come back from disk.

**After a crash or a power cut** the same happens, and the status bar says *Restored N
tabs from an interrupted session (saved HH:mm)* — the file never got its closing note, so
OverShell knows. After a Windows sign-out or restart it says that instead. Start with
`OverShell --fresh` to skip the restore once; the session is not lost, it is in the
history below. Each restored tab shows **what was on its screen** when the run was cut
off — by default up to 200 lines of text, dimmed above a rule. **Recovery output rows**
(`session.recoveryRows`) accepts 1–2,000 lines, capped at 65,536 characters per tab.
The running UI saves changed output about every five seconds with Windows current-user
data protection. `session.showPreviousScreen` controls when to display it: `interrupted`,
`always` or `never`. `never` also stops new captures. If two runs in a row end interrupted within a minute, the
restore is **held** — the tabs stay in the history, the status bar says so — rather than
reopening whatever keeps bringing the window down.

**After a restart Windows forces** — an update installed by policy, say — it is the same.
Windows ends every shell first, before it asks OverShell to close or without asking at all;
a tab whose program Windows ended (exit code `0x40010004`, or any exit while Windows signs
out) is saved as it was just before — directory, label, agent and session id — so it comes
back and its agent can resume when supported. A shell you ended yourself (`exit`)
still does not come back.

**Closing a persistent window** normally offers **Hide and keep running**,
**End workspace** or **Cancel**, with a second confirmation before ending busy terminals. Windows
sign-out does not ask. `session.confirmCloseWithAgents: false` disables the extra
workspace safeguard; it doesn't disable `session.onWindowClose: "ask"`.

For a single terminal, **Ctrl+Shift+W** and the close button check for a running
command, a waiting program, pending input or an unseen outcome. **Keep open**
has keyboard focus. **End terminal** stops that process. Set
`session.confirmCloseBusyTabs` to `false` to skip this check. With the check on,
MCP close requests for these terminals are refused; review them in the window.

![Keep open is the default when a program is waiting for approval](images/close-busy.png)

**Program resume.** On a cold start, a cooperating local program can offer to
reopen in its pane via [OSC 7577](https://www.superlogical.com/rex/docs/build/program-resume).
Check the executable, working folder and each argument. **Start fresh** (Enter
or Esc) opens the usual profile. **Run once** starts the reviewed executable
directly with those arguments. This starts a new process; its application owns
the saved state. A live reconnect needs no review and keeps the original process.

![The program review shows the resolved executable, directory and separate arguments. Start fresh has focus.](images/program-review.png)

* Requires a new restorable terminal on a 0.16 or newer host. Temporary workspaces,
  scratch and one-shot launches, controlled tabs and elevated hosts are excluded.
  Set `session.programResume` to `false` to turn it off. `session.resumeAgents`
  also applies when restoring a recognized agent.
* The host checks a fresh per-terminal proof, time and process owner. Windows
  protects the single-use proposal for your account. An application in the terminal can
  still request a command: read the arguments before accepting. Only local `.exe`
  targets are supported; shell aliases, batch files and remote paths don't qualify.
* Closing a tab deliberately discards its proposal. A declined or unavailable
  proposal doesn't fall back to the last conversation. Automatic host replacement
  requires you to finish programs that need this review first.

**Agent session resume** is a separate path for eligible tabs without a
program proposal. With `session.resumeAgents` enabled, OverShell tries:

- by **session id** when one is known — `opencode --session <id>`, `copilot --resume=<id>`,
  `claude --resume <id>`, `codex resume <id>` — from the integration's report;
- else, when `resumeWithoutId` is on (default), by the tool's own **most recent session**
  form — `opencode --continue`, `copilot --continue`, `claude --continue`,
  `codex resume --last`. "Most recent" is the tool's notion, usually machine-wide, so
  OverShell uses it for at most one tab per harness per restore (the one you were
  looking at); the others of that harness come back with their directory only.

*How* depends on the profile: a shell profile gets the command typed once the shell has
shown its prompt and gone quiet; a profile whose program *is* the agent (`opencode.exe`
as the command line) is relaunched with the resume arguments appended; a profile that
wraps the agent in a shell command (`pwsh -NoExit -Command opencode`) gets neither — only
its directory, because neither way is safe. `tab.resume` types the known command again
any time; `session.save` writes the file now. Install the harness's integration
([8](#8-harness-integrations)) to report the selected session id: OpenCode's V2 bridge
tracks it after resuming or navigating to another existing session too.

**History.** Press `Ctrl+Shift+Z` repeatedly to reopen eligible tabs and panels,
newest first. Terminal closures remember the profile, directory, label, group,
tab position and available agent resume information. A terminal gets a new process.

**Workspace Hub → History** (`session.history`, workspace leader then `Shift+Z`)
combines closed tabs, earlier windows and autosaves in a searchable timeline.
Select a window to see its tabs. Check the ones you want, even across different
windows, and press **Reopen**. **Skip open tabs** is on by default. A complete
window can also reopen as an independent workspace. [History walkthrough, retention
and shortcuts](HISTORY.md).

![Two checked terminals from a four-tab window, ready to reopen](images/history-choose-tabs.png)

**Autosaves.** Every ten minutes while the window runs, when the tabs changed since the
last one, a copy of the session is kept under `sessions\autosaves\` in the state root —
like a game's autosaves, for a session lost to anything at all. `session.autosaves`
(palette, the jump list or `overshell://autosaves`) lists
them newest first — *Autosave Mon 16:00 · this run* — with each one's tabs in the preview,
● where an agent was running. Enter opens all its tabs next to yours, agents resumed;
Shift+Enter chooses: *Open the 2 tabs not open now*, *Open all 8 tabs*, or one tab.
Kept: every autosave of the last hour, one an hour for a day, one a day for a week. When a
start finds nothing to restore although the last run did not end by your hand, the status
bar names the autosave that has its tabs. `"session": { "autosaveMinutes": 10,
"autosaveDays": 7 }` set the interval (`0` turns autosaves off) and how long they stay;
`overshell://autosaves/<file name>` opens one from outside. For a set of tabs to keep by
name, save a workspace.

**Workspaces.** A workspace is a named set of tabs — profile, directory, label, group —
kept as `workspaces\<name>.jsonc` in the configuration root, so it syncs with your
dotfiles. `workspace.save` (palette) writes the open tabs under a name you give; each file
is a `Workspace: <name>` command that opens its tabs next to the current one (`command`
is typed once the shell is at its prompt; `view` switches the view; `detached` opens the
tab in a tear-off); the files reload live. `overshell://workspace/<name>` opens one from outside (§12).

```jsonc
{
  "name": "Blog", "description": "The site and an agent on it", "view": "herd",
  "tabs": [
    { "profile": "PowerShell", "cwd": "D:\\src\\blog", "label": "site", "command": "npm run dev" },
    { "profile": "PowerShell", "cwd": "D:\\src\\blog", "label": "agent", "group": "blog", "command": "opencode" },
    { "profile": "PowerShell", "cwd": "%USERPROFILE%", "detached": true }
  ]
}
```

**The taskbar jump list** (right-click the OverShell button) has *New tab*, *Reopen closed
tab*, *Session history* and *Session autosaves*, the five most recent sessions, and your
workspaces.

**Restart with Windows.** With `"session": { "restartWithWindows": true }` OverShell asks
Windows to start it again after a restart or sign-out, when the Windows setting
*Automatically save my restartable apps and restart them when I sign back in* is on.
Never after a crash. Off by default.

`"session": { "restore": false }`, `"resumeAgents": false`, `"resumeWithoutId": false`
or `"restoreWindows": false` turn each part off.

## 12. `overshell://` and toast clicks

At start OverShell registers `overshell://` for your user (HKCU, no elevation; `"protocol":
{ "register": false }` to opt out, `OverShell protocol status|register|unregister` by
hand). The session host routes tab-specific URLs to the owning instance, including
after a move. Other URLs target the most recently active instance. So:

- `overshell://focus/<tabId>` brings the running window up on that tab — this is what the
  Palantir recipe's `--launch` and the native `toast` sink put on their toasts;
- `overshell://float/<tabId>` opens that tab interactively floating;
- `overshell://view/<terminal|herd|dashboard|zen>` switches views;
- `overshell://new?profile=<id or name>&cwd=<path>` opens a tab;
- `overshell://workspace/<name>` opens a workspace, `overshell://reopen` the latest eligible closure,
  `overshell://history` the History page and `overshell://history/<archive>` a whole
  archived session, `overshell://autosaves` and `overshell://autosaves/<autosave>` the same
  for the autosaves — the jump list uses these (§11).

## 13. Appearance: styles, palettes and skins

The look has four parts, all in `settings.jsonc` and all applied live: the **style** (shapes and
sizes), the **palette** (colours), the **density**, and an optional **skin** over everything.
They stack in that order (style, density, palette with its accent, then the skin), so a skin
still has the last word. The defaults:

```jsonc
"style": "modern",                                    // modern | classic
"palette": { "dark": "rose", "light": "porcelain" },  // a pair "theme" picks from, or one name
"theme": "system",                                    // system (follow Windows) | dark | light
"accent": "palette",                                  // palette | system | "#RRGGBB"
"terminalColors": "profile",                          // profile | palette
"density": "comfortable",                             // comfortable | compact | adaptive
"contextBar": { "visible": true, "placement": "bottom" },   // bottom | top
"skin": null
```

The commands are under **Appearance** in the palette, and each setting is also in the settings
picker (**Setting: Style**, **Setting: Palette in dark mode**, …).

### Styles

**modern** (the default) has rounded tabs with each tab's key hint as a keycap under its state
dot. The active tab joins the terminal below it: it is filled with the terminal's own background
(at the body's opacity) and curves into it with concave corners. The caption shows the logo and
a compact view switch with the count of tabs needing you on Herd. The Herd sidebar has
small-capital project groups and a *Compose message…* box that opens the prompt bar. With a
translucent body, the side panels are glass. Caption 48, tabs 40 (the active one 44), status bar 28.

**classic** is the tab strip, sidebar and sizes as they were before styles: caption 44, tabs
40, status bar 26. With `"palette": { "dark": "classic", "light": "classic-light" }`,
`"accent": "system"` and `"contextBar": { "visible": false }`, the window looks exactly as it
did.

Commands: **Style: Modern**, **Style: Classic**, **Style: Switch between modern and classic**.

### Palettes

| Palette | Kind | |
|---|---|---|
| `rose` | dark | Warm aubergine, Rosé Pine-inspired: rose accent, lavender for work in progress. The dark default |
| `indigo-dusk` | dark | Deep indigo-navy with a periwinkle accent |
| `graphite` | dark | Monochrome charcoal: only an agent's state adds colour |
| `frost` | dark | Calm Nord-inspired slate with a frost-cyan accent; lower contrast |
| `porcelain` | light | Warm paper-white with a cobalt accent. The light default |
| `mocha` | dark | Soft pastels on deep blue-grey, Catppuccin-inspired: mauve accent |
| `evergreen` | dark | Green-grey forest shades with a moss accent, Everforest-inspired |
| `ember` | dark | Warm charcoal with an ember-orange accent, Gruvbox-inspired |
| `solstice` | light | Sunlit parchment with a deep teal accent, Solarized-inspired |
| `sakura` | light | Cherry-blossom white with a raspberry accent and plum ink |
| `classic` | dark | The colours before palettes: cool greys, blue accent |
| `classic-light` | light | The light colours before palettes |

In every palette amber means *needs you* and green means *done*. Where a palette's accent is
orange or green, work in progress takes another colour, so the two never blur. Every built-in
is checked for contrast: text at 7:1 and, the classic pair aside (they keep the earlier colours
exactly), the states at 3:1 on the chrome.

`"palette"` is one name for both modes (`"palette": "graphite"`) or a pair that `"theme"`
picks from; `system` follows Windows' *Choose your mode*, live. The palette's own kind decides
the window frame and the backdrop's tint, so a light palette chosen as the dark side shows light.

**Palette: Choose…** lists every palette and previews each on the whole window as you move.
Enter keeps it: it is written to `settings.jsonc` as the side of the pair on screen, or as the
one name if that is how the file has it. Esc or clicking away goes back. **Palette: Next** and
**Palette: Previous** step through them, and each palette is a command of its own
(**Palette: Mocha**). `OverShell palettes list` shows them all and which one is showing.

`"accent"`: `palette` (the default) is the palette's own; `system` is the Windows accent colour,
in the variant that reads on the palette; or any `"#RRGGBB"`. An accent from settings replaces
the accent and the colours that are the accent in another form (text on it, the colour of work
in progress); the rest of the palette stays.

### Your own palettes

Palettes of yours go in `palettes\` beside `settings.jsonc` (`OverShell palettes path`), one
`.jsonc` each; the file name is the palette's id. They are read while OverShell runs: a new file
becomes a palette and a command at once, and saving one repaints the window. There is no restart
and no rebuild. Three ways to start one:

- **Palette: Customize current…** writes `palettes\<current>.jsonc` and opens it. It is the
  current palette's replacement, every colour listed at its value and commented out. Uncomment
  a line, change it, save.
- `OverShell palettes new "My Rose" --from rose` writes `palettes\my-rose.jsonc`, a palette
  of its own starting from Rosé, laid out the same way.
- By hand. Three colours make a whole palette; everything else is derived from them:

  ```jsonc
  // palettes\dusk.jsonc
  { "colors": { "background": "#1B1D2A", "foreground": "#E6E6F0", "accent": "#FF9E64" } }
  ```

A palette file in full:

```jsonc
{
  "extends": "rose",           // start from another palette, built in or yours; optional
  "name": "My Rose",           // shown in the pickers; default: from the file name
  "description": "Rosé, bluer",
  "kind": "dark",              // dark | light; default: decided by the background
  "colors": {
    "surface": { "base": "#191724", "chrome": "#1F1D2E" },  // nested...
    "accent.base": "#9CCFD8",                               // ...or dotted, alike
    "segment.selected": "accent.base@20%",                  // another colour, at an opacity
    "surface.raised": null                                  // back to the derived colour
  },
  "tabAccents": ["#EBBCBA", "#C4A7E7", "#9CCFD8"],          // the profiles' dots; fewer than 8 repeat
  "terminal": { "background": "#191724", "foreground": "#E0DEF4", "red": "#EB6F92" }
}
```

- Colours are `#RRGGBB` or `#AARRGGBB`, alpha **first** as in XAML (not CSS's `#RRGGBBAA`).
- `background`, `foreground` (or `text`) and `accent` are short for `surface.base`,
  `text.primary` and `accent.base`.
- What a file leaves out is derived from the background, the text and the accent, in the
  classic palette's proportions, so a palette stays whole when OverShell grows a colour.
- A file named like a built-in replaces it wherever that name is used. `"extends"` with its own
  name starts from the original: `palettes\frost.jsonc` with
  `{ "extends": "frost", "colors": { "accent": "#FF8FAB" } }` is Frost with a pink accent.
- `"terminal"` is a Windows Terminal colour scheme (`background`, `foreground`, `cursorColor`,
  `selectionBackground`, `black` … `brightWhite`; `magenta` works for `purple`) or the name of
  a scheme you have installed: `"terminal": "One Half Dark"`. Without it, the terminal's colours
  come from the palette: red is its error colour, green done, yellow blocked, blue the accent.
- Mistakes are reported, never fatal: an unknown colour name (with a suggestion), a value that
  is not a colour, references in a loop, a file that does not parse. They show in the status bar
  when the file is saved and in `OverShell palettes list`. The rest of the file still applies, a
  file that does not parse is left out, and a palette name in settings that does not exist falls
  back to Rosé or Porcelain, with the reason in the status bar.

The colours a palette sets (the same keys a skin overrides, written `Surface.Base` there):

| Colour | Paints |
|---|---|
| `surface.base` | the window behind everything; the backdrop's tint when it is off |
| `surface.chrome` | caption bar, side panels and status bar without a backdrop |
| `surface.chromeTranslucent`, `surface.statusTranslucent` | the same over the acrylic or mica backdrop |
| `surface.raised` | selected rows, cards, menus and pickers |
| `surface.hover`, `surface.pressed` | under the pointer; a pressed button |
| `surface.selected`, `surface.selectedInactive`, `surface.danger` | active and inactive list selection, destructive actions |
| `border.focus`, `border.selected` | keyboard focus rings and selection markers |
| `text.support`, `text.danger` | secondary row content and destructive action labels |
| `surface.border` | hairlines between regions |
| `text.primary`, `text.secondary`, `text.disabled` | labels; secondary labels and idle icons; quiet text (details, ages) |
| `accent.base`, `accent.muted`, `accent.onAccent` | selection, the active tab's line, focus; a pressed accent; text on the accent |
| `danger.base` | the close button under the pointer |
| `state.working`, `state.blocked`, `state.done`, `state.error`, `state.idle`, `state.exited` | an agent's state |
| `state.disconnected`, `state.reconnecting`, `state.transferring`, `state.success`, `state.warning` | session and operation feedback |
| `scroll.thumb`, `scroll.thumbHover`, `scroll.thumbActive` | the terminal's scroll bar |
| `keycap.background`, `keycap.border`, `keycap.text` | the boxes around tab hints and key names |
| `segment.background`, `segment.border`, `segment.selected`, `segment.selectedText` | the view switch |
| `attention.text` | the count on the Herd button, drawn on the state colour |

### Terminal colours

`"terminalColors": "profile"` (the default) keeps each terminal in its profile's Windows Terminal
colour scheme. `"palette"` paints every terminal with the palette's scheme, live, so the window
is one colour system; switching back gives each terminal its own scheme again. The active tab
and the margin around the terminal follow whichever scheme is in force. Command: **Terminal
colours: Switch between the palette's and each profile's**.

### The context bar

The active tab at a glance: its state, its name, then project, branch, agent and the time since
it last moved. `"placement": "bottom"` (the default) puts it at the start of the status bar and
moves the profile to the right; `"top"` makes it a slim bar above the terminal in the
terminal's own colours (not over the dashboard, which has no single terminal);
`"visible": false` hides it. Commands: **Context bar: Show or hide**, **Context bar: Move
between the status bar and the top**.

### Density

`"density": "compact"` shortens the caption (42), the tabs (34) and the status bar (24) and
tightens the sidebar's rows, with either style. Command: **Density: Switch between comfortable
and compact**.

Press `Ctrl+Shift+P`, type `density adaptive` and select **Density: Adaptive**.
**Setting: Density** → **adaptive** also works. This retains the comfortable heights
and simplifies crowded horizontal tabs. The label, state, hint and close action
stay available; the second line and optional icons return when space allows.
Chrome uses Windows system color pairs in high contrast. Working arcs stop moving
when you minimize the window or scroll them out of sight. They resume when visible,
even if the agent hasn't sent another update. To keep the arcs still, turn off
**Animation effects** under **Settings → Accessibility → Visual effects** in Windows 11.

### Skins

`"skin": "mine"` loads `skins\mine.xaml`, a WPF `ResourceDictionary` over all of the above, for
what a palette cannot say. Colours (any key from the table above, written `Surface.Chrome`,
`Accent.Base`, `State.Blocked`, …, and `TabAccent.0` to `TabAccent.7`) update live when you
save it; fonts (`Font.Ui`, `Font.Mono`, `Font.Size.Body`, …) and sizes (`Metrics.CaptionHeight`,
`Metrics.TabHeight`, `Metrics.StatusBarHeight`, `Tab.MinWidth`, `Tab.MaxWidth`, …) apply at the
next start. Skins are your own files and are trusted like configuration.

```xml
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <SolidColorBrush x:Key="Accent.Base" Color="#FF3DD68C" />
  <SolidColorBrush x:Key="Surface.Chrome" Color="#FF14171C" />
</ResourceDictionary>
```

A skin can replace the templates too: `TabStrip.StripTemplate`, `TabStrip.ListTemplate`,
`TabStrip.RailTemplate`, `TabStrip.StripGroupStyle`, `TabStrip.ListGroupStyle` and
`Herd.GroupTemplate` (start from `Theme\Style.Modern.xaml` in the source). Templates carry no
code: the strip handles clicks, drags and menus whatever the template, and a close button is
`Command="{x:Static chrome:TabStrip.CloseTabCommand}" CommandParameter="{Binding}"`. Keep the
part names `TabRoot`, `TabLabel`, `TabDetail` and `TabHint`, which OverShell's own checks look
for. Templates are taken when the window starts or the style changes.

### A translucent terminal body

Windows Terminal's `opacity`, for OverShell - on by default at 0.85:

```jsonc
"window": { "backdrop": "acrylic", "terminalOpacity": 0.85 }   // 1.0 for a solid body
```

`backdrop` is the Windows 11 material behind the window - `acrylic` (the default; shows what is
behind the window), `mica` or `micaalt` (wallpaper-tinted), `none`; `OVERSHELL_BACKDROP` in the
environment overrides it for one run. `terminalOpacity` is the opacity of the terminal's default
background: 0.85 by default, so the backdrop shows through it while text and cells with their own
background colour stay opaque; 1 makes the body solid. The chrome bands have always been
translucent; the body followed. The quickest way to try values is the palette: **Setting:
Terminal body opacity** lists them with the current one marked, and the change applies live.

Two things to know. The opacity follows the settings live, but the *mode* - translucent or not -
is chosen when OverShell starts, because a terminal's window is created once: changing
`terminalOpacity` across 1 in either direction asks for a restart in the status bar. And an
inactive OverShell window looks exactly like an active one, acrylic and all, as Windows Terminal's
does (Windows normally paints a flat grey instead of the material behind an inactive window;
OverShell keeps its frame "active" for the compositor, so the blur stays). If you would rather
see which window is inactive, `"terminalOpacityUnfocused": 1.0` (palette: *Terminal body opacity
when the window is not active*) makes an inactive body the theme's own background, opaque; a
number below 1 is its own translucency for the inactive window; `null`, the default, means the
same as `terminalOpacity`. Each window follows its own activation: with the override, an active
tear-off is translucent while the main window behind it is opaque. With "Transparency effects"
off in Windows Settings the body stays opaque.

This works because the terminal control OverShell ships is built by its own fork of Windows
Terminal (`OverShell.Terminal.Wpf`, from [MoaidHathot/terminal](https://github.com/MoaidHathot/terminal))
with a rendering mode the official control does not have; DESIGN.md §12.20 has the story.
## 14. Command line

```
OverShell                                   # return to the preferred workspace or Main (§11)
OverShell --new-instance                    # independent workspace window
OverShell --instance work                   # open, focus or reconnect work
OverShell --attach work                     # reconnect only if still live
OverShell --disconnect --instance work      # hide the UI, keep processes running
OverShell --saved                           # browse Saved for later
OverShell --resume-saved ID[,ID...]         # resume by saved ID
OverShell --reuse                           # focus an existing instance or launch
OverShell --instances                       # list live instances and terminals
OverShell --open-directory PATH             # start the default profile in an absolute folder
OverShell explorer status|register|unregister
OverShell --demo                            # run the local Brewday workspace (Node.js 22+, WebView2)
OverShell --upgrade --instance main         # live UI and renderer replacement
OverShell --upgrade-all                     # replace all attached UIs in the pool
OverShell --upgrade-host --preview          # inspect restart readiness only
OverShell --upgrade-host                    # review restarting all processes in the pool
OverShell --upgrade-host --when-idle        # schedule a confirmed restart when supported
OverShell --fresh                           # the window without the last session (kept in the history)
OverShell overshell://focus/<tabId>         # same, with a request for the running window
OverShell settings path|init|open|sdk|validate
OverShell settings example [ID]              # list or install a Lua example
OverShell palettes list                     # every palette, built in and yours, and which one shows
OverShell palettes new <name> [--from <id>] # palettes\<name>.jsonc to edit, every colour listed (§13)
OverShell palettes path|open                # where your palettes go
OverShell integrations status
OverShell integrations install   <opencode|copilot|claude|codex|shell|all>
OverShell integrations uninstall <opencode|copilot|claude|codex|shell|all>
OverShell integrations show      <claude|codex|bash|zsh>
OverShell plugin list
OverShell plugin install SOURCE [--version REF] [--preview]
OverShell plugin sync|update [ID]
OverShell plugin rollback|disable|enable|remove ID
OverShell protocol status|register|unregister
OverShell mcp [--instance NAME]             # MCP for the selected instance, calling terminal's UI or main
OverShell version                           # also --version, -v: version, commit, path
OverShell help                              # also --help, -h, -?
```

Output goes to the console you ran it from, or to a file when redirected. Installed as
a .NET tool the command is `overshell`; the wrapper returns at once for the window
([1](#1-install-or-build-and-run)) and `--no-detach` keeps it attached instead.

### Terminal automation

For a first run, [collect a result without a project or agent](AUTOMATION.md).
For a .NET project, open a new PowerShell tab in the solution folder, assign it
the alias `build`, and use a **different** prompt for the example below. Check
`promptReady` before submitting a command. Review the request in the window.

```powershell
overshell tabs
overshell wait alias:build --prompt --timeout 10
$run = overshell run alias:build --timeout 30 -- 'dotnet test' | ConvertFrom-Json
if ($run.submitted -and !$run.completed) {
    $run = overshell wait $run.tab --run $run.runId --timeout 90 | ConvertFrom-Json
}
$run
```

To inspect a terminal or follow activity, use these separately:

```powershell
overshell capture alias:build --text
overshell send alias:build --no-enter -- 'git status'
overshell events --follow
```

* `tabs` lists the terminals, `capture TAB` reads the viewport, `capture TAB --text`
  prints plain text. Otherwise responses are JSON. `TAB` is an ID, `alias:name`
  or an unambiguous label. Select a workspace with `--instance NAME` and optional
  `--host POOL`, before `--`. In a hosted terminal, the default is its own window.
* `run TAB -- 'COMMAND'` expects a single string. `send TAB -- 'TEXT'` requests
  interactive input with Enter unless `--no-enter` is given. Both use input review.
  The `run` deadline includes approval. Use `wait TAB --run ID` to continue waiting.
  `wait TAB --prompt` checks shell readiness. `wait TAB --states Blocked,Error,Done`
  waits for a tab state instead. `--timeout` takes seconds (1–115 for run, 0–115 for wait).
* `events` returns `stream`, `cursor`, `trimmed` and up to 512 events from this
  window. `--after N` starts after a cursor and `--timeout 0..30` can wait for
  activity. `--follow` writes one JSON object per line until interrupted or the
  stream changes. Events include terminal lifecycle, state, submitted input kind,
  command duration and exit status. Input and screen text stay out of the stream.
* CLI status codes: `0` success, `1` request error, `2` usage error, `3` timeout,
  `4` command returned nonzero. The actual command exit code is in `exitCode`.
  Use a current host for new routes accessed from inside a terminal. A UI-only
  upgrade can serve them through `--instance NAME` from another prompt.

## 15. Diagnostics and troubleshooting

| Variable | Effect |
|---|---|
| `OVERSHELL_CONFIG_DIR`, `OVERSHELL_STATE_DIR` | override the roots ([§2](#2-where-configuration-lives)) |
| `OVERSHELL_BACKDROP` | `acrylic` (default), `mica`, `micaalt`, `none` |
| `OVERSHELL_TRACE_AGENTS=1` | `%TEMP%\overshell-agents.log`: detection, every state change with its reason, endpoint traffic, notifications, reloads |
| `OVERSHELL_TRACE_KEYS=1` | `%TEMP%\overshell-keys.log`: every chord seen |
| `OVERSHELL_TRACE_LINKS=1` | `%TEMP%\overshell-links.log`: link hover and click resolution |
| `OVERSHELL_SELFTEST=1` | runs the in-process end-to-end self-test; `opencode` / `opencode-resume` run it against the real OpenCode; `session1`/`session2` check restore across a restart, `sessionend` a sign-out, `history` the history, `icons` the icons; `polish`, `cwd`, `resilience`, `ghost`, `workspaces`, `overflow`, `jumplist`, `theme`, `tearoff`, `find`, `inject`, `env` one feature each. `%TEMP%\overshell-selftest.log`. `tools\Invoke-SelfTest.ps1 -Mode <mode>` runs one on a private desktop: nothing appears on yours and nothing takes your focus; `-Visible` for the modes that read pixels off the screen |
| `OVERSHELL_WT_SETTINGS` | read this Windows Terminal `settings.json` instead of the installed one |
| `OVERSHELL_PROFILE_ROOT` | where `integrations install shell` looks for the PowerShell profile folders instead of Documents |

Crash diagnostics go to `%TEMP%\overshell-crash.log`. Each process samples a
repeating error once per minute and writes at most 12 samples per minute. The
next entry reports the suppressed count. The file is recycled before it would
exceed **1 MiB**, including when a previous build left an oversized file.
`tools\Show-LinkTestCard.ps1` prints the manual test card.

**A tab says "working" but the agent is waiting.** Nothing on screen matched a `blocked`
pattern — by design OverShell never infers "needs you" from silence. Install the harness's
integration, or add the prompt's text to `screen.blocked` in that harness's rule file
(`Ctrl+Shift+E` shows what the detector last saw and matched).

**The working directory does not follow `cd`.** A plain PowerShell profile announces it
(the integration rides on its command line, §7); OverShell otherwise reads the shell process
(cmd, bash) or the prompt line (PowerShell). A PowerShell profile that runs its own command,
with a prompt that does not print the path, hides it: `OverShell integrations install
shell` makes the prompt announce it. `Ctrl+Shift+E` shows which source the tab is using.

**A tool I just installed is not found in a new tab.** It should be — every tab's
environment comes from the registry (§7). If `Ctrl+Shift+E` says `env  inherited`, the
setting `compatibility.reloadEnvironmentVariables` is off, or Windows refused to build the
block; otherwise the installer did not put the tool on the user or system PATH (check
*Edit environment variables for your account*).

**The PowerShell banner is gone.** `-Command`, which carries the shell integration,
suppresses it — as in VS Code's terminal. `"detection": { "injectShellIntegration": false }`
brings it back (the probe follows `cd` instead).

**A toast click opens a "choose an app" dialog.** `overshell://` is not registered for
this executable (a moved build, or `protocol.register` off): `OverShell protocol
register`.

**Nothing reloads when I save a file.** `OverShell settings path` shows which root is
watched; a file saved elsewhere is not it.
