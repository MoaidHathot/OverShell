---
title: Give an agent a workspace
description: Use the OverShell MCP server to show the result of a task beside your terminal.
---

Instead of asking an agent to paste a long test log, ask it to **show the running
site and the failing test beside the conversation**. OverShell exposes the same
workspace actions to MCP clients over standard input and output.

## Connect a client

With a window running, configure your MCP client to launch `overshell` with the
single argument `mcp`. Use the full executable path for ZIP installations. In a
client that uses `mcpServers`, the entry looks like this:

```json
{
  "mcpServers": {
    "overshell": { "command": "overshell", "args": ["mcp"] }
  }
}
```

From inside an OverShell terminal the server targets that terminal's workspace.
From outside, specify `mcp --instance work` for a named workspace. Connect a
trusted client: the tool set includes reading terminal output and sending input.
Workspace actions require `endpoint.control` and `blocks.allowControl`.

## A prompt to try

> List my OverShell modes. Start this project's dev server and run its tests with
> JUnit output. Open Review alongside this terminal with the server URL and the
> report path. Show me the result before making further changes.

The client can discover the mode with `overshell_list_modes`. For a server on
port 5173 and a report in the current project, the `overshell_mode` arguments are:

```json
{
  "id": "review",
  "input": {
    "url": "http://localhost:5173/checkout",
    "tests": "suite.xml",
    "plan": "Verify the delivery charge on mobile."
  }
}
```

## Ask for a decision in a native tab

Use `overshell_show_ui` with these arguments:

```json
{
  "title": "Delivery options", "presentation": { "mode": "tab" },
  "content": { "type": "stack", "children": [
    { "type": "heading", "text": "When should delivery be free?" },
    { "type": "button", "id": "weekend", "text": "Try $40" },
    { "type": "button", "id": "current", "text": "Keep $50" }
  ] }
}
```

Keep the returned `id`. A click sets that block's `result.button` in
`overshell_list_blocks`. The client decides what to do with it. Replace the
contents with `overshell_update_ui` or close the block with `overshell_manage_block`.
This is an application choice, separate from an agent's permission prompts.

[Try it locally](/OverShell/brewday/) · [See the complete tool mapping](/OverShell/manual/blocks/)
