# OverShell 0.12.0 — Programmable workspaces

Keep your terminal running while you inspect the page, check a diff, read test
results and send feedback to the conversation that owns the work.

## Start with the keyboard

Press **Ctrl+Shift+/** or right-click the OverShell logo → **Keyboard shortcuts**.
Search by key, action or command ID. Check **Uses Alt** and **Issues**, change a
leader, or copy the selected keys with **Enter**. The map follows live changes.

Press **Ctrl+Shift+;**, release it, then choose one of these:

| Key | Action |
|---|---|
| `A` | Choose an app. Try **Project explorer** for a shell, files and a linked preview. |
| `R` / `D` | Split right / below. Use arrows to focus, Shift+arrows to swap. |
| `E` | Run **Review changes** for the current shell or agent. |
| `S` / `X` | Switch companions / hide or restore the mode's panels. |
| `Shift+A` | Open **Apps & modes**. Select Review → **Run with…** to choose inputs. |
| `/` | Browse and run workspace shortcuts. |

For a tiling manager, enable **Alt-free** in the map. All 18 built-in Alt bindings
move under the workspace leader. Enable **Vim motions** for `h j k l` to focus and
Shift to swap. LazyGit becomes `g` instead of `l g`. Both leaders yield to a
detected Vim or Neovim terminal; Space stays available for your editor. These
options are independent and off by default. [Full key table and settings](GUIDE.md#leaders-alt-free-shortcuts-and-vim-motions).

**Herd ordering fix.** Two working projects no longer swap places as their agents
take turns reporting output. The sidebar ranks by urgency and when that state
began. A new request for input still rises to the top.

## Review and build your own tools

* Arrange terminals, terminal apps and native viewers in splits, stacks, floating
  panels or detached windows. Drag to dock and undo layout changes.
* Start your development server, then open Review. Check the responsive preview,
  tracked Git changes, JUnit or TRX results and notes. Compare screenshots or mark
  up a crop. Review confirms the destination before sending feedback. A plain
  shell gets an editable prompt. Accepting a review does not change Git.
* **Review** and **Inspect** use the same public SDK as your own modes. Edit a copy
  or create a Lua or JSONC mode and save to reload. Use trusted scripts only.
  Project-local executable recipes require approval for the reviewed revision.
* Use Smart Open, app providers and companions from the palette, shortcuts, CLI,
  Neovim, HTTP or MCP. `overshell settings sdk` writes the offline editor files.

See [Apps and blocks](BLOCKS.md), the [Review walkthrough and Lua SDK](MODES.md)
and the [Neovim adapter](blocks/overshell.nvim.lua). Browser and web document
views use the Microsoft Edge WebView2 Runtime. External terminal apps such as
LazyGit and Yazi use your installed executables.

## Try or upgrade

```powershell
dnx OverShell@0.12.0 -- version
dnx OverShell@0.12.0 -- --new-instance
dnx OverShell@0.12.0 -- --upgrade --instance main
```

The last command replaces Main's UI on a compatible session host while keeping
terminals running. A UI-only upgrade keeps the existing host version. For a
pre-0.9 window, use `--new-instance` alongside it. See [live upgrades](GUIDE.md#live-instances-and-upgrades).
