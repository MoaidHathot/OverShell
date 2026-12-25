# OverShell

**A terminal your AI knows how to use.** OverShell is a programmable terminal
and local multiplexer for Windows. Open a live browser beside PowerShell, give
a test report its own tab or build a native panel in Lua.

![A PowerShell tab with the sample project and a waiting prompt](https://raw.githubusercontent.com/MoaidHathot/OverShell/main/docs/images/brewday/00-prompt.png)

[First session](https://moaidhathot.github.io/OverShell/start/) · [Watch the demo](https://moaidhathot.github.io/OverShell/#tour) · [Source](https://github.com/MoaidHathot/OverShell)

## Get started

Windows x64 or Arm64, build 19041 or newer. The tool uses the .NET 10 Desktop Runtime.
With the .NET 10 SDK, run `dotnet dnx OverShell` or install once:

```powershell
dotnet tool install --global OverShell
overshell
```

Prefer a standalone application? The [self-contained Windows ZIP](https://github.com/MoaidHathot/OverShell/releases/latest)
includes the runtime. Release binaries are signed.

## Things to try

- **Open your usual shell.** OverShell reads Windows Terminal profiles without editing them. Press **Ctrl+Shift+P** to find a command.
- **Try a checkout.** With Node.js 22+ and WebView2, run `overshell --demo`. The separate sample workspace uses a scripted MCP client, so you can explore it without an agent account.
- **Add a live panel.** Run `overshell settings example pulse` and search for **Workspace pulse**. [Lua and JSONC recipes](https://moaidhathot.github.io/OverShell/customize/)
- **Install a plugin.** Choose **Manage plugins…** to review the source or update a [Lua and JSONC package](https://moaidhathot.github.io/OverShell/manual/plugins/).
- **[Connect your AI](https://moaidhathot.github.io/OverShell/mcp/).** In the command palette, choose **Connect your AI** to register `overshell mcp` with a trusted client. Ask it to show a preview, offer a choice or start a review. [Runnable checkout example](https://github.com/MoaidHathot/OverShell/tree/main/examples/brewday)

[Guide](https://github.com/MoaidHathot/OverShell/blob/main/docs/GUIDE.md) · [Release notes](https://github.com/MoaidHathot/OverShell/releases) · [Report an issue](https://github.com/MoaidHathot/OverShell/issues/new/choose)
