# Find and copy terminal output

You remember the error, but which tab printed it? Search the text in **all
open terminals** with `Ctrl+Shift+U`. If you know which command failed, use
`Ctrl+Shift+L` to see its output, folder and exit code together.

Try these steps in two new PowerShell tabs in the same OverShell window. They
need no project, plugins or agent.

## Find a line in another tab

In the first tab, run:

```powershell
1..150 | ForEach-Object { "Receipt $_" }
```

In the second, run:

```powershell
Write-Output ('Receipt ' + 704)
```

1. Press **Ctrl+Shift+U**. Turn on **Regex** with **Ctrl+R** and search for
   `Receipt (10[0-2]|704)\b`. You should see receipts 100, 101 and 102 from
   the first terminal, and 704 from the second.
2. Use **F3** and **Shift+F3** to move between matches. The preview selects
   the matching text. Press **F6**, then **y** to copy it. **Ctrl+F** returns
   to the query.
3. Choose **Go to tab** to visit the source, or **Esc** to stay where you were.

![Search all terminals with Receipt 101 selected in the read-only preview](images/search-output.png)

The preview is a snapshot. New output can scroll by in the terminal without
moving your selection. Press **F5** to take a new snapshot. To search just the
current terminal, use **Ctrl+Shift+F**. Plain text search selects the match in
the live buffer. Press **Ctrl+R** in that box for a regex snapshot, or choose
**All** to carry the query across terminals.

## Copy a few lines with the keyboard

Press **Ctrl+Shift+M** to start at the end of the current terminal's snapshot.
Move up to the lines you want. Hold **Shift** while moving with the arrows to
extend the selection. Press **y** or **Enter** to copy it, then **Esc** to close.

Prefer Vim keys? Press **v** to start selecting, move with **h j k l** or by
word with **b** and **w**, then press **y**. These keys act on the preview.
In the live shell, hold **Ctrl+Shift** and use **↑/↓**, **Page Up/Down** or
**Home/End** to scroll by line, page or to either end.

## Find a failed command

In a spare PowerShell tab, run this **one line** and switch to the other tab
before the six seconds are up:

```powershell
Start-Sleep 6; Write-Output 'Delivery: expected 5.00, got 0.00'; cmd /c exit 17
```

Only the child `cmd` exits. PowerShell stays open. The tab with the failed
command shows **Error** until you visit it. Even a short
failure counts. A successful background command needs at least five seconds
to trigger a completion notice.

1. From the other tab, press **Ctrl+Shift+L**. Select **All terminals** and
   **Failures**, then search for `exit 17`. The **5 s or longer** filter
   narrows the list to slower jobs.
2. Use **↑/↓** to select a command and **Enter** to focus its output.
   **Copy command** gives you the line to edit. **Copy output** gives you
   just the retained result. Neither runs it again.
3. For the latest result in the current tab, **Ctrl+Shift+P → Copy last
   command output** is a shortcut. **Jump to previous prompt** and **Jump to
   next prompt** move the live viewport between shell marks.

![The selected checkout command exited with code 17; the output shows a delivery rate mismatch](images/command-blocks.png)

### Ask about the failure

If you have a coding agent open in another tab, choose **Ask an agent…** on
the failure. Select a conversation. OverShell prepares an editable question
with the folder, command, exit code and retained output. Remove anything private
and decide whether to send it. The draft stays addressed to that conversation;
clear the text to release it. If you already have a draft, finish or clear it
first.

From the failing terminal, **Ctrl+Shift+;**, release, then **Shift+E** starts
with its most recent failure. Plain **E** after the same leader opens
[Review](MODES.md#review-a-change).

## What can I recover?

| Looking for | Where to look |
|---|---|
| A line you saw, including output from a program without shell integration | **Ctrl+Shift+U** searches retained text. Overwritten or evicted rows can't be recovered. |
| A command and its result | **Ctrl+Shift+L** uses new, complete shell marks. It doesn't import PSReadLine history. |
| Which client requested input | **Ctrl+Shift+P → AI and client activity…** shows recent [client input previews](AUTOMATION.md#review-client-activity). |
| A job submitted by a script | [Wait with its run ID](AUTOMATION.md#run-once-and-collect-the-result). A screen capture only shows the current viewport. |
| A tab you closed | **Ctrl+Shift+Z** reopens an eligible tab with a new process. [Workspace History](HISTORY.md) holds saved context. |

**Empty command list?** Use a fresh interactive Windows PowerShell or
PowerShell 7 tab. Run `Get-Date` and let the prompt return. Press
**Ctrl+Shift+E** to check shell integration. For custom launch commands, Bash
or Zsh, see [shell setup](GUIDE.md#shell-commands). Search and copy mode work
without these marks.

**Missing older results?** Command blocks live in this window's memory. The
list holds up to 200 commands and may trim long output. Closing or transferring
a terminal removes its entries. **Clear all** clears the whole window, even
when filtered. Turn off **Keep command blocks in memory** to stop collection.
See [command limits](GUIDE.md#shell-commands) and [snapshot and regex limits](GUIDE.md#search-output-and-copy-mode).
