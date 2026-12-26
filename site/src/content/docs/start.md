---
title: Your first workspace
description: Start with PowerShell, find the result of a command, open a file beside the prompt and turn a Lua script into a tab.
---

[Get OverShell](/OverShell/download/) and start it. You can do this entire walkthrough with PowerShell and a text file.

## Start with what you know

![One PowerShell tab waiting for input](/OverShell/generated/images/brewday/00-prompt.png)

Press **Ctrl+Shift+N** and pick Windows PowerShell or PowerShell 7. OverShell reads the
profiles, colours and fonts from your settings without editing the file. To use
Windows Terminal Preview instead, press **Ctrl+Shift+P**, find **Setting: Profile
source** and choose **preview**.

:::tip[Remember one shortcut]
**Ctrl+Shift+P** searches commands by name. **Ctrl+Shift+/** shows the current keyboard map, including changes you've made.
:::

## Keep the result, skip the scrolling

Run this in a new PowerShell tab:

```powershell
Write-Output ('Subtotal: ' + (6 * 7))
```

1. Wait for the prompt, then press **Ctrl+Shift+L**. Pick the command you
   just ran. **Copy output** gives you `Subtotal: 42` without the command or prompt.
2. Press **Esc**, then **Ctrl+Shift+U**. Search for `Subtotal: 42`. This works
   across open terminals, even while another job is printing new lines.
3. Press **F6** and **y** to copy the selected match. **Esc** returns to the
   shell. To select a few lines without searching, start with **Ctrl+Shift+M**.

Try [a failed command and a two-tab regex search](/OverShell/manual/output/).
If the command list is empty, check [shell integration](/OverShell/manual/guide/#shell-commands).

## Put a file beside your prompt

Press **Ctrl+Shift+;**, release, then **A** and choose **Project explorer**. Select
a Markdown file or a source file. The shell stays open while you browse. Try the
same with a CSV and you'll see a table.

![A terminal beside the project tree and a Markdown preview](/OverShell/generated/images/panes.png)

Each view is a **block**. A tab can hold one block, a split, or a stack of views.
Drag a pane header onto the empty tab strip to give it its own tab. To close one
pane, focus it and press **Ctrl+Shift+W**. If you try to close a busy terminal,
**Keep open** lets the job continue.

## Give a script a tab

1. Search **Install a Lua example** in the palette and select **Workspace pulse**.
2. Press **Ctrl+Shift+;**, release, then **V**, **P**.
3. Open another tab and return. Choose **Refresh snapshot**. The count changes.

This is a native panel defined in [a short Lua file](https://github.com/MoaidHathot/OverShell/blob/main/docs/blocks/modes/pulse.lua).
You can edit your copy or rename it to `pulse.lua.disabled` to remove the command.

## Where next?

- [Hands-on tutorial](/OverShell/manual/tutorial/) — tabs, shortcuts, layouts and optional agent exercises.
- [Leave a job running](/OverShell/multiplex/) — reconnect to the same live process.
- [Automate a terminal](/OverShell/manual/automation/) — run a job from another PowerShell tab and collect the result later.
- [Try a checkout](/OverShell/brewday/) with a scripted MCP client, [connect your AI](/OverShell/mcp/) or [make a mode](/OverShell/customize/).
