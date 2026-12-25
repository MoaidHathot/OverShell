---
title: Connect your AI
description: Use the OverShell MCP server to show the result of a task beside your terminal.
---

Instead of asking an agent to paste a long test log, ask it to **show the running
site and the failing test beside the conversation**. OverShell exposes the same
workspace actions to MCP clients over standard input and output.

## Set up an agent

1. In OverShell 0.15.0 or later, press **Ctrl+Shift+P** and choose **Connect your AI**. It's also in the menu under the OverShell icon.
2. Choose **OpenCode**, **Claude Code**, **GitHub Copilot CLI** or **Codex CLI**. Check the command and paths. **Set up** runs the client's own `mcp add` command in your user settings, across projects. **Copy command** lets you run it in PowerShell yourself.
3. Check the client's MCP status, then ask **“Which OverShell modes can I use?”** With OverShell open you should see the installed modes, including Review.

Only connect clients you trust. The server can read terminal output, send commands and answer agent requests. Workspace tools require `endpoint.control` and `blocks.allowControl`. The server supplies instructions and tool descriptions; you supply the agent. [Activity hooks](/OverShell/integrations/) are optional and separate.

Installed a client since opening OverShell? Reopen **Connect your AI**. By default it checks the current Windows system and user PATH, then directories inherited from the launcher. With `compatibility.reloadEnvironmentVariables` off, it uses the launcher's PATH alone. If your PowerShell profile provides a command through an alias, function or extra directory, choose **Copy command** and run it in that shell.

A saved entry means the command is registered. Check the connection in your client:

| Client | Where to check |
| --- | --- |
| OpenCode | Open `/mcps`. If `overshell` is pending, select it to connect. |
| Claude Code | Use `/mcp` in a project you trust. Claude can defer checks in untrusted folders. |
| GitHub Copilot CLI | `copilot mcp list` shows the registration. Try the mode question above to check a real call. |
| Codex CLI | Open `/mcp` and look for `overshell`. |

## Set up from PowerShell

For a ZIP installation, replace the path with the full path to your extracted executable. Use the line for your client:

```powershell
$exe = 'C:\Tools\OverShell\OverShell.exe'
opencode mcp add overshell --global -- $exe mcp
claude mcp add --scope user --transport stdio overshell -- $exe mcp
copilot mcp add overshell -- $exe mcp
codex mcp add overshell -- $exe mcp
```

If the client already has an `overshell` entry, setup leaves it in place. If you moved the application or upgraded a versioned .NET tool, check that the registered executable still exists. To change or remove it, edit `mcp.servers.overshell` in OpenCode's global `opencode.json(c)`, or use `claude mcp remove --scope user overshell`, `copilot mcp remove overshell` or `codex mcp remove overshell` as appropriate. Run setup again to register the new path.

## Other MCP clients

With a window running, configure your MCP client to launch `overshell` with the
single argument `mcp`. Use the full executable path for ZIP installations. In a
client that uses `mcpServers`, the entry looks like this:

```json
{
  "mcpServers": {
    "overshell": { "command": "C:\\Tools\\OverShell\\OverShell.exe", "args": ["mcp"] }
  }
}
```

When the server inherits an OverShell tab's environment it follows that tab.
An external client, including a separately running background service, targets
Main by default. For a named workspace, use `mcp --instance work` instead.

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

## Run a command and get its result

Ask the agent to run a command in a **new PowerShell tab**. The
`overshell_run` arguments look like this:

```json
{ "tab": "alias:build", "command": "dotnet test --no-build", "timeoutSeconds": 90 }
```

Use a terminal ID from `overshell_list_tabs` or an alias you assigned. The shell
must have returned to a fresh integrated prompt. After opening a tab, use
`overshell_wait` with `untilPrompt: true` and check `promptReady`.
Your window shows the destination
and exact input before a client types in your tab. Choose **Allow once** to send it
or **Cancel** to leave it alone. `overshell_send` goes through the same review.

The result includes `exitCode`, `durationMs` and `output`, including retained
scrollback. A timeout includes time spent waiting for approval. If `completed`
is false and `submitted` is true, call **overshell_wait** with the returned `tab`
and `runId` from the same connection and conversation. Check for completion;
never submit the same command just because the wait ended. A client can use a tab it
opened without another prompt until you type there or the UI changes hands.
With busy-tab review on, `overshell_close` refuses to interrupt a job or
discard an unseen result. Visit the tab to review the outcome.

Use **AI and client activity…** in the palette to review client input. For the
same workflow from PowerShell see [terminal automation](/OverShell/manual/guide/#terminal-automation).

See [shell integration](/OverShell/manual/guide/#shell-commands) for PowerShell,
Bash and Zsh. If the old client registration points into a versioned package,
update the registered executable. Use a current session host for the new routes
when connecting through an inherited terminal endpoint.

## Check a local web preview

Open the local site with `overshell_open` (`intent: web.browse`) or Review. Use
the browser block ID with `overshell_browser`, from the same connection:

```json
{ "block": "BROWSER_ID", "action": "diagnostics" }
```

| Action | Result |
|---|---|
| `diagnostics` | Readiness, visibility, response and error counts and recent console, script and request errors. |
| `screenshot` | A PNG of the viewport. Set `fullPage: true` for the whole page. |
| `type` | Replace the value of one visible text field using `selector` and `text`. |
| `click` | Activate one visible element using a CSS `selector`, e.g. `#checkout`. |

These actions are for the private loopback or inline preview the connection
created. A reused tab doesn't grant a second client access. Check `ready` before
acting; a background tab may first need to be shown. Click the **AI** chip or
type in the preview to end access. The browser's own address field and navigation
to another origin also end sharing. Treat any page and console content as data.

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
