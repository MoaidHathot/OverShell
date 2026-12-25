# OverShell 0.17.0 · Read the result

Search the output of every open terminal, select text with the keyboard and
browse command blocks by folder, duration and exit status. Turn a failed command
into an editable question for an agent you choose.

## Find and copy

At a normal PowerShell prompt, run `1..150 | ForEach-Object { "Receipt $_" }`.
Press **Ctrl+Shift+U**, enable **Regex** and search for `Receipt 10[0-2]`.
Use F3 to step, F6 to select text and F5 to read fresh output. The live command
keeps running while you inspect a snapshot.

![Searching rendered output across terminals](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.17.0/docs/images/search-output.png)

**Ctrl+Shift+M** opens copy mode. Select with Shift+arrows or press `v` and
move with `h j k l`. Press `y` to copy. In a live shell use Ctrl+Shift with
↑/↓, Page Up/Down or Home/End to scroll.

## Command blocks

Press **Ctrl+Shift+L**. Pick an entry to inspect the output or copy just the
command. Choose **All terminals** for the whole window. Select a failure and
choose **Ask an agent…** to prepare a draft. Check the contents before sending.

![A failed checkout test in Command blocks](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.17.0/docs/images/command-blocks.png)

History is bounded and lives in memory for this window. Choose **Clear all**
or turn off `terminal.commandBlocks` to discard it. See the [shell guide](https://moaidhathot.github.io/OverShell/manual/guide/#shell-commands)
for integration and retention limits.

## Upgrade a running window

```powershell
dotnet dnx OverShell@0.17.0 -- --upgrade --instance main
dotnet dnx OverShell@0.17.0 -- --instances
```

This preserves the original session host, shells and conversations. Start a new
terminal for shell marks if the existing shell predates command tracking.
