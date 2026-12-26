# OverShell plugins

A plugin is a collection of [Lua modules](LUA.md) and [JSONC definitions](BLOCKS.md)
you can install, update and remove together. Use **Ctrl+Shift+P → Manage plugins…**
to see what's active. Your configuration says what to load. No plugin manager to
bootstrap, and no DLL or Lua installation required.

## Try Test receipt

Choose **Install a plugin…** and paste
`github.com/MoaidHathot/OverShell/examples/plugins/test-receipt`.
Or run this from PowerShell:

```powershell
overshell plugin install github.com/MoaidHathot/OverShell/examples/plugins/test-receipt
```

![Test receipt from GitHub in the plugin review window, with command, event and options](images/plugin-review.png)

1. Read the [manifest](../examples/plugins/test-receipt/plugin.jsonc) and
   [Lua source](../examples/plugins/test-receipt/modes/receipt.lua) in the review
   window. Use **Trust and install** if you want this revision. Escape cancels.
2. In **Change a setting…**, find **Test receipt: Open test report** and turn it on.
3. Open a new PowerShell tab in a .NET test project and run:

   ```powershell
   dotnet test --results-directory ./TestResults --logger 'trx;LogFileName=results.trx'
   ```

4. Check the exit status and elapsed time in the status bar. The Tests companion
   opens beside the shell. **Show test receipt** in the palette opens it on demand.
   For a different file, set **Test receipt: Report path**.

If nothing appears, press **Ctrl+Shift+L** in that tab and check for the test
command. Use a fresh [integrated shell](GUIDE.md#shell-commands). The plugin
listens for `command.finished`, which can include command text, exit status and
duration. It reads the test report separately. To collect the output from a
script, use the [terminal CLI](AUTOMATION.md).

The same features work with personal `modes/*.lua` files. Packaging is useful
when you want to share a set of definitions or reproduce it on another computer.

## Your dotfiles

Run `overshell settings path` to find the configuration root. Installation writes
one file under `plugins/` and updates `plugins.lock.json` in the root. Edit the
file directly or use the manager. For example, `plugins/test-receipt.jsonc`:

```jsonc
{
  "$schema": "../sdk/plugin.schema.json",
  "source": "github.com/MoaidHathot/OverShell/examples/plugins/test-receipt",
  "version": "v0.18.0", // optional Git tag, branch or commit
  "enabled": true,
  "options": { "openReport": true, "report": "TestResults/results.trx" }
}
```

Use **Install editor schemas and Lua types** for the optional schema. The filename
stem must match the manifest ID. To work from a folder you maintain, use
`{ "path": "~/src/test-receipt" }` instead. A relative `path` in a declaration is
relative to the configuration root. A path passed to the CLI starts in the current
directory. Local installs snapshot the source; **Update…** reviews later edits.
For immediate reload while writing a script, use a personal mode.

The lock records the source, requested ref, exact Git revision (or `local`) and
content digest. Commit it with the declarations to reproduce your versions. If
you leave it out, each new PC resolves the requested ref at first installation.
With no ref the default branch is used. Pulling a lock never grants trust. Open
**Manage plugins…** or run `overshell plugin sync` and review missing packages.

## Startup cost

Normal startup reads the approved local index without Git or network requests.
JSONC definitions need no Lua VM. Each Lua module initializes on its first
command, shortcut, placement rule or event. A handler for `workspace.ready`
can therefore run during startup. Prefer a command for expensive work that
only matters when you open a panel.

In [11 alternating launch pairs on Windows x64](PROGRAMMABLE-WORKSPACE.md#whole-window-startup--0160),
30 installed copies of Workspace pulse added **14 ms** to median first render
and **18 ms** to median first prompt compared with an empty configuration.
These are measurements of one setup, not a time budget for custom handlers.

## Daily commands

| Command | Result |
|---|---|
| `overshell plugin list` | See ready, disabled, missing and broken plugins. |
| `overshell plugin install SOURCE [--version REF]` | Review a public GitHub repository, a subdirectory or a local folder. |
| `overshell plugin sync [ID]` | Use the lock when it matches the declaration. A different download requires review via update. |
| `overshell plugin update [ID]` | Fetch the requested revision again. Review changed files and compare to the previous version. |
| `overshell plugin rollback ID` | Review and restore the previous snapshot from this PC for the same source and ref. |
| `overshell plugin disable ID` / `enable ID` | Change `enabled` in the declaration. Existing terminals keep running. |
| `overshell plugin remove ID` | Remove the declaration, including its options, and the lock entry. The source repository stays where it was. |

Add `--preview` to install, sync, update or rollback to print the file summary
without activating anything. Approval opens a Windows dialog. For updates `+`,
`~` and `−` mark added, changed and removed files. Switch **Show previous version**
to inspect the older text. Options are validated by name and type. The palette
edits the individual declaration, preserving its comments.

## Package format

At the package root put `plugin.jsonc`:

```jsonc
{
  "schema": 1, "id": "team-build", "name": "Team build", "version": "1.0.0",
  "minOverShell": "0.15.1",
  "options": { "label": { "type": "string", "default": "Build", "label": "Title" } }
}
```

Add a command in `modes/build.lua`:

```lua
local s = overshell
s.command {
  id = 'team-build.status', name = 'Show build location',
  run = function(ctx)
    s.notify(s.plugin.options().label .. ' · ' .. ctx.cwd)
  end
}
```

* `modes/*.lua` registers commands, handlers, panels, modes and keybindings through
  the same `overshell` API as personal scripts. A package has `s.plugin.id`,
  `s.plugin.version` and `s.plugin.options()` (inside a callback). Keep registrations
  deterministic. Use `require('format')` for `lib/format.lua` in that package.
* `modes/*.jsonc`, `apps/*.jsonc`, `intents/*.jsonc`, `layouts/*.jsonc`,
  `palettes/*.jsonc` and `agents/*.jsonc` have the same shapes as personal files.
  Choose unique IDs. Personal settings win. **Manage plugins…** reports conflicts.
* Use `string`, `boolean`, `integer` or `number` options. Manifest `version` labels
  the release; the declaration's `version` selects a Git revision. `minOverShell`
  is an optional numeric minimum. The loader reads at most 128 UTF-8 files of
  256 KiB each and 2 MiB in total. GitHub archive downloads are capped at 32 MiB.
* The overview lists names found in the source. Inspect whole files before accepting.
  Scripts can start installed tools and publish commands. Event handlers can see
  command text. Keep secrets out of declarations. Only approved snapshots in the
  machine state directory are active. Network fetches occur on explicit requests.
  [Process and DLL extensions](EXTENSIONS.md) use their own settings.

Run `overshell settings validate` for diagnostics. To fix a bad package, edit the
declaration or source and review an update. Personal modules can be repaired
individually; the rest of the workspace remains available.
