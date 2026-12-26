# OverShell cookbook

Start in a PowerShell tab **inside OverShell**, with `overshell` on PATH. ZIP
users can substitute the full path to `OverShell.exe`. Everything here works
without a coding agent. Press **Ctrl+Shift+P** to search commands by name.

## Find a failure after the prompt returns

```powershell
Write-Output 'Delivery rate mismatch'; cmd /c exit 17
Get-Date
```

Run each line separately. **Ctrl+Shift+L → Failures** shows the earlier
command even though the last one succeeded. Search for `exit 17` or part of
the message. **Copy output** gets the error alone. For a line anywhere in
scrollback, [search every open terminal](OUTPUT.md) with **Ctrl+Shift+U**.

## Collect a long build without running it twice

In a second PowerShell tab, change to your .NET solution's folder, give the
tab the alias `build` and leave its prompt empty. From the first tab:

```powershell
overshell wait alias:build --prompt --timeout 10
$job = overshell run alias:build --timeout 30 -- 'dotnet build' | ConvertFrom-Json
```

Review the destination and choose **Allow once**. If the build outlasts the
wait, work in the first terminal until you're ready to check again:

```powershell
if ($job.submitted -and !$job.completed) {
    $job = overshell wait $job.tab --run $job.runId --timeout 90 | ConvertFrom-Json
}
$job | Format-List completed, exitCode, output
```

Repeat only the wait while the result is pending. If verification stops,
inspect the build tab. [Try a timed example without a project](AUTOMATION.md).

## Keep a document beside the command

From a repository with a README:

```powershell
overshell open README.md --right
overshell block list
```

The first command opens a Markdown view. The second lists the live blocks,
including the document and its terminal. Click the page header to focus it and
press **Ctrl+Shift+W** to close just that block. Change the path to a CSV to
inspect it as a table, or to `src/main.cs:12:4` to jump to a source position.

## Make a reusable reading mode

Copy [focus.jsonc](blocks/modes/focus.jsonc) to `modes/focus.jsonc` under the
configuration directory shown by `overshell settings path`. Run:

```powershell
overshell settings validate
overshell doctor modes
```

Press **Ctrl+Shift+;**, release, then **M**. Choose **Reading room** and select
a file. The right pane takes 40% of the workspace. Change `40%` in the recipe
and use it in a new tab. Removing the file removes the mode after reload.

## Give a tool a whole tab

Choose **Install a Lua example** in the command palette and select **Workspace
pulse**, or use:

```powershell
overshell settings example pulse
```

Press **Ctrl+Shift+;**, then **V**, **P**. The numbers are read from your live
workspace. Create another tab, come back and click **Refresh snapshot**. Edit
the [Lua source](blocks/modes/pulse.lua) in your personal `modes` directory to
add your own metric, or rename the file to `pulse.lua.disabled` to unload it.

![Workspace pulse is a Lua-built tab with counters and a refresh button](images/lua-workspace-pulse.png)

## Review a local website

Start your project's dev server and run its tests with JUnit or TRX output.
Substitute your URL and report path:

```powershell
overshell mode review --url http://localhost:5173/checkout --tests .\suite.xml --plan 'Check the delivery charge'
```

Choose **Tests** to inspect the results or **Preview** to see the site.
**Ctrl+Shift+;**, then **X** hides or restores the companions. Review reads a
report; it doesn't start your server or run your tests. [Review details](MODES.md)

## Let an MCP client ask a question

Run the [Brewday checkout](../examples/brewday/README.md) in a separate sample
workspace. The client calls `overshell_show_ui`, waits for an explicit choice,
and updates the checkout. Try the other choice on a second run. A real coding
agent can call the same tools through `overshell mcp`.

![OverShell tab showing two delivery decisions published through MCP](images/brewday/03-choice.png)

## Keep Alt and Space for your other tools

Press **Ctrl+Shift+/**, choose **Alt-free**, and enable **Vim motions** if you
like. With the terminal focused, press **Ctrl+Shift+;**, then **H J K L** to
move between panes. In Neovim, Space stays available as your leader. The same
map turns either option off. [Keyboard reference](GUIDE.md#leaders-alt-free-shortcuts-and-vim-motions)

## Prove a process survived

In an ordinary PowerShell tab run `$marker = [guid]::NewGuid(); $PID; $marker`.
Choose **Workspace: Hide and keep running** in the palette of a persistent
workspace. Reconnect via Workspace Hub and run `$PID; $marker`. Both values
should match. A [host restart](GUIDE.md#restart-the-host-and-restore-workspaces)
or [History restore](HISTORY.md) starts new processes.
