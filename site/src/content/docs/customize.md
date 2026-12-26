---
title: Program a workspace
description: Choose between declarative JSONC, scripted Lua, MCP and executable extensions.
---

**A mode is a command that arranges tools around your current work.** Start by
opening a file next to a shell. Then turn that into a reusable layout or a tool of your own.

To use a package someone has already made, choose **Manage plugins…** in the
command palette. The [plugin guide](/OverShell/manual/plugins/) shows how to
review, install, pin and customize a working example. Startup reads a local
index. Each plugin's Lua module starts when a command, shortcut, rule or
event first needs it. Neither JSONC nor Lua requires compiling a DLL.

## A layout in JSONC

Run `overshell settings path`. Save this as `modes/reading.jsonc` in the config root:

```jsonc
{
  "version": 1,
  "id": "reading",
  "name": "Read beside the shell",
  "inputs": { "document": { "type": "path", "required": true } },
  "open": [{
    "intent": "files.preview", "input": { "path": "{input.document}" },
    "companion": { "key": "reading" },
    "presentation": { "mode": "split", "direction": "right", "size": "40%" },
    "activate": false
  }]
}
```

Press **Ctrl+Shift+;**, release, then **M**. Select **Read beside the shell**
and choose a document. The companion key lets you update the same pane.

## A new interface in Lua

Save `modes/counter.lua` in the same configuration root:

```lua
local s = overshell
s.commands.register {
  id = 'counter', name = 'Count my tabs',
  run = function(ctx)
    s.ui.panel {
      title = 'Inventory', presentation = {mode = 'tab'},
      content = {type = 'heading', text = #s.tabs.list() .. ' tabs before this one'}
    }
  end
}
```

Find **Count my tabs** in **Ctrl+Shift+P**. To remove either example, rename
its file with a `.disabled` suffix. Check errors with `overshell doctor modes`.
For completion in LuaLS, run `overshell settings sdk` and add the generated
`sdk` folder to your editor's `workspace.library` setting.

## React to a command finishing

The [Test receipt plugin](/OverShell/manual/plugins/#try-test-receipt) listens
for `command.finished` and can open a test report beside your prompt. The Lua
event includes timing, the exit status and command text when available. For
the output itself, inspect [command blocks](/OverShell/manual/output/) or run
the job through the [CLI](/OverShell/manual/automation/).

## Adopt a complete example

[Download the mode collection](/OverShell/generated/modes.zip). Read a file,
copy the one you want to your `modes` folder, then run `overshell settings validate`.
The collection includes a dashboard, keyboard commands and a tab placement policy.

| When you want to… | Start here |
|---|---|
| Change how new tabs are placed or react to events | [Lua SDK](/OverShell/manual/lua/) |
| Assemble tools and collect input | [Modes](/OverShell/manual/modes/) |
| Drive a second terminal from a script | [CLI and command results](/OverShell/manual/automation/) |
| Drive the workspace from an agent | [MCP](/OverShell/mcp/) |
| Connect another executable or write a .NET extension | [Extensions](/OverShell/manual/extensions/) |
