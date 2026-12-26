# Contributing to OverShell

Start with a task you wanted to accomplish. A short reproduction, a clearer
guide, an accessible keyboard path or a working mode is as welcome as a patch.
Use the [issue forms](https://github.com/MoaidHathot/OverShell/issues/new/choose)
to discuss a change. For security reports use [private reporting](SECURITY.md).

## Run it locally

Use Windows x64 or Arm64, the .NET 10 SDK and Node 24. In PowerShell at the repository root:

```powershell
dotnet build OverShell.slnx -c Debug -p:Platform=x64 -warnaserror
.\artifacts\bin\OverShell.App\debug_win-x64\OverShell.exe --dev
dotnet test OverShell.slnx -c Debug -p:Platform=x64
node --experimental-vm-modules --test tests/OverShell.Tests/OpenCodeV2Bridge.test.mjs tests/Brewday.test.mjs
./tests/ConPty.Tests.ps1
```

On Arm64 use `-p:Platform=ARM64` and `debug_win-arm64`. `--dev` uses a separate
pool and configuration. For package source mapping or offline builds see
[ConPTY restore](docs/CONPTY.md). The [build reference](docs/REFERENCE.md#build--run)
covers private-desktop checks for shell output, automation and program resume.
Run the website independently using [the site guide](site/README.md).

## Where a change belongs

| Change | Start with |
|---|---|
| Windows UI, accessibility, input or session behaviour | `src/OverShell.App`, [architecture](DESIGN.md), [live session checks](docs/HOST-RELIABILITY.md) |
| Commands, rules and workspace APIs | `src/OverShell.Core`, `tests/OverShell.Tests`, [Lua](docs/LUA.md) |
| Program status, command output or the terminal CLI | [Shell marks](docs/GUIDE.md#shell-commands), [copy and search](docs/OUTPUT.md), [automation](docs/AUTOMATION.md) |
| A reproducible workspace | [Brewday](examples/brewday/README.md) or [cookbook](docs/COOKBOOK.md) |
| A task guide, reference or screen capture | `site/src/content/docs`, `docs`, [media kit](brand/README.md) |

## Submit a change

Branch from `main` and keep each PR about one problem. Explain the observable
before and after, how to reproduce it and what you tested. Include a regression
test for a fixed bug. For UI changes, show the relevant frame and check keyboard
access, narrow windows and both colour schemes. Use example projects, not personal
terminal history. Keep generated builds in `artifacts/` and text files in LF.

CI builds and packages the app without signing. The website job checks the built
links, sample downloads and search index. Releases are managed by the maintainer.
