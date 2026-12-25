---
title: Download OverShell
description: Choose a signed Windows x64 or Arm64 build or install the .NET tool.
---

**Windows 10 build 19041 or later · x64 and Arm64 · MIT licence**

## Standalone application

Open the [latest signed release](https://github.com/MoaidHathot/OverShell/releases/latest). Choose **win-x64-selfcontained.zip** for Intel or AMD, or **win-arm64-selfcontained.zip** for Windows on Arm. Check **Settings → System → About → System type** if unsure.
Extract the entire folder and run **OverShell.exe**. It includes the .NET runtime.
For browser panes and the checkout sample, use Microsoft's [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), included with most current Windows installations.

Already have the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)?
The smaller **win-x64.zip** and **win-arm64.zip** use it. Each download includes the matching renderer and ConPTY.
You don't need to install the WPF library separately.

## Try it from a prompt

With the .NET 10 SDK and Desktop Runtime installed:

```powershell
dotnet dnx OverShell
```

To put `overshell` on PATH, install the [global tool](https://www.nuget.org/packages/OverShell):

```powershell
dotnet tool install --global OverShell
overshell version
overshell
```

If the command isn't found, open a fresh PowerShell window and check that `%USERPROFILE%\.dotnet\tools` is on PATH.

## Check your download

Compare `Get-FileHash .\OverShell-*-win-*.zip` with `SHA256SUMS.txt` from the
same release. Check **Properties → Digital Signatures** on the extracted EXE.
The application and renderer are signed by the project. ConPTY retains Microsoft's signatures.

## Update or remove

Use `dotnet tool update --global OverShell` or unpack a new ZIP into a new folder.
Updating installed files doesn't switch a live workspace. [Read about live upgrades](/OverShell/multiplex/)
before restarting a host. To remove the global command, use `dotnet tool uninstall --global OverShell`.

[Open your first workspace →](/OverShell/start/)
