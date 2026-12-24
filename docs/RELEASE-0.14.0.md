# OverShell 0.14.0 · Start with a shell. Build a workspace.

Try a working checkout in a separate OverShell workspace. Set a delivery rule,
inspect the actual order total and open the tests beside it. A script builds a
native summary tab from your decision.

[![Brewday: the checkout, the decision tab, the tests and the Lua receipt](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.14.0/docs/images/brewday/tour.gif)](https://moaidhathot.github.io/OverShell/#tour)

## Try Brewday

With Node.js 22+, WebView2 and the .NET 10 SDK:

```powershell
dotnet dnx OverShell@0.14.0 -- --demo
```

Or run `OverShell.exe --demo` from one of the Windows ZIPs. The local example
uses a scripted MCP client, so you don't need an agent account. The shipping brief
is a JSONC mode. The delivery form is a tab published through MCP. Review and the
final receipt are Lua modes. Close the sample window to stop the preview.

[Watch the 37-second tour](https://moaidhathot.github.io/OverShell/#tour) · [Walk through the code](https://moaidhathot.github.io/OverShell/brewday/) · [Get the source](https://github.com/MoaidHathot/OverShell/tree/v0.14.0/examples/brewday)

## Find your way around

- **Ctrl+Shift+P → Help: Tutorial** opens the [new field guide](https://moaidhathot.github.io/OverShell/start/). Search the reference, try a [recipe](https://moaidhathot.github.io/OverShell/manual/cookbook/) or [build a native panel](https://moaidhathot.github.io/OverShell/customize/).
- The new Orbit mark connects the Windows app, documentation and packages. The NuGet README now uses gallery-compatible links and media.
- This release includes [OverShell.Terminal.Wpf 1.26.261221.2](https://www.nuget.org/packages/OverShell.Terminal.Wpf/1.26.261221.2) with refreshed package metadata and WebView2 SDK 1.0.4443.33. Microsoft ConPTY stays at 1.25.261221001.

## Install or upgrade

Windows 10 build 19041 or newer, x64. The **self-contained ZIP** includes .NET;
the smaller ZIP needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
Compare downloads against `SHA256SUMS.txt`. Node.js is only needed for the sample.

Use `dotnet tool install -g OverShell --version 0.14.0` or, for an existing
installation, `dotnet tool update -g OverShell --version 0.14.0`.
To replace the running Main UI while keeping the original shell processes:

```powershell
dotnet dnx OverShell@0.14.0 -- --upgrade --instance main
dotnet dnx OverShell@0.14.0 -- --instances
```

The session host can stay at 0.13.1. [A separately confirmed host restart](https://moaidhathot.github.io/OverShell/multiplex/)
ends processes in the pool, including background workspaces.
