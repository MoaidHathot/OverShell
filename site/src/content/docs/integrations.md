---
title: Track agent activity
description: Choose an integration, inspect agent status and answer requests from the Inbox.
---

You can run a coding CLI in any shell. OverShell watches signals such as the
title, progress and visible prompts. A supported integration adds information
directly from the agent. **Ctrl+Shift+E** shows how a state was determined.

![Tab indicators for idle, needs you, working and done](/OverShell/generated/images/agent-indicators.png)

## Choose your integration

Run `overshell integrations status` first. Choose the command for your installed tool:

| Tool | Install | What changes |
|---|---|---|
| OpenCode | `overshell integrations install opencode` | Per-client V2 plugin for session state, questions and replies |
| GitHub Copilot CLI | `overshell integrations install copilot` | A dedicated hooks file |
| Claude Code | `overshell integrations install claude` | Marked entries merged into Claude settings |
| Codex CLI | `overshell integrations install codex` | A notify script and config entry |

Run the agent **inside OverShell**. OpenCode V2 reloads plugins after a save;
use `/reload` if needed. For other clients, start a new session to load the hooks.
If you already have custom hooks, use
`overshell integrations show claude` or `overshell integrations show codex` to
inspect the entries before merging. To undo, for example, run
`overshell integrations uninstall opencode` and restart the agent.

## See who needs a decision

An open arc means working. A closed amber ring means an explicit request was
detected. Silence alone doesn't count. Green marks a result you haven't seen.

Press **Ctrl+Shift+I** to open the Inbox, or **Ctrl+Shift+J** to visit the next
waiting tab. Check the request and the reply route shown in the Inbox. Available
actions depend on the agent and its integration.

Want the agent to **open tools** as well as report status? [Connect your AI](/OverShell/mcp/).
