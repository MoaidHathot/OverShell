# OverShell 0.15.1 · From the prompt to the result

Copy the output of one command, even when the first line has scrolled away.
Install a Lua or JSONC plugin from GitHub. Let your agent run a test and see
what happened in a private preview. Now available for **x64 and Arm64**.

## Start with a shell

Open a new PowerShell tab, run a build, then press **Ctrl+Shift+P** and choose
**Copy last command output** or **Jump to previous prompt**. Background commands
lasting at least five seconds can notify when they finish. PowerShell keeps your
prompt theme. The [shell guide](https://moaidhathot.github.io/OverShell/manual/guide/#shell-commands)
also covers enabling the Bash and Zsh hooks in WSL.

## Plugins in your dotfiles

Choose **Manage plugins…** or try the [Test receipt example](https://moaidhathot.github.io/OverShell/manual/plugins/):

```powershell
overshell plugin install github.com/MoaidHathot/OverShell/examples/plugins/test-receipt --version v0.15.1
```

![Reviewing the Test receipt plugin from GitHub](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.15.1/docs/images/plugin-review.png)

Inspect files before accepting a revision. The package manager keeps your choices
in `plugins/*.jsonc` and exact revisions in `plugins.lock.json`. Review updates,
roll back or disable a plugin from the same window. Startup reads a local index;
the first command or subscribed event loads the plugin's Lua code.

## Connect your AI

**Connect your AI** now finds clients added to your Windows user PATH after the
launcher started, including OpenCode via Chocolatey and Copilot CLI via WinGet.
Existing MCP entries are preserved. If one points into an older versioned tool
folder, [update its executable](https://moaidhathot.github.io/OverShell/mcp/).

* `overshell_wait` can wait for a fresh prompt. `overshell_run` returns the exit
  code, duration and retained output. `overshell_run` and `overshell_send` request
  confirmation in terminals you own. Typing in a client-created terminal takes
  back control. Stopping a wait leaves an already submitted command running.
* `overshell_browser` captures a PNG, reads recent errors, clicks a control or
  fills a field in the private local preview the client opened. Click the **AI**
  chip in that preview to end access.

![Review input in a PowerShell tab](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.15.1/docs/images/command-review.png)

## Also in this release

* Review lists untracked files. Choose LazyGit as the `git.diff` provider if
  you prefer its interface.
* The SQLite viewer pages through read-only table and view data.
* Review multiline pastes when the current program lacks bracketed paste.
* After an interruption, recover up to 200 lines per tab by default, protected
  with your Windows account. `session.recoveryRows` adjusts the limit.
* One malformed personal Lua file no longer disables all other modules on launch.

## Install and upgrade

Choose the ZIP for your architecture; `-selfcontained` includes the runtime.
Or install `dotnet tool install --global OverShell --version 0.15.1`. For a
live replacement of Main, run from a separate PowerShell window:

```powershell
dotnet dnx OverShell@0.15.1 -- --upgrade --instance main
dotnet dnx OverShell@0.15.1 -- --instances
```

This keeps the existing session host, processes and conversations. Open a new
shell for command marks. A client inheriting a terminal endpoint needs a current
host for the new routes. [Review a host update](https://moaidhathot.github.io/OverShell/multiplex/)
when ready to restart the pool. Host replacement starts new processes.

The bundled [WPF control 1.26.261221.4](https://www.nuget.org/packages/OverShell.Terminal.Wpf/1.26.261221.4)
adds native mark navigation and command output. ConPTY remains on 1.25.261221001.
