# OverShell

**A terminal your AI knows how to use.** OverShell is a programmable terminal
and local multiplexer for Windows. Open a live browser beside PowerShell, give
a test report its own tab or build a native panel in Lua.

![A PowerShell tab with the sample project and a waiting prompt](https://raw.githubusercontent.com/MoaidHathot/OverShell/main/docs/images/brewday/00-prompt.png)

[First session](https://moaidhathot.github.io/OverShell/start/) · [Tutorial](https://moaidhathot.github.io/OverShell/manual/tutorial/) · [Watch the demo](https://moaidhathot.github.io/OverShell/#tour) · [Source](https://github.com/MoaidHathot/OverShell)

## Get started

Windows x64 or Arm64, build 19041 or newer. The tool uses the .NET 10 Desktop Runtime.
With the .NET 10 SDK, run `dotnet dnx OverShell` or install once:

```powershell
dotnet tool install --global OverShell
overshell
```

Prefer a standalone application? The [self-contained Windows ZIP](https://github.com/MoaidHathot/OverShell/releases/latest)
includes the runtime. Release binaries are signed.

## At the prompt

- **Open your usual shell.** Press **Ctrl+Shift+N** for Windows Terminal profiles and named OpenSSH hosts. `overshell explorer register` adds a [folder menu](https://moaidhathot.github.io/OverShell/download/#open-a-folder-from-explorer) for your Windows account.
- **Find a result.** Press **Ctrl+Shift+L** to inspect a failed command, **Ctrl+Shift+U** to search all terminals or **Ctrl+Shift+M** to copy with the keyboard. [Search and copy](https://moaidhathot.github.io/OverShell/manual/output/)
- **Follow a job.** Press **Ctrl+Shift+E** to see why a tab needs attention. **Hide and keep running** lets you [reconnect to the same process](https://moaidhathot.github.io/OverShell/multiplex/).

![A failed command with its output and exit code](https://raw.githubusercontent.com/MoaidHathot/OverShell/main/docs/images/command-blocks.png)

## Automate a second terminal

Right-click a second PowerShell tab, choose **Set alias…** and enter `build`.
Leave the prompt empty. In the first tab run:

```powershell
overshell wait alias:build --prompt
overshell run alias:build -- 'Write-Output (6 * 7)'
```

Review the input and choose **Allow once**. Look for `42` and exit code `0`.
For a long-running command, [collect the result by ID](https://moaidhathot.github.io/OverShell/manual/automation/)
instead of submitting it again. **Ctrl+Shift+P → AI and client activity…** shows recent input.

## Extend your workspace

- **Try a checkout.** With Node.js 22+ and WebView2, run `overshell --demo`. The separate sample workspace uses a scripted MCP client, so you can explore it without an agent account.
- **Add a live panel.** Run `overshell settings example pulse` and search for **Workspace pulse**. [Lua and JSONC recipes](https://moaidhathot.github.io/OverShell/customize/)
- **Install a plugin.** Choose **Manage plugins…** to review the source or update a [Lua and JSONC package](https://moaidhathot.github.io/OverShell/manual/plugins/).
- **[Connect your AI](https://moaidhathot.github.io/OverShell/mcp/).** In the command palette, choose **Connect your AI** to register `overshell mcp` with a trusted client. Ask it to show a preview, offer a choice or start a review. [Runnable checkout example](https://github.com/MoaidHathot/OverShell/tree/main/examples/brewday)

[Guide](https://moaidhathot.github.io/OverShell/manual/guide/) · [Screenshots](https://moaidhathot.github.io/OverShell/manual/gallery/) · [Release notes](https://github.com/MoaidHathot/OverShell/releases) · [Report an issue](https://github.com/MoaidHathot/OverShell/issues/new/choose)
