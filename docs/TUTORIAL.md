# OverShell hands-on tutorial

Start at a PowerShell prompt. Open another tab, track down a failed command,
then run a job in one terminal from the other. You can do all three without
installing an agent or opening a project.

- **First ten minutes:** follow steps 0–2. Then try [changing a setting](#3-make-it-look-like-yours),
  [switching views](#7-four-views-of-the-same-tabs) or [leaving a job running](#10-leave-and-come-back).
- **Working with agents?** Start at [step 4](#4-run-an-agent-and-watch-it) for
  activity, the Inbox and conversations. [Step 11](#11-let-an-agent-oversee-the-herd)
  connects an MCP client.
- **Prefer a short demo?** [Open your first workspace](https://moaidhathot.github.io/OverShell/start/)
  or [try a checkout with a scripted client](../examples/brewday/README.md).

## 0. Install and start

Use OverShell 0.18 or newer on **Windows 10 build 19041+ or Windows 11**, x64
or Arm64. The exercises work with **Windows PowerShell 5.1** and **PowerShell 7**.

The [self-contained ZIP](https://github.com/MoaidHathot/OverShell/releases/latest)
includes the runtime. Extract the whole folder and open `OverShell.exe`. For
command-line examples, replace `overshell` with your executable, for example
`& 'C:\Tools\OverShell\OverShell.exe'`.

With the .NET 10 SDK and Desktop Runtime, you can instead install the global tool:

```powershell
dotnet tool install --global OverShell
overshell
```

Start in a new, interactive PowerShell tab. **Ctrl+Shift+N** opens the profile
picker if your default is another shell. On first launch, a short note above
the prompt points to the palette and the first workspace guide.

![PowerShell waiting at a prompt in the Brewday example](images/brewday/00-prompt.png)

> OverShell reads your Windows Terminal `settings.json` for the profiles, colour schemes and
> font. It changes nothing there.
> If your profiles are in **Windows Terminal Preview**, open the command palette and
> choose **Setting: Profile source** → **preview**. **Setting: Default profile** lets
> OverShell choose its own default. Both preferences live in OverShell's `settings.jsonc`.

## 1. The window, and the key that finds everything

**Do:** press `Ctrl+Shift+P`.

**You see:** the command palette - a search box with `>` in it and the list of every command,
its category, and the key bound to it on the right. Type a word (`tab`, `view`, `setting`) and
the list narrows; `Enter` runs the selected one, `Esc` closes. Everything in this tutorial is in
that list, so when you forget a key, this is the one to remember.

**Try:** `Ctrl+Shift+/` opens the keyboard map. Type `block.focus`. **Workspace**
and **Herd** show the two leaders. If your window manager owns Alt, check
**Alt-free**. **Vim motions** adds `h j k l` after the workspace leader. Both
options are live. `Esc` returns to the terminal.

![The workspace filter shows the focus commands with Vim motions turned on](images/shortcuts.png)

**Do:** press `Ctrl+Shift+Space`.

**You see:** the tab switcher: the same box without the `>`, listing the tabs with a preview of
the selected tab's screen on the right. With one tab it is a short list; it earns its key in
step 5.

The strip of tabs sits in the caption bar; the status bar at the bottom shows the active
tab's directory and, once there are agents, how many are working, waiting for you, or done.

## 2. Tabs that remember who they are

**Do:** press `Ctrl+Shift+N` and type part of a profile's name.

**You see:** a searchable profile picker, showing the default and the imported settings
file. Arrow keys select a row; Enter opens that profile and focuses its terminal; Esc
cancels. **New tab: &lt;profile&gt;** in the command palette opens a profile directly.
If you use Windows OpenSSH, look for **SSH - name** for explicit host aliases.
Profiles requiring elevation are skipped. Choose **Profiles: show source and
diagnostics** to see why a profile is missing. [Profile shortcuts](GUIDE.md#32-open-a-specific-profile-with-the-keyboard)

### Find a result without running the command again

**Do:** keep two PowerShell tabs open. In the first, run this one line, then
switch to the second before the six seconds are up:

```powershell
Start-Sleep 6; Write-Output 'Delivery: expected 5.00, got 0.00'; cmd /c exit 17
```

**You see:** the first tab marks an error. Only `cmd` exited. From the second
tab, press **Ctrl+Shift+L**, check **All terminals** and search for `exit 17`.
Check the command, folder and elapsed time. Choose **Copy output** to get the
delivery message. Visit the first tab to clear the mark. The command stays in
the list while you work.

![Command blocks with a failed delivery check selected and the output beside it](images/command-blocks.png)

**Try:** run `1..150 | ForEach-Object { "Receipt $_" }`. Press **Ctrl+Shift+U**,
turn on **Regex** and search for `Receipt 10[0-2]`. Press **F3** to step through
the matches, **F6** to focus the selected text, then **y** to copy it. **F5**
refreshes the snapshot. **Esc** returns to the live prompt.

Hold **Ctrl+Shift** and press **Page Up** to scroll the terminal itself.
**Ctrl+Shift+End** returns to the bottom. For a longer selection, press
**Ctrl+Shift+M** and use Shift+arrows, then **y**. [More ways to read output](OUTPUT.md)

**Do:** open several tabs, then make the window narrow.

**You see:** the tabs shrink and then scroll, while **+** (new default-profile tab) and
**⌄** (profile list) stay pinned beside them. **…** opens a menu with **Switch tab…**,
**New tab**, and **New tab with profile…**. Choose the last entry to open the same
searchable picker. In a side-list or rail layout, the creation/profile buttons stay
below the scrolling list. The button tooltips and menu show your configured shortcuts.

**Do:** `Ctrl+Shift+T` for a spare tab. In it, `cd` somewhere. Press `Ctrl+Shift+R` and type
a name, say `notes`. Press `Ctrl+Shift+G` and type a group name, say `writing`.

**You see:** the tab's label is `notes`, the strip shows a `writing` header over it, and the
status bar follows the directory as you `cd` - a plain PowerShell profile announces it from
the first prompt without any setup on your part. Close the tab (`Ctrl+Shift+W`) and open
another tab in the same directory: it has its own automatic name. Custom names belong
to individual tabs and return when those tabs are restored or reopened.

**Do:** `Ctrl+Shift+Z`.

**You see:** a new process opens with your tab's directory, label and group. Try closing
two spare tabs and pressing `Ctrl+Shift+Z` twice. The last one returns first.
Use **History** (step 10) to choose exactly what to bring back.

**Do:** `Ctrl+Shift+X`, then `Ctrl+Shift+A`.

**You see:** the tab's terminal moves into a window of its own and back. Nothing restarts and
the scrollback stays: the same terminal is re-parented. Tear-offs are for the agent you want
on the other monitor; they come back as tear-offs after a restart.

Dragging reorders tabs. `Ctrl+PgUp` / `Ctrl+PgDn`
cycle, and so do `Ctrl+Tab` / `Ctrl+Shift+Tab` - right and left as the strip shows the tabs,
wrapping at the ends, like Windows Terminal (`switcherMode: "mru"` makes `Ctrl+Tab` a
most-recently-used switcher instead: hold Ctrl, tap Tab, release to land).
If Alt is available, `Alt+1` … `Alt+9` jump by position.

**Do:** look for the small **tab hint** below a status dot. Press **Ctrl+Shift+Q**,
release the modifiers, then type that hint.

**You see:** the hints become prominent, a bar lists their tab names, and typing a
hint jumps straight to its tab. **Esc** cancels. Digits `1`–`9` come first, then letters;
larger sets use hints such as `01`. **Setting: Tab hints → on demand** hides the
markers until you start picking. **Direct tab hint shortcuts** can generate `Alt+A`
and similar bindings automatically. [The guide](GUIDE.md#tab-hints-pick-a-tab-without-searching)
covers configuration and rebinding.

### A temporary address and a quick detour

**Do:** right-click a PowerShell tab, choose **Set alias…**, and call it `build`. Switch to another
tab, open `Ctrl+Shift+Space`, type `@build`, then press **Shift+Enter**.

**You see:** the build terminal is interactive in an inset panel inside the existing
window, so your Windows tiling manager does not rearrange it. The main tab remains
selected underneath. Type or inspect what you need, then click the float's **X** or press
**Ctrl+Shift+H**. The float hides, the process keeps running, and input returns to your work.
**Ctrl+Shift+W** requests a close instead. Escape belongs to the terminal.

**Do:** use **Assign shortcut…** on that tab and choose **Toggle floating**. Your chosen
chord now opens/hides that same live tab even if you rename its alias. Closing the tab
releases both its alias and assigned shortcut; they do not return after a restart.

**Do:** press **Ctrl+Alt+Shift+T** for a scratch terminal. With **Alt-free**
enabled, use **Ctrl+Shift+;** then **Shift+N** instead. Use **Run a command in a scratch
float…** from the palette to run a one-shot command, or **Keep this tab** to preserve a
useful scratch shell in your session. The [guide](GUIDE.md#52-scratch-and-one-shot-terminals)
describes retention, exit policies, and configured shortcuts.

After several **Ctrl+Shift+J** attention jumps, **Ctrl+Shift+H** returns to the original
work. **Ctrl+Shift+K, L** remains the simpler last-tab switch.

### Run a command in the other PowerShell tab

Leave `build` at an empty prompt. From a **different** PowerShell tab in the
same window, check readiness, then run one command:

```powershell
overshell wait alias:build --prompt --timeout 10
overshell run alias:build -- 'Write-Output (6 * 7)'
```

**You see:** the first call reports `promptReady: true`. Review the proposed
input and choose **Allow once**. Look for `output` of `42`, `exitCode` of `0`
and a `runId`. In the palette, open **AI and client activity…** to see the
client, destination and command.

For a slower job, a timeout can leave you with `submitted: true` and
`completed: false`. Keep the returned `tab` and `runId` and **wait instead of
running it again**. [Try an intentional timeout and collect the result](AUTOMATION.md).

### Put files and a preview beside the shell

Press `Ctrl+Shift+;`, release it, then press `A`. Choose **Project explorer**.
Select a text file. Its preview follows the file selection while the terminal keeps
running. Press the same leader then an arrow to move between panes; `Esc` ends
navigation. Try `Z` after the leader to maximize a pane, then repeat to restore it.

![Project explorer with a file tree and a linked Markdown preview beside Git output](images/panes.png)

Running a development server? Use the leader then `E` in its terminal to
[review the change](MODES.md#review-a-change). The **Tests** panel reads a
report. Run your tests separately. Use the leader then `X` to hide the companions.

## 3. Make it look like yours

**Do:** `Ctrl+Shift+P`, type `opacity`, choose **Setting: Terminal body opacity**.

**You see:** a picker with the values the setting takes, the current one marked. Pick `0.7`.
The status bar says *Reloaded Terminal body opacity = 0.7 ...* and the terminal's background
lets more of what is behind the window through - acrylic, blurred. Text stays opaque. The
default is 0.85; `1.0` is a solid body. OverShell keeps the same material when inactive;
the unfocused-opacity setting can give inactive windows a different opacity.

**Do:** `Ctrl+Shift+P`, **Change a setting...**

**You see:** every setting the palette knows - theme, accent, backdrop, the view at start,
two-line tabs, what comes back after a restart, notification sinks, the summon key - each
with its current value and a line on what it does. Choosing one opens its values. Try
**Theme** = `light` and back.

Every change is one line written into `settings.jsonc`; the file is written from the
commented defaults the first time, so the line lands among its explanation and the rest of
the file is untouched. **Open settings.jsonc** (same menu) opens it in your editor, and
anything you type there applies live when you save - a typo keeps the previous values and
is reported in the status bar, it never leaves you without a terminal. `Open keybindings.jsonc`
is the same for keys: Windows Terminal's shape, later entries win, `"unbound"` removes a default.

## 4. Run an agent and watch it

### See a program ask for attention

Try the [PowerShell status example](GUIDE.md#live-program-status) before
starting an agent. Switch tabs while it runs. The tab shows progress and then
a request. Press **Ctrl+Shift+E** on that tab to see **program status (OSC
7501)**. Press **Esc** and answer the example in the terminal with **Enter**.
The status report doesn't turn PowerShell into an agent or enable replies.

![Checkout reports that it needs approval beside an ordinary PowerShell tab](images/program-status.png)

### Follow a conversation

**Do:** in a tab, start your agent - `opencode` is the example here - and give it something
to do that takes a minute. Switch to another tab (`Ctrl+Tab`).

**You see:** an open arc turns slowly around the dot while the agent works. It stays
still if animations are off or high contrast is on. On a two-line tab, `working`
leads the subtitle. When it needs you - a permission,
a question - the arc becomes a closed ring, the status bar counts *needs you*, and a toast
appears over the terminal in the tab you are looking at (with **Allow** / **Deny** when the
request can be answered). When the agent finishes while you are not looking, the dot turns
green and stays green until you look: *done* is unread until seen.

**Do:** `Ctrl+Shift+E` on the agent tab.

**You see:** the evidence: which harness was recognised and how (the command line, a
process below the shell, the title), the state and why, which rule decided, the session id
when one is known, the processes below the shell. Nothing is a guess you cannot inspect.

**Do:** `Ctrl+Shift+P`, **Integrations: install opencode** (or `overshell integrations install opencode`
in PowerShell), then use `/reload` in OpenCode V2 inside the tab.

**You see:** the states now come from the harness itself - exact, with the session id - and
the explain panel says *authority: integration*. OpenCode V2 gets a small `overshell-v2`
plugin directory with a per-client bridge; `uninstall` removes OverShell's files.
The session name becomes the large first line on the tab, with project and state below.
Two sessions in the same folder keep their task names. Identical names stay clean;
the tab selector shows small numbers to distinguish them when choosing a tab.
**Setting: Tab labels** selects session-first, project-first or harness-name labels.
The guide's [section 8](GUIDE.md#8-harness-integrations) has Copilot, Claude and Codex.

**Try:** go back to the terminal with the failed command from step 2. Press
**Ctrl+Shift+;**, release, then **Shift+E**. Choose the agent conversation.
Read the proposed question, folder, command and output. Edit or clear the
draft. Nothing is sent until you submit it. To pick a different failure, use
**Ctrl+Shift+L → Ask an agent…** on that result.

*Needs you* requires an explicit signal. An integration takes priority over a
current program report, which takes priority over detection from the screen
and other terminal signals. Silence alone never means a question.

## 5. Several agents: herd mode

**Do:** start a second agent in another tab (step 4), and a third if you like. Then press
`Ctrl+Shift+K` and let go.

**You see:** a hint bar under the terminal listing one key per action. Herd mode is one leader
chord, then single keys:

| Key | What |
|---|---|
| `b` / `B` | the next / previous tab **waiting for you** - the one that has waited longest first |
| `d` | the next tab that finished unseen |
| `j` / `k` | next / previous tab (these repeat: `Ctrl+Shift+K j j j` walks three tabs) |
| `1`-`9`, `l` | a tab by number; the last tab you were in |
| `n` `x` `r` `g` `e` | new, close, rename, group, explain |
| `i`, `p`, `/` | the inbox, the prompt bar, the tab switcher |
| `N` / `W` | spawn an agent in a new tab / in a fresh git worktree (step 9) |
| `L` / `D` | the herd log; what an agent changed while you were away (step 10) |
| `?` | the keys |

`Ctrl+Shift+J` outside herd mode is `b`: the tab that needs you, blocked first, the one that
has waited longest. The status bar's counters are clickable and do the same.

**Do:** switch to another application. When a tab needs you, press `` Win+` ``.

**You see:** OverShell comes to the front on that tab. Pressed while it is in front, it goes
away again. The key is a setting (**Setting: Summon key**).

## 6. Answer without visiting

**Do:** with an agent waiting on a permission, press `Ctrl+Shift+I`.

**You see:** the Inbox lists waiting tabs with a preview. Check the reply
route before acting. A supported permission can go through an integration
(such as OpenCode's permission API) or use the agent's configured keys.
When offered, `y` approves and `n` denies. For a text reply use `i` or `Tab`
and review the message before pressing `Enter`.

**Enter** on a row takes you to the terminal. Use it for a program-only
request: only the program itself can take your answer there. The Inbox,
toast buttons and broadcasts can't answer it for you.

Two more keys in herd mode: `m` mutes a tab (its dot still shows, nothing fires for it,
survives a restart) and `w` watches a tab for a pattern - a regular expression over its screen,
one notification when a row starts matching, again only after the row has gone. `BUILD
SUCCEEDED` in a plain shell is the classic.

## 7. Four views of the same tabs

**Do:** `Ctrl+Shift+2`, `Ctrl+Shift+3`, `Ctrl+Shift+4`, `Ctrl+Shift+1`.

**You see:**

- **Herd** - the terminal with a sidebar listing every tab grouped by project, the ones
  needing you first, with how long since they did anything. Press `Ctrl+Shift+K`, then `s`,
  and a cursor appears in the list: `j`/`k` move it, `Enter` switches, `Esc` returns to the
  terminal.
- **Dashboard** - one card per tab: state, label, project and branch, with a live rendered
  preview or a styled full-viewport snapshot. Colours and formatting are preserved, and
  the terminal keeps its original dimensions. The footer identifies the preview backend.
  Click a card once to open its terminal and dismiss any enlarged hover preview.
- **Zen** - the terminal alone, for focus; in the palette, type `zen` or `focus`.
- **Terminal** - back to the strip in the caption bar. `` Ctrl+Shift+` `` bounces between the
  last two views.

Herd, Dashboard and Zen are toggles: press a view's key again to return to the view you
came from. A view is a layout plus what the middle shows; the five-line layout files are
yours to edit ([guide, section 6](GUIDE.md#6-views-and-layouts)).

**Do:** in the Dashboard, hover over a card, or press `Ctrl+Shift+K`, then `c`, choose a
card with arrows and press `Space`.

**You see:** an enlarged, read-only preview. Hovering keeps your keyboard focus in place.
The keyboard preview supports arrows to change tab, `Enter` to open it and `Esc` to
return. `Ctrl+Shift+O` opens a preview from any view. **Setting: Dashboard previews**
chooses automatic live/styled previews, always-styled snapshots, or the legacy text
extract; **Enlarge previews on hover** controls mouse enlargement.

## 8. Say it once, to several

**Do:** `Ctrl+Shift+Enter`.

**You see:** a message composer under the terminal. `F2` chooses recipients and
`F3` chooses delivery. Start with **Draft** in a spare shell and type `echo hello`.
Press `Enter` in the composer. The text appears in the terminal. Press `Esc` and
then `Enter` in the terminal to run it.

`Ctrl+Shift+B` targets eligible agents. **When ready** waits independently for each
busy agent. `F6` previews recipients; `F4` opens the outbox. Try editing or
cancelling one waiting message. [How the four modes work](GUIDE.md#10-the-prompt-bar-and-snippets).

![The message composer in a narrow window with a working recipient](images/composer-tiled-light.png)

**Do:** with **Draft** selected, type `@2 echo hello` or `#writing echo hello`.
Press **F6** to preview recipients, then clear the draft. Groups can include shells.

**You see:** the bar echoes where it will go (`-> api, web`) before you press Enter. `@3` is a
tab by number, `@name` by label (a prefix is enough), `#group` a group, `@blocked` /
`@working` / `@done` by state, `@agents` / `@all`. A program's status alone
doesn't make it an agent recipient. Reusable prompts go in `snippets.jsonc` and
appear on the bar's menu and as `Snippet: ...` commands.

## 9. Spawn agents with their first task

**Do:** `Ctrl+Shift+K` then `N`.

**You see:** three questions - which harness (the ones with a known launch command), which
directory, and the first prompt. A tab opens, the agent starts, and the prompt is delivered
once the agent is up and waiting for input (through its integration when the plugin listens,
else pasted). Not before: a starting TUI is silent in places, so OverShell waits for the
harness's own idle marker, not for silence.

**Do:** `Ctrl+Shift+K` then `W`, in a tab inside a git repository.

**You see:** the same, in a fresh **git worktree**: the branch name you give, checked out beside
the repository as `<repo>-<branch>`, so several agents work on one repository without touching
each other's files. A workspace file (step 10) can carry a `"prompt"` per tab for the same
effect at open.

## 10. Leave, and come back

**Try with a spare workspace:** open the workspace switcher from the logo. Create a
workspace, run `$answer = 42` in a PowerShell tab, then choose **Hide and keep
running**. In the switcher, choose **Reconnect** and type `$answer`. The same
PowerShell process still knows the answer. Closing a persistent window normally
asks whether to hide or end it; you can remember a preference.

![The workspace switcher offers Reconnect for a background workspace](images/switcher.png)

**End workspace** stops its processes. Restoring from a snapshot launches new ones
in the saved directories. An agent with a known session ID can resume the same
conversation. Read [restore and resume](GUIDE.md#cold-restore-and-history) for
profile fallbacks, crash recovery and how to disable automatic resume.

**Closing one terminal?** With a job running, a request waiting or an unseen
result, **Ctrl+Shift+W** can ask first. **Keep open** is selected by default.
**End terminal** stops the process. Reopening a closed tab can't bring that
running job back.

![Close this terminal with Keep open selected for a pending approval](images/close-busy.png)

**Starting after a restart?** A cooperating local program can propose how to
reopen. Inspect its executable, folder and arguments. **Start fresh** opens
your normal profile. **Run once** starts a new process with the reviewed
arguments. Reconnecting to live work needs neither choice.

![A single-use program proposal with Start fresh selected](images/program-review.png)

To keep notes for later, use **Save for later** on a tab. Open **Workspace Hub** →
**Saved for later** to find that task by title, tag, collection or directory.

**Do:** `Ctrl+Shift+K` then `L`; then `D` on a tab whose agent finished while you were away.

**You see:** the **herd log** - everything that happened this run, newest first: tabs opened
and closed, every state change with its reason, every call for attention; `Enter` goes to the
tab. The same is on disk as one JSON line per event under `%LOCALAPPDATA%\OverShell\logs\`.
And the files the agent **changed while you were away** - `git status` in its repository
compared with the last time you looked, the tab's item saying *2 changed*, the list naming
them; `Enter` opens one.

**Do:** `Ctrl+Shift+P`, **Save tabs as a workspace** (`workspace.save`), give it a name.

**You see:** a `Workspace: <name>` command that opens that set of tabs - profile, directory,
label, group, an optional command to type and prompt to deliver - next to the open ones, and
a `workspaces\<name>.jsonc` file in your configuration root that syncs with your dotfiles.

**Try:** `Ctrl+Shift+;`, release, then `Shift+Z`. In **History**, search by project
or folder. Check a closed tab and a second one. **Reopen 2** adds them to the
current workspace. To recover only part of an earlier window, choose **Windows**
and check individual tabs on the right. In a narrow window press **Details** first.

![Choosing two tabs to recover from an earlier window](images/history-choose-tabs.png)

[History](HISTORY.md) also shows autosaves for the current workspace. The taskbar
jump list offers the five most recent sessions and your workspace recipes.

## 11. Let an agent oversee the herd

The integration in step 4 reports activity. **Connect your AI** gives a trusted
client tools to read terminal output, launch processes and work with panes.

1. Press **Ctrl+Shift+P → Connect your AI**. Choose OpenCode, Claude Code,
   GitHub Copilot CLI or Codex CLI. Review the command and executable path.
   **Set up** registers `overshell mcp` in the client's user settings.
2. Verify the connection. In OpenCode V2 use `/reload` and open `/mcps`.
   The entry lives under `mcp.servers`. [Setup and removal for each client](https://moaidhathot.github.io/OverShell/mcp/).
3. Ask **“Which OverShell modes can I use?”** Look for Review. Then ask:

> Find the PowerShell tab with alias `build`. Wait for its prompt. Run
> `Write-Output (6 * 7)` once and show me its output and exit code.

Review the destination and text. Choose **Allow once** to see the same `42`
as in step 2. Check **AI and client activity…** to compare the two requests.
For long jobs, the same client and conversation can call `overshell_wait`
with `tab` and `runId` from `overshell_run`. [Terminal tools](AUTOMATION.md#command-reference)
· [Control API](GUIDE.md#the-control-api-and-overshell-mcp)

## 12. Where next

- The [guide](GUIDE.md): [settings](GUIDE.md#3-settingsjsonc), [keys](GUIDE.md#4-keys-and-the-command-palette),
  [agents and detection](GUIDE.md#7-agents-what-overshell-sees-and-how),
  [integrations](GUIDE.md#8-harness-integrations), [notifications](GUIDE.md#9-notifications),
  [sessions](GUIDE.md#11-sessions-restore-resume-and-history), [themes, palettes and skins](GUIDE.md#13-appearance-styles-palettes-and-skins),
  [the command line](GUIDE.md#14-command-line), [troubleshooting](GUIDE.md#15-diagnostics-and-troubleshooting).
- `OverShell settings path` prints where your configuration and state live and which
  variable chose them; `OverShell integrations status` what is installed; `Ctrl+Shift+E` why
  a tab is in the state it is in. `OVERSHELL_TRACE_AGENTS=1` writes a trace of every decision
  to `%TEMP%\overshell-agents.log`.
- [DESIGN.md](../DESIGN.md) is the why behind every one of these decisions, and what was
  measured before each was made.

In the palette, **Help: Tutorial** opens [Your first workspace](https://moaidhathot.github.io/OverShell/start/).
**Help: User guide** opens the complete guide. For more exercises, see the [cookbook](COOKBOOK.md).
