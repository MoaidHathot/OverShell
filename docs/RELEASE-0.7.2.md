# OverShell 0.7.2

In 0.7.1, the herd log and changed-files shortcuts intercepted the `l` and `d`
navigation keys. Press `Ctrl+Shift+K`, release the modifiers, then use:

| Key | Action |
|---|---|
| `d` | Next tab that finished unseen; press `d` again to keep cycling |
| `Shift+D` | Show files changed while you were away |
| `l` | Return to the last active tab |
| `Shift+L` | Open the herd log |

## Upgrade from the local feed

Close the running OverShell window, then launch `dnx OverShell@0.7.2`. To check the
package version and path without opening a window, run `dnx OverShell@0.7.2 -- version`.
For a globally installed tool, run `dotnet tool update -g OverShell --version 0.7.2`.
