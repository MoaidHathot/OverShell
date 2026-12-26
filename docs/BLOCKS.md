# Apps, blocks and companions

An **app** is an installed definition. A **block** is a live instance, such as a
terminal, a browser or a report. A tab can contain many blocks. An **intent** names
the job to do; your provider preference chooses the app. A **companion** is a block
linked to a source. A [mode](MODES.md) combines these operations with commands and
event handlers. For the full workflow try [Review changes](MODES.md#review-a-change).

## Try it

Open **Project explorer** from the workspace leader then `A`. The left terminal,
the file tree above and the preview below it are three blocks in one tab. Choosing
another file updates the linked preview. Each pane can be focused independently.

![Project explorer: terminal on the left, files and Markdown on the right](images/panes.png)

From a terminal in **this build** of OverShell, using the matching executable on PATH:

```powershell
overshell app list
overshell app open project-explorer
overshell app toggle project-tools
overshell app toggle lazygit --cwd .
overshell open README.md --right
overshell open src/OverShell.Core/Blocks/AppCatalog.cs:24:5 --below
overshell open files.preview --path README.md --right --size 40%
overshell open web.browse --url http://localhost:5173/checkout --companion checkout --background
overshell mode inspect
overshell mode review --url http://localhost:5173/checkout --plan 'Check totals'
overshell pick files --multiple --json
overshell block list
```

Use the example file paths from the repository root. Start your dev server separately.
Use the same preview command again after an edit:
the same source and key reuse the live page. Normal hot reload belongs to your dev
server. The bubble on a linked pane opens **Feedback**: enter a comment, optionally
include the URL and screenshot, mark it up or drag a crop. Send to the original
agent or prepare a draft for a plain terminal. Sending checks that the live target
and conversation still match. A page has no direct access to terminal input.

The CLI targets the terminal's own relay even after a move. From outside, specify
`--instance NAME` and optionally `--host POOL` or use the main endpoint. A CLI
invocation normally returns JSON. `--background` leaves keyboard input with the user.
CLI, HTTP and MCP workspace operations require `endpoint.control` and
`blocks.allowControl`; both default on. The offline settings and doctor commands
work without a running window.

### Keyboard and mouse

![A live LazyGit terminal floating above its original shell](images/lazygit.png)

Toggle this panel with `Ctrl+Shift+;`, then `L`, `G` (`G` alone after the leader
with Vim motions). LazyGit must be on PATH. Show it again in the same worktree to
return to its running process. See the [full tour](GALLERY.md) for other layouts.

**Ctrl+Shift+/** opens the searchable keyboard map. **Workspace** shows your actual
app, mode and pane shortcuts. Press the workspace leader (`keys.leader`, default
**Ctrl+Shift+;**), release it, then:

| Key | Action |
|---|---|
| A / B | Open an app / switch block, including hidden ones |
| Shift+A / M | Manage apps and modes / choose a mode |
| E / X | Run the shipped Review mode / hide or restore mode companions |
| Shift+E | Choose an agent and review a [draft about the terminal's most recent failure](OUTPUT.md#ask-about-the-failure) |
| O / Shift+F / Shift+T | Smart Open / choose files / run a project task |
| R / D | Split right / below |
| Arrows / Shift+arrows | Focus / swap with the neighboring pane, repeatable |
| H J K L / Shift+H J K L | With **Vim motions**, focus / swap left, down, up or right, repeatable |
| N / P | Next / previous pane, repeatable; Escape leaves the sequence |
| Q / T | Pick a visible pane by hint / stack with another block |
| = / U / Shift+U | Balance panes (the `plus` key) / undo / redo layout changes |
| Z | Maximize the pane or restore its layout |
| Shift+Z | Search [History](HISTORY.md) for closed tabs, panels and windows |
| C / S | Add a companion / switch companions |
| W / F | Browser / preferred file browser |
| L then G | Toggle LazyGit in this worktree. With **Vim motions**, use G instead. |
| / | Show pane shortcuts and run one |

In the map, **Alt-free** moves tab, float and workspace shortcuts under the same
leader. **Vim motions** yields both leaders to the focused editor when Vim or
Neovim is detected. The two settings are independent. See the
[profile guide](GUIDE.md#leaders-alt-free-shortcuts-and-vim-motions) for all alternatives.

The **⌄** beside **+**, tab context menu, and **…** in pane headers lead to the same
commands. Drag a divider to resize; double-click to balance. Drag a pane header or
stack entry to a pane edge to split, its center to stack, a tab to join that stack,
empty tab-strip space for a new tab, or outside the window to detach. The highlight
previews the drop. **Esc** cancels. Right-click a stack entry for actions; middle-click
closes that entry. The overflow chevron lists titles when space is tight.

**Ctrl+Shift+W** closes the focused block. A busy terminal or an unread result
can prompt for review; **Keep open** is selected. **Ctrl+Shift+Z** reopens
eligible content near its former position with a new process for a terminal.
**Ctrl+Shift+F** finds text in supported hosts. **Ctrl+Shift+U** searches
terminal buffers. **Ctrl+Shift+L** shows [command blocks](OUTPUT.md), the
recent commands and results inside a terminal, rather than the pane layout.
**Ctrl+Shift+H** returns to the source or dismisses the foreground float. Promote to
make an independent tab. Closing a detached block window brings its content back to
the main window. A single pinned pane can stay alongside the active tab. Use
**Open with…** for an explicit provider or
**Choose default app for an intent…** to save your choice. The dashboard includes
app launch cards; terminal cards still use live/styled previews.

Use a float's top grip to move it and its bottom corner to resize. The frame snaps
near workspace edges. **Roll up** puts it in the tray, **Keep in tray across tabs**
keeps it there when you switch to the workspace, and **×** hides it. With several
floats, click a lower panel or its tray entry to raise it. The top panel is interactive;
lower layers show a terminal preview or a clickable title while the sessions keep
running. This avoids overlapping native terminal and browser windows.

## Configure

Run `overshell settings path` to locate the configuration root. Add `apps/<id>.jsonc`,
`intents/<id>.jsonc` and `companions.jsonc` there. An omitted ID comes from the file
name. IDs are short, case-insensitive identifiers with dots, dashes or underscores.
Save to reload. Bad definitions are diagnosed; a failed live reload retains the
previous catalog. Changes affect new instances. A user app replaces its bundled
definition. [Example files](blocks/) are opt-in. The bundled
[Project explorer](../src/OverShell.Core/Resources/apps/project-explorer.jsonc) and
[Project tools](../src/OverShell.Core/Resources/apps/project-tools.jsonc) are working
layout and panel recipes you can copy into `apps/` and edit.

In **Apps & modes** you can create terminal apps, edit definitions, bind shortcuts,
set defaults and adjust placement and reuse. Use **Save focused block as an app…**,
**Save tab layout as an app…** or **Copy block definition** for a reusable recipe.
This captures installed provider IDs, eligible file/URL inputs, splits, stacks and
connections. Use **Save tabs as a workspace…** for a whole window. For debugging,
try `overshell doctor apps`, `overshell doctor intents`, `overshell app explain lazygit`
and `overshell settings validate`. `overshell settings sdk` installs local schemas.

```jsonc
// settings.jsonc (merge with existing preferences)
{
  "blocks": {
    "newTab": "terminal",             // app ID; null uses the imported default profile
    "startup": "project-explorer",    // when there is no previous work to restore
    "allowControl": true,
    "allowRemoteWeb": false,
    "floatDim": 0.29,                  // 0–1
    "compactHeaders": false,
    "autoHideActions": false,
    "suspendAfterSeconds": 60,         // 0 disables automatic browser suspension
    "shortcuts": { "app.toggle.project-tools": "<leader> v p" },
    "workspaceDefaults": { "work": { "files.browse": "builtin.files" } }
  },
  "intents": {
    "files.browse": { "default": "yazi", "fallback": "builtin.files" }
  },
  "openRules": [
    { "match": { "extensions": [".cs", ".lua"] }, "intent": "files.edit", "presentation": "right" }
  ]
}
```

An **intent** is a named operation. An **app** provides zero or more intents.
Resolution uses an explicitly requested app, otherwise the named instance's override,
your default, the fallback, then the first available provider. An unavailable explicit
choice returns an error. Discover contracts with `overshell intent list` and
`overshell intent describe files.browse`. A custom intent can declare `inputs`, e.g.
`"environment": { "type": "string", "default": "local", "required": true }`.
Types: string, path, url, boolean, number, integer, object and array. Set `input` on
the app itself for direct launch defaults. A [trusted project](MODES.md#project-configuration)
can supply additional apps, intents, defaults, rules, tasks and workspace recipes.

| Intent | Bundled provider or preset |
|---|---|
| `terminal.open` | `terminal` (imported default profile) |
| `web.browse` | `browser`, accepts `input.url` or an inline `input.html` string |
| `files.browse`, `files.pick` | `builtin.files` with filtering, navigation, native file drag/drop and multiple selection; optional `yazi` for browsing or choosing files |
| `files.edit` | `neovim` (`nvim` on PATH) with optional `line` and `column` |
| `files.preview`, `image.view`, `markdown.preview`, `data.inspect` | `builtin.preview`: file watching, pan/zoom for common bitmap formats, native Markdig Markdown with links, tables and fences, JSON/JSONC/YAML trees with Copy path |
| `code.view` | `builtin.code`, highlighted source with one-based `line` and `column` targeting |
| `git.diff` | `builtin.diff`, tracked changes against HEAD plus untracked filenames. Pick a new text file to preview its content. Optionally choose `lazygit` as the provider. |
| `git.manage` | `lazygit`, requires the executable on PATH |
| `tests.inspect` | `builtin.tests`, JUnit XML or TRX report, searchable outcomes and details |
| `image.compare` | `builtin.compare`, `before` and `after` image paths, slider, side-by-side and pixel diff |
| `table.view`, `logs.view` | `builtin.table` reads CSV/TSV; `builtin.log` follows recent lines in a log or JSONL file |
| `database.view` | `builtin.database`, read-only SQLite schema and rows. Double-click a table or view, press Enter or choose **View rows**. **Tables** or Backspace returns to the schema. |
| `document.view`, `diagram.view` | `builtin.pdf` and `builtin.diagram`, local PDF and offline Mermaid diagrams using WebView2 |
| `notebook.view` | `builtin.notebook`, read-only Markdown and code cells from `.ipynb` |
| `http.request` | `builtin.http`, explicit **Send**, JSON request body, response and in-memory history |
| `resources.view` | `builtin.resources`, process IDs, CPU and working sets, counting a shared process only once |
| `project.inspect`, `ui.show` | `project-tools`, `builtin.ui` |

The **host** renders the app. `terminal` accepts a `profile` and/or a real `process`
with `executable` and `arguments` (an argv array). Relative executable paths containing
a slash resolve under the config root. Examples: [LazyGit](blocks/apps/lazygit.jsonc),
[custom intent](blocks/intents/project.inspect.jsonc). Placeholders include `{context.cwd}`,
`{context.gitRoot}` (cwd outside Git), `{context.project}`, `{context.block}`, `{configDir}`
and `{input.name}`. OverShell substitutes values once per argument. Executable names
are installation settings. Treat configured commands, native DLLs and data sources as
trusted code. For a TUI, `onExit` is `closeOnSuccess`, `closeAlways` or `keep`.

`instance.scope` accepts `global` (this instance), `window`, `tab`, `block`,
`directory`, `worktree` or `new`. `reuse:false` or `app new` creates a fresh copy;
`keepAlive:false` closes on hide. `presentation.mode` accepts `floating` (width/height
percentages), `split` (left/right/above/below and size), `tab` or `detached`.
Split sizes are 5–95%; float dimensions are 5–100%. `host:layout` nests `horizontal`
(left/right) and `vertical` (top/bottom) splits and `stack` groups. Each
child can itself be a split or provide `app`, `intent`, `input`, `title`, `id`, `size`.
Use distinct local IDs for connections. App expansion checks recursion and provider
eligibility first. A workspace can name a whole layout as a tab, see
[web.jsonc](blocks/workspaces/web.jsonc).

Every app registers `app.open.ID`, `app.toggle.ID`, `app.new.ID`; every intent registers
`intent.open.ID`. Add your own shortcut in `keybindings.jsonc`:

```jsonc
[
  { "keys": "<leader> v g", "command": "app.toggle.lazygit" },
  { "keys": "<leader> v f", "command": {
    "action": "block.open", "intent": "files.browse", "presentation": { "mode": "split", "direction": "left", "size": "32%" }
  } }
]
```

In Neovim you can keep your own leader. For commands, a multi-file picker and mode
calls, install the [Neovim adapter](MODES.md#neovim). A single binding also works:

```lua
vim.keymap.set('n', '<leader>lg', function()
  vim.system({'overshell', 'app', 'toggle', 'lazygit', '--cwd', vim.fn.getcwd()})
end)
```

### Smart Open, pickers and previews

Try **O** after the leader, `overshell open .`, `overshell open README.md` or
`overshell open 'source file.cs:15:8'`. **Ctrl+click** a recognized path or web link
in a terminal to route it; **Ctrl+Shift+click** opens it beside the source. An existing
path wins over an identically named intent. The first matching `openRules` entry
wins. Combine `scheme`, `host`, `extensions` arrays and a `directory` boolean in
`match`. A rule names an `intent` and optionally an `app` and a placement (`left`,
`right`, `above`, `below`, `floating`, `tab`, `detached`). In the absence of a rule,
directories open the preferred browser for files, locations open the source viewer,
and known extensions use the matching intent. `.trx` and `.junit` open as test
reports; for ambiguous `.xml` files use `overshell open tests.inspect --path suite.xml`.

`overshell pick files --multiple` waits for a person to choose files and prints
one path per line. Add `--json` for `requestId`, `path` and `paths`. Cancellation
returns exit code 3 (`cancelled:true` with `--json`). Use `--app yazi` for Yazi's
chooser. `overshell pick ui.show --content docs/blocks/checklist.jsonc --json`
returns form fields and `button` directly to the requester. The source can have
one pending picker; closing it or changing its session cancels the request. The
default timeout is 110 seconds; `--timeout` selects 1–115 seconds. The host owns
temporary chooser files and removes the picker on completion.

When a terminal prints a loopback HTTP(S) address with a port, select the port in
the status bar to open it beside the source, floating or in a tab. **Always for this
terminal** opts in to automatic background previews; **Toggle automatic local
preview for this terminal** turns the behavior on or off. Detection uses terminal
output. A new conversation clears the detected address.

**Ctrl+L** focuses the browser address. The responsive menu has Fit pane, 390×844,
768×1024, 1440×900, custom dimensions (200–4096 CSS pixels per side), a separate
mobile companion, full-page PNG capture and baseline comparison. The presets change
the CSS viewport, not the device or user agent. Browser actions include history
navigation, find, zoom and developer tools. Narrow toolbars move actions into **…**.
The activity badge shows response or error counts. A refused local connection can
retry as the server starts. Hidden pages can suspend and resume without losing form
state. Use `input.html` or `html.update` for a small inline mockup.

### Private browser automation

`overshell_browser` (`POST /v1/blocks/browser`) works on the private local preview
created by the same client. The **AI** chip in the address bar identifies a shared
preview. Click it to end access. Changing the address manually or typing in the
page ends sharing. A new connection must open a fresh preview. A named profile
cannot be shared this way. `blocks.allowRemoteWeb` concerns navigation; browser
inspection stays limited to loopback pages on the original origin or inline HTML.

Pass `block` and `action`. `diagnostics` returns `ready`, `visible`, response and
error counts and up to 40 recent issues, 512 characters each. `screenshot` returns
an MCP PNG image, optionally `fullPage: true` (3 MiB maximum encoded file size).
`click` and `type` take a CSS `selector` for one visible, enabled element. `type`
sets `text` on a plain input or textarea and dispatches input and change events.
Use a separate click to submit. [MCP guide](https://moaidhathot.github.io/OverShell/mcp/).

### SQLite rows

Choose **View rows** to page through 200 records at a time. Filtering applies to
the current page. The viewer shows the first 64 columns, the first 1,024 characters
of long text and the sizes of BLOBs. It opens SQLite in read-only mode.

### Companions and events

A tab has a tree of split panes; a leaf can hold a stack of ordinary blocks or
companions with one selected. The source block, reported agent session and key
identify a published companion. Switching tabs preserves its state. A background
source can update its own layout while you work elsewhere; hidden previews and
background floats can be selected via **Switch block…**. `pin` keeps a block in view
across tabs. `link` assigns a source, `follow` docks with it, `promote` unlinks.
To remove just the relationship, use `unlink`. A mode groups only following panes
that it created. [Mode lifetime](MODES.md#lifetime) explains the toggle behavior.

Connect providers inside a layout with a `connections` array. For example, save
this as `apps/reader.jsonc` and run `overshell app open reader`:

```jsonc
{
  "name": "Reader", "host": "layout",
  "layout": { "split": "horizontal", "children": [
    { "id": "files", "intent": "files.browse", "size": "35%" },
    { "id": "preview", "intent": "files.preview" }
  ] },
  "connections": [
    { "from": "files", "event": "selection.changed", "to": "preview", "action": "preview.open" },
    { "from": "files", "event": "file.opened", "to": "preview", "action": "preview.open" }
  ]
}
```

Without `arguments`, the target receives the event data. For an explicit mapping
use e.g. `"arguments": {"path":"{event.path}"}`. See the
[complete layout](../src/OverShell.Core/Resources/apps/project-explorer.jsonc).
Use [Lua handlers](MODES.md#context-and-events) for conditional behavior. An
automatic file-follow rule matches an app and optionally a file extension without
the dot. `markdown` also matches `md`. `follow:false` skips subsequent selection
and file-change updates.

[companions.jsonc](blocks/companions.jsonc) configures defaults and automatic rules.
To have Neovim report the active document to that example rule:

```lua
vim.api.nvim_create_autocmd('BufEnter', { pattern = '*.md', callback = function(ev)
  if vim.env.OVERSHELL_BLOCK_ID then
    vim.system({'overshell', 'block', 'emit', '--event', 'file.changed', '--data',
      vim.json.encode({path = vim.api.nvim_buf_get_name(ev.buf)})})
  end
end })
```

The `yazi` preset uses `adapter:"yazi"` to route DDS hover and directory events
through a separate stdout stream while its TUI keeps the terminal. This integration
needs the `dotnet` console host, an enabled control endpoint and a Yazi version
supporting `--local-events`. Without dotnet the app falls back to plain Yazi.
Native drag/drop in the built-in Files panel uses Windows file data. Yazi's own
Kitty drag-and-drop protocol is separate and isn't implemented in this terminal engine.

## CLI, control API and MCP

Use **`overshell block list`** to inspect a layout. For shell commands, use
**`overshell tabs`** and target the terminal ID, not its enclosing page ID.
[Terminal automation](AUTOMATION.md) covers `run`, `wait`, `send`, `capture`
and `events`, including retrieving a result after a timeout. External terminal
input goes through [input review](GUIDE.md#the-control-api-and-overshell-mcp).

`GET /v1/blocks` returns `blocks` and `tabs` (the page trees). `GET` also works for
`/v1/blocks/list`, `/v1/blocks/apps`, `/v1/blocks/intents` and `/v1/blocks/modes`.
`POST /v1/blocks/{operation}` accepts a JSON object with the existing bearer
authorization and control switch. CLI options
include `--cwd`, `--title`, `--source`, `--app`, `--input JSON`, `--url`, `--path`,
`--companion KEY`, `--background`, `--float`, `--tab`, `--detached`, `--left`, `--right`,
`--above`, `--below`, `--size 40%`, `--width 80%` and `--height 75%`. For management
use `--id BLOCK` and `--to BLOCK`. A terminal's inherited relay supplies the source
ID. For an external client, use an explicit `source` rather than relying on focus.
An ordinary CLI open activates by default; HTTP/MCP opens default to background
unless configured otherwise. Toggle is an explicit show/hide request. Mode opens
through control are passive, and picks always request attention.

For a **new tab**, `open` and `app open|new|toggle` accept one of `--position
STRATEGY`, `--before-tab ID` or `--after-tab ID`. Use `--tab` when a provider
would normally split or float. `--before` / `--after` still name comparison
images. Reusing an existing instance doesn't reposition it.

```powershell
overshell app new terminal --tab --position afterCurrent --background
overshell block list
overshell open README.md --tab --before-tab $pageId  # use a live ID from the list
```

For HTTP and MCP pass `"position":"projectEnd"` or `"position":{"after":"LIVE_ID"}`.
Block opens accept live page or pane IDs. `POST /v1/tabs` and `overshell_spawn`
use a terminal ID from the tab list. Explicit positions override [Lua and JSONC
placement](LUA.md#choose-where-a-new-tab-goes). Stale or inaccessible anchors are
refused. Temporary pickers and split panes don't take a strip position.

| Operation | CLI | MCP |
|---|---|---|
| `apps` | `app list` | `overshell_list_apps` |
| `intents`, `describe` | `intent list`, `intent describe ID` | `overshell_list_intents`, `overshell_describe_intent` |
| `open`, `toggle` | `open INTENT`, `app open ID`, `app new ID`, `app toggle ID` | `overshell_open`, `overshell_open_app`, `overshell_toggle_app`, `overshell_show_ui` |
| `smart` | `open PATH[:LINE[:COLUMN]]` or `open URL` | `overshell_smart_open` |
| `modes`, `mode` | `mode list`, `mode ID [--show/--hide/--toggle]` | `overshell_list_modes`, `overshell_mode` |
| `pick` | `pick files` or `pick INTENT` | `overshell_pick` |
| `task`, `project` | `task ID`, `project WORKSPACE` (use `list` to discover) | `overshell_task`, `overshell_project` |
| `list` | `block list` | `overshell_list_blocks` |
| `manage` | `block ACTION --id ID` | `overshell_manage_block`, `overshell_update_ui` |

Send this object to `overshell_open` or `POST /v1/blocks/open` from an agent terminal:

```json
{
  "intent": "web.browse", "title": "Checkout",
  "input": { "url": "http://localhost:5173/checkout" },
  "companion": { "of": "self", "key": "preview" },
  "presentation": { "mode": "split", "direction": "right", "size": "45%" },
  "activate": false
}
```

`open` returns a block descriptor; for a layout, the first visible leaf. `id` is
the block's address, `tabId` identifies its current page. `terminalId` is non-null
only for a terminal. Inspect `host`, `app`, `capabilities`, `events`, `companion`,
`mode`, `visible`, `focused`, `presentation`, `unread`, `rolled` and `sticky` before
updating a live surface. A control error returns an `error` string. HTTP requests
use the endpoint's 256 KiB body limit.

`manage` uses `block`, `action` and action-specific fields. Some actions require a
particular host or presentation:

| Actions | Arguments |
|---|---|
| `focus`, `show`, `hide`, `close`, `next`, `previous`, `maximize`, `balance` | Block ID |
| `split`, `move`, `stack`, `resize`, `neighbor`, `swap` | `to` for move/stack, `direction` for spatial operations, percentage `size` for split/move/resize, optional `app` and `activate` for split |
| `link`, `unlink`, `follow`, `return`, `promote`, `pin`, `unpin` | `to` and optional `key` for link |
| `float`, `toggle`, `roll`, `sticky`, `detach` | `toggle` here toggles a block float. `roll` and `sticky` apply to floats. |
| `navigate`, `html.update`, `viewport`, `back`, `forward`, `suspend`, `resume` | `url`, `html`, or integer `width` and `height` in CSS pixels. `0` and `0` reset the viewport. Suspension is for hidden browsers. |
| `refresh`, `find`, `zoomIn`, `zoomOut`, `zoomReset`, `preview.open` | `text` for search, `path` and optional `line`/`column` for preview, `before` and `after` for comparison refresh |
| `ui.update`, `ui.data`, `emit` | `content`, optional `preserve` and `data` for an update; `data` for bindings; `event` and `data` for a declared event |

```powershell
$page = overshell open web.browse --url http://localhost:5173 --companion preview --background | ConvertFrom-Json
overshell block viewport --id $page.id --width 390 --height 844
overshell block viewport --id $page.id --width 0 --height 0
overshell block refresh --id $page.id
```

`overshell_list_tabs` and terminal input, reply and screen
operations retain their per-terminal addresses. A content-only panel has no PTY.
`overshell_present` also accepts `mode: "split"`, `to` (destination ID), `direction`
and `size`, or `pin`, `detached` and `promote`. Use `overshell_manage_block` for
direct management by ID even if a terminal has the same display name.

### Panels

Try `overshell open ui.show --content docs/blocks/checklist.jsonc --right` from the
repo. `overshell_show_ui` accepts that [schema](blocks/checklist.jsonc) in `content`.
After a submission, `block list` returns the block's `result`. Set `private:true`
on the root to suppress the public result, as Review does. Use `pick` for a response
to a single pending request. A button can invoke
an installed intent with `arguments`. The renderer accepts `stack`, `row`, `card`,
`heading`, `caption`, `text`, `icon`, `markdown`, `image`, `button`, `menu`, `form`, `input`, `textbox`,
`select`, `checkbox`, `list`, `tree`, `table`, `chart` and `progress`. Use `children`
for containers, `fields` for forms, `options` for choices, `items` for lists and menus,
`columns` and row arrays for tables, and `{label,value}` items (0–100) for bar charts.
`{data.name}` binds text to `input.data` or a subsequent data update, `itemsFrom`
binds an array and `when` conditionally shows a component. An installed UI app can
specify a `dataSource` executable and argument array that prints a JSON object on
stdout. Refresh reruns it (10 s, 128K characters). Use `ui.data` for pushed updates.
Set `multiline:true` on an input for longer notes. Republishing a companion or
using `ui.data` keeps draft fields by ID; `ui.update` replaces them unless you pass
`preserve:true` (`--preserve`). A private draft never carries over to a public
schema. The renderer does not load XAML from messages.

## Extensions

Use the [Lua SDK](MODES.md#lua-reference) to compose hosts and handle events in
dotfiles. For a native extension, `IShell.Blocks.Execute(operation, JsonObject)`
runs on the UI thread. Use `ExecuteAsync` for `modes`, `mode`, `pick` and the same
synchronous operations. It accepts `controlled` and a cancellation token. `Changed`
delivers `BlockEvent` (ID, name, data). A trusted .NET extension can register a new
host with `shell.Blocks.RegisterHost("my.viewer", context => new MyView(context))`.
Return an `IBlockContent` with a stable unparented WPF `FrameworkElement` as `View`,
`Focus()`, `Dispose()` and optionally `Capabilities` and `Invoke(action, arguments)`.
The `BlockHostContext` contains the block ID, resolved launch plan, `Controlled`,
`IsPicker` and an event emitter. A picker provider declares `submit` or `file.opened`
and emits the chosen values or `cancel`.
Dispose the registration on unload. A dotfile app then names `"host": "my.viewer"`.
Command extensions receive block summaries and can send `block.open` and `block.manage`
commands (`operation` names the management action), or invoke `mode.ID` with
`arguments.input`. Explicit IDs avoid focus races. See [the protocol](EXTENSIONS.md).

## Lifetime and boundaries

* Closing a block disposes its content. Moving within the UI keeps the live visual.
  A browser requires the Edge WebView2 Runtime. It defaults to a private profile.
  For a persistent profile on a manually opened browser app, set `browserProfile`
  on the installed definition. Controlled launches use private profiles and cannot
  redirect a named one. Manual bookmarks store the URL through the path. Permissions,
  downloads, popups, native host objects and web messaging are disabled. Automatic
  navigation uses loopback HTTP(S) by default. `blocks.allowRemoteWeb` opts into
  external HTTP(S) navigation. This is a navigation policy, not network isolation.
* Session snapshots, full history restores, autosaves and `workspace.save` preserve
  eligible split trees, selected stack entries, mode links and connections. A restart
  reopens a URL or file; form drafts, feedback history and WebView memory live only in
  the UI. URLs with queries/fragments, inline HTML, dynamic panels, pickers,
  externally published nonterminal content, extension controls and data-source apps
  are excluded. The comparison, database, HTTP and resource inspectors are transient.
  Use `instance.restore:false` to exclude an installed content app. Cold restore does
  not replay one-shot commands. Live reconnect retains running terminals. Republish
  external companions using the original source ID. A move to another running
  workspace transfers terminals; UI-only controls belong to their original window.
* Control is opt-out per app (`allowControl:false`); explicit control of a window is
  powerful. Only configure executables and extensions you trust. The built-in preview
  caps text at 512 Ki characters, directory listings at 5,000 entries, and images at
  64 MiB and 60 MP. Comparison accepts images up to 12 MP each. For combined canvases
  over 12 MP it offers side-by-side only. Code view shows an 800-line window; structured
  trees display up to 1,500 nodes. A layout accepts 2–16 children per split or stack;
  the live split depth is capped at 24. Existing native terminal tear-offs
  are separate; attach one before splitting it. Standalone arbitrary EXE windows are
  outside the content host contract.

## Research and implementation plan

Starting point: `f740780`, .NET 10 / WPF / Windows x64. Baseline: 681 .NET tests passed.
`TerminalTab` owns the terminal's renderer and agent identity. `MainWindow.Tabs` also feeds
the host handoff, screen reader, input, broadcasts, history and integrations. Preserve that
terminal address space. Give the workspace a layout of block IDs, a separate focus target
and a projection onto the tab strip. Use one live visual per block, including after a move.

Experiments on a private Win32 desktop, Windows build 26300, WebView2 SDK 1.0.4314.35,
runtime 159.0.4402.78:

* A WPF grid with the actual composed terminal control retained the same child HWND going
  from 57×34 to 57×17. Standard WebView2 loaded a page in 282 ms (warm sample); moving it
  into another cell, another window, then back produced viewport widths 593/706/593,
  one navigation, the original edited input value and valid PNG captures at each stop.
* `WebView2CompositionControl` failed in `TryInitializeD3DImage` on this TFM (missing
  `Microsoft.Windows.SDK.NET`). Use the ordinary windowed control, reserve separate
  rectangles for chrome and take native content out of the way under floats. Check
  focus with the real application; WPF focus alone was false in the private desktop probe.
* Use the [STA threading model](https://learn.microsoft.com/microsoft-edge/webview2/concepts/threading-model)
  and [WebView2 security guidance](https://learn.microsoft.com/microsoft-edge/webview2/concepts/security):
  lazy init, no native bridge, separate data, validate navigation including redirects.
* Local LazyGit 0.67.0 and Yazi 26.9.1 are available. `yazi --help` confirms chooser file,
  client ID and local events. [DDS](https://yazi-rs.github.io/docs/dds/) provides structured
  events. A TUI launch alone does not implement [native drag/drop](https://yazi-rs.github.io/docs/dnd/).

Implementation gates (review each against ToggleTerm, nested exploration, checkout,
dotfiles dashboard and multi-agent switching):

1. Pure Core app/intent catalog, context, typed inputs, policy, composition and reuse.
   Check literal arguments, scope boundaries, fallback, malformed and recursive definitions.
2. Block IDs, layout operations, companion ownership, follow/pin, selection and close.
   Test arbitrary nested edits, independent groups, source closure and identity.
3. Integrate the WPF stage, tab strip, commands, menus, focus, floats, detachment and
   live terminals. Verify process/HWND stability, keyboard targeting and legacy behavior.
4. Browser, files, documents, declarative UI, extension providers, events, feedback
   and connections. Exercise a real local page, screenshots and interactive state.
5. Expose the same operations through configuration, workspace recipes, CLI, HTTP,
   extensions and MCP. Check inherited targeting, validation and control-off behavior.
6. Verify integrated scenarios, release build, regressions, docs and examples. Record
   measurements and limits here. No synthetic desktop input (DESIGN §7.8).

### Review record

Windows x64 verification on this checkout (Release, warnings treated as errors):

| Check | Evidence |
|---|---|
| .NET solution | 789 passed (681 initial baseline), no failures or skips |
| OpenCode V2 bridge | 16 Node tests passed |
| `blocks` | 50 passed including live LazyGit, Yazi events and choosing a file, browser state, feedback, CLI and forms |
| `blockrestore1`, `blockrestore2` | 8 passed including cold restore, mode membership and workspace copy with links remapped |
| `modes`, `providers`, `panes` | 66, 26 and 24 passed, including a real Neovim invocation, local HTTP server, Git worktrees, rollback and feedback delivery |
| `mcp`, `shelf` | 34 and 32 passed, respectively |
| Live session harness with `-Blocks` | 88 passed including disconnection, split recovery, UI replacement, moves, crash and host loss |
| Workspace harness with `-SavedWork` | 21 passed including remembered close behavior and saved-work cold recovery |

See [the review gates and evidence](PROGRAMMABLE-WORKSPACE.md). Local logs and WPF
captures are under `artifacts/selftest/workspace-verified-*/`. The offline gallery
is `artifacts/block-gallery/index.html` in the verification checkout.

* Core: tests exercise provider and fallback resolution, schema validation, literal
  argv, late session identity, catalog reload, recipe cycles, and 500 randomized
  ownership transitions. The shadowed-key regression now selects the precise chord
  since the defaults also contain multi-key bindings.
* Presentation: checked PIDs and HWNDs independently of WPF focus. A slow reveal
  could leave the old HWND focused while the heartbeat ran; the generation-bound
  handoff now waits for the intended visual. Rechecked on three independent private
  desktops including the opaque renderer. Reviewed WPF captures at 150% and adjusted
  tab contrast, narrow file lists, input hints, feedback and keyboard focus styling.
* Providers: the initial Yazi adapter received valid events but produced an empty
  terminal. Running the adapter via the console `dotnet` host rather than the GUI
  apphost produced both real file rows and the separate selection stream. The test
  requires both. LazyGit ran against an isolated repository and kept the same PID.
* Endpoints: a background PowerShell invoked the real CLI while a different tab
  had focus. The relay attributed the resulting companion to the caller. The MCP
  suite goes through stdio, HTTP, the UI thread and a real form. The test launcher
  clears inherited endpoint variables so its own children always use private routing.
* Reliability: the command-extension test's file observer could deny a write and
  restart its PowerShell fixture. Shared reads now consume only complete lines. One
  generated Core reference assembly failed metadata loading (CS0009); a non-incremental
  Release rebuild regenerated it. No build flag suppresses that failure.

Reproduce from the repository root, PowerShell 7, Windows x64:

```powershell
dotnet build OverShell.slnx -c Release -p:Platform=x64 -warnaserror --no-incremental -m:1
dotnet test OverShell.slnx -c Release -p:Platform=x64 --no-build
node --experimental-vm-modules --test tests/OverShell.Tests/OpenCodeV2Bridge.test.mjs
dotnet publish src/OverShell.App/OverShell.App.csproj -c Release -p:Platform=x64 --no-build -o artifacts/blocks-preview
$exe = 'artifacts/blocks-preview/OverShell.exe'
./tools/Invoke-QuickAccessTests.ps1 -Exe $exe -Modes modes,blocks,blockrestore1,blockrestore2,providers,panes -Tag modules -Output artifacts/selftest/modules
./tools/Invoke-QuickAccessTests.ps1 -Exe $exe -Modes mcp,quickrestore1,quickrestore2,settings,shelf -Tag api -Output artifacts/selftest/api
./tools/Invoke-QuickAccessTests.ps1 -Exe $exe -Modes floats,quicknav,scratch,profiles,workspaces,history,autosaves,tearoff,overflow,hints -Tag shell -Output artifacts/selftest/shell
./tools/Invoke-LiveSessionTests.ps1 -Exe $exe -Blocks -Output artifacts/selftest/blocks-live
./tools/Invoke-WorkspaceTests.ps1 -Exe $exe -SavedWork -Output artifacts/selftest/blocks-lifecycle
```

The mode fixture requires Git and WebView2. Add `-Env @{ OVERSHELL_TEST_TUIS = '1' }`
to the modules matrix with LazyGit, Yazi and Neovim on PATH for the full count;
use `-Env @{ OVERSHELL_PREVIEW_OPAQUE = '1' }` for opaque terminals.
The fixture uses a local HTTP server and deterministic integration reports. It does
not contact a model. Private-desktop `SaveVisual` snapshots cover WPF; browser pixels
are verified through WebView2 capture. A native on-screen dashboard pixel check in
the existing `previews` suite needs an unlocked input desktop and was skipped.
