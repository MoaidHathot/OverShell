# OverShell 0.7.5

Views and layouts are now toggles. Run a view's key, or its **View:** command in the
palette, again to return to the view you came from; several unwind in order. Terminal is
home, so running it again keeps you there.

| Command | First run | Run again |
|---|---|---|
| **View: Herd** `Ctrl+Shift+2` | Shows the Herd sidebar | Returns to the view before it |
| **View: Dashboard** `Ctrl+Shift+3` | Shows the dashboard cards | Returns to the view before it |
| **View: Zen** `Ctrl+Shift+4` | Focus mode: the terminal alone | Returns to the view before it |
| **Layout: …** | Uses that layout for the current view | Restores the view's own layout |

In the command palette (`Ctrl+Shift+P`), typing a view's name lists that view first, and
`focus` finds Zen. Previously, typing `zen` and pressing Enter applied the Zen *layout* to
the current view, which left it without tabs.

The keyboard cursor for the Herd sidebar and the dashboard cards now opens from herd
mode only: press `Ctrl+Shift+K`, then `s` for the sidebar or `c` for the cards. Pressing
`Ctrl+Shift+2` or `Ctrl+Shift+3` again leaves the view instead.

## Upgrade

Close your running OverShell window, then launch `dnx OverShell@0.7.5`. To check the
resolved version without opening a window, run `dnx OverShell@0.7.5 -- version`.
For a global tool installation, run `dotnet tool update -g OverShell --version 0.7.5`.
