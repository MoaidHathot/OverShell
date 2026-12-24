# OverShell

*Overseer Shell* - a Windows terminal shell that wraps the real Windows Terminal
rendering engine in your own chrome, tabs and layout - and watches the AI coding agents
running in its tabs so you know which one needs you.

![Review changes: a PowerShell test run on the left and its live checkout preview on the right](docs/images/review.png)

**[Screenshot tour](docs/GALLERY.md)** · [First ten minutes](docs/TUTORIAL.md) · [Keyboard map](docs/GUIDE.md#4-keys-and-the-command-palette) · [Apps and panes](docs/BLOCKS.md) · [Lua SDK](docs/LUA.md) · [Review](docs/MODES.md) · [History](docs/HISTORY.md)

The terminal emulation is Microsoft's: VT/ANSI parsing, the text buffer, the GPU-accelerated
DirectWrite renderer, selection and scrollback all come from `Microsoft.Terminal.Control.dll`,
built from Windows Terminal's source by [our fork](https://github.com/MoaidHathot/terminal) and
shipped as the `OverShell.Terminal.Wpf` package - upstream plus a short, documented patch series
(a rendering mode that lets the terminal body be translucent). Everything around it - window
chrome, tab strip, layout, keybindings, agent detection, notifications - is ours.

It reads your existing **Windows Terminal `settings.json`**: profiles, colour schemes and
fonts are shared, and there is no second configuration to maintain. OverShell never
writes to it.

Choose **Stable, Preview, unpackaged, or a custom settings file**, and set OverShell's
own default profile in `settings.jsonc`. **Ctrl+Shift+N** opens the keyboard profile
picker. See [profile configuration](docs/GUIDE.md#31-profile-source-and-default).

## Install

Windows 10 19041+ (Windows 11 22621+ for the system backdrop), x64 only.

| Channel | Command |
|---|---|
| winget | `winget install MoaidHathot.OverShell` - installs the .NET 10 Desktop Runtime if needed, puts `overshell` on your PATH. Pending: the first winget-pkgs submission has not been made yet |
| .NET tool | `dotnet tool install -g OverShell` then `overshell` - or run it without installing: `dnx OverShell` |
| Zip | From the [releases](https://github.com/MoaidHathot/OverShell/releases): `OverShell-<version>-win-x64.zip` (needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)) or `OverShell-<version>-win-x64-selfcontained.zip` (needs nothing). Unzip anywhere, run `OverShell.exe` |

Every release ships `SHA256SUMS.txt`. Release assets are built by the
[release workflow](.github/workflows/release.yml), which Authenticode-signs the OverShell
binaries with Azure Artifact Signing; the Windows Terminal control binaries arrive signed the
same way from [our fork](https://github.com/MoaidHathot/terminal), and the ConPTY binaries carry
Microsoft's signature. `overshell version` prints the version and where it runs from.

**[OverShell 0.13.1](https://github.com/MoaidHathot/OverShell/blob/v0.13.1/docs/RELEASE-0.13.1.md)**
updates the [Windows Terminal control](https://www.nuget.org/packages/OverShell.Terminal.Wpf/1.26.261221.1)
and Microsoft's ConPTY host binaries with December servicing fixes. A live UI
upgrade updates the renderer while jobs keep running. Use a reviewed host restart
when you're ready to start new processes with the new ConPTY build.

[OverShell 0.13.0](https://github.com/MoaidHathot/OverShell/blob/v0.13.0/docs/RELEASE-0.13.0.md)
lets you place new tabs next to the current one, in a group or by Git worktree.
Right-click **+** or choose **Setting: New tab position**. Use **Install a Lua
example…** to try [custom commands, panels and placement rules](https://github.com/MoaidHathot/OverShell/blob/v0.13.0/docs/LUA.md).
Live UI upgrades preserve running jobs. The new, separately confirmed
[host restart](https://github.com/MoaidHathot/OverShell/blob/v0.13.0/docs/GUIDE.md#restart-the-host-and-restore-workspaces)
saves recovery copies and opens new processes for eligible workspaces.

[OverShell 0.12.5](https://github.com/MoaidHathot/OverShell/blob/v0.12.5/docs/RELEASE-0.12.5.md)
recovers tab badges when a font file disappears. Repeated rendering failures
offer a safe reconnect to the original terminals. Crash logging is capped at
1 MiB. [Recover a window](https://github.com/MoaidHathot/OverShell/blob/v0.12.5/docs/GUIDE.md#recover-a-window-that-stops-drawing).

[OverShell 0.12.4](https://github.com/MoaidHathot/OverShell/blob/v0.12.4/docs/RELEASE-0.12.4.md)
restores animated and percentage progress lines when a live terminal reconnects,
moves to another window or gets a new UI. A cleared line stays cleared.

[OverShell 0.12.3](https://github.com/MoaidHathot/OverShell/blob/v0.12.3/docs/RELEASE-0.12.3.md)
gives working agents a [slowly rotating arc](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.12.3/docs/images/agent-indicators.gif).
Live upgrades ask full-screen apps to repaint when the original frame has fallen
out of history. To refresh a tab yourself, press `Ctrl+Shift+P` and choose
**Terminal: Redraw screen**.

[OverShell 0.12.2](https://github.com/MoaidHathot/OverShell/blob/v0.12.2/docs/RELEASE-0.12.2.md)
keeps an open arc around working agents and reserves the closed ring for requests
that need you. The state comes before long project names. Live UI upgrades now
hand off status bar publishers such as Taj without clearing the new indicators.

[OverShell 0.12.1](https://github.com/MoaidHathot/OverShell/blob/v0.12.1/docs/RELEASE-0.12.1.md)
adds **History** to Workspace Hub and a themed message composer with an outbox.
Press `Ctrl+Shift+Z` to reopen the last closure, or `Ctrl+Shift+;` then `Shift+Z`
to choose tabs from earlier windows. `Ctrl+Shift+B` opens a broadcast that waits
for each busy agent independently by default.

[OverShell 0.12.0](https://github.com/MoaidHathot/OverShell/blob/v0.12.0/docs/RELEASE-0.12.0.md)
puts a local browser, Git changes, tests and review notes beside your running terminal.
Press `Ctrl+Shift+;`, release, then `E` for **Review changes** or `Shift+A` to
customize apps and modes in Lua or JSONC. `Ctrl+Shift+/` opens the new keyboard
map with optional **Alt-free** and **Vim motions** profiles. Herd keeps working
projects in place while agents stream.

[OverShell 0.11.0](https://github.com/MoaidHathot/OverShell/blob/v0.11.0/docs/RELEASE-0.11.0.md)
brings terminals, saved work and host diagnostics together in **Workspace Hub**
(`Ctrl+Alt+Shift+D`). Click the OverShell logo or press `Ctrl+Alt+Shift+Space`
to switch workspaces. Choose **End…** beside **Reconnect** to review and stop a
hidden workspace without opening its window.

[OverShell 0.10.1](https://github.com/MoaidHathot/OverShell/blob/v0.10.1/docs/RELEASE-0.10.1.md)
explains when Main belongs to a window from before 0.9.0. Keep that window
open and use `dnx OverShell -- --new-instance` to work alongside it.

[OverShell 0.10.0](https://github.com/MoaidHathot/OverShell/blob/v0.10.0/docs/RELEASE-0.10.0.md)
adds **Saved for later**. Right-click a tab or press `Ctrl+Alt+Shift+S` to save
its directory, notes, agent conversation reference and selected terminal output.
Save & Close verifies the copy first. `Ctrl+Alt+Shift+L` opens your library,
with search, tags, collections and read-only transcripts. A closed shell reopens
as a new process; choose **Run in background** for exact live continuity.

Plain launches return to existing work. Closing a persistent window asks whether
to hide it or end it, unless you've already configured a preference. Learn about
[saving work](https://github.com/MoaidHathot/OverShell/blob/v0.12.5/docs/GUIDE.md#saved-for-later),
[live sessions and upgrades](https://github.com/MoaidHathot/OverShell/blob/v0.12.5/docs/GUIDE.md#live-instances-and-upgrades)
and [report feedback](https://github.com/MoaidHathot/OverShell/issues/new).

[OverShell 0.8.0](docs/RELEASE-0.8.0.md) introduced a new look and colours you choose: a modern
style by default, twelve palettes with a picker that previews each one as you move
(**Palette: Choose…** in the command palette), and palettes of your own in `palettes\`, applied
while OverShell runs. See [0.7.6](docs/RELEASE-0.7.6.md) for tabs that survive a restart Windows
forces and session autosaves, [0.7.5](docs/RELEASE-0.7.5.md) for views and layouts as toggles,
[0.7.4](docs/RELEASE-0.7.4.md) for the Copilot tab icon and [0.7.3](docs/RELEASE-0.7.3.md)
for the terminal engine update and the other changes since 0.6.0.

For a package launched through DNX, `dnx OverShell -- version` prints the selected
package's version and path. To see the running window and session host versions, right-click the
OverShell logo → **About OverShell**, or search **About** in the command palette.

## Build & run

```powershell
dotnet build OverShell.slnx -c Debug -p:Platform=x64
.\artifacts\bin\OverShell.App\debug_win-x64\OverShell.exe
dotnet test OverShell.slnx -c Debug -p:Platform=x64
node --experimental-vm-modules --test tests/OverShell.Tests/OpenCodeV2Bridge.test.mjs
```

Requires the .NET 10 SDK and Windows 10 19041+ (Windows 11 22621+ for the system
backdrop). x64 only. The OpenCode bridge tests additionally use Node.js 22.13+ (CI uses 24).

The first restore caches [Microsoft's corrected ConPTY package](https://github.com/microsoft/terminal/releases/tag/v1.25.3551.0)
in `artifacts/conpty/` and checks its SHA-256 before NuGet uses it. This is the
December reissue for machines without AVX. For offline builds, place the original
`Microsoft.Windows.Console.ConPTY.1.25.261221001.nupkg` in that folder. If your
machine enforces package source mapping, also mirror the verified package to a
permitted feed. See [the pinned download and checksum](build/ConPty.targets).

| Environment variable | Values | Purpose |
|---|---|---|
| `OVERSHELL_BACKDROP` | `acrylic` (default), `mica`, `micaalt`, `none` | Backdrop behind the chrome |
| `OVERSHELL_CONFIG_DIR` | a directory | Configuration root; see *Configuration* below |
| `OVERSHELL_STATE_DIR` | a directory | State root (labels, the session, `sessions\` history) |
| `OVERSHELL_TRACE_KEYS` | `1` | Trace keyboard chords to `%TEMP%\overshell-keys.log` |
| `OVERSHELL_TRACE_LINKS` | `1` | Trace link hover/click resolution to `%TEMP%\overshell-links.log` |
| `OVERSHELL_TRACE_AGENTS` | `1` | Trace agent detection, state changes and their evidence, endpoint traffic and notifications to `%TEMP%\overshell-agents.log` |
| `OVERSHELL_SELFTEST` | `1`, `opencode`, `opencode-resume`, `session1`/`session2`, `sessionend`, `signout1`/`signout2`, `autosaves`, `history`, `icons`, `polish`, `cwd`, `resilience`, `ghost`, `workspaces`, `overflow`, `jumplist`, `theme`, `tearoff`, `find`, `inject`, `env`, `herdmode`, `mru`, `summon`, `address`, `keynav`, `inbox`, `triage`, `opencode-reply`, `spawn`, `spawn-opencode`, `mcp`, `herdlog`, `changes`, `transparency`, `settings`, `unfocused`, `transfers`, `promptattachments`, `labels`, `labels1`/`labels2`, `opencode-labels`, `profiles`, `previewbench`, `previewnative`, `previews`, `sixel` | Run the in-process end-to-end self-test (`%TEMP%\overshell-selftest.log`). `opencode-labels` checks real OpenCode V2 clients; the older run-based OpenCode probes target the legacy integration. `session1`/`session2` and `labels1`/`labels2` check restoration across a restart; `signout1` (`-End kill`) then `signout2` (`-KeepState`) a restart Windows forces, its shells ended first; `autosaves` the autosaves and their picker. `tools\Invoke-SelfTest.ps1 -Mode <mode>` runs one on a private desktop, so it never takes your focus (`-Visible` for the pixel checks) |
| `OVERSHELL_WT_SETTINGS` | a file | Read this Windows Terminal `settings.json` instead of the installed one |

Managed exceptions are logged to `%TEMP%\overshell-crash.log`. Native crashes appear
in the Windows Application event log; Windows Error Reporting may also save a dump.

To exercise the link handling and shortcuts by hand, run `tools\Show-LinkTestCard.ps1`
inside a tab: it prints every case with what should happen.

`tools\Invoke-SelfTest.ps1 -Mode transfers` checks file/media drops through the real
terminal and ConPTY, including detach/reattach, on a private desktop.
`-Mode promptattachments` checks prompt attachments, broadcasts and rejected drafts.
`-Mode labels` checks naming and live settings; `labels1` then `labels2 -KeepState`
checks a real restart. `-Mode opencode-labels` uses two real OpenCode V2 clients with a
scratch database and metadata-only operations, without model requests.
`-Mode profiles` seeds isolated profile files and checks startup overrides, keyboard
selection and focus, live reload/recovery, and workspace/protocol/HTTP profile launches.
`-Mode overflow` checks crowded tabs, minimum-window-size controls, profile/overflow
menus, and pinned actions in top, bottom, side-list and rail layouts.
`-Mode previews` checks dashboard and enlarged previews, focus, clipping and cleanup;
`previewnative -Visible` checks the native mirror's pixels on an unlocked desktop.
`-Mode switcherpreviews` checks faithful tab/MRU switcher previews, search, focus and
cleanup; add `-Visible` to verify their actual pixels, including in layered windows.
`previewbench` records repeatable CPU/GPU-counter/memory measurements. See the
[preview design and evidence](docs/DASHBOARD-PREVIEWS.md) for the native dependency
and benchmark protocol.
`tools\Invoke-QuickAccessTests.ps1` runs aliases, floating terminals, scratch processes,
navigation and a real restart pair on private desktops, retaining logs and a summary.
Individual modes are `quicknav`, `aliases`, `floats`, `scratch`, `quickrestore1` and
`quickrestore2`; see the [verification record](docs/TAB-QUICK-ACCESS.md).
The tab-hint and restored-detail checks use `hints`, `details`, and `details1,details2`;
the last pair abruptly terminates an isolated instance and verifies the next process's
restored subtitles. See the [tab-hint verification record](docs/TAB-HINTS-AND-RESTORE.md).
`-Mode sixel -Visible` checks native images and their pixels through ConPTY;
the [Sixel crash report](docs/SIXEL-CRASH.md) includes the real DNX application check.

## Configuration

Configuration lives in the first of `OVERSHELL_CONFIG_DIR`, `$XDG_CONFIG_HOME\overshell`,
`%APPDATA%\OverShell` - so a dotfiles directory that other tools already share through
`XDG_CONFIG_HOME` picks up OverShell too. Machine-local state (labels, the last
session) goes to the first of `OVERSHELL_STATE_DIR`, `$XDG_STATE_HOME\overshell`,
`%LOCALAPPDATA%\OverShell`.

```powershell
OverShell settings path    # which directories, chosen by which variable, and every file
OverShell settings init    # a fully commented settings.jsonc + keybindings.jsonc to start from
```

Or from the window: `Ctrl+Shift+P`, **Change a setting...** picks a setting and then its value
(theme, accent, backdrop, terminal opacity, what comes back after a restart, notification sinks,
the summon key, ...), each with its current value and a line on what it does; **Open
settings.jsonc** opens the file in your editor, written from the commented defaults first. A
change from the palette is one line written into the file, the rest of it untouched.

Most settings are JSONC. Apps, intents, workspaces, `companions.jsonc`, Lua and JSONC
modes, agent rules, layouts, palettes, keybindings, snippets and XAML skins reload when
saved. Below, *the configuration directory* means that root.

**User extensions** can live in your dotfiles. Start with the [Lua workspace SDK](docs/LUA.md)
to add commands, tab rules, shortcuts, native panels and event handlers. An entry under `extensions` can also name
a resident command (PowerShell, a C# file-based app, or any executable) that receives
change-driven JSON snapshots, or a DLL implementing `IExtension`. OverShell owns
their lifecycle; the extension supplies its own integration and settings. See
[the extension protocol and examples](docs/EXTENSIONS.md).

### New tabs, right where you want them

Right-click **+** to place just the next tab, or press **Ctrl+Shift+P** and choose
**Setting: New tab position**. For a new tab right beside the one you're working in,
merge this into `settings.jsonc`:

```jsonc
{ "tabs": { "newTabPosition": "afterCurrent" } }
```

The default is `end`. [Seven strategies](docs/LUA.md#choose-where-a-new-tab-goes)
include group edges and the end of a Git worktree. Drag a tab or choose **Move tab
to position…** to move its whole split layout with the processes still running.

![The new tab position picker showing all seven insertion slots](docs/images/tab-position-picker.png)

Want a rule instead? Choose **Install a Lua example…** for a source preview, or run
`overshell settings example tab-tools`. Press **Ctrl+Shift+;**, then **V**, **N**
to open a background shell in the current folder. **V**, **B** jumps back to your
previous tab. [See the code and customize it](docs/blocks/modes/tab-tools.lua).

### Profiles and tab controls

To import Windows Terminal Preview and open a named profile by default:

```jsonc
{ "profiles": { "source": "preview", "defaultProfile": "PowerShell" } }
```

The palette offers **Setting: Profile source**, **Setting: Profile settings file**, and
**Setting: Default profile**. Profile changes apply to new tabs; imported file edits
reload automatically. `OVERSHELL_WT_SETTINGS` has priority over these source settings.

| Action | Default shortcut | Mouse |
|---|---|---|
| Open the default profile | `Ctrl+Shift+T` | **+** or **… → New tab** |
| Choose a profile | `Ctrl+Shift+N` | **⌄** for the profile list, or **… → New tab with profile…** for the searchable picker |
| Switch to an open tab | `Ctrl+Shift+Space` | **… → Switch tab…** |
| Pick a tab by its small hint | `Ctrl+Shift+Q`, then the hint, or `Ctrl+Shift+P`, hint, `Enter` | **Pick tab by hint** in the palette |

**+** and **⌄** follow the last tab. When tabs overflow, they stay pinned at the right
of the scrolling tabs, including at minimum window size. In side-list and rail layouts
they stay below the scrolling list.
The **…** menu includes both tab switching and profile creation. Shortcut hints follow
your keybindings. See the [guide](docs/GUIDE.md#32-open-a-specific-profile-with-the-keyboard)
for direct per-profile shortcuts and the [tutorial](docs/TUTORIAL.md#2-tabs-that-remember-who-they-are)
for a walkthrough.

## Apps, blocks and programmable modes

**Ctrl+Shift+;**, release, then **A** opens the app picker. Try **Project explorer**:
a shell on the left, a file browser and linked preview on the right. **R** and **D**
after the same leader split the focused pane right or below. The **⌄** next to New tab
also offers apps, companions and splits. **Ctrl+Shift+Space** searches live content.

**Ctrl+Shift+;** then **E** runs **Review changes** on the current conversation.
Switch between the local preview, Git changes, test results, and review notes in a
single side pane. **X** after the leader puts the mode away and brings it back.
**Shift+A** after the leader opens **Apps & modes**. Select Review and use **Run
with…** to choose the URL, report, images and plan, or **Edit definition** to make
your own copy. The [shipped Review mode](src/OverShell.Core/Resources/modes/review.lua)
and [Inspect mode](src/OverShell.Core/Resources/modes/inspect.lua) use the same public
SDK available in `modes/*.lua`. You can also use [a JSONC recipe](docs/blocks/modes/focus.jsonc).

From inside a running window:

```powershell
overshell app toggle lazygit                    # one live inset per Git worktree
overshell app open project-explorer             # nested layout, no external tool required
overshell open files.preview --path README.md --right
overshell open web.browse --url http://localhost:5173 --companion preview --background
overshell mode list
overshell mode review --url http://localhost:5173 --plan 'Check the cart totals'
overshell mode review --toggle
overshell pick files --multiple --json
overshell open README.md --right
overshell block list
overshell app new terminal --tab --position afterCurrent
overshell settings example                     # list opt-in Lua examples
overshell settings sdk                         # install offline schemas and Lua types
overshell settings validate                    # check definitions without launching apps
```

Terminal apps use installed executables. Web previews use the Microsoft Edge WebView2
Runtime on demand. Choose your own provider for an intent like `files.browse`, define
apps and reusable layouts in dotfiles, or publish a form from MCP. See the
[block guide](docs/BLOCKS.md), [mode SDK and walkthrough](docs/MODES.md),
[Neovim adapter](docs/blocks/overshell.nvim.lua), and [design and evidence](docs/PROGRAMMABLE-WORKSPACE.md).

## Agents

Every tab is watched for the harness running in it - OpenCode, GitHub Copilot CLI,
Claude Code, Codex, or any other - and shows what it is doing: **working**, **needs you**
(a permission or question prompt - never inferred from silence), **done** (finished
while you were not looking; stays until you look), **error**, **exited**. Detection uses
what the program already emits (title, OSC 9;4 progress, notifications, bell, screen
text, the process tree) plus, when installed, the harness's own hooks:

```powershell
OverShell integrations install opencode   # installs the per-client OpenCode V2 bridge
OverShell integrations install copilot    # writes hooks into ~/.copilot/hooks
OverShell integrations install claude     # merges hook entries into ~/.claude/settings.json
OverShell integrations install codex      # a notify script + one line in ~/.codex/config.toml
OverShell integrations install shell      # only for profiles that run their own command: a prompt hook in the PowerShell profiles
OverShell integrations status
```

The OpenCode and Copilot files are separate from your own configuration; Claude Code
and Codex keep hooks in their own config files, so OverShell's entries are merged in under
a marker and taken out again by `uninstall` — never replacing anything of yours (a Claude
`settings.json` with comments, or a Codex `notify` you wrote, is left alone and
`integrations show <claude|codex>` prints the entries to add by hand). All of them do
nothing outside OverShell. Inside a tab, `OVERSHELL_ENDPOINT`,
`OVERSHELL_TOKEN` and `OVERSHELL_TAB_ID` let any script report state with one `curl`:

```powershell
curl.exe -X POST "$env:OVERSHELL_ENDPOINT/v1/report?token=$env:OVERSHELL_TOKEN" `
  -H "Content-Type: application/json" `
  -d "{`"tab`":`"$env:OVERSHELL_TAB_ID`",`"source`":`"me`",`"state`":`"blocked`",`"message`":`"needs a decision`"}"
```

Rules per harness live in `agents\*.jsonc` in the configuration directory (bundled defaults inside
the app; a file with the same name replaces one wholesale).

**Recognizable tab names.** Agent tabs show their session/task title prominently, with
project, branch and state underneath. The icon identifies the harness. When metadata is
unavailable, the terminal title and then the project supply a name. Duplicate automatic
names use a project qualifier when it helps; small tab-order numbers appear in selectors
instead of machine IDs on the tab strip. `Ctrl+Shift+R` gives one tab a custom name; restoring or reopening that tab
keeps it, and new tabs in the same folder start with their own names.

**Setting: Tab labels** in the palette changes `tabs.labelMode` live: `session` (default),
`project` (project followed by task), or `harness`. For reliable OpenCode session switching
and renames, rerun `OverShell integrations install opencode` with this build and restart
the clients. It installs `plugins/overshell-v2/index.ts` and `tui.ts` and migrates OverShell's
old V1 file; the bridge reads the selected session in each client, including when OpenCode's
terminal-title updates are disabled.

**Spawning and orchestration.** `agent.new` (herd mode `N`) opens a tab that starts a harness
in a directory with a **first prompt**, delivered once the agent shows its composer;
`agent.newWorktree` (`W`) does it in a fresh `git worktree` beside the repository, so several
agents share one repository without touching each other's files. The same is available to
programs: a **control API** on the loopback endpoint (`GET /v1/tabs`, `.../screen`,
`.../wait`, `POST /v1/tabs` to spawn, `.../input`, `.../reply`, `DELETE`) and **`OverShell
mcp`**, an MCP server over stdio with tools for listing, reading, sending,
replying, spawning, waiting, closing, aliases, presentation, shortcuts, returning and
keeping scratch tabs, discovering apps, intents and modes, opening companions, running
trusted project tasks and requesting user selections.
`"endpoint": { "control": false }` turns both off.

**Coming back.** The **herd log** (herd mode `L`) lists everything that happened this run - every
state change with its reason, every call for attention - newest first, and keeps it as JSON lines
under the state folder's `logs\`. When an agent's turn ends in a tab you are not looking at, the tab
says *2 changed*: `tab.changes` (`D`) lists the files it changed in its repository since you last
looked, with their status; Enter opens one.

## Prompt bar, sessions, groups

### Quick-access aliases and floating terminals

Give any open tab a temporary address with **Set tab alias…** (herd mode **Shift+R**),
then find it by `@alias` in the tab picker or assign it a shortcut from its context menu.
Aliases and on-the-fly shortcuts belong to that live tab and expire when it closes.
Custom display names (`Ctrl+Shift+R`) retain their existing restoration behavior.

**Ctrl+Shift+Y** toggles the current terminal floating; **Ctrl+Alt+Shift+J** floats a
tab needing attention. In the tab picker, **Shift+Enter** floats the selected tab.
The same terminal, process and scrollback move into an inset panel inside the existing
window, so a Windows tiling manager has no additional window to tile. The tab stays
listed. **X hides** the panel; **Ctrl+Shift+W terminates** its tab. **Ctrl+Shift+H** returns
to the interrupted work, including after several attention jumps. **Ctrl+Shift+K, L**
still switches to the last-used tab.

Floating preserves the terminal's font size and opacity. The compact header has **X**
to hide and **…** for other actions; initial size is capped by `floating.maxWidth` and
`floating.maxHeight` (1200 × 800 DIPs by default; `0` removes a limit).

**Ctrl+Alt+Shift+T** opens a scratch float in the invoking directory. Scratch tabs default
to no restoration/history; **Keep this tab** promotes one. **Run a command in a scratch
float…** runs a real one-shot process with configurable keep/close-on-success/close-always
behavior. Escape remains terminal input. Settings cover geometry, dismissal, alias display,
notification activation and scratch defaults. See the [quick-access guide](docs/GUIDE.md#51-aliases-floating-terminals-and-returning)
and [API/design evidence](docs/TAB-QUICK-ACCESS.md).

Selectors show `1`, `2`, `3`, … alongside clean names; `@number` selects a specific tab.
**Show this tab's number and ID** exposes its runtime address when needed. The settings
`tabs.showPickerNumbers` and `tabs.showDuplicateIds` control these presentation choices.

**Automatic tab hints.** A small monospaced marker below each status dot gives a quick
navigation address: `1`–`9`, then letters (omitting `I` and `O`). Press **Ctrl+Shift+Q**,
release the modifiers, and type the hint to jump; **Esc** cancels. More than 33 tabs use
additional hints beginning with `0`, such as `01`. The pick bar lists off-screen tabs too.
Hints follow grouped tab order and keep their captured targets while you are choosing.
**Setting: Tab hints** selects always-visible or on-demand display; **Toggle tab hints**
changes visibility for this run. Optional **Direct tab hint shortcuts** automatically
adds bindings such as `Alt+A` on unoccupied chords, with your keybindings taking priority.
This is the `tabs.hints` extension, using the public badge, display-order and key-mode APIs.
See the [guide](docs/GUIDE.md#tab-hints-pick-a-tab-without-searching) and
[design and verification](docs/TAB-HINTS-AND-RESTORE.md).

### Prompt bar and restoration

`Ctrl+Shift+Enter` opens the [message composer](docs/GUIDE.md#10-the-prompt-bar-and-snippets).
`Ctrl+Shift+B` targets all agents. **When ready** waits
for each busy agent independently. Use `F2` to change recipients, `F3` to select
delivery, `F6` to preview routes and `F4` to edit or cancel a pending message.

![Message composer with three agents waiting independently](docs/images/composer-broadcast.png)

Snippets in `snippets.jsonc` —
`[ { "name": "Explain", "text": "Explain what you just did." } ]` — appear on the bar and
as `Snippet: …` commands.

The session - tabs (profile, directory, label, group), view, layout, where every window
sits - is saved every two seconds, so a crash or a power cut loses seconds, not the
session: the next start brings everything back, says so when the last run was
interrupted, and resumes each agent that was running - by session id when the
integration reported one (`opencode --session <id>`, `copilot --resume=<id>`), else
with the tool's "most recent session" form (`opencode --continue`); a profile whose
program is the agent is relaunched with those arguments, a shell gets them typed.
A restart Windows forces - an update, a policy - ends every shell before OverShell is
asked to close; those tabs are saved as they were, agents included, and come back too.
`Ctrl+Shift+Z` reopens the latest closed tab or panel. Repeat to walk backwards.
**Workspace Hub → [History](docs/HISTORY.md)**
(`Ctrl+Shift+;` then `Shift+Z`) lets you search closed tabs, earlier windows and
autosaves. Check several rows, pick individual tabs from a window or reopen the
whole snapshot in a new window. `Ctrl+Shift+T` still creates a tab.

![History in Workspace Hub, with a four-tab window selected](docs/images/history-overview.png)

Every ten minutes while the tabs change, a copy of the session is also kept as an
**autosave** - every one from the last hour, one an hour for a day, one a day for a week:
`session.autosaves` lists them with each one's tabs in a preview; Enter opens its tabs
next to yours, Shift+Enter chooses which. The History page supports multi-selection.
After a crash each restored tab shows the last screen it had, dimmed, above its new
prompt; two crashes in a minute hold the restore instead of looping; closing with agents
working asks first. Workspaces (`workspaces\<name>.jsonc`, `workspace.save`) are named
sets of tabs to open together. `OverShell --fresh` starts without restoring. `Ctrl+Shift+G` puts a tab in a named group (headers in the strip and the list);
drag a tab along the strip to reorder it, or use `Alt+Shift+←/→`. `Ctrl+Shift+E` opens
the explain panel — why a tab is in its state, with the transition history.
`Ctrl+Shift+X` detaches a tab into a window of its own with the same chrome (the terminal
moves; nothing restarts) and `Ctrl+Shift+A`, or that window's close button, brings it back.
`Ctrl+Shift+F` finds in the tab, scrollback included: Enter walks up through older text,
Shift+Enter down; the match is the terminal's selection, the others on screen are tinted.

`overshell://focus/<tab>` is registered for your user at start; a clicked toast (the
Palantir recipe sets `--launch`) targets the instance that owns the tab.

### Open, hide and move live workspaces

By default `dnx OverShell` returns to your preferred or sole workspace. It starts
**Main** if none is running and offers a picker when there are several choices.
`Ctrl+Shift+P` → **Setting: When launching OverShell** also offers Main, most recent,
new and ask every time. When a newer build meets an older attached UI, choose to
keep the window, update it in place or try the new version on a separate host.

In `Ctrl+Shift+P`, search **new window**, **open workspace**, **move tab** or
**move tabs**. Choose several live terminals with arrows and Space, then Enter
to pick a destination. A new destination starts with exactly those tabs. Shells
keep their process IDs and agents keep their pending questions. Direct moves
into a new workspace need a 0.10.0 host. With a 0.9.0 host, open the
destination first, then move the tabs into it.

**X** asks by default. **Hide and keep running** leaves terminals and jobs live;
**End workspace** stops them. **Remember my choice** applies to this workspace.
To change it, use **Workspace: Close behavior for this workspace…** or set the
default with **Setting: When closing a window**. An existing explicit setting
such as `"onWindowClose": "disconnect"` still applies. Closing a single tab ends
its terminal.

```powershell
dnx OverShell -- --new-instance              # an independent workspace window
dnx OverShell -- --instance work             # open or create a named workspace
dnx OverShell -- --saved                     # browse Saved for later
dnx OverShell -- --resume-saved <id>         # use More → Copy saved ID
dnx OverShell -- --reuse                     # most recently focused workspace
dnx OverShell -- --dev                       # separate host, workspace and settings
dnx OverShell -- --instances                 # see live names, tabs, versions and PIDs
dnx OverShell -- --upgrade --instance main   # replace Main's UI on a compatible 0.9.0+ host
dnx OverShell -- --disconnect --instance main # leave the processes running
dnx OverShell -- --attach main               # live only; never restart a shell
```

**Need the new host too?** From a separate PowerShell window, run
`dotnet dnx OverShell@0.13.1 -- --upgrade-host --preview` for a read-only check.
Then `--upgrade-host` opens a [review for the whole pool](docs/GUIDE.md#restart-the-host-and-restore-workspaces).
After confirmation it saves recovery copies in History, **ends the processes**
and reopens eligible tabs and conversations. Use `--upgrade` when jobs and shell
variables must stay live.

### Switch workspaces and manage them in one place

Click the OverShell logo or press `Ctrl+Alt+Shift+Space` for the quick switcher.
Type a name, project or alias. Click a row or press Enter to switch or reconnect.
Right-click the logo for the OverShell menu. The number or initials on the icon
identify your workspace; choose **Setting: Workspace identity style** to change it.

**To end a hidden workspace**, click **End…** next to **Reconnect**. Review the
workspace address, terminals and jobs, then confirm **End workspace**. This stops
the entire workspace directly through the host, without opening its window.
Cancel is the default.

| Shortcut | Destination |
|---|---|
| `Ctrl+Alt+Shift+D` | **Workspace Hub → All terminals**. Search across workspaces, check **Inbox** or review **Background**. |
| `Ctrl+Alt+Shift+I` | **Workspace Hub → Current workspace**. Pin it, change its **Appearance**, set a default or review its host. |
| `Ctrl+Alt+Shift+L` | **Workspace Hub → Saved for later**. Browse collections, read saved output and resume tasks. |
| `Ctrl+Shift+3` | **Dashboard**. Preview cards for this window's tabs. |

In the Hub, select a terminal and choose **Manage** (`Ctrl+M`). Back returns to
your search and selection. In `Ctrl+Shift+P`, `work:a` targets a tab in `work`;
`*:backend` searches all terminals. Search **Workspace Hub**, **Manage hosts** or
**Upgrade** for more actions. Live replacement requires a compatible session host:
windows started by pre-host versions can run alongside a new build, but cannot transfer their processes.
See [live sessions](docs/GUIDE.md#live-instances-and-upgrades) for migration and limits.

New hosts default to one Windows notification-area icon per pool. Right-click it
to switch, reconnect, disconnect or end a background workspace. To change the
shared preference, use **Setting: Session host tray icon** in the command palette.

### Appearance

The look is `settings.style` (`modern`, the default, or `classic`, the look before styles) plus
`settings.palette`: twelve built in (Rosé and Porcelain are the dark and light defaults), or
your own `palettes\<name>.jsonc` (three colours make one; **Palette: Customize current…** writes
one listing every colour), all switched live, with a picker that previews as you move.
`Ctrl+Shift+P` → **Density: Adaptive** simplifies crowded strips and restores
details as space returns. `settings.theme` picks the dark or light side (`system`
follows Windows, live), `settings.accent`
is the palette's own, the Windows accent or any colour, and `settings.terminalColors: "palette"`
paints the terminals with the palette too. `settings.skin` names a `skins\<name>.xaml`
ResourceDictionary over all of it. See the [guide's §13](docs/GUIDE.md#13-appearance-styles-palettes-and-skins).

## Views & layouts

Four views, one key each (`Ctrl+Shift+1..4`), and a switch in the caption bar with a badge
for tabs that need you. A view's key or palette command run again returns to the view
before it (Terminal is home), and `` Ctrl+Shift+` `` toggles the last two:

| View | What it is |
|---|---|
| **Terminal** | The live tab; tab strip in the caption bar |
| **Herd** | The live tab plus a project sidebar. Requests rise first; streaming output alone never reshuffles working agents. |
| **Dashboard** | One card per tab with a live terminal mirror or styled viewport snapshot, plus state and activity |
| **Zen** | Focus mode: just the terminal (`zen` or `focus` in the palette) |

Dashboard cards preserve the terminal's original rows and columns. Hover to enlarge a
card, or press `Ctrl+Shift+K` then `c`, move with arrows and press **Space**. **Ctrl+Shift+O**
opens an enlarged preview of the current terminal from any view. In that window,
arrows change tab, **Enter** opens the terminal, and **Esc** returns. Hovering keeps
keyboard focus where it was. **F6** in a picker, MRU switcher or keyboard preview
switches framing. Cards and enlarged previews have **Read** / **Fit grid** buttons.

```jsonc
{ "dashboard": { "previewMode": "auto", "previewFraming": "smart", "snapshotIntervalMs": 1000,
                 "hoverPreview": true, "hoverDelayMs": 500 } }
```

`auto` shares the live GPU-rendered surface where supported (the composed renderer),
with styled cell snapshots for opaque terminals. `styled` selects snapshots explicitly;
`text` selects the plain text fallback. **Setting: Preview framing** chooses
`smart` (zoom past blank space), `fit` (entire grid) or `readable` (larger recent
output, which can crop long lines). Visible previews share change-driven cell
measurements; styled consumers share a drawing. Hidden/scrolled-out previews release
their work. The native preview API ships in **OverShell.Terminal.Wpf 1.26.261221.1**;
its dependency and validation details are in the [build notes](docs/DASHBOARD-PREVIEWS.md#native-preview-dependency).

A view is a **layout** plus what the middle shows. Layouts are small JSONC files: where
the tabs go (`top`, `bottom`, `left`, `right`, `hidden`), how they look (`strip`, `list`,
`rail`), whether the sidebar and status bar show. Eight presets ship (`top`, `bottom`,
`left-rail`, `left-list`, `right-list`, `zen`, `herd`, `dashboard`); drop a same-named file
into `layouts\` to change one, or pick any preset for the current view from the palette
(`Layout: …`; the same command again undoes it). Retune the views in `settings.jsonc`:

```jsonc
{ "views": { "terminal": { "layout": "left-list" } } }
```

Every configuration file — `settings.jsonc`, `keybindings.jsonc`, `agents\*.jsonc`,
`layouts\*.jsonc` — reloads live when saved. Tabs in a git repository show their branch
(from `.git/HEAD`, no process spawned); `"git": { "dirty": true }` adds a `*` from
`git status`.

## Keys & palette

**Ctrl+Shift+/** opens **Keyboard shortcuts**. You can also right-click the OverShell
logo or search `help.keys` in **Ctrl+Shift+P**. Find an action by name, command ID or
key. The map shows the live bindings, where they came from and any conflicts.

| Default keys | What they do |
|---|---|
| `Ctrl+Shift+;` then a key | Workspace: `a` apps, `m` modes, `e` Review, `r` / `d` split right / below, arrows focus, Shift+arrows swap, `/` pane shortcuts |
| `Ctrl+Shift+K` then a key | Herd: `j` / `k` next / previous tab, `b` waiting longest, `i` inbox, `l` last tab, `s` / `c` sidebar / dashboard cursor, `?` hints |
| `Ctrl+Shift+Z` / `Ctrl+Shift+;` then `Shift+Z` | Reopen the last closed item / browse History |
| `Ctrl+Shift+Space` / `Ctrl+Shift+Q` | Search tabs with previews (`@blocked`, `#repo`) / pick by hint |
| `Ctrl+Shift` + `T` / `N` / `W` / `D` | New tab / choose profile / close / duplicate. `Ctrl+T` stays with the shell. |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Right / left along the strip, wrapping, or the opt-in most-recent switcher |
| `Alt+1`–`9` / `Alt+Shift` + `←` or `→` | Jump to a tab / reorder |
| `Ctrl+Shift` + `J` / `O` / `E` | Jump to attention / enlarge terminal preview / explain the tab's state |
| `Ctrl+Shift` + `1`–`4` / `R` / `G` / `F` | Views / rename / group / find |
| `Ctrl+Shift+Enter` | Prompt bar: address `@3`, `#group` or `@blocked` |
| `Ctrl+Shift+C` / `Ctrl+Shift+V` | Copy / paste. `Ctrl+C` copies only a selection; `Ctrl+V` and `Shift+Insert` also paste. |
| `` Win+` `` | Summon from anywhere |

**Using a tiling manager or Neovim?** Turn on **Alt-free** and **Vim motions** in
the map. Press the workspace leader, release it, then `h j k l` to move between
panes, or add Shift to swap. `Esc` ends repetition. Both leaders yield to a detected
focused Vim or Neovim process. Space stays yours. [All alternatives and configuration](docs/GUIDE.md#leaders-alt-free-shortcuts-and-vim-motions).

`Ctrl+=` / `Ctrl+-` increase/decrease the focused terminal's font size; `Ctrl+0` resets
it to the profile size. Zoom belongs to the open tab, including while floating or
detached. The increment is configurable with `terminal.fontSizeStep` (default: 1 point).
Right-click a tab, a sidebar row or a card for rename / treat as agent or shell / explain /
close.

Override commands in `keybindings.jsonc` (Windows Terminal's shape;
`"command": "unbound"` removes a default). Use `<leader>` or `<herd>` in sequences
to follow your leader settings. [Full keyboard guide](docs/GUIDE.md#4-keys-and-the-command-palette).

`Ctrl+Shift+Y` interactive float · `Ctrl+Alt+Shift+J` float attention · `Ctrl+Shift+H`
return to interrupted work · `Ctrl+Alt+Shift+T` scratch float. These are distinct from
the read-only preview (`Ctrl+Shift+O`) and inbox (`Ctrl+Shift+I`).

## Notifications

`settings.jsonc` names the sinks: an in-window toast for background
tabs, a taskbar badge with the number of tabs needing you (amber while one is blocked),
a system sound while the window is unfocused, a native Windows toast (`toast`, no
external program; a click opens the tab), and any command - the shipped recipe sends
richer toasts through [Palantir](https://github.com/MoaidHathot/Palantir):

```jsonc
{ "notifications": { "sinks": { "palantir": { "enabled": true } } } }
```

## Status

Working: single terminal on launch, tabs with live titles, profile menu, theming from
your colour schemes, custom chrome with a Windows 11 backdrop, links (hover underlines
one in its own colour where the renderer would, Ctrl+click opens it), bracketed paste,
the agent layer (detection, two-line tabs with state, palette, endpoint, OpenCode plugin,
Copilot, Claude Code and Codex hooks, notifications incl. native toasts), the views
(layouts, Herd sidebar, Dashboard cards, Zen, live configuration reload, git branch per
tab), the depth features (prompt bar and broadcast, session restore with agent
resume, `overshell://` toast clicks, tab groups and drag reorder, explain panel, skins,
tear-off windows), and resilience (two-second session saves, restore after a crash with
window placement and tear-offs, agent resume with or without a session id, recently
closed tabs and session history, opt-in restart with Windows, tabs that survive a restart
Windows forces, autosaves to browse and reopen), and the polish pass
(Windows Terminal chords, an honest working directory with a shell hook, restore hold and
close question, the previous screen after a crash, workspaces, tab-strip overflow, the jump
list, light and dark themes with the Windows accent, tear-offs with the window's chrome,
find in the buffer), Terminal parity (the shell integration injected into a plain
PowerShell launch, no profile edit; every tab's environment rebuilt from the registry, so
a freshly installed tool is on PATH in the next tab), and an **extension API** (`IShell`,
`ITab`, `IExtension`: the shell is the engine, features sit on top) with the keyboard
features built on it (herd mode with a which-key bar, an MRU `Ctrl+Tab` switcher, global summon,
prompt addressing, a cursor in the sidebar and dashboard, waiting tabs by age), and triage
(an **inbox** of everything waiting for you with `y`/`n` and replies that reach the agent
through its own API when the integration is installed, Allow / Deny on toasts, mute,
watch, auto-advance), and orchestration (spawn an agent in a tab or a fresh worktree with a
first prompt; a control API over the endpoint; `OverShell mcp` so an agent can oversee the
herd itself), and oversight (a **herd log** of every state change as JSON lines with a picker;
**changes while you were away** - the files an agent changed in its repository while you were
not looking, counted on the tab and listed), and appearance (modern and classic styles, twelve
palettes and your own in `palettes\`, live, with the terminals' colours from the palette on
request, a context bar and a compact density).

Not yet confirmed by a human: see the test card (`tools\Show-LinkTestCard.ps1`) and
[DESIGN.md 8](DESIGN.md#8-status).

A translucent terminal body, on by default (`"window": { "terminalOpacity": 0.85 }`; `1.0` for a
solid one) - the one thing the control
as Microsoft ships it could not do ([DESIGN.md 7.6](DESIGN.md#76-transparency-was-structurally-impossible-here-until-the-fork-1220)),
and the reason the control is now built by our fork ([DESIGN.md 12.20](DESIGN.md#1220-the-terminal-control-built-by-us-a-fork-as-a-distributable-and-the-body-goes-translucent)).

## Documentation

**[Screenshot tour](docs/GALLERY.md)** — follow a change from a test run through
browser preview and review, then find the same work again in Workspace Hub.

**[docs/TUTORIAL.md](docs/TUTORIAL.md)** - ten minutes, hands on: the window and the palette,
tabs, the look, an agent and what OverShell shows about it, herd mode, the inbox, views, the
prompt bar, spawning, leaving and coming back, the control API. In the palette: **Help:
Tutorial**. The first start says so above the first prompt.

**[docs/GUIDE.md](docs/GUIDE.md)** - the user guide: configuration and where it lives,
every setting, keys and commands, views and layouts, agents and integrations,
notifications, prompt bar, sessions, `overshell://`, skins, the command line,
troubleshooting.

**[Lua customization](docs/LUA.md)** — placement policies, native actions, events,
LuaLS setup and examples. See [programmable modes](docs/MODES.md) for Review,
project recipes, providers and the Neovim adapter.

**[DESIGN.md](DESIGN.md)** - what it is, why it is built this way, the architecture
decision behind embedding Windows Terminal, the configuration pipeline, field notes on
every non-obvious trap encountered, the herd-overseer plan (12), distribution and the
release pipeline (13), and the open/closed item list.

## Licence

MIT - see [LICENSE](LICENSE).
