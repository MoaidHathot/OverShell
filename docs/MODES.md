# Programmable modes · workspace SDK v1, API level 2

For tab placement, pane and window actions, agents, settings, commands, keymaps
and lifecycle events see **[Customize OverShell with Lua](LUA.md)**. You can use
these APIs from any personal module, even without registering a mode.

A **mode** is a command that arranges tools around the block you are working in.
It can also respond to events, publish a panel or ask you to choose something.
Use JSONC for a list of opens. Use Lua for decisions, shortcuts and event handlers.
Both formats live in your configuration directory and reload on save.

**Review changes** and **Inspect project** are installed examples. The actual code is
in [review.lua](../src/OverShell.Core/Resources/modes/review.lua) and
[inspect.lua](../src/OverShell.Core/Resources/modes/inspect.lua). OverShell provides
the terminal, browser, document viewers, native controls and layout operations.
The scripts choose what to open, how to arrange it and what to do with a decision.
You can change those choices without compiling a DLL.

## Review a change

![Review mode showing a local checkout with Preview, Changes, Tests and Review tabs](images/review.png)

1. In OverShell, select the shell or agent that owns the work. Start the development
   server if you want a preview. For a Git diff, use a repository with a commit.
2. Press **Ctrl+Shift+;**, release, then **E**. Or use **Ctrl+Shift+P** →
   **Mode: Review changes**. A side pane opens; the source keeps keyboard focus.
3. To supply inputs, press **Ctrl+Shift+;** then **Shift+A**, search for **Review**
   and choose **Run with…**. The same five inputs are available to scripts and agents.
4. Click the headings in the side pane, or use **Ctrl+Shift+;** then **S** to
   switch companions. **Ctrl+Shift+H** takes you back to the source.
5. Open **Review**, type a note, then choose **Accept** or **Request changes**.
   Check the destination and edit the message in the confirmation window. **Send
   feedback** submits it to the original agent; **Prepare prompt** puts it in the
   prompt bar for a plain shell. **Esc** cancels. These buttons express a decision;
   neither changes Git nor approves an agent permission request.

From a PowerShell prompt inside OverShell, with the matching executable on PATH:

```powershell
overshell mode list
overshell mode review --url http://localhost:5173/checkout --tests .\suite.xml --plan 'Check totals and delivery'
overshell mode review --before .\baseline.png --after .\updated.png
overshell mode review --hide
overshell mode review --show
```

| Companion | Where the content comes from |
|---|---|
| Preview | `url`, otherwise the latest loopback server detected in the source. On first run, no URL means no Preview. The server provides hot reload. |
| Changes | `git.diff` in the requested directory. Tracked changes relative to `HEAD`, including staged and unstaged edits, plus new, untracked filenames. Use **Refresh** or rerun Review after editing. |
| Tests | `tests`: a JUnit XML or TRX file. With no report selected, the viewer looks under `TestResults` or offers a file chooser. Running Review does not run tests. Select a row for failure details; **Esc** in the table resumes automatic refresh. |
| Before / after | Supply **both** `before` and `after`, or choose **Capture baseline** and later **Compare against baseline** in the preview's responsive menu. Compare side by side, with a slider, or by changed pixels. |
| Review | `plan` in Markdown, the agent's summary, or a short default checklist. The notes field keeps its draft across updates. **History** recalls confirmed notes from this conversation. |

Prefer LazyGit? Choose **Choose default app for an intent… → git.diff → LazyGit**
and start a fresh Review. Close the existing Changes companion first if you are
switching providers in the same conversation. OverShell opens the tool in the
worktree. The built-in diff remains available as the fallback.

For visual feedback, use the speech bubble in the **Preview** header. You can add
the URL, include a screenshot, draw on it and drag a crop. In a document, select
text before opening feedback to quote it. Review checks the original live terminal
and session again on confirmation. Changing focus is fine; changing conversations
requires reopening feedback. A page cannot type into a terminal.

**Ctrl+Shift+;** then **X** hides or restores the mode's linked panes. They keep
their addresses and live state. Run Review again to update the existing stack. To
review a second agent, run it in that agent's terminal. See [Lifetime](#lifetime)
for the distinction between updating, hiding and closing.

## Make it yours

**Ctrl+Shift+;** then **M** picks a mode. **Shift+A** after the same leader opens
**Apps & modes**. Filter by name, ID, provider, description or origin. Use **↑/↓**
from the search field, **Enter** to run, **Ctrl+F** to search again and **Esc** to
close. The detail panel shows the source file, shortcut and input contract.

![Apps and modes manager with Review selected, listing its five inputs and edit actions](images/manager.png)

**Ctrl+Shift+/** opens the live keyboard map. Search `mode.review` to see the
effective shortcut. Change the **Workspace** leader there to move all `<leader>`
bindings together, including bundled Review. `<herd>` follows the **Herd** leader.
The [keyboard profiles](GUIDE.md#leaders-alt-free-shortcuts-and-vim-motions) can
keep Alt for your window manager and Space for Neovim.

* **Edit definition** on a bundled mode writes a personal copy and opens it. For
  example, change the fallback checklist in `review.lua`, save, and press the Review
  shortcut again. Rename the copy to `review.lua.disabled` to use the shipped version.
* **+ Mode** creates a working Lua or JSONC example with a unique name. **Shortcut…**
  adds a binding to `blocks.shortcuts`. The command palette also has **Open modes
  folder**, **Reload Lua and JSON modes** and **Check workspace configuration…**.
* **Run** prompts for missing required inputs. **Run with…** also shows optional
  fields. Path inputs have file choosers. Cancelling the form opens nothing.

```powershell
overshell settings path        # actual configuration and state directories
overshell settings sdk         # writes missing editor files into sdk\
overshell settings example     # list the four opt-in Lua modules
overshell settings example pulse  # install the refreshable Workspace pulse panel
overshell settings validate    # parse packages and check configuration offline
overshell doctor modes         # mode/command IDs, resolved offline shortcuts and source files
overshell doctor apps          # installed apps and unavailable executables
overshell intent explain files.browse
```

Use the configuration root reported by the running window (**Help: About
OverShell**) when working with an isolated workspace. Paths below are relative to
that root. `settings sdk` writes [editor declarations and schemas](../src/OverShell.Core/Resources/sdk/)
without overwriting existing files. Add the `sdk` directory to your Lua language
server's `workspace.library`; keep `sdk/overshell.lua` out of `modes/`. JSONC files
can use `"$schema": "../sdk/mode.schema.json"` as in the example below.

### Loading and overrides

| File | Meaning |
|---|---|
| `modes/NAME.lua` | One Lua module. Its file stem replaces a bundled module with the same name, including that module's handlers and bindings. |
| `modes/NAME/init.lua` | Folder form, preferred to `NAME.lua` if both exist. Only `init.lua` runs. |
| `modes/anything.jsonc` | One declarative mode. Its `id` can replace the corresponding bundled Lua module. |
| `apps/ID.jsonc`, `intents/ID.jsonc` | Personal definitions, loaded after Lua contributions. `settings.jsonc` supplies provider preferences. See [Configure](BLOCKS.md#configure). |

Use unique command IDs across personal modules. Do not install a Lua and a JSONC
definition of the same mode together. A new Lua filename that still registers
`id='review'` conflicts with the shipped command: override the **module name** or
change the ID and shortcut for a copy. IDs start with an ASCII letter or digit and
can contain letters, digits, dots, underscores and dashes. Prefer short names.

Saving triggers a debounced reload. A broken live edit reports a problem and keeps
the previous working set. A failed mode load at startup falls back to bundled modes.
Fix the file and save again. A successful reload replaces registrations and Lua
state together. Duplicate write notifications for unchanged files preserve state
and open pickers. Open controls live on; run the mode again to update their content.
The offline doctor loads your installed modules but does not invoke their commands
or start their providers.

## First mode: JSONC

Copy [focus.jsonc](blocks/modes/focus.jsonc) to `modes/focus.jsonc`, or write:

```jsonc
{
  "$schema": "../sdk/mode.schema.json",
  "version": 1, "id": "focus", "name": "Reading room",
  "inputs": { "document": { "type": "path", "required": true, "label": "Read beside me" } },
  "open": [{
    "intent": "files.preview", "title": "Notes · {context.title}",
    "input": { "path": "{input.document}" },
    "companion": { "key": "reading" }, "activate": false,
    "presentation": { "mode": "split", "direction": "right", "size": "40%" }
  }]
}
```

Run **Reading room** from the picker or from PowerShell:

```powershell
overshell mode focus --input '{"document":"README.md"}'
```

Publish another document with the same key to reuse the
pane. `open` accepts 1–32 [open requests](BLOCKS.md#cli-control-api-and-mcp).
`{context.name}` and `{input.name}` look up fields once. Inside an action's `input`,
a whole placeholder passes the JSON value through, so `"line":"{input.row}"` can
supply an integer. Surrounding text produces a string. Give optional placeholders a
default; a referenced but missing field is an error. Use Lua for conditional actions.

## First script: Lua

Save this as `modes/brief.lua`. Press **Ctrl+Shift+;** then **V**, **B**, or run
`overshell mode brief --input '{"note":"Check the empty cart"}'`.

```lua
local shell = overshell
assert(shell.version == 1)

shell.mode.register {
  version = 1, id = 'brief', name = 'Project brief', keys = '<leader>vb',
  inputs = {note = {type = 'string', label = 'Brief', multiline = true,
                    default = 'Check the changes, then leave a note.'}},
  run = function(ctx)
    local owner = ctx.owner or ctx
    shell.companion.open {
      key = 'brief', source = owner.id, cwd = owner.cwd, title = 'Brief',
      intent = 'ui.show', activate = false,
      content = {type = 'form', private = true, submit = 'Review message', fields = {
        {type = 'caption', text = owner.title},
        {type = 'markdown', text = ctx.input.note},
        {type = 'input', id = 'reply', label = 'What should change?', multiline = true}
      }}
    }
  end
}

shell.on('submit', function(ctx)
  if ctx.key == 'brief' and ctx.focused then
    shell.feedback {text = ctx.data.reply}
  end
end)
```

For a larger example copy [studio.lua](blocks/modes/studio.lua) into `modes/`.
It registers an intent and a provider, composes **Inspect project**, and handles a
file-picker result. Try `overshell mode studio`, `overshell app open studio.info`,
`overshell open studio.summary` and **Studio: Choose a document** in the palette.

## Lua reference

`overshell` is provided by the host. Use dot calls, not method calls with `:`. Each
module has its own state. **Register** contributions at file scope; **request** work
inside a callback. A request queues an action and has no synchronous return value.

### Registration

| Function | Contract |
|---|---|
| `mode.register{…}` | `id`, `run(ctx)`, optional `version=1`, `name`, `description`, `keys`, `inputs`, `allowControl`. Registers `mode.ID` in the palette, picker and manager. |
| `command{…}` | Same declaration, registered as `lua.ID` in the palette, outside the mode picker. |
| `app.register{…}` | [App manifest](../src/OverShell.Core/Resources/sdk/app.schema.json) with explicit `id`. Short forms: `executable` and `arguments` for `process`, `scope` for `instance.scope`, `presentation='floating'` for `presentation={mode='floating'}`. |
| `intent.register{…}` | `id`, optional `name`, `description`, `inputs`, `default` and `fallback` provider IDs. Apps advertise their `provides` list. |
| `keymap.set(keys, action)` | Action is a command ID or `function(ctx) … end`. `'<leader>vg'` means the configured workspace leader, then `v`, then `g`. Use spaces for named keys: `'<leader> shift+f8'`. `'<herd> v'` follows the Herd leader. Personal `keybindings.jsonc` takes precedence over defaults. |
| `on(name, callback)` | One handler per event name per module. Check `ctx.key`, `ctx.app` or `ctx.mode` before responding. |

Each input has `type` (`string`, `path`, `url`, `boolean`, `integer`, `number`,
`object`, `array`), optional `default`, `required`, `description`, `label` and
`multiline`. Supply actual JSON booleans, numbers, objects and arrays. The native
editor parses those fields as JSON. URLs use HTTP(S) without credentials. Intent
defaults apply when opening **by intent**. For direct app launches put any required
fallbacks in the app's own `input` object too.

### Actions

| Function | Effect |
|---|---|
| `open{app=…, intent=…, …}` | Open by app or intent; specifying both selects an explicit provider. Optional `source`, `cwd`, `input`, `title`, `presentation`, `new`, `activate`, `content`, `companion`, and a [position](LUA.md#choose-where-a-new-tab-goes) for a fresh tab. |
| `app.open(id)`, `app.toggle(id)` | Open or toggle the installed app with its configured reuse scope. |
| `companion.open{key=…, …}` | Like `open` with `key`, `of` and `follow` at the top level. A stable key identifies the pane within a source and conversation. |
| `smart{target=…, …}` | Route a path, `file:line:column`, directory or URL through the user's rules. |
| `ui{content=…, …}` | Open `ui.show` with a [declarative panel](BLOCKS.md#panels). The same call is available as `ui.panel{…}` and `ui.open{…}`. |
| `manage{block=…, action=…, …}` | Address an existing block. Defaults to the caller. Use `action='ui.data'` with `data`, `action='navigate'` with `url`, or another [management action](BLOCKS.md#cli-control-api-and-mcp). |
| `mode.open{id=…, input=…}` | Expand another mode into this batch, with the same source and control policy. Pass its input explicitly. Newly linked panes belong to the outer mode. |
| `mode.hide(id)`, `mode.show(id)`, `mode.toggle(id)` | Change the presentation of the existing mode group for this conversation. Use IDs without `mode.`. |
| `pick{intent=…, key=…, …}` | Ask for a file or form submission. Continue from `on('pick.result', …)` and match `ctx.data.key`. |
| `feedback{text=…}`, `feedback{history=true}` | Open the confirmation editor or feedback history from a focused, linked companion. |
| `task(id)`, `project(id)` | Run an approved project task or open a project workspace. |
| `notify(message)` | Show a short status message. |

### Context and events

Callbacks receive a snapshot. `ctx.id` is the **originating block**, including when
another tab has focus. `ctx.tab` is its layout page; `ctx.workspace` is the running
instance. `title`, `app`, `host`, `cwd`, `session`, `summary`, `url` (last detected
development server), `focused` and `controlled` describe this invocation. Optional
values can be `nil`. `ctx.input` holds call parameters; `ctx.data` holds event data.

For a companion, `ctx.source` is its direct owner's ID, `ctx.key` is the link key,
`ctx.mode` is its owning mode if any, and `ctx.owner` gives the owner's `id`, `app`,
`title`, `cwd`, `session`, `summary` and `url`. `ctx.companions` maps the current
block's keys to IDs for this session. `ctx.blocks` contains summaries (`id`, `app`,
`title`, `host`, `mode`, `key`, `visible`, `focused`), excluding temporary pickers.

| `ctx.event` | `ctx.data` or trigger |
|---|---|
| `opened`, `focused`, `layout.changed` | A block opened, received pane input, or a layout was rendered. |
| `tab.opened`, `tab.focused`, `tab.moved`, `tab.grouped`, `tab.renamed`, `tab.closed` | A strip page changed. `data.tab` describes the affected page. See [page versus pane IDs](LUA.md#live-identities-and-snapshots). |
| `workspace.ready`, `settings.changed`, `agent.stateChanged` | Workspace ownership, configuration or an agent transition. See [event payloads](LUA.md#events-and-safety-boundaries). |
| `selection.changed`, `directory.changed`, `file.changed`, `file.opened` | `path` from a provider; file opens can include `paths`. |
| `server.ready`, `browser.ready` | A loopback `url` appeared in terminal output; or a browser navigation succeeded. Detection does not probe the server. |
| `command.finished` | `command` when available, `durationMs` and the shell's `exitCode` when reported. No command output. Use a [report-reading plugin](PLUGINS.md) or [run and wait](AUTOMATION.md) to collect a result. |
| `agent.completed`, `session.changed` | Agent entered Done; or its `session` changed, including leaving a conversation. |
| `submit` | Field IDs and `button` for a panel submit. `private=true` suppresses the public block result; installed handlers still receive the submission. |
| `pick.result` | `key`, `requestId` and `path`/`paths`, submitted fields, `cancelled=true` or an `error`. |
| `feedback.prepared`, `feedback.sent` | Source ID, session and attachment count after confirmation. |
| `mode.hidden`, `mode.shown` | `id` of the mode group whose presentation changed. |

An app can also declare its own `events`. Have its process report one through
`overshell block emit --event NAME --data JSON`. The host coalesces bursts by
block and name, ignores recursive Lua deliveries, and caps connection depth at
eight. Treat events as notifications rather than a durable queue. Native
`IBlocks.Changed` also observes block `closed`. Lua `tab.closed` has a final page
snapshot and allows notifications, never an action on a replacement tab.

## Lifetime

* The first following companion normally creates a split. Further companions of
  the same source and session share a selectable stack. A publication updates the
  same key without reloading an unchanged URL. Use a different key for another
  provider. Switching agent sessions parks following panes and restores them on
  return. An independent pin stays where you placed it.
* A mode can put away only linked panes it created that are following their owner
  on the same page. Existing tools it reused, independent tabs and manually hidden
  panes keep their own presentation. **X** uses the focused companion's mode or a
  group on its source. With several modes, specify the ID for an exact target.
* **Hide** keeps live controls. **Show** brings back panes hidden by the mode.
  **Close** disposes the block. Promoting to an independent tab removes the link.
  Closing the source releases its links. For restart and reconnect behavior see
  [Lifetime and boundaries](BLOCKS.md#lifetime-and-boundaries).
* Automatic and controlled mode opens leave focus with the user. Background
  callbacks cannot issue focus-moving management actions. Interactive picks and
  confirmed feedback deliberately involve the user.

## Project configuration

Put shared recipes in `.overshell/` under the project. Discovery walks up from
the working directory and stops at the first configuration or Git boundary.
Choose **Project: Review trust…** from the palette. **Inspect folder** lets you
read the definitions; **Trust this version** enables the reviewed snapshot. Use
the same command to revoke it. Approval covers the project path and configuration
contents, not the binaries or scripts named by recipes. Changing a configuration
file requires approval for the new revision. Personal Lua packages run from your
own configuration root; a checkout cannot install a Lua package by itself.

* `apps/*.jsonc`, `intents/*.jsonc`, `companions.jsonc` and `settings.jsonc`
  (`openRules` and intent defaults) can extend the project. Personal preferences
  take precedence. Project-relative executables and `{configDir}` resolve under
  `.overshell/`; personal apps keep their own root.
* [tasks.jsonc](blocks/project/tasks.jsonc): each task names one `app`, `process`
  or single-line `command`. Optional `cwd`, `presentation`, `companion` and
  `allowControl` configure its launch. **Ctrl+Shift+;** then **Shift+T** picks a task.
* `workspaces/*.jsonc`: use 1–32 `tabs` with apps, intents or shell profiles. A
  layout app can supply a nested tree. Use **Project: Open a workspace recipe…**.
  Use project-relative working directories inside the project, not personal saved
  layout snapshots. See [an example](blocks/workspaces/web.jsonc).

`overshell task list` and `overshell project list` report names and trust. Run
`overshell task test` or `overshell project web-development` after installing and
approving the corresponding examples. The example `dev` task uses
`allowControl:false` and is available through the local UI.

## Calling modes from tools

* **Keybindings and command extensions**: invoke `mode.ID` with `input`, e.g.
  `{"keys":"<leader> v r","command":{"action":"mode.review","input":{"plan":"Check totals"}}}`
  in `keybindings.jsonc`. For JSON-lines commands use
  `{"type":"command","command":"mode.review","arguments":{"input":{"plan":"Check totals"}}}`.
* **CLI**: `overshell mode ID --input JSON [--source BLOCK] [--cwd PATH]`.
  `--hide`, `--show` and `--toggle` operate on the existing group. `--url`,
  `--tests`, `--before`, `--after` and `--plan` are convenience input fields.
* **HTTP**: `GET /v1/blocks/modes` for discovery; `POST /v1/blocks/mode` with
  `id`, optional `input`, `source`, `cwd` and `action` (`open`, `hide`, `show`,
  `toggle`). Use the authenticated loopback endpoint. A terminal's inherited
  relay supplies its block ID when the source is omitted or `self`.
* **MCP**: start `overshell mcp`. `overshell_list_modes` returns IDs and input
  contracts. `overshell_mode` takes the same object as HTTP. An outside client
  should pass a block ID from `overshell_list_blocks` rather than rely on focus.
  See [all workspace tools](BLOCKS.md#cli-control-api-and-mcp).
* **Extension SDK**: on the UI thread, await `shell.Blocks.ExecuteAsync("mode", args)`
  or `ExecuteAsync("modes", new())`. Use `controlled: true` for externally supplied
  requests. The opening response contains `command`, `source` and `blocks` (IDs),
  or `error`. A browser ID can be returned before its page finishes loading.

Example HTTP body for Review (also valid MCP tool arguments):

```json
{
  "id": "review",
  "source": "self",
  "input": { "url": "http://localhost:5173/checkout", "tests": "suite.xml", "plan": "Check **discounts**" }
}
```

### Neovim

Copy [overshell.nvim.lua](blocks/overshell.nvim.lua) to `lua/overshell.lua` in
your **Neovim** configuration. The adapter uses `vim.system` (Neovim 0.10+) with an
argument list. Run Neovim inside OverShell so its CLI calls inherit the right relay.

```lua
local shell = require('overshell')
shell.setup { exe = 'overshell' }  -- or the full path to OverShell.exe
vim.keymap.set('n', '<leader>vr', function()
  shell.mode('review', { plan = 'Check the active branch' })
end)
```

Try `:OverShellMode inspect`, `:OverShellToggle lazygit`, `:OverShellOpen` and
`:OverShellPick`. To follow Markdown buffers, install the example
[companion rule](blocks/companions.jsonc), start the `neovim` app (it declares
`file.changed`) and set `follow_markdown = true` in `setup`. The adapter executes
in Neovim; workspace modules run in OverShell and have no `vim` global.

## Execution and limits

Lua is for trusted personal modules. MoonSharp runs callbacks serially on a worker,
with a restricted standard library and no CLR objects, `io`, `os` or `loadfile`.
Only [plugin packages](PLUGINS.md) can `require` their own helpers. A module can
register launchable providers and call installed apps. The VM
instruction budget is not a memory or process sandbox. Use JSON-compatible values,
string-keyed objects and dense one-based arrays. An empty Lua table represents an
object. Avoid mixed keys, cycles and functions in action data.

Each module file is limited to 256 KiB and Lua source to 128 Ki characters. Each
module load or callback has a 100,000-instruction budget. The host limits calls to
32 actions including nested opens, four levels of nested modes or commands, 128
snapshot reads per callback, 128 contributions per module and 64 in-flight
invocations. It validates opens before applying the layout and discards newly
created blocks if that batch fails. It also restores live tab order, labels,
groups and focus. Existing content updates, external process
side effects and later actions such as picks and tasks are not transactional.

`endpoint.control` and `blocks.allowControl` govern external workspace operations.
`allowControl=false` on a mode excludes it from controlled discovery and execution,
including nested calls. Use the same flag on an app to protect its own blocks, or
on a task to restrict its launch. Controlled web navigation defaults to loopback.
See [design, experiments and verification](PROGRAMMABLE-WORKSPACE.md).
