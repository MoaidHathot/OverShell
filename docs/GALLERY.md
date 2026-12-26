# OverShell in pictures

**[A $4 decision · watch the 42-second walkthrough](https://moaidhathot.github.io/OverShell/#tour)**
starts with one PowerShell tab, ready for a command.

![PowerShell waiting at the prompt after listing the sample files and reading the brief](images/brewday/00-prompt.png)

Type [**`overshell --demo`**](images/brewday/00-demo.png) to open a separate
[checkout workspace](images/brewday/01-checkout.png). A scripted MCP client
shows a delivery choice. Review the updated order, the tests and a native Lua
summary. [Run it yourself](../examples/brewday/README.md).

![Brewday checkout with free delivery opened through Lua Review](images/brewday/04-review.png)

These are captures of OverShell on Windows with example projects and sessions.
Open a picture at full size for details. The workspace leader below is
`Ctrl+Shift+;`: press it once, release, then press the next key.

[Open the interactive gallery](https://moaidhathot.github.io/OverShell/generated/gallery.html).
Use the arrow keys to browse or press `G` for the thumbnail grid. Offline,
open [gallery.html](gallery.html) in your checkout.

[Output](#find-a-result) · [Status](#know-when-to-come-back) · [Automation](#review-client-input) · [Composer](#compose-for-the-herd) · [History](#recover-closed-work) · [Panes](#panes-and-tools) · [Review](#review-a-checkout) · [Modes](#make-it-yours) · [Keyboard](#learn-the-keys) · [Workspaces](#find-your-work)

## Find a result

**Ctrl+Shift+L → All terminals → Failures.** Inspect the folder, exit code and
output together. Copy just the result, or select **Ask an agent…** to review
a question about the failure before sending it.

![Command blocks with a delivery rate mismatch and exit 17](images/command-blocks.png)

**Ctrl+Shift+U → Regex.** The same search finds receipts in Build and Checkout.
**F6** puts you in the read-only text. **Ctrl+Shift+M** takes you straight to
copy mode in one terminal. [Reproduce the search in PowerShell](OUTPUT.md).

![A regular expression finds Receipt 101 and shows the surrounding lines](images/search-output.png)

## Know when to come back

**Ctrl+Shift+E.** Checkout reports a request for approval. Inspect the source
of the request, then answer in the terminal. [Try a program status report](GUIDE.md#live-program-status).

![An amber ring next to Checkout and an ordinary PowerShell tab](images/program-status.png)

**Ctrl+Shift+W.** OverShell asks before ending this waiting process.
**Keep open** has focus. To leave the whole workspace running, use **Hide and
keep running** when closing its window.

![Confirmation with terminal name, folder and process ID](images/close-busy.png)

**After a cold restart.** Check the executable, folder and arguments of a
program's single-use proposal. **Start fresh** opens the usual profile.
**Run once** starts a new process. [Recovery choices](HISTORY.md).

![Program resume review with both arguments visible and Start fresh selected](images/program-review.png)

## Review client input

**Ctrl+Shift+P → AI and client activity…** Filter by client, command or target.
Here the list shows requests from the CLI and a test MCP client. [Try it with
two PowerShell tabs](AUTOMATION.md).

![Activity with a submitted command selected and a preview of the exact input](images/client-activity.png)

## Compose for the herd

**Read the tab strip.** Here tab 2 needs an answer, tab 3 is still working
and tab 4 has an unread result. [Watch the working arc rotate](images/agent-indicators.gif).
The open arc stays visible with reduced motion or without a second line.

![Four tabs showing idle, needs you, working and done](images/agent-indicators.png)

**Follow a task through an upgrade.** The moving line under Test checkout
shows activity without a percentage. Run tests reports 63%. Both indicators
follow their running terminals when the UI reconnects.

![Two working agents showing indeterminate and measured progress](images/agent-progress.png)

**Ctrl+Shift+B** targets eligible agents. These three are busy or waiting for input.
The [delivery guide](GUIDE.md#10-the-prompt-bar-and-snippets) explains what happens next.

![The themed composer and its recipient preview](images/composer-broadcast.png)

| F2 · Recipients | F3 · Delivery | F6 · Routes |
|---|---|---|
| ![Target menu with counts](images/composer-targets.png) | ![Four delivery modes](images/composer-modes.png) | ![Preview by recipient with status](images/composer-recipients.png) |

**F4** opens the outbox. A pending count also appears on each relevant Herd row.

| Herd | Editing one pending message |
|---|---|
| ![Three agents with one pending message each](images/composer-herd.png) | ![An outbox edit with Save changes and Back](images/composer-edit.png) |

![The compact light composer with @Mobile selected](images/composer-tiled-light.png)

## Recover closed work

**Leader → Shift+Z.** The History page groups closed
tabs, earlier windows and autosaves by day. `Ctrl+Shift+Z` reopens the last item
directly. [How to recover one tab, a selection or a window](HISTORY.md).

![History with tabs, a file panel, earlier windows and autosaves](images/history-overview.png)

**Combine selections.** Two tabs from a four-tab window and a closed terminal
are checked. The action shows how many will reopen.

![Three selected terminals from two history entries](images/history-batch.png)

**Keep the windows separate.** With two whole windows checked, the inspector
offers to reopen each as an independent workspace. The primary button adds the
five tabs here instead.

![Two selected windows offer five tabs here or two separate workspaces](images/history-windows.png)

**Stay tiled.** At narrow widths choose **Details** to switch from the list to
the window contents, then **Back** to return to the same row.

| Results | Individual tabs |
|---|---|
| ![History in a narrow light window](images/history-tiled.png) | ![Choosing terminals in the compact details view](images/history-tiled-detail.png) |

## Panes and tools

**Leader → A → Project explorer.** Select a file to change its preview. Keep the
shell on the left while browsing the working tree on the right.

![PowerShell showing a diff, a file tree, and a linked Markdown document](images/panes.png)

**Leader → L → G.** LazyGit runs in a floating terminal for this worktree. With
Vim motions enabled, use **leader → G** instead. [Apps, docking and placement](BLOCKS.md).

![LazyGit in a floating panel with the original terminal behind it](images/lazygit.png)

## Review a checkout

**Leader → E.** Here the terminal ran six tests, then started a local server.
Review found the URL. Use the buttons above the browser to change the viewport
or compare screenshots, or the speech bubble to annotate a crop for feedback.

![Running checkout with order summary and a local development server](images/review.png)

**Select Tests.** Choose a JUnit XML or TRX file. This panel reads the report,
so you decide when to run the tests. Select a result for details.

![The Tests panel showing results of the checkout suite](images/review-tests.png)

**Select Review.** Type notes next to the plan. Accept and Request changes open a
confirmation editor. Check the destination before sending to the original agent.
In an ordinary shell you get an editable draft. [Walk through Review](MODES.md#review-a-change).

![Review checklist and notes with Accept and Request changes actions](images/review-notes.png)

## Make it yours

**Right-click +** for a one-off position or choose **Change new tab position…**.
Each row shows where the new tab goes. Here C is active and B–E are grouped.

![Seven placement strategies with the new tab highlighted in each row](images/tab-position-picker.png)

**Ctrl+Shift+P → Install a Lua example…** Read the source before copying an
editable script to your configuration. [Try the examples](LUA.md#try-a-working-example).

![Lua example picker with the Tab flow script visible](images/lua-example-picker.png)

**Leader → V → P** after installing **Workspace pulse**. This native panel is
[written in Lua](blocks/modes/pulse.lua). In this test workspace Build is working
and Release notes needs a response. **Refresh snapshot** updates the same panel.

![Workspace pulse showing one waiting agent and one working agent](images/lua-workspace-pulse.png)

**Leader → Shift+A.** Inspect the apps and modes in your configuration. Edit a
copy of a bundled Lua mode, create a JSONC recipe, or assign a shortcut.

![Apps and modes showing Review, its description and input contract](images/manager.png)

**Review changes → Run with…** Supply a URL or test report explicitly. Choose
both images to compare them. These fields come from the [mode definition](../src/OverShell.Core/Resources/modes/review.lua).

![Review form with URL, test report, two images and a multiline plan](images/review-inputs.png)

## Learn the keys

**Ctrl+Shift+/** opens the live map. Here `block.focus` shows both Vim and arrow
motions. Search by action, command ID or key. [Leaders, alternatives and Vim](GUIDE.md#leaders-alt-free-shortcuts-and-vim-motions).

![The active workspace filter and both optional keyboard profiles](images/shortcuts.png)

## Find your work

**Click the logo.** Pick an attached workspace to switch, or reconnect to a hidden
one. **Reconnect** keeps the processes running, including the contents of the shell.

![Quick switcher with a workspace available to reconnect](images/switcher.png)

**Workspace Hub → All terminals.** A waiting conversation rises above background
work. See its project, workspace and status before jumping to it.

![Workspace Hub with terminals from several workspaces and a selected agent](images/workspace-hub.png)

**[Restart the host and restore workspaces](GUIDE.md#restart-the-host-and-restore-workspaces).**
Check the whole pool before confirming. The review includes hidden workspaces. When
activity reporting is available, wait for three consecutive idle checks.

| Restart review | Waiting for idle |
|---|---|
| ![Review of an open workspace and a hidden one](images/host-upgrade-review.png) | ![First idle check with a cancel button](images/host-upgrade-waiting.png) |

**Saved for later.** Pin a task, add next steps and use collections or searches
to find it again. [Choose the right kind of recovery](GUIDE.md#11-sessions-restore-resume-and-history).

![Saved for later with five tasks and a resumable agent session](images/saved-work.png)
