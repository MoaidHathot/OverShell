---
title: Program and agent status
description: Read progress, spot background failures, check where a request came from and choose an agent integration.
---

Press **Ctrl+Shift+E** on a terminal. **State** tells you what is happening,
**why** shows the evidence and **authority** tells you where it came from.
You can use the tab indicators with ordinary shell commands too.

![Tab indicators for idle, needs you, working and done](/OverShell/generated/images/agent-indicators.png)

## Start with a PowerShell command

Run `Start-Sleep 6; cmd /c exit 17` in one PowerShell tab and switch to
another. The first tab shows **Error** until you visit it. Even a short
background failure counts. Successful commands and those without a known
exit code can signal completion after five seconds. Press **Ctrl+Shift+L**
and choose **All terminals** to [read the result](/OverShell/manual/output/).

## Read a program's request

![The Checkout tab asks for approval next to PowerShell](/OverShell/generated/images/program-status.png)

An **open arc** means working. The line beneath a tab shows reported progress.
A **closed ring** marks a question, approval or sign-in request. Silence alone
doesn't count. Green marks a result you haven't seen.

Programs can report their own status using **OSC 7501**. A waiting worker can
surface even when its parent is idle. [Try a question in PowerShell](/OverShell/manual/guide/#live-program-status).
Visit the terminal to answer. Reporting a status gives a program no way to
receive replies from the Inbox, toasts or broadcasts.

When several signals are present, an active agent integration takes priority,
then a current program report, then detection from the title, screen, progress
and other terminal signals. **Ctrl+Shift+E → progress** distinguishes live
updates, retained history and the value restored by the session host.

## Choose your integration

Run `overshell integrations status` first. Choose the command for your installed tool:

| Tool | Install | What changes |
|---|---|---|
| OpenCode | `overshell integrations install opencode` | Per-client V2 plugin for session state, questions and replies |
| GitHub Copilot CLI | `overshell integrations install copilot` | A dedicated hooks file for session, prompt, stop and permission events |
| Claude Code | `overshell integrations install claude` | Activity hooks merged into Claude settings under a marker |
| Codex CLI | `overshell integrations install codex` | A notify script for turn completion and thread ID. Other states still use detection. |

Run the agent **inside OverShell**. Use `/reload` in OpenCode V2 after installing
or updating the bridge. For other clients, start a new session to load the hooks.
If you already have custom hooks, use
`overshell integrations show claude` or `overshell integrations show codex` to
inspect the entries before merging. To undo, for example, run
`overshell integrations uninstall opencode` and reload the client.

## See who needs a decision

Press **Ctrl+Shift+I** to open the Inbox, or **Ctrl+Shift+J** to visit the next
waiting tab. Check the request and the reply route shown in the Inbox. Available
actions depend on the agent and its integration. **Enter** on a row visits the
terminal. Use **y** or **n** only for a supported permission request.

To turn a failed command into a question for an agent, use
[Ask an agent…](/OverShell/manual/output/#ask-about-the-failure). To let the
client open panes and use workspace tools, [connect your AI](/OverShell/mcp/).
