---
title: Download OverShell
description: Choose a signed Windows x64 or Arm64 build or install the .NET tool.
---

**Windows 10 build 19041 or later · x64 and Arm64 · MIT licence**

## Standalone application

Open the [latest signed release](https://github.com/MoaidHathot/OverShell/releases/latest). Choose the ZIP ending in **win-x64-selfcontained.zip** for Intel or AMD, or **win-arm64-selfcontained.zip** for Windows on Arm. Check **Settings → System → About → System type** if unsure.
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

## Open a folder from Explorer

With OverShell 0.18 or newer, try `overshell --open-directory "$HOME"` to
launch the default profile in your home folder. Use an existing absolute path.
From a ZIP, use the extracted executable instead of `overshell`, for example
`& 'C:\Tools\OverShell\OverShell.exe' --open-directory "$HOME"`.

To add **Open in OverShell** to the folder and folder background menus for
your Windows account:

```powershell
overshell explorer register
overshell explorer status
```

Right-click a folder. On Windows 11, check **Show more options**. Run
`overshell explorer unregister` to remove both entries. If you move the
executable or change a versioned tool path, register again from the new copy.

## Find your profiles

Press **Ctrl+Shift+N**. With Windows OpenSSH installed, named `Host` entries
from your SSH configuration appear as **SSH - name**. Use **Ctrl+Shift+P →
Reload configuration** after editing the file. For a missing profile, check
**Profiles: show source and diagnostics**. Profiles that require elevation are
skipped. [Profile sources and SSH discovery](/OverShell/manual/guide/#31-profile-source-and-default).

## Check your download

Compare `Get-FileHash .\OverShell-*-win-*.zip` with `SHA256SUMS.txt` from the
same release. Check **Properties → Digital Signatures** on the extracted EXE.
The application and renderer are signed by the project. ConPTY retains Microsoft's signatures.

## Update or remove

Use `dotnet tool update --global OverShell` or unpack a new ZIP into a new folder.
Updating installed files doesn't switch a live workspace. From a separate prompt,
run `overshell --instances` to check the UI and host versions. [Upgrade the window](/OverShell/multiplex/#upgrade-the-window)
to keep shells and conversations running. A host restart ends the processes in
its pool.

Before removing an installation, unregister its Explorer menu and check any
[MCP client registrations](/OverShell/mcp/#set-up-from-powershell) pointing at it.
To remove the global command, use `dotnet tool uninstall --global OverShell`.

[Open your first workspace →](/OverShell/start/)
