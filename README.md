<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="brand/wordmark-on-dark.svg">
    <img src="brand/wordmark.svg" width="262" alt="OverShell">
  </picture>
</p>

<h1 align="center">A terminal your AI knows how to use.</h1>

<p align="center">
  A programmable terminal and local multiplexer for Windows.<br>
  Open a browser or a test report beside your shell. Build a tab in Lua.<br>
  Connect your agent through MCP and it can open those same tools for you.
</p>

<p align="center">
  <strong><a href="https://github.com/MoaidHathot/OverShell/releases/latest">Download for Windows</a></strong> ·
  <a href="https://moaidhathot.github.io/OverShell/">Website</a> ·
  <a href="https://moaidhathot.github.io/OverShell/start/">First session</a> ·
  <a href="https://moaidhathot.github.io/OverShell/manual/cookbook/">Cookbook</a> ·
  <a href="https://moaidhathot.github.io/OverShell/releases/">What's new</a>
</p>

<p align="center">
  <a href="https://moaidhathot.github.io/OverShell/#tour">
    <picture>
      <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/brewday/00-prompt.png">
      <img src="docs/images/brewday/tour.gif" alt="From a waiting PowerShell prompt, overshell --demo opens a checkout. A scripted MCP client shows a choice, three tests and a receipt built in Lua.">
    </picture>
  </a>
</p>

**[Watch the 42-second tour](https://moaidhathot.github.io/OverShell/#tour)** · [Full-size screenshots](docs/GALLERY.md) · [Try `overshell --demo`](examples/brewday/README.md) · [Connect your AI](https://moaidhathot.github.io/OverShell/mcp/)

## Get started

**Windows 10 build 19041 or later · x64 and Arm64 · MIT**

Download the **self-contained ZIP** from the [latest release](https://github.com/MoaidHathot/OverShell/releases/latest), extract everything and run `OverShell.exe`. It includes the .NET runtime. Release binaries are signed; `SHA256SUMS.txt` lists the downloads.

With the .NET 10 SDK and Desktop Runtime you can also run it once:

```powershell
dotnet dnx OverShell
```

Or install the [global tool](https://www.nuget.org/packages/OverShell):

```powershell
dotnet tool install --global OverShell
overshell
```

**First minute:** press **Ctrl+Shift+N** to open a familiar profile, then **Ctrl+Shift+;**, release, and press **A**. Choose **Project explorer**. Select a file to preview it beside your prompt. **Ctrl+Shift+P** finds commands by name.

## Your everyday terminal

Use PowerShell, WSL or your usual Windows Terminal profiles. OverShell reads your existing settings without changing them. Split panes, stack tools and move a live terminal between workspaces. Leave a job running in the background and reconnect to the same process while the local session host is alive.

![PowerShell beside a project tree and a Markdown preview](docs/images/panes.png)

After a build, choose **Copy last command output** in the palette. OverShell uses
the shell's command boundaries, even when the result has scrolled off screen.
Use **Jump to previous prompt** and **Jump to next prompt** to navigate the buffer.
Press **Ctrl+Shift+L** for recent command blocks, **Ctrl+Shift+M** to select text
with the keyboard or **Ctrl+Shift+U** to search output across terminals.

Know which background command failed and which job needs a decision. Programs
can [report their own status](docs/GUIDE.md#live-program-status) without a plugin.
If a program offers to reopen after a restart, review its arguments before running it.

Use `overshell explorer register` for **Open in OverShell** on folders. The
profile picker includes explicit OpenSSH aliases. For scripts, `overshell tabs`,
`run`, `wait`, `capture`, `send` and `events` use the [local control API](docs/GUIDE.md#terminal-automation).

[Shell profiles](docs/GUIDE.md#31-profile-source-and-default) · [Keyboard map](docs/GUIDE.md#4-keys-and-the-command-palette) · [Live sessions and upgrades](https://moaidhathot.github.io/OverShell/multiplex/)

## A tab can be a tool

Put a browser, document, Git diff, test report or interactive form in a tab of its own. A **mode** brings tools together around your current work. For example, start your dev server and run your tests, then open a review beside the terminal:

```powershell
overshell mode review --url http://localhost:5173/checkout --tests .\suite.xml
```

The [shipped Review mode](src/OverShell.Core/Resources/modes/review.lua) is a Lua script. Edit it, or use [a JSONC layout](docs/blocks/modes/focus.jsonc) to describe what should open where.

## Program the workspace

**Manage plugins…** installs Lua and JSONC packages from a local folder or GitHub.
Inspect the source and choose the exact revision you want. Keep a small declaration
per plugin in your dotfiles and use the lockfile to reproduce it on another PC.
[Try the Test receipt plugin](docs/PLUGINS.md).

Try **Install a Lua example** from the command palette and choose **Workspace pulse**. Press **Ctrl+Shift+;**, then **V**, **P**. The dashboard reads your live tabs, panes and agent states. Its [entire implementation](docs/blocks/modes/pulse.lua) is editable without compiling a DLL.

| Build your own | Start here |
|---|---|
| A layout, shortcut or project-specific tool | [Apps and panes](docs/BLOCKS.md) · [Modes](docs/MODES.md) |
| A native panel, event handler or tab placement policy | [Lua SDK and LuaLS](docs/LUA.md) · [Examples](docs/COOKBOOK.md) |
| A command, local service or .NET extension | [Extension guide](docs/EXTENSIONS.md) |
| A keyboard workflow that leaves Alt and Space free | [Alt-free and Vim navigation](docs/GUIDE.md#leaders-alt-free-shortcuts-and-vim-motions) |

## Connect your AI

Press **Ctrl+Shift+P → Connect your AI**. Choose OpenCode, Claude Code, GitHub Copilot CLI or Codex CLI. Review the command and select **Set up**. This registers `overshell mcp` in the client's user settings. Only connect a trusted client: the tools include reading output and sending commands.

Ask **“Which OverShell modes can I use?”** Then ask your agent to show a running site and its tests in Review, the same mode you can open from the keyboard.

For an integrated shell, `overshell_run` returns the exit status, duration and
output. Review proposed input before it reaches your terminal. Your next keystroke
takes back control of a terminal the agent opened. In a private local preview,
the agent can inspect errors, capture a screenshot and try the controls.

**Try it without a model:** run `overshell --demo` with Node.js 22+ and WebView2. A scripted MCP client uses a separate sample workspace. Choose a free-delivery threshold, inspect the checkout and see which tests ran. [Follow the walkthrough](https://moaidhathot.github.io/OverShell/brewday/).

For day-to-day agent work, OverShell integrates with OpenCode, Claude Code, GitHub Copilot CLI and Codex. **Ctrl+Shift+I** opens the Inbox. **Ctrl+Shift+E** explains why a tab needs you. Silence alone never counts as a request.

![A quiet tab, a request for input, work in progress and an unread result](docs/images/agent-indicators.png)

[Track agent activity](https://moaidhathot.github.io/OverShell/integrations/) · [Configure MCP](https://moaidhathot.github.io/OverShell/mcp/) · [Brewday source](examples/brewday/flow.mjs)

## Under the hood

The UI runs [our build of the Windows Terminal WPF control](https://github.com/MoaidHathot/terminal/tree/overshell/build/overshell). A separate local host runs Microsoft's [ConPTY](docs/CONPTY.md). You can upgrade the UI while your processes keep running. A host restart starts new processes; see [recovery and history](docs/HISTORY.md).

## Explore and contribute

- [Complete guide](docs/GUIDE.md) · [Build and configuration reference](docs/REFERENCE.md) · [Architecture](DESIGN.md)
- [Contributing](CONTRIBUTING.md) · [Roadmap](docs/ROADMAP.md) · [Report a problem](https://github.com/MoaidHathot/OverShell/issues/new/choose) · [Security](SECURITY.md)
- [Brand and media kit](brand/README.md) · [MIT licence](LICENSE)
