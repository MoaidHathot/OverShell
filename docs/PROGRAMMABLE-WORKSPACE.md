# Programmable workspace — design, plan and evidence

Start with [Review changes and the SDK](MODES.md) or [apps and panes](BLOCKS.md).
This is the engineering record: what the host owns, what a package can replace,
and what was measured on the Windows x64 verification machine.

## Terminal workflows

Releases 0.16–0.18 share the renderer and ConPTY pins in
[Directory.Packages.props](../Directory.Packages.props). The UI uses
`OverShell.Terminal.Wpf 1.26.261221.4` for command reads and prompt jumps;
the host uses stable `Microsoft.Windows.Console.ConPTY 1.25.261221001`.

| Boundary | Owner and lifetime | Verification |
|---|---|---|
| Program signals | The host handles probes and snapshots current OSC 7501 reports. The UI gives integrations priority and restores program state without replaying alerts. A waiting task grants no reply channel. | [ConPTY fixture](../tests/program-status.py) and [UI checks](../src/OverShell.App/Diagnostics/HerdSelfTest.Programs.cs) |
| Program restart | A per-terminal proof, time and ownership checks precede a user-protected, single-use OSC 7577 proposal. Only a cold start can ask to run it. Approval launches an executable with separate arguments. | [Two cold starts per decision](../tools/Test-ProgramResume.ps1) |
| Rendered output | Search and keyboard selection use on-demand text snapshots. The window matches live OSC 133 completions against native marked regions for [command blocks](OUTPUT.md). A failure draft captures its conversation. | `output` private-desktop scenario |
| Command results | Each accepted `run` gets a terminal- and caller-scoped receipt. The initial timeout stops waiting. Tracking continues until verified completion, interruption or expiry. A later `wait` never writes input. | [CLI fixture](../src/OverShell.App/Diagnostics/HerdSelfTest.TerminalCli.cs) and [MCP checks](../src/OverShell.App/Diagnostics/HerdSelfTest.Commands.cs) |

Window-local state includes command blocks, run results, input previews and
event cursors. It is separate from the host's retained terminal output and
from session archives. Replacing the UI can keep a job alive without retaining
its receipt. [Retention limits](AUTOMATION.md) · [Live upgrade and recovery](GUIDE.md#live-instances-and-upgrades)

[0.18.0 CI](https://github.com/MoaidHathot/OverShell/actions/runs/51867555033)
exercised both architectures and the Bash/Zsh hooks. The [build reference](REFERENCE.md#build--run)
includes the local commands for testing these paths.

## Whole-window startup · 0.16.0

`tools/Measure-Plugins.ps1 -WholeWindow -Samples 11` launched fresh Release x64
windows and hosts on isolated desktops with Windows PowerShell 5.1, a plain
profile and either zero or 30 approved copies of Workspace pulse. One warm-up
pair was discarded. Launch order alternates, and the fixture checks the number
of registered plugin commands. Measurements start at UI process creation.

| Milestone | Empty median | 30 median | Empty p95 | 30 p95 |
|---|---:|---:|---:|---:|
| First WPF ContentRendered | 3,359 ms | 3,373 ms | 3,582 ms | 3,659 ms |
| First integrated prompt mark | 3,641 ms | 3,659 ms | 3,875 ms | 3,904 ms |

Observed median differences: 14 and 18 ms. Eleven samples per configuration
are a small comparison, not evidence of zero overhead. The launch includes
host discovery and WPF, not a NuGet download, DNX resolution or a user's profile.

On the hosted Arm64 runner, a [separate probe](https://github.com/MoaidHathot/OverShell/actions/runs/51857116614)
timed the first `Test-Path` lookup in Windows PowerShell at 23 seconds. Reading the
session tables directly removed that cost; the first `cd` and then `Write-Host`
still waited on module discovery. On Windows PowerShell 5.1 on Arm64 the hook now
loads missing inbox Management and Utility modules by full path with `-NoClobber`
when auto-loading is enabled. [After the change](https://github.com/MoaidHathot/OverShell/actions/runs/51858892896/job/160328968730)
the hook probe took 424 ms, the normal integrated prompt 3,523 ms from UI launch,
and the first `cd` and `Write-Host` each returned in the first 200 ms check.
CI retains independent plain and integrated launch checks and command timings.

## Plugin loading and shell results · 0.15.1

The declaration is a user preference. A lockfile identifies the exact source;
the machine-local snapshot is created only after source review. Registration
produces a data-only index of commands, keys, events, apps, intents and placement.
Catalog startup loads the index. Each module acquires a MoonSharp state on its
first invocation and verifies its registrations against that index. Local
libraries stay in the same coroutine budget. No Git or HTTP requests on startup.
Individual personal modules are compiled with bounded parallelism and registered
in deterministic order.

On the Windows x64 development machine, `tools/Measure-Plugins.ps1 -Samples 41`
measured warm `WorkspacePackages.Read` calls with separate approved copies of
Workspace pulse. The order of each pair alternates. This measures catalog loading,
not whole-window startup, first action time or a guarantee on another PC.

| Plugins | No plugins, median | With plugins, median | With plugins, p95 |
|---:|---:|---:|---:|
| 1 | 16.33 ms | 14.49 ms | 28.36 ms |
| 10 | 10.98 ms | 15.41 ms | 27.94 ms |
| 30 | 11.46 ms | 24.40 ms | 31.96 ms |

The one-plugin difference is within run-to-run variation. For context, on 0.15.0
30 eager personal scripts took a median 260 ms. `PluginTests` checks that a
JSONC-only command needs zero plugin VMs, and a Lua command initializes just its
own. Use the [plugin guide](PLUGINS.md) for setup and rollback.

The renderer consumes a chunk before the UI processes shell marks. Only live
marks drive events. A command request binds to the resolved terminal, input
revision, conversation and next command sequence. A new local key, loss of
ownership or exit ends the wait. A response must match the submitted line and
status. A viewport is never substituted. Shell output is the retained, rendered
text; a full-screen TUI isn't a command transcript.

`Invoke-QuickAccessTests.ps1 -Modes plugins,mcp,modes,providers,transfers,ghost`
exercises source approval and option changes, shell hooks, 120 output rows and
exit 17, an empty result, local key takeover, PNG and diagnostic responses,
client separation, a page click and text input, SQLite rows, rejected paste,
and recovery beyond a viewport. The Linux PTY check uses `tests/shell-hooks.py`.
CI separately starts a real Windows on Arm terminal and verifies DNX selects
the Arm64 payload from the package assembled on x64.

## Tab placement and Lua API level 2

The [user guide and examples](LUA.md) cover the public contract. The engineering
question was whether a script could decide where a new terminal goes without
making scripts own the UI, the live terminal or its conversation.

### Research and decisions

* [Windows Terminal](https://learn.microsoft.com/windows/terminal/customize-settings/appearance#new-tab-position)
  offers after-last and after-current. [VS Code](https://code.visualstudio.com/docs/configure/settings)
  exposes `workbench.editor.openPositioning`. [Neovim](https://neovim.io/doc/user/tabpage.html)
  opens a page after the current one and moves a whole page. [WezTerm](https://wezterm.org/config/lua/keyassignment/MoveTabRelative.html)
  exposes an explicit Lua move action. Keep append as the compatible default,
  offer a one-shot override and make the selected page available by identity.
* A WPF `ListCollectionView` with live grouping was given A and C in one group
  and B in another. Inserting X in B's group at source index zero displayed
  `ACXB` instead of `XBAC`. Refreshing the view corrected it. A move then showed
  `BXAC` until refresh. Use first group appearance and order within groups for
  navigation; synchronize the WPF projection when it diverges. Resolve a drag
  against the actual header, including split and content-only pages.
* Compute the page and terminal insertion slots before publication. A page may
  have zero, one or several terminals. Give the page, each terminal and each
  workspace generation their own IDs. Placement uses the focused pane's working
  directory for an existing page. Use Git **worktree** roots, including `.git`
  files, and directory paths outside Git. Do not group by the last path segment.
* Keep the Lua module format at v1. Load an embedded facade into each restricted
  MoonSharp state. The `ui` table has a host-provided call metamethod so existing
  `ui{…}` code keeps working. The host captures UI values on the dispatcher;
  worker queries cache catalogs and project discovery for that invocation.
  No WPF references are handed to Lua. Callbacks return data actions only.

### Placement timing

Native creation needs a synchronous answer. Try the catalog semaphore without
queueing, run the callback on a worker and wait up to 40 ms. A timed-out worker
keeps the semaphore until it unwinds. Reject stale results; an explicit request
never invokes the rule. The 100,000-instruction coroutine budget is separate from
the elapsed-time limit. A regression holds an event inside a query and verifies
that placement immediately declines and later sees the committed module state.

The initial snapshot-only probe took 0.14–4.61 ms median across 5–512 entries.
The integrated probe called `ModeCatalog.DecidePlacement` 60 times per size
after a warm-up, scanning backward to the first matching page. It measured the
worker handoff, conversion of an already captured JSON snapshot, Lua execution
and result decoding. It excludes WPF capture, filesystem lookup, painting and
shell startup. These are local observations, not an upper bound.

| Pages | Median (ms) | p95 (ms) | Missed decisions |
|---:|---:|---:|---:|
| 5 | 0.13 | 12.28 | 0 |
| 30 | 0.49 | 14.58 | 0 |
| 150 | 1.20 | 11.40 | 0 |
| 512 | 3.83 | 17.06 | 0 |

### Review and reproduction

* A provider failure after a rename, group change, move and active open left the
  discarded terminal selected. The batch now buffers callbacks until commit,
  restores page geometry and existing labels, groups, order and focus, and
  releases only newly created blocks on failure.
* A background callback using `source='self'` split the foreground page. Resolve
  `self` against the invocation, validate again after worker execution and
  prevent passive actions from hiding or focusing existing work. In a controlled
  mixed page, keep accessible pane rows but omit the joint header if private IDs
  would be exposed.
* A second notification for the same module contents reset a running file picker.
  The watcher compares effective module names and contents. The test explicitly
  touches the file while the picker is open. A genuine edit still replaces the
  catalog atomically and rejects stale actions.
* New UI processes load before the live host transfers ownership. A staged UI
  emits `workspace.ready` after commit. The live test checks one delivery,
  no replay on ordinary moves, retained process IDs, a reply to the original
  pending request, and pane identity after reconnect. The examples fixture uses
  synthetic agent reports with real terminals, controls and keyboard handlers.

```powershell
dotnet test OverShell.slnx -c Release -p:Platform=x64 -p:Version=0.13.0-lua.1 -warnaserror -m:1
node --experimental-vm-modules --test tests/OverShell.Tests/OpenCodeV2Bridge.test.mjs
dotnet publish src/OverShell.App/OverShell.App.csproj -c Release -p:Platform=x64 -p:Version=0.13.0-lua.1 -r win-x64 --self-contained true -o artifacts/programmable-tabs-preview
$ui = 'artifacts/programmable-tabs-preview/OverShell.exe'
./tools/Invoke-QuickAccessTests.ps1 -Exe $ui -Tag lua-verify -Modes tabplacement,luasdk,luaexamples,modes,blocks,panes,hints,overflow,keymap,historyhub,blockrestore1,blockrestore2
./tools/Invoke-LiveSessionTests.ps1 -Exe 'artifacts/public-v0.12.5/win-x64/OverShell.exe' -UpgradeExe $ui -Blocks -LuaSdk
```

The last command needs an extracted 0.12.5 build at the indicated path. These
fixtures use private desktops and disposable configuration roots. The editor
check used LuaLS 3.19.1 against the **exported** SDK and four installed examples,
including LSP completion requests for namespaces, tab operations, the current
page, `ctx.new`, UI methods and command context fields.

The Windows x64 self-contained preview was published from a clean checkout of
`5524913`, using `0.13.0-lua.1` as the build version. All of the following passed
with zero skips. Evidence paths are relative to `artifacts/selftest/programmable-tabs/`.

| Verification | Passed | Local evidence |
|---|---:|---|
| Release solution, clean checkout | 864 | `release-clean/final.trx` |
| Node bridge | 19 | `bridge.log` |
| Placement, Lua SDK and installed examples | 118 | `desktop-final/summary.json` |
| Modes, blocks, panes, hints, overflow, keymap, History and two-stage restore | 331 | `desktop-final/summary.json` |
| Upgrade from 0.12.5, rollback, transfer, reconnect and recovery | 99 | `live-final/live-*/checks.log` |
| Archive contents compared with the publish directory | 424 files | `archive.json` |

The timing samples are in `review/placement-timings.json`. `preview-cli/` contains
example installation and LuaLS results. The separate `guide-check/` workspace
validated the Lua and JSONC snippets from the guide. The sections below document
the original modes implementation and its earlier verification runs.

## Research before integration

* Local changes on `f740780`: 696 passing .NET tests. A `git merge-tree` rehearsal
  against `2e24e17` found three conflicts (resources, `IShell`, self-test routing).
  The newer host also supplies Workspace Hub, saved work, input ownership and a
  capability-dependent MCP catalog. Preserve those checks and the block contracts.
* Prototype in `artifacts/mode-lab`: .NET 10 x64, MoonSharp 2.0.0,
  `CoreModules.Preset_HardSandbox`, no registered CLR types. An assertion confirmed
  `io`, `os`, `require`, `debug` and `loadfile` absent. Cold VM + compile 87.2 ms;
  1,000 small coroutine → table → host callbacks 254.3 ms total, not a UI benchmark.
  An infinite loop yielded at 50,000 VM instructions in 1.9 ms. Use a serialized
  worker, bounded work, coalesced events and native UI commands. The [interpreter
  checklist](https://www.moonsharp.org/sandbox.html) and [preemption caveats](https://www.moonsharp.org/coroutines.html)
  matter: a CPU budget is not memory isolation. Only user-installed code may run.
* WebView2 SDK 1.0.4314.35 exposes `TrySuspendAsync`, `Resume`, capture and profile
  options. [Named profiles](https://learn.microsoft.com/microsoft-edge/webview2/concepts/multi-profile-support)
  share a browser process; don't attribute its working set to every pane. WPF native
  airspace still requires disjoint content rectangles or parking for a float.

## Execution and review gates

1. Fast-forward with local work preserved. Reconcile terminal discovery, permissions,
   reconnect and saved work, then build and run the merged baseline.
2. Versioned Lua contracts, reloadable mode packages, events, commands, keybindings,
   configurable apps and a bundled Review mode. Test an externally defined second mode,
   rejection, failure containment, stale work and reuse.
3. Unify pane actions, focus and histories. Add directional navigation, hints, stacks,
   docking, undo/redo, independent floats and avoid unnecessary view reparenting.
4. Resolve Smart Open and project tasks through the same app registry. Support request/
   result lifetimes, CLI, HTTP and MCP. Test cancellation and project trust boundaries.
5. Browser tools, resource lifecycle, rich viewers and review primitives. Verify on a
   real local site, including capture, visual feedback and keeping the right source.
6. App management, reusable recipes, diagnostics, schema and docs. Exercise through
   the public surface, recheck existing workflows and publish a runnable build.

At each gate check the actual implementation against the five workflows in
[BLOCKS.md](BLOCKS.md), especially an ordinary user's tool, a non-terminal-only page,
multiple agent conversations, and a custom mode installed without rebuilding.

## Results of the reviews

### 1. Integration and ownership

The original block prototype took the checkout from 681 to 696 passing .NET tests.
The integration moved `main` forward 56 commits to `2e24e17` (v0.11.0). Local work
was backed up before the fast-forward. Reconciled `App.xaml`, the extension contract
and self-test dispatch, then repaired the merged MCP endpoint selection to keep the
invoking terminal's relay distinct from external workspace selection.

The host still owns ConPTY processes. A UI owns one visual per block and a tree of
block IDs per page. A terminal's block and terminal IDs agree. Existing terminal
screen, input, reply, profile and saved-work operations continue to address
terminals. File browsers and web pages don't get dummy shells. `IShell.Blocks`
adds the shared operation surface to the existing contract. The live protocol adds
optional metadata for app identity and control policy.

### 2. Script contract and lifecycle

The [Lua bridge](../src/OverShell.Core/Modes/LuaWorkspace.cs) translates Lua values
to data requests. The [catalog](../src/OverShell.Core/Modes/ModeCatalog.cs) builds
off the dispatcher and serializes invocations. The production instruction budget
is 100,000 per callback; the 50,000 limit above was the preemption experiment.
Nested calls share the action limit and the caller's control policy. Checks cover
an infinite loop, cyclic data, nested control opt-out, recursion, a failing listener
beside a working one and 30 concurrent requests to one stateful callback.

Lua app registration must finish before opening the initial tab. The window now
receives one matched catalog of commands, shortcuts, providers and intents. Parsing
a broken override identifies its file. An invalid live edit preserves the last good
set. A bad cold mode install falls back to the bundled scripts. Both a personal
`init.lua` and a JSONC replacement for Review were exercised. Replacing the module
removes its old event handler as well as its command.

The [bundled Review package](../src/OverShell.Core/Resources/modes/review.lua)
chooses the keys, intent IDs, ordering, input contract, private panel and decision
wording. The host has generic open, feedback, history and presentation operations.
The same APIs support [Inspect](../src/OverShell.Core/Resources/modes/inspect.lua)
and a separate [Studio module](blocks/modes/studio.lua). Tests run the actual
documented modules. This caught an absent default for direct `studio.info` launches
and a JSONC interpolation bug that converted a source line number to a string.

### 3. Layout, focus and history

The native terminal and ordinary WebView2 retained their handles/state in the
[initial experiments](BLOCKS.md#research-and-implementation-plan). The composition
control failed to initialize without `Microsoft.Windows.SDK.NET`. Native surfaces
therefore use disjoint rectangles; the top inset is live and overlapping lower
panels have selectable representations. A sticky panel rolls into the tray when
the user returns to the workspace. Dock highlights use a click-through owned
overlay, including over native HWNDs. A visible-pane focus change avoids removing
the terminal from its parent.

Tests exercise normalized geometry, 500 randomized moves, docking onto an edge,
stack, tab-strip entry and outside a window. The UI fixture uses actual screen
coordinates and calls the drop action; it does not inject desktop input. Undo parks
only participants created by the operation. Reopen restores the lost leaf near
surviving neighbors. A failing regression showed that the tree could recover the
right geometry while the mode forgot its pane. Mode membership and the reason a
companion is parked now travel with its link through undo, reopen and eligible
session snapshots. Cold restore remaps IDs without claiming a pre-existing preview.

The detached profile-picker regression failed twice on a private desktop. Windows
could activate the main window when the palette closed and leave keyboard input
with the wrong terminal. Explicit dismissal now activates the owner on the same
dispatcher using `SetActiveWindow`. Deactivation by clicking elsewhere still
respects that choice. The test checks the detached terminal HWND before opening,
the focused picker, the HWND after Escape and the new main terminal HWND after
a profile selection. All 71 profile checks subsequently passed.

### 4. Routing, policy and failures

The CLI, HTTP and stdio MCP all reach the running window's block operations. The
base MCP catalog contains 12 terminal and 16 workspace tools. Saved-work tools are
capability-dependent. A real PowerShell child and headless Neovim using the example
adapter returned **the same companion ID** from the inherited relay. LazyGit kept
its PID. Yazi produced a visible TUI plus structured hover events; the chooser
returned the selected path and removed its temporary result file.

The route tests include ANSI-colored loopback addresses, `file:line:column`, custom
provider rules, literal process arguments and cancellation. Project trust covers
the selected directory and the contents of the bounded JSONC configuration, with
personal settings taking precedence. Project definitions cannot move a personal
executable's configuration base. Changing an approved workspace recipe invalidated
the previous task authorization. Project-local Lua is not auto-loaded.

Two deliberately failing provider launches originally left partial tasks and
workspaces. The host now preflights requests and applies their synchronous UI
changes as a batch. If creation fails it retires only new blocks and restores the
original geometry and focus. This cannot undo external process effects. Control
opt-out is checked for providers, mode calls, legacy terminal operations, reopened
terminals and saved-work visibility. A pending selection is tied to its source,
session and cancellation lifetime.

### 5. Browser and review evidence

* A published-build HTTP call to Review returned four pane IDs in **213 ms**,
  including initial host allocation. Other local runs included 189, 203, 230 and 272 ms.
  Page readiness was checked separately. These samples measure one machine and a
  local fixture, not general startup or end-to-end site latency.
* Mobile device simulation produced a wider layout on pages without viewport
  metadata. CSS breakpoint emulation measured `window.innerWidth == 390`. An invalid
  width returned an API error without changing the viewport. WebView2 suspension and
  resume kept a live edited field. The page logged an error, and its full-page
  capture included 2,649 pixels of height.
* A scrollbar made successive captures 791×2649 and 768×2649. Comparing only
  equal-sized bitmaps disabled both the diff and slider. Top-left alignment at
  original resolution reported 2,082,870 changed pixels for the deliberately
  recolored fixture. The slider clip was checked separately. A combined canvas
  above 12 MP uses side-by-side view.
* `NavigateToString` reported a `data:text/html` navigation URI with an `about:blank`
  origin. The host admits the pending inline load. The fixture verified an initial
  HTML mockup and a second publication to its existing controller, plus a real
  WebView2-generated PDF in a script-disabled document viewer.
* [Mermaid](../build/Update-Mermaid.ps1) 11.17.2 from jsDelivr and unpkg matched
  [published package metadata](https://data.jsdelivr.com/v1/package/npm/mermaid@11.17.2/flat):
  SHA-256 `581ED7D74BD9048D0E3A91363927D72EF22942D7722546B27F7CC29E35390EB8`.
  Brotli reduced the renderer from 3,572,661 to 745,043 bytes. The build embeds it
  with its MIT license. A real offline render produced the three expected SVG nodes.
* NuGet audit flagged the evaluated YamlDotNet versions (17.1.0, 18.1.0, 18.1.1)
  with `NU1903`. A [bounded SharpYaml 3.18.0 event reader](../src/OverShell.Core/Blocks/StructuredDocument.cs)
  replaced an indentation-only outline. The prototype and tests covered flow and
  block syntax, multiple documents, a literal alias and a depth-32 cutoff. No
  user-specified types are constructed. JSON data preserves case-distinct names.
* Review rendered tracked edits from two Git worktrees on the same terminal and
  changed test-report directories without allocating duplicate panes. A plan change
  retained the draft text, keyboard focus and exact selection. Hiding the stack and
  showing it again kept the same IDs. A session switch refused a stale confirmation;
  switching back restored the first session. The confirmed decision reached the
  original ConPTY consumer despite a focus change. The consumer read data from
  stdin without running a model service. A plain terminal received an editable draft.

### 6. Usability and delivery

The manager, native input editor and review controls use the active palette. Review
of Windows captures led to improved selection contrast, a narrow toolbar overflow
menu, explicit test outcomes and duration units, readable labels and a multiline
plan editor. The local gallery opens on Review. It combines fourteen Windows
Graphics Capture frames, two WPF dialog captures and a divider comparison. An
offline Edge run at 1440×900 and 375×812 exercised all 17 images, full-size links,
keyboard wrapping and horizontal fit.

The SDK exporter preserves existing editor files. The real CLI validated a sample
root with 23 apps, 25 intents and four modes and explained the Studio provider.
Python `jsonschema` checked nine schema resources against ten actual configurations.
The examples in the guides were also extracted to an isolated configuration:
`settings validate` accepted them, `doctor modes` discovered `brief` and `focus`,
and `app explain reader` resolved the new composite layout. The 16 workspace tool
names in the reference matched the MCP catalog exactly.

The saved-work regression initially observed process activity as soon as PowerShell
started. It could capture before the fixture finished. The check now waits for a
real prompt and an exact final output row, then verifies **all 100 lines** after
close. The separate lifecycle harness also checked cold recovery after shutdown.

The live-session harness kept terminal IDs, PIDs, variables, input and split geometry
across UI reconnect. It verified crash recovery, UI replacement and live moves.
Externally published nonterminal panels were absent on reattach, and the API
republished to the same source. The host retains running terminals, not a WebView's
JavaScript heap. Standalone desktop EXE window embedding remains outside this design.

## Verification record

Release, Windows x64, .NET 10. Build with `-warnaserror --no-incremental -m:1`:
zero warnings and zero errors. A prior `CS0009` on the ReFS checkout came from a
zero-filled generated `ref/OverShell.dll`; the corresponding `refint` image was
valid. A non-incremental build regenerated matching images without suppressions.
The published UI and Core assemblies matched the Release outputs.

| Suite | Passed | Evidence under `artifacts/selftest/` |
|---|---:|---|
| .NET solution | 789 | `workspace-final-dotnet/workspace-after-focus.trx` |
| Node bridge | 16 | `workspace-final-dotnet/bridge-results.txt` |
| Modes, blocks, two-stage restore, providers, panes | 174 | `workspace-verified-modules/summary.json` |
| Stdio MCP, two-stage quick restore, settings, saved work | 107 | `workspace-verified-api/summary.json` |
| Profiles, floats, quick navigation, scratch, workspaces, history, autosaves, tear-off, overflow, hints | 335 | `workspace-verified-shell/summary.json` |
| Live session host, moves, reconnect, replacement and recovery | 88 | `workspace-verified-live/live-*/checks.log` |
| Workspace lifecycle and saved-work cold recovery | 21 | `workspace-verified-lifecycle/workspace-*/checks.log` |

The three private-desktop groups total **616 checks**, with zero failures or skips.
The .NET and Node runs also had zero failures or skips. The live-session and
workspace-lifecycle harnesses make separate process-level assertions. Run the
[reproduction commands](BLOCKS.md#review-record) with the optional TUI flag to
include LazyGit, Yazi and Neovim. The independent foreground dashboard pixel test
requires an unlocked input desktop and is outside these counts. The gallery is at
`artifacts/block-gallery/index.html` in the verification checkout. The published
framework-dependent executable is `artifacts/blocks-preview/OverShell.exe`.
