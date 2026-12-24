<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="brand/wordmark-on-dark.svg">
    <img src="brand/wordmark.svg" width="262" alt="OverShell">
  </picture>
</p>

<h1 align="center">Start with a shell. Build a workspace.</h1>

<p align="center">
  A programmable, AI-native terminal and local multiplexer for Windows.<br>
  Keep shells running, give your tools their own tabs and build native panels in Lua.
</p>

<p align="center">
  <strong><a href="https://github.com/MoaidHathot/OverShell/releases/latest">Download for Windows</a></strong> ·
  <a href="https://moaidhathot.github.io/OverShell/">Website</a> ·
  <a href="https://moaidhathot.github.io/OverShell/start/">First session</a> ·
  <a href="https://moaidhathot.github.io/OverShell/manual/cookbook/">Cookbook</a> ·
  <a href="https://moaidhathot.github.io/OverShell/releases/">What's new</a>
</p>

[![A $4 decision: a checkout, a shipping policy, a choice over MCP, three tests and a receipt built in Lua](docs/images/brewday/tour.gif)](https://moaidhathot.github.io/OverShell/#tour)

**[Watch the 37-second tour](https://moaidhathot.github.io/OverShell/#tour)** · [Full-size screenshots](docs/GALLERY.md) · [Run this workspace](examples/brewday/README.md)

## Get started

**Windows 10 build 19041 or later · x64 · MIT**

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

[Shell profiles](docs/GUIDE.md#31-profile-source-and-default) · [Keyboard map](docs/GUIDE.md#4-keys-and-the-command-palette) · [Live sessions and upgrades](https://moaidhathot.github.io/OverShell/multiplex/)

## A tab can be a tool

Put a browser, document, Git diff, test report or interactive form in a tab of its own. A **mode** brings tools together around your current work. For example, start your dev server and run your tests, then open a review beside the terminal:

```powershell
overshell mode review --url http://localhost:5173/checkout --tests .\suite.xml
```

The [shipped Review mode](src/OverShell.Core/Resources/modes/review.lua) is a Lua script. Edit it, or use [a JSONC layout](docs/blocks/modes/focus.jsonc) to describe what should open where.

## Program the workspace

Try **Install a Lua example** from the command palette and choose **Workspace pulse**. Press **Ctrl+Shift+;**, then **V**, **P**. The dashboard reads your live tabs, panes and agent states. Its [entire implementation](docs/blocks/modes/pulse.lua) is editable without compiling a DLL.

| Build your own | Start here |
|---|---|
| A layout, shortcut or project-specific tool | [Apps and panes](docs/BLOCKS.md) · [Modes](docs/MODES.md) |
| A native panel, event handler or tab placement policy | [Lua SDK and LuaLS](docs/LUA.md) · [Examples](docs/COOKBOOK.md) |
| A command, local service or .NET extension | [Extension guide](docs/EXTENSIONS.md) |
| A keyboard workflow that leaves Alt and Space free | [Alt-free and Vim navigation](docs/GUIDE.md#leaders-alt-free-shortcuts-and-vim-motions) |

## Give an agent the same tools

Ask an agent to show the running site instead of pasting a URL. Through the `overshell mcp` stdio server, a client can open a preview, present a choice and run the same Review mode you use from the keyboard.

**Try it without a model:** run `overshell --demo` with Node.js 22+ and WebView2. A scripted MCP client uses a separate sample workspace. Choose a free-delivery threshold, inspect the checkout and see which tests ran. [Follow the walkthrough](https://moaidhathot.github.io/OverShell/brewday/).

For day-to-day agent work, OverShell integrates with OpenCode, Claude Code, GitHub Copilot CLI and Codex. **Ctrl+Shift+I** opens the Inbox. **Ctrl+Shift+E** explains why a tab needs you. Silence alone never counts as a request.

![A quiet tab, a request for input, work in progress and an unread result](docs/images/agent-indicators.png)

[Connect an agent](https://moaidhathot.github.io/OverShell/integrations/) · [Configure MCP](https://moaidhathot.github.io/OverShell/mcp/) · [Brewday source](examples/brewday/flow.mjs)

## Under the hood

The UI runs [our build of the Windows Terminal WPF control](https://github.com/MoaidHathot/terminal/tree/overshell/build/overshell). A separate local host runs Microsoft's [ConPTY](docs/CONPTY.md). You can upgrade the UI while your processes keep running. A host restart starts new processes; see [recovery and history](docs/HISTORY.md).

## Explore and contribute

- [Complete guide](docs/GUIDE.md) · [Build and configuration reference](docs/REFERENCE.md) · [Architecture](DESIGN.md)
- [Contributing](CONTRIBUTING.md) · [Roadmap](docs/ROADMAP.md) · [Report a problem](https://github.com/MoaidHathot/OverShell/issues/new/choose) · [Security](SECURITY.md)
- [Brand and media kit](brand/README.md) · [MIT licence](LICENSE)
