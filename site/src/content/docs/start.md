---
title: Your first workspace
description: Open a shell, add a second pane, then turn a Lua script into a native tab.
---

[Get OverShell](/OverShell/download/) and start it. You can do this entire walkthrough with PowerShell and a text file.

## Start with what you know

![One PowerShell tab waiting for input](/OverShell/generated/images/brewday/00-prompt.png)

Press **Ctrl+Shift+N** and pick a Windows Terminal profile. OverShell reads the
profiles, colours and fonts from your settings without editing the file. To use
Windows Terminal Preview instead, press **Ctrl+Shift+P**, find **Setting: Profile
source** and choose **preview**.

:::tip[Remember one shortcut]
**Ctrl+Shift+P** searches commands by name. **Ctrl+Shift+/** shows the current keyboard map, including changes you've made.
:::

## Put a file beside your prompt

Press **Ctrl+Shift+;**, release, then **A** and choose **Project explorer**. Select
a Markdown file or a source file. The shell stays open while you browse. Try the
same with a CSV and you'll see a table.

![A terminal beside the project tree and a Markdown preview](/OverShell/generated/images/panes.png)

Each view is a **block**. A tab can hold one block, a split, or a stack of views.
Drag a pane header onto the empty tab strip to give it its own tab. To close one
pane, focus it and press **Ctrl+Shift+W**.

## Give a script a tab

1. Search **Install a Lua example** in the palette and select **Workspace pulse**.
2. Press **Ctrl+Shift+;**, release, then **V**, **P**.
3. Open another tab and return. Choose **Refresh snapshot**. The count changes.

This is a native panel defined in [a short Lua file](https://github.com/MoaidHathot/OverShell/blob/main/docs/blocks/modes/pulse.lua).
You can edit your copy or rename it to `pulse.lua.disabled` to remove the command.

**Next:** [Keep a job running](/OverShell/multiplex/), [connect your AI](/OverShell/mcp/), [change a checkout with MCP](/OverShell/brewday/) or [make a mode](/OverShell/customize/).
