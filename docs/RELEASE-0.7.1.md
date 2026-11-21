# OverShell 0.7.1

## Faithful switcher previews

The tab picker and Ctrl+Tab MRU switcher use the same full-viewport preview renderer
as dashboard cards and enlarged previews. Composed terminals share their live GPU
surface; opaque terminals use styled snapshots. Colours, fonts, glyphs and layout are
preserved without resizing or activating the source terminal.

The original switcher read only the last 14 rows as plain text. Preview work now follows
the selected tab, and filtering, source closure and dismissal release that work. See
the [rendering investigation and verification](DASHBOARD-PREVIEWS.md#switcher-integration-2026-11-17).

## See the running version

Click the **OverShell icon at the top left** to open the app menu. Its header shows the
running version, and **Help: About OverShell** opens a persistent, selectable details
window. The same command is searchable as **About** in `Ctrl+Shift+P`.

About shows the full build identifier, executable path, .NET runtime, terminal
renderer, preview configuration and settings/state locations. **Copy details** copies
the report; **Esc** and **Close** return focus to the terminal.

## Build and local-feed upgrade

A folder produced by `dotnet publish` is runnable directly. DNX selects a NuGet tool
package, so it needs a separate pack and push. Build a new package version rather than
replacing an existing one in NuGet's cache:

```powershell
dotnet pack .\src\OverShell.App\OverShell.App.csproj -c Release -p:Platform=x64 -p:Version=0.7.1 -warnaserror -o .\artifacts\local-feed
dotnet nuget push .\artifacts\local-feed\OverShell.0.7.1.nupkg --source local
dnx OverShell@0.7.1 -- version
```

`local` is the registered local NuGet source (`dotnet nuget list source` shows its
directory). You can also pass the feed's directory directly to `--source`.

If an unversioned DNX command still resolves an older cached package, refresh its
resolution and check the result:

```powershell
dnx OverShell --no-http-cache -- version
dnx OverShell -- version
```

Close the running OverShell instance, then launch:

```powershell
dnx OverShell@0.7.1
```

For a globally installed tool:

```powershell
dotnet tool update -g OverShell --version 0.7.1
```

The About window describes the running GUI process. The CLI `version` command
describes the package/executable just launched; another launch does not replace the
existing GUI process. This distinction matters when comparing a local build with an
older DNX or globally installed copy.

For the complete ZIP/tool/winget artifact set, use `build\Release.ps1 -Version 0.7.1`.

## Verification

- Warnings-as-errors build and tool packaging passed; the application assembly in the
  NuGet package matches the tested Release publish byte-for-byte.
- **601 C# tests** passed.
- **26 settings/About UI checks** and **34 tab-strip/overflow checks** passed on private
  desktops. About is checked through its command and the actual app-icon menu, including
  persistence, selectable build details, bounded layout, cleanup and native focus return.
- The package was pushed to the registered `local` feed on 2026-11-19, and both pinned
  and unversioned `dnx ... -- version` commands resolve **0.7.1** from the NuGet cache.
- **31 switcher preview checks** passed against that installed DNX executable on a
  private desktop. Its screen-pixel check is skipped there; the earlier composed and
  opaque input-desktop rendering checks are recorded in the preview report.

UI evidence is under `artifacts/selftest/about-version/`. When testing an executable
inside DNX's NuGet cache with `Invoke-SelfTest.ps1`, pass `-Arguments @('--no-detach')`
so the harness retains the GUI process instead of following the tool wrapper's early exit.
