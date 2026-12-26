# Customize OverShell with Lua

**For a tab beside the current one, set `tabs.newTabPosition` to `afterCurrent`.**
Use Lua when the answer depends on what you're doing, or when you want your own
commands, shortcuts, panels or responses to events. Save a file in `modes/`.
OverShell reloads it in the running window. No DLL or external Lua runtime is required.

For reusable packages with options, shared Lua helpers, update review and a
lockfile, see [Plugins](PLUGINS.md). The runtime is MoonSharp 2.0 with a restricted
Lua 5.2 library. Luau syntax, `io` and `os` are unavailable. Packaged scripts can
`require` their own helpers under `lib/`.

This guide covers **Lua API level 2** in OverShell 0.13.0 and later. The module format
stays at `overshell.version == 1`. Run `overshell doctor modes` with the matching
executable to see the API level and active placement policy.
See [modes and providers](MODES.md) for the original API, [the type library](../src/OverShell.Core/Resources/sdk/overshell.lua)
for editor signatures, and [the engineering notes](PROGRAMMABLE-WORKSPACE.md#tab-placement-and-lua-api-level-2)
for measurements and regression tests.

## Try a working example

Press **Ctrl+Shift+P**, choose **Install a Lua example…**, read the source on the
right, then press **Enter**. OverShell installs that file and missing editor support.
Existing modules are protected. Use **Open modes folder** to edit the copy.

![The example picker with the source of the Tab flow policy](images/lua-example-picker.png)

| Install ID | What to try |
|---|---|
| [tab-flow](blocks/modes/tab-flow.lua) | Open a tab while working with an agent. The rule chooses `projectEnd`; from an ordinary tab it uses the current ID. Scratch and one-shot terminals append. Explicit groups and control requests use the setting. |
| [tab-tools](blocks/modes/tab-tools.lua) | **Leader → V → N** opens a background sidecar in your directory. **V → B** jumps between two recently focused pages. **V → M** opens the native move picker. |
| [pulse](blocks/modes/pulse.lua) | **Leader → V → P** opens **Workspace pulse**. Choose **Refresh snapshot** after opening another tab. The same panel updates in place. |
| [studio](blocks/modes/studio.lua) | **Leader → V → S** combines file browsing and a custom notes provider. Try **Studio: Choose a document** to see a two-stage picker. |

**Leader** means press and release **Ctrl+Shift+;**, then press each following key
separately. The examples follow your configured leader. They can coexist. If you
already have a placement policy, merge the logic from `tab-flow` into that function.

```powershell
overshell settings path              # actual configuration root
overshell settings example           # list templates without installing
overshell settings example tab-tools # install just this one
overshell settings sdk               # install missing LuaLS types and JSON schemas
overshell doctor modes               # offline check, policy source, events, keys and commands
```

Use the executable containing API level 2. In an isolated workspace, **Help: About
OverShell** shows that window's configuration directory. Rename a file to
`NAME.lua.disabled` to remove its contributions. A successful code change resets
module-local variables. An identical write from an editor or sync client keeps
state and outstanding pickers. **Reload Lua and JSON modes** forces a fresh load.

### Editor setup

Open the configuration root as a workspace. Lua Language Server can index the
generated `sdk/overshell.lua` directly. If you edit only the `modes/` folder, add
the adjacent `sdk` directory to `workspace.library`. For example, in a `.luarc.json`
at the **configuration root**:

```json
{ "workspace.library": ["./sdk"] }
```

In a larger dotfiles workspace use the path relative to that workspace, or an
absolute path with forward slashes. Type `overshell.tabs.` or `ctx.new.` inside a
placement callback. Keep declarations outside `modes/`. For JSONC, use
`"$schema": "./sdk/settings.schema.json"` in `settings.jsonc` or
`"$schema": "../sdk/mode.schema.json"` in a mode file.

**Upgrading the types:** `settings sdk` fills missing files only. Move your old
`sdk` folder aside, run the command again and merge any personal edits. Restart
the language server if it has cached an older declaration.

## Choose where a new tab goes

Right-click **+** for a one-off position. Choose **Change new tab position…**
there, or **Setting: New tab position** in the command palette, to save a default.
The check marks the saved setting. The highlighted row is the next choice.
The previews use the same insertion calculation as a real open.

![Seven insertion previews. C is active and the plus sign shows the new tab.](images/tab-position-picker.png)

Merge this into `settings.jsonc`. The keyboard options are optional. `altFree`
moves built-in Alt chords to the workspace leader for window managers such as
Shubbak. `vimNavigation` adds leader → H/J/K/L for panes. Space stays available
to Neovim. Check personal overrides in **Ctrl+Shift+/**.

```jsonc
{
  "tabs": { "newTabPosition": "afterCurrent" },
  "keys": {
    "leader": "ctrl+shift+semicolon",
    "altFree": true,
    "vimNavigation": true
  }
}
```

| Strategy | Rule for a fresh tab | Preview |
|---|---|---|
| `start` | First in the strip, joining the first group, or first in the requested group | `+ A B C D E F` |
| `beforeCurrent` | Immediately before the source, inheriting its group | `A B + C D E F` |
| `afterCurrent` | Immediately after the source, inheriting its group | `A B C + D E F` |
| `groupStart` | First in the requested or source group | `A + B C D E F` |
| `groupEnd` | Last in the requested or source group | `A B C D E + F` |
| `projectEnd` | After the last matching worktree in visual order, falling back to a matching directory | `A B C D + E F` |
| `end` | Append in creation order; the built-in default | `A B C D E F +` |

The example uses group B–E and project C–D. Group headers stay together, including
the ungrouped run. Appending an ungrouped terminal can therefore put it before a
later named group. Use `{after = last.id}` to join the last **visible** group.
An explicit group restricts placement to that group; `group = ''` requests no
group. When the source is in a different group, `beforeCurrent` uses the beginning
of the requested group and `afterCurrent` its end. A missing source or unmatched
project normally appends. Worktrees are compared by root path, not folder name.

OverShell chooses the slot **before publishing a new tab**. Precedence:

1. Explicit `position` on a request, a one-off command, or the **+** menu.
2. One installed Lua placement callback, if present.
3. `tabs.newTabPosition`.
4. `end` if the setting is missing or unrecognized.

Duplicates normally go beside their source. A duplicate starts a **new shell**
of the same profile in the same directory. It does not clone a running process
or agent conversation. Restoration, History, workspace recipes, live attachment
and transfers use their own ordering. Opening an existing reusable app doesn't
move it. A split adds a pane to its page, so it doesn't take a `position`.

### A placement policy

Install one rule in `modes/placement.lua`. This example sends background work to
the end, opens regular shells near the source and leaves the rest to the setting.

```lua
local s = overshell
if (s.apiLevel or 1) < 2 then return end

s.tabs.placement(function(ctx)
  if ctx.controlled or ctx.new.group ~= nil then return nil end
  if not ctx.new.activate then return 'end' end
  if ctx.current and ctx.new.app == 'terminal' then
    return {after = ctx.current.id}
  end
end)
```

`ctx.tabs` is a one-based list in visual order. `ctx.current` is the placement
source when it has a visible tab. Its `ctx.id` and `ctx.tab` are the source pane
and page IDs. `ctx.new` contains `cwd`, `app`, optional `profile`, `label` and
`group`, plus `reason`, `scratch`, `oneShot`, `activate` and `floating`. The context
also includes `controlled`, `settings`, `workspace`, `instance` and `view`.
Use these values, `tabs.list/current/get`, `settings.get/list` or
`workspaces.current` here. Other catalogs are available in ordinary callbacks.

Return a strategy, `{before = id}`, `{after = id}` or `nil`. The callback runs on
a worker with a 100,000-instruction limit. Native creation waits at most 40 ms for
the result and never queues behind another callback. A busy VM, timeout, error,
invalid return value, inaccessible or stale anchor, or an attempted action uses
the setting. A late answer cannot rearrange the new tab. Keep the rule small and
read-only. A second rule is a load error identifying the first file.

For an **explicit** request, a missing anchor, a conflicting group or a malformed
position is an error. The host never silently picks a tab with a similar name.

## Live identities and snapshots

| Value | Meaning |
|---|---|
| `ctx.id` | Originating block. For a shell this is also the terminal ID. `self` in an open or management request resolves to this block. |
| `ctx.tab` | Layout page containing that block. Splitting a page adds another block ID. |
| `ctx.current` | Selected strip page at invocation, if available. It can differ from `ctx.tab` for an event. |
| `tab.block`, `tab.panes` | The selected pane ID on that page and all its pane IDs, including inactive stack members. |
| `tab.index` | One-based position for display. Reordering and closing tabs changes it. |
| `ctx.window` | `main` or a detached window ID. |
| `ctx.workspace`, `ctx.instance.id` | Running instance name and its live generation ID. Recipe names are separate. |

Use live IDs for actions. A tab label, hint, position and agent session identifier
are different things. Page IDs belong to this layout and can change when a UI is
rebuilt. Query again after attachment. Check for `nil` if you retain an ID between
callbacks. Moving a tab carries its complete pane tree, keeping the same terminal
processes. To move one leaf between pages, use `panes.move` instead.

Reads return copies, and actions are queued. Reading `tabs.list()` immediately
after `tabs.open()` in the same callback returns the **original** snapshot. Use
`tab.opened` for the new ID. `ctx.input` contains arguments and `ctx.data` contains
the event payload. `ctx.focused`, `ctx.controlled`, `ctx.cwd`, `ctx.app`, `ctx.title`,
`ctx.session` and the [companion context](MODES.md#context-and-events) help decide
what to do. Use dot calls: `s.tabs.list()`, not `s.tabs:list()`.

## Commands and actions

Register at file scope. Query and act inside a command, mode or event handler.
For example, save this as `modes/pair.lua` and run **Pair: Open a test shell**:

```lua
local s = overshell
s.commands.register {
  id = 'test-shell', name = 'Pair: Open a test shell',
  keys = '<leader>vt', allowControl = false,
  run = function(ctx)
    local here = s.tabs.get(ctx.id)
    if not here then return s.ui.notify('Choose a visible tab first.') end
    s.tabs.open {label = 'Tests', cwd = ctx.cwd, activate = false,
                 position = {after = here.id}}
  end
}
```

This registers `lua.test-shell`. Use `mode.register` for a command also available
in the mode picker and as `mode.ID`. `commands.register` is an alias of `command`.
Both accept [input contracts](MODES.md#registration), a description and an optional
key sequence. `keymap.set` accepts a command ID or a callback. The user's
`keybindings.jsonc` takes priority. Native commands also work directly in JSONC:

```jsonc
[
  { "keys": "<leader>vi", "command": "tab.new.beforeCurrent" },
  { "keys": "<leader>vj", "command": "tab.new.projectEnd" }
]
```

### Tabs and panes

| Call on `overshell` | Result or action |
|---|---|
| `tabs.list()`, `tabs.current()`, `tabs.get(id)` | Visible strip pages, selected page or a page by its own ID or a member ID. A page describes the header, group, pane IDs and the selected pane's directory, profile and agent state. |
| `tabs.open{…}` | Open a terminal. Optional `profile`, `cwd` (defaults to the caller), `label`, `alias`, `group`, `position`, `activate` (default true), `scratch`, `restore`, `history`, `onExit`. A foreground command can supply `command`, `prompt` or a one-shot `process={executable=…, arguments={…}}`. Omit `arguments` when empty. |
| `tabs.duplicate(id, options)` | Duplicate the indicated shell, or the page's selected shell, with optional `activate`, `label`, `group` and `position`. A different explicit group wins over implicit adjacency. |
| `tabs.move{id=id, position=…}` | Move the live page. `start` / `end` go to the visible edges. An anchor joins its group. `groupStart` / `groupEnd` stay in the moved page's group. |
| `tabs.focus(id)`, `tabs.rename(id, name)`, `tabs.group(id, name)` | Select, rename or group the page. Clear the name with `''` or `nil`. |
| `panes.list([pageId])`, `panes.current()`, `panes.get(id)` | Query all accessible panes or just one page. Includes hidden, pinned, detached and floating blocks. `current()` means the originating pane. |
| `panes.split{…}` | Fresh terminal by default. Accepts [open fields](MODES.md#actions), `source`, `direction` (`left`, `right`, `above`, `below`), `size` such as `'40%'` and `activate`. |
| `panes.move{id=…,to=…,direction=…,size=…}`, `panes.stack(id,to)`, `panes.swap(id,direction)` | Move one block, stack it with another block, or swap neighbors. `to` can name a block or page. |
| `panes.resize(id, '35%')`, `panes.balance(id)`, `panes.maximize(id)` | Resize, balance or toggle maximization. |
| `panes.focus(id)`, `show`, `hide`, `float`, `detach`, `promote` | Manage a live block. Promoting unlinks a companion. Hiding follows the app's keep-alive policy. |

Use `s.open{app='…', presentation={mode='tab'}, position='start', new=true}` for a
fresh app tab. `s.smart{target='README.md', …}` routes a file or URL. Use the
existing [block actions](BLOCKS.md#cli-control-api-and-mcp) for provider-specific work.

### Windows, workspaces, projects and agents

| Call | Result or action |
|---|---|
| `windows.list()`, `current()`, `get(id)`, `focus(id)` | Windows in this workspace. Focus `main` or a live detached window. |
| `windows.open()`, `windows.detach(paneId)` | Start a new terminal window here, or detach an existing block. |
| `workspaces.current()`, `workspaces.list()` | Current instance, then other eligible live instances from the same host pool. Isolated, temporary and controlled callers see only their instance. |
| `workspaces.focus(instance.id)` | Focus or reattach to that generation. If the workspace name was recycled the action fails. |
| `workspaces.recipes()`, `workspaces.open(nameOrSlug)` | List or open personal `workspaces/*.jsonc` recipes here in their declared order. |
| `projects.current()`, `projects.list()` | Current folder or worktree and distinct project roots represented by the snapshot. Fields: `id`, `name`, `root`. |
| `projects.tasks()`, `projects.task(id)` | List task IDs and run an approved task in this project. |
| `projects.workspaces()`, `projects.open(id)` | List and open recipes from the [approved project](MODES.md#project-configuration), distinct from personal recipes. |
| `agents.list()`, `agents.current()`, `agents.get(id)` | Agent panes, including `state`, `harness`, `needsAttention` and optional `session` and `summary`. Use the pane ID. |
| `agents.focus(id)`, `agents.open{harness='…', …}` | Visit a live agent or start one from its installed launch rule. Optional `prompt`, `cwd`, `profile`, `label`, `alias`, `group`, `position`, `activate` and `scratch`. |

### Commands, settings and UI

`commands.list()` and `commands.get(id)` return `id`, `title`, `category` and
optional `keys`. `keymap.get(id)` gives the first resolved chord. Use a full ID
with `commands.run('tab.new', {position='groupEnd'})` or
`commands.run('lua.test-shell')`. Nested Lua calls expand before UI work with
the same origin and control policy.

`settings.list()` returns a map keyed by dotted paths. `settings.get(path)`
returns one value. `settings.set(path, value)` validates through the setting picker
and saves a JSONC edit, including when the requested value is `false`. The file
watcher applies the edit. `settings.get('view')` is the **startup** view; use
`ctx.view` and `ui.view('herd')` for the live view. Available paths:

* `tabs.newTabPosition`, `tabs.labelMode`, `tabs.aliasDisplay`, `tabs.twoLine`,
  `tabs.showHarnessGlyph`, `tabs.showDuplicateIds`, `tabs.showPickerNumbers`
* `keys.leader`, `keys.altFree`, `keys.vimNavigation`, `keys.hints`
* `theme`, `style`, `density`, `view`, `window.terminalOpacity`, `window.backdrop`
* `attention.order`, `attention.presentation`, `dashboard.previewMode`, `dashboard.hoverPreview`

`ui.notify(text)` shows a short status message. `ui.panel{…}`, `ui.open{…}` and
the original callable `ui{…}` use [declarative panels](BLOCKS.md#panels).
`ui.pick{…}` continues via `pick.result`. `ui.feedback{…}` opens the feedback
editor for a linked companion. The [pulse example](blocks/modes/pulse.lua) shows
how to handle a submit and refresh the same panel.

![Workspace pulse showing four other tabs, two agents, Build working and Release notes waiting](images/lua-workspace-pulse.png)

## Events and safety boundaries

```lua
local s = overshell
s.tabs.on('moved', function(e)
  local tab = e.data.tab
  s.ui.notify(tab.title .. ' moved to #' .. tab.index)
end)
s.agents.on('stateChanged', function(e)
  if e.data.to == 'Blocked' then s.ui.notify(e.title .. ' needs you') end
end)
```

`events.on` aliases `on`. Each module can register one listener per event name.
Events run after the originating UI operation. Match `ctx.id`, `ctx.tab`, `ctx.key`
or `ctx.app` rather than assuming the source still has focus.

| Event | Payload and timing |
|---|---|
| `workspace.ready` | Once when the window owns the workspace. `data.reconnected` indicates a live reattachment. A staged UI waits for commit. File reloads and moves into an existing workspace do not replay it. |
| `tab.opened` | A fresh strip page, including a duplicate. `data.tab` is its description and `data.reason` identifies the opening path. Startup reconstruction and transfers are not new-tab automations. |
| `tab.focused` | A different strip page was selected. `tabs.on('activated', fn)` is an alias. Use `panes.on('focused', fn)` for pane input. |
| `tab.moved`, `tab.grouped`, `tab.renamed` | A page move, group edit or explicit name edit. `data.tab.index` is its new position; `data.from` is the previous position on local moves. |
| `tab.closed` | The last description in `data.tab` when the final block on the strip page closes. Notifications and script state only. No substitute source is chosen. |
| `agent.stateChanged`, `agent.completed` | `data.from`, `data.to` and `data.at` on a transition, or a Done notification. Use `agents.on('stateChanged', fn)` or `agents.on('completed', fn)`. |
| `settings.changed` | Settings, keybindings or agent definitions reloaded. Read the new snapshot. Also `settings.on('changed', fn)`. |
| `command.finished` | [Integrated shell](GUIDE.md#shell-commands) reported a result. `data.command` is the rendered command when available, `data.exitCode` the reported status when known, and `data.durationMs` elapsed milliseconds. No command output in this event. |

`command.finished` works for short commands too. It isn't replayed on reconnect.
For a handler that reads a report, see the [Test receipt plugin](PLUGINS.md).
The [CLI event stream](AUTOMATION.md#watch-without-reading-the-screen) is separate:
it omits command text. Use `run` and `wait` when a caller needs the actual output.

`tabs.on('opened', fn)` subscribes to `tab.opened`; plain `on('opened', fn)`
subscribes to each block. See the [block and companion event list](MODES.md#context-and-events).
Notifications can be coalesced or dropped if the source closes. Don't use them
as a durable log. Recursive deliveries are bounded.

* A **foreground command** can perform all supported local actions. A handler
  that finishes after the user changes tabs is treated as background work.
* **Events and background callbacks** cannot focus, hide or close a pane, change
  views or settings, run native commands or start an agent via `agents.open`.
  Local tab opens and duplicates are backgrounded. Direct command, process and
  prompt fields on `tabs.open` require foreground use. User pickers and confirmed
  feedback retain their interactive contracts.
* **Controlled requests** (including modes called through CLI, HTTP or MCP) also
  exclude private blocks, omit page rows with a private member, and have no
  command or personal-recipe catalog. Use the controlled `open` API for providers
  that allow it. Direct `tabs.*` mutations are local. `allowControl=false` also
  applies to nested calls. Project code needs explicit revision approval.
* The restricted MoonSharp VM sees data, never WPF objects. Use trusted personal
  scripts: they can invoke installed tools. No `io`, `os` or CLR access. Only an
  approved [plugin](PLUGINS.md#package-format) can `require` its own `lib/` helpers.
  Budget: 128 contributions per module, 128 snapshot queries per callback,
  100,000 VM instructions, 32 actions including nested calls, four nested command
  levels and eight event hops. Store a list locally before looping over it.
* Layout and tab actions run as a batch before native commands, settings edits,
  notifications, tasks and pickers. A failed layout batch discards new blocks and
  restores existing geometry, names, groups, order and focus. External process
  effects, updates inside providers and later actions are not transactional.

## Troubleshooting

* **The rule doesn't run:** look at **Setting: New tab position** and `overshell
  doctor modes`. A one-off placement skips the rule. A Lua file with a syntax
  error keeps the last working live catalog; on a cold start the built-ins remain
  available. Check the status line and trace for the filename and failure.
* **A command is missing:** check the file's extension, unique registration ID
  and the window's configuration root. Commands are `lua.ID`, modes are `mode.ID`.
  Use `Ctrl+Shift+/` for the live keymap. `settings validate` checks definitions
  offline without opening terminals or running commands.
* **A tab lookup returns nil:** it may have closed, left the strip or been filtered
  by control policy. Use `panes.get(id)` for a block in a detached or hidden page.
* **A project list is empty:** check **Project: Review trust…** in that directory.
  Editing the project's definitions requires a fresh review.
