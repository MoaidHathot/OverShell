# Updating Microsoft ConPTY

OverShell bundles two terminal components. The UI loads `OverShell.Terminal.Wpf`
from [our renderer fork](https://github.com/MoaidHathot/terminal/tree/overshell/build/overshell).
The session host loads `conpty.dll` and the matching `x64/OpenConsole.exe` or
`arm64/OpenConsole.exe` from Microsoft's `Microsoft.Windows.Console.ConPTY`
package. The renderer follows its own upstream line. The ConPTY updater follows
**stable** [Windows Terminal releases](https://github.com/microsoft/terminal/releases/latest).
Installing OverShell gets both; see [UI and host upgrades](GUIDE.md#restart-the-host-and-restore-workspaces).

## Who proposes updates?

[ConPTY updates](https://github.com/MoaidHathot/OverShell/actions/workflows/conpty.yml)
runs on Mondays at 06:47 UTC. **Run workflow** defaults to a read-only check. Clear
`dry_run` on `main` to allow an update PR. The run summary shows the decision:

| Decision | What happens |
|---|---|
| `Current` | The selected version and source are already in use. |
| `Older` | Keep the higher pin. A servicing release cannot downgrade the host. |
| `Update` · GitHub | Propose Microsoft's stable release tag, exact package version and SHA-256 together. |
| `Update` · NuGet | Propose a normal `PackageVersion`, even if only the source changed. The GitHub download and additional feed are then disabled. |
| `Dependabot` | Both versions are on NuGet.org. The existing weekly NuGet updates handle the bump. |

The [check](../build/Update-ConPty.ps1) verifies the GitHub asset digest, Microsoft
package signature and the timestamped signatures on both binaries for x64 and
Arm64. Only a 404 for the exact gallery version counts as missing. A listed
package must match the gallery
SHA-512 and every GitHub payload entry. The `.signature.p7s` files are verified
separately because NuGet.org countersigns the package. Ambiguous releases, changed
bytes under the same GitHub pin, service errors and verification failures stop the run.

The [PR job](../build/Submit-ConPtyUpdate.ps1) commits only the `ConPTY` group in
[Directory.Packages.props](../Directory.Packages.props). It starts the regular
read-only CI workflow explicitly, since GitHub can hold the bot's `pull_request`
run for approval. Check the upstream release notes and the CI result before merging.
Closing the PR suppresses that version/source pair. The job never approves, merges,
tags or publishes. The repository setting **Allow GitHub Actions to create and
approve pull requests** must be enabled; the default token can stay read-only.

## Local checks and offline builds

From the repository root in PowerShell on Windows:

```powershell
./build/Update-ConPty.ps1          # inspect the latest stable release
./build/Update-ConPty.ps1 -Apply   # write a proposed change locally, if needed
git diff -- Directory.Packages.props
dotnet build OverShell.slnx -c Debug -p:Platform=x64 -warnaserror
./tests/ConPty.Tests.ps1           # uses the restored package and simulated gallery responses
```

If the pin contains `ConPtyRelease`, the [restore target](../build/ConPty.targets)
caches the tagged release's `Microsoft.Windows.Console.ConPTY.<ConPtyVersion>.nupkg`
in `artifacts/conpty/` and checks `ConPtySha256` on every restore. For offline use,
put the original GitHub archive there first. With package source mapping, also mirror
the verified package to a permitted feed. A literal NuGet `PackageVersion` needs only
your normal package sources. The [packaging check](../build/Release.ps1) verifies
the package and compares the shipped binaries in both ZIP layouts and the .NET
tool for each architecture.

This fallback first shipped for [Microsoft's non-AVX correction](https://github.com/microsoft/terminal/releases/tag/v1.25.3551.0)
when the gallery still listed the [affected build](https://github.com/microsoft/terminal/issues/21082).
