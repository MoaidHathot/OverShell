# Security policy

## Reporting a vulnerability

Please do not open a public issue for a security problem. Use GitHub's private vulnerability
reporting for this repository (Security > Report a vulnerability), which reaches the maintainer
privately; you will get an acknowledgement within a week and a fix or a decision within 90 days,
sooner for anything exploitable.

In scope: OverShell itself (`src/`), its release and build scripts (`build/`), its workflows
(`.github/`), and the fork of Windows Terminal that builds the terminal control it ships
([MoaidHathot/terminal](https://github.com/MoaidHathot/terminal), branch `overshell` - its own
patches, scripts and workflows). A problem in Windows Terminal itself belongs to Microsoft:
see [microsoft/terminal's SECURITY.md](https://github.com/microsoft/terminal/blob/main/SECURITY.md).

## What OverShell exposes, so you know where to look

- Agent integrations report to a loopback HTTP endpoint. Terminals inherit
  their own relay address and bearer token. The relay follows the terminal's
  current window. External clients can discover a window's separate endpoint
  through `endpoint.json` under its state root while control is enabled.
  `endpoint.control: false` disables the control routes and removes that file.
- The [CLI and MCP server](docs/AUTOMATION.md) use this control API. Trusted
  clients can read terminal contents and start processes. `endpoint.confirmInput`
  defaults on for `run` and `send` in user-owned terminals. This is input
  review, not approval for every tool. [Preview automation](docs/BLOCKS.md#private-browser-automation)
  is limited to the creating client and an eligible private local preview.
- [Command blocks](docs/GUIDE.md#shell-commands), [client input previews](docs/AUTOMATION.md#review-client-activity)
  and command results are bounded and kept in window memory. Output and input
  can include private text. `terminal.commandBlocks` and `endpoint.recordActivity`
  control their respective lists. The event stream omits input and screen text.
  [Session recovery](docs/GUIDE.md#cold-restore-and-history) is separate.
- Program reports (OSC 7501) supply status only. A restart proposal (OSC 7577)
  requires a per-terminal proof and freshness and ownership checks. Windows
  protects it for the current user. [Program resume](docs/HISTORY.md#when-a-program-asks-to-reopen)
  defaults to **Start fresh**. **Run once** launches the reviewed executable and
  arguments directly. The proposal cannot be reused.
- The `overshell://` protocol handler (HKCU), which focuses tabs, opens workspaces and - with a
  per-run nonce - answers a permission prompt.
- `overshell explorer register` adds a per-user folder menu. It passes a literal
  directory to OverShell. `overshell explorer unregister` removes the entries.
- Plain interactive PowerShell tabs get shell marks without editing a profile.
  Optional `integrations install` commands write marked hooks or plugin files;
  `integrations uninstall` removes them. [Plugin packages](docs/PLUGINS.md)
  have their own local source review and approval step. A lockfile alone does
  not authorize execution on a new machine.

## Supply chain

Releases are built by GitHub Actions from a tag, with actions pinned to commits. The NuGet
packages (`OverShell`, and `OverShell.Terminal.Wpf` from the fork) are published through nuget.org
Trusted Publishing: a short-lived key exchanged for the workflow's OIDC token against a policy that
names the repository and workflow - there is no long-lived publishing credential anywhere. Every
GitHub release carries `SHA256SUMS.txt`.
