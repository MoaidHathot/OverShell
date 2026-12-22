# OverShell 0.12.1 — History and message delivery

Recover tabs from earlier windows and send a message to several agents without
interrupting the ones still working.

## Recover closed work

Press `Ctrl+Shift+Z` repeatedly to reopen recent tabs and eligible panels, newest
first. Terminal closures remember their position, group, profile, directory and
available conversation information. The last 20 terminal closures survive restart.

Open **Workspace Hub → History** with `Ctrl+Shift+;`, release, then `Shift+Z`.
Search across closed tabs, earlier windows and autosaves. Check individual tabs
from several snapshots and choose **Reopen**, or restore complete snapshots as
separate windows. **Skip open tabs** is on by default when adding work here.

![Choosing two tabs from an earlier window](images/history-choose-tabs.png)

History starts new processes. To return to a running shell and its variables,
choose **Background → Reconnect**. [History walkthrough](HISTORY.md).

## Compose for the herd

Choose **Compose message…** in Herd or press `Ctrl+Shift+Enter`. `Ctrl+Shift+B`
targets all agents in this workspace. Use `F2` for recipients, `F3` for delivery,
`F6` to preview each route and `F4` to open the outbox.

| Mode | Behavior |
|---|---|
| **When ready** (default) | Wait for each busy agent independently. Ordinary shells receive input immediately. |
| **Send now** | Submit immediately, using native steering when available. Use the Inbox for open questions and permissions. |
| **Queue next** | Send to the OpenCode V2 inbox when supported, otherwise use the local wait. |
| **Draft** | Paste without adding Enter. |

![Broadcasting to three agents in When ready mode](images/composer-broadcast.png)

Edit or cancel a pending delivery per recipient. Changing the reported conversation
cancels a local wait. Local waits last up to 30 minutes by default and end when
the UI closes. [Delivery settings and receipts](GUIDE.md#message-outbox).

## Install or upgrade

```powershell
dnx OverShell@0.12.1 -- version
dnx OverShell@0.12.1 -- --upgrade --instance main
```

The second command replaces Main's UI on a compatible session host while keeping
its live terminals. A UI-only upgrade keeps the older host. To try native queueing
alongside existing work, install the updated bridge and use a fresh host pool:

```powershell
dnx OverShell@0.12.1 -- integrations install opencode
dnx OverShell@0.12.1 -- --host composer --new-instance
```

Use `/reload` in OpenCode V2 after updating the integration. Check the recipient
preview for **OpenCode inbox**. See [live upgrades](GUIDE.md#live-instances-and-upgrades)
and the [illustrated tour](GALLERY.md).
