# Stability review and release gates

Scope: host-backed instances at `f740780`. The baseline Release run of the
instance and host suites passed 27 tests. This review concerns the first four
stability milestones, before a multi-day qualification run.

## 1. Review

* **Ownership:** `SessionHost.Handle` checks the current owner under a single
  control lock. `Subscribe` orders history and live output under the terminal
  lock. A candidate is read-only until commit. However the instance picker drops
  the destination generation on moves and ordinary connects. A workspace can be
  renamed and the old name reused during confirmation. Commit also discards the
  result of enqueueing its confirmation; detach acknowledges before `Leave`.
  Test a recycled name, failed or disconnected destination, and immediate attach.
* **Recovery:** processes survive a lost UI, not a lost host. `Latest` bypasses
  the backup for missing or structurally invalid primaries. Releasing a bridge
  leaves stale pending evidence in `SavedTab`. Host and UI persist independently;
  multi-workspace checkpoint writes are not one atomic filesystem transaction.
* **Concurrent edits:** a shared JSONC read/modify/write uses a common temporary
  path. Atomic rename alone cannot serialize two editors. Window reload also
  replaces working preferences with defaults during a failed parse. Preserve
  valid settings on live reload. Check contention in disposable roots.
* **Flow control:** one output queue per client preserves order, bounded by frame
  and byte limits. A blocked transport can still delay other terminals on that
  client. The session host must release failed readers without ending jobs. VT
  reset recognition currently misses an ESC at the exact end of a journal block;
  shrinking capacity can leave an oversized tail. Test both boundaries.
* **Resource lifetime:** temporary cleanup resolves a mutable path after releasing
  the workspace lease and retries deletion. Retire the exact directory before
  allowing reuse. Host I/O, delayed callbacks and the config writer require
  explicit failure cleanup; a controller failure must not leave a zombie lease.
* **Compatibility:** retain protocol 1, additive fields, and older bindings.
  Runtime tab IDs, generation IDs and persistent settings have separate scopes.
  Host-specific OS work belongs in App; policy, sample aggregation and API
  contracts belong in Core; user choices in JSONC and the setting catalog.

## Plan and measurements

2. Reproduce high-impact races and data loss in focused tests; fix them, then
   verify against real shells, moves, UI loss and cold recovery.
3. Add bounded opt-in instrumentation, extension reads and a private WPF
   benchmark. Distinguish handler cost, WPF frame readiness, dispatcher delay,
   steady-state CPU and whole-window reconnection. Record counts and percentiles,
   including missing frames, without capturing input or terminal contents.
4. Run a seeded mix of continuous agents, independent output producers, jobs,
   full-screen clients and idle terminals. Validate actual output and replies,
   stable identities, configuration, churn, resizes, disconnects, replacements
   and crash behavior. Keep the long-duration gate explicit and reproducible.

Initial targets: tab switch 50 ms, palette open 100 ms, filtering 30 ms,
view change 100 ms, global dashboard 200 ms, dashboard navigation 50 ms,
dispatcher stalls above 100 ms, idle host under 1% of one core. Track 30/50
terminal reconnect against 3/5 seconds. These are targets, not prior results.

Measurement and I/O contracts checked against Microsoft Learn:
[WPF Rendering](https://learn.microsoft.com/dotnet/api/system.windows.media.compositiontarget.rendering),
[dispatcher scheduling](https://learn.microsoft.com/dotnet/api/system.windows.threading.dispatchertimer),
[Stopwatch](https://learn.microsoft.com/dotnet/api/system.diagnostics.stopwatch.gettimestamp),
[bounded channels](https://learn.microsoft.com/dotnet/core/extensions/channels), and
[file sharing](https://learn.microsoft.com/dotnet/api/system.io.fileshare). Rendering
is after WPF layout, not a guarantee that the display or native renderer presented pixels.

## 2. Reliability gate

Three baseline regression tests failed: stale destination accepted (`pong` instead
of rejection), missing recovery backup (`null`), and old text replayed before a
split reset. All three now pass. Moves from the picker and the CLI carry the
resolved destination generation. An incomplete handoff or a failed confirmation
enqueue leaves the original controller in place. Detach releases ownership before
its acknowledgement. A renderer callback failure closes its transport; a lost
candidate after one tab of a batch leaves all source programs reachable. Cleanup
renames the temporary directory before any delayed deletion. Other checks cover
concurrent JSONC edits and checkpoint precedence. Settings writes serialize other
OverShell writers; a third-party editor isn't a participant in this lock.

Release with warnings as errors: 687 .NET tests passed. Private-desktop lifecycle
run `live-fa9adc23addd4e60b510a67856a3f74c` passed including PID 67276 continuing
through UI death, moves, agent reply and merge. Settings (26) and resilience
passed. Scope limit: a crash after ownership transfer still requires reattaching
to the new owner, and a simultaneous host failure can lose changes since the
last independent checkpoint. The live transfer does not guarantee atomic crash
recovery of multiple files.

## 3. Interaction baseline

Run `tools\Invoke-InteractionBench.ps1 -Tabs 12 -Rounds 20`. Use
`-EnforceBudgets` to fail on a p95 miss, a dispatcher stall, idle CPU >=1%, or
missing frames. The ordinary fixture asserts completeness, independently of
thresholds. Measurements use a cold exercise, a five-second host CPU sample and
20 warm rounds. Each operation waits for the first subsequent WPF rendering
callback. A missing callback expires and counts separately. For asynchronous
inventory, work includes waiting for rows; it is elapsed time, not CPU time.
Dispatcher delay is lateness of a 50 ms input-priority timer. Tests use routed
input in an isolated desktop, not a hardware latency measurement.

Private run `bench-ba2a315eb8db49b091afca303044ff27`, milliseconds:

| Operation | Samples | Work p95 | Frame p95 | Target |
|---|---:|---:|---:|---:|
| Switch tab | 20 | 1.49 | 4.37 | 50 |
| Command palette open | 20 | 249.37 | 249.64 | 100 |
| Palette filter | 60 | 2.06 | 25.98 | 30 |
| Change view | 40 | 5.04 | 14.91 | 100 |
| Dashboard navigation | 20 | 0.03 | 2.12 | 50 |
| Global dashboard | 20 | 263.01 | 271.21 | 200 |

Idle host: 0.31% of one logical core. No missing frames. Dispatcher delay p95
214.76 ms, 68 of 144 ticks over 100 ms. Opening both owned windows missed budget;
filtering had one individual overrun. These are investigation targets, **not** a
performance pass. Avoiding redundant native opacity assignments did not resolve
the misses in a follow-up run; that experiment was reverted. Removed a redundant
initial palette refresh and an unrelated foreground-wait timeout in the fixture.

`performance.enabled` in settings.jsonc (default false) enables the rolling probe.
`windowSize` defaults to 512 samples per metric (16–4096); `stallMs` and
`budgetsMs` set thresholds. Use **Performance: Export interaction timings** for
`interaction-timings.json` in the instance's state folder or read
`IShell.Performance?.Snapshot()` from an extension. No terminal text, keys,
paths or session IDs enter the sample store. Disabling stops the timer and
render hooks. **Performance: Reset interaction timings** clears the window.

## 4. Continuous mixed workload

The generator uses two windows and a host on a private desktop, disposable
state/config and a per-run identity. Node 22+ runs the fixture agents, jobs and
streams; Neovim supplies interactive alternate-screen terminals. Real OpenCode
clients are optional (`--standalone`, isolated data and database, no prompts).
By default `Small` runs eight terminals. `Full` runs 50: ten PowerShell, ten
fixture agents, five streams, five jobs, five editors, two initial shells plus
eight idle shells, and five slots that default to idle. `-RealClients 5` fills
those slots. Use the Release x64 Windows build and PowerShell 7.

```powershell
dotnet build OverShell.slnx -c Release -p:Platform=x64 -warnaserror
dotnet publish src\OverShell.App\OverShell.App.csproj -c Release -p:Platform=x64 -p:Version=0.9.0-stability.1 -p:ArtifactsPath="$PWD\artifacts\second" -o artifacts\stability-upgrade
tools\Invoke-ConcurrentWorkload.ps1 -Seconds 1
tools\Invoke-ConcurrentWorkload.ps1 -Size Full -RealClients 5 -Seed 20261219 -Seconds 70 -UpgradeExe artifacts\stability-upgrade\OverShell.exe
```

`-Seconds` is a minimum after setup: the generator always finishes the seeded
deck. `-BurstRows` adjusts the output rate. A second binary adds upgrade and
rollback to every deck. The script drives the normal paste path with a counted
70,000-character payload, without replacing the system clipboard. Only the
known synthetic tab and matching request ID can receive a fixture response.
The script denies synthetic permission requests and echoes unique question IDs.
It samples memory, CPU, handles, latency and throughput in `samples.csv` and
records the seed, action counts and results in `result.json`. Keep the per-run
folder private: the app also writes normal state and snapshot files there.

* Small plus one real client: 9 terminals, one complete round passed. The first
  full run exposed a file-sharing bug in the **fixture**: Windows denied replacement
  while sampling a progress file. The reader now grants delete sharing; producers
  tolerate bounded transient replacement failures. The same seed was then rerun.
* Full run `mixed-e9903732d67d48dd8a92d1243f4be2a9`: 103.71 active seconds,
  three randomized decks and 30 successful actions. All 50 original terminal
  ID/PID pairs matched after each action. Workers reported 268,421 lines, 257
  verified replies and three large transfers by the end, including setup. Three
  forced UI crashes, three disconnections, three project round trips and three
  upgrade/rollback pairs ran amid continued output. Sampled peak host private
  memory 90.19 MiB and peak handles 1,149. These short runs do not establish
  long-duration stability or a memory leak trend.
* Final Release suite: 688 .NET tests, no failures or skips. Real WPF regressions:
  69 hint/dashboard/manager checks and 27 clipboard/transfer checks passed.

Next investigation: profile the owned-window opening and foreground transitions
on a visible desktop. For long runs, keep disk usage and CPU under observation.
The existing `Invoke-HostEndurance.ps1` remains the separate fixed-count reconnect
test; its connect timings exclude time spent deliberately disconnected, whereas
the mixed runner's action durations include that time and controller startup.

## Follow-up: palette opening and dispatcher stalls

The slow path was synchronous WPF render synchronization during window lifecycle
operations. A tier-2 private desktop reproduced the pauses with three or twelve
tabs, with the terminal backdrop disabled, and with interaction timing turned off
and 600 ms between palette invocations. In the latter trial four of ten opens
exceeded 100 ms, as did three Escape dismissals. A slow phase trace measured
3.4 ms from the palette request to `Show()` followed by 209 ms before the first
owner activation message. Owner deactivation handlers took less than a millisecond
in that sample. The dashboard's inventory lookup occurs after `Show()`.

`dotnet-trace` sampled thread time on the test UI only. Of 7,478 UI-thread wall
samples, 4,245 were in the message wait. 1,479 had `DUCE.Channel.SyncFlush` under
`HwndTarget.UpdateWindowPos`, including 1,227 during `Window.CreateSourceWindow`
and 252 during close. Other waits included `MediaContext.CompleteRender` (772)
and `NotifyChannelMessage` → `SyncFlush` (350). These are sampled wall waits,
not CPU percentages. See WPF's [HwndTarget](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/InterOp/HwndTarget.cs)
and [MediaContext](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs).
The data identifies the synchronization point; it does not establish which driver,
compositor or desktop condition causes a slow render thread on another machine.

Changing only the owned HWNDs did not resolve the stalls. Setting the WPF
[process render preference](https://learn.microsoft.com/dotnet/api/system.windows.media.renderoptions.processrendermode)
helped both before and after window creation. Adaptive mode measures only the
synchronous `Show()` of palette-family and fleet windows. Three calls >=100 ms
among the last four within 60 s request software WPF at background priority, once
per UI until explicitly changed. Unrelated config reloads preserve this decision.
This is a heuristic, not a GPU diagnostic. The change does not replace the terminal
processes, renderer or windows. The palette shadow now applies to the border
instead of also reprocessing the changing list and text.

### Matched measurements

Separate runs of `tools\Invoke-InteractionBench.ps1 -Tabs 12 -Rounds 20 -WpfRendering MODE`
in Release on the same private-desktop fixture. `interactions.json` records raw
warm `paletteShowMs` and `dashboardShowMs`, WPF preference/tier and UI process CPU
per round. The warm measurements include any fallback transition after the cold
exercise. First-frame and dispatcher-delay columns are p95 in milliseconds.

| Mode | Palette open | Filter | Fleet open | Dispatcher delay | Ticks >100 ms | UI CPU ms/round |
|---|---:|---:|---:|---:|---:|---:|
| system | 322.98 | 30.45 | 274.12 | 246.82 | 66/162 | 455.5 |
| adaptive | 62.98 | 27.24 | 72.87 | 58.73 | 1/117 | 453.9 |
| software | 65.95 | 29.22 | 94.03 | 54.64 | 0/120 | 446.9 |

The adaptive maximum was 166.47 ms for opening and 139.57 ms for dispatcher
delay. Its p95 targets passed; the strict zero-stall criterion did not. The
forced software trial had 1.25% idle host CPU over five seconds (adaptive 0.31%,
system 0.62%). CPU time is cumulative across UI process threads, not an idle
usage guarantee. Before isolating the shadow, adaptive measured 552.3 ms of CPU
per round vs 440.6 ms for system. Software can cost more at other resolutions;
retain the `system` override. Repeat on a visible display before generalizing
private-desktop timings or drawing conclusions about perceived input latency.

Local traces: `artifacts/selftest/latency/` under `trace`, `probe`, `idle-*`,
`cost-*` and `shadow-{system,adaptive,software}`. Only the isolated test recorded
phase markers and sampled stacks. The normal app does not trace stacks or keys.

## Follow-up: live ownership and launch outcomes

Local candidate **`0.9.0-latency.3`** (`f8d81d0`), compared with the original
`0.9.0-latency.1` review. All 12 files in the Release publish directory matched
the corresponding package entries byte for byte. Local package SHA-256:
`1DDD76F84C89904B1A5AE8A4AF1C5429CEFBDF56646023F92658BEEB43468846`.

* **Transport loss:** the old remote session continued to report a running
  terminal. After loss the renderer is read-only, drops global keys, removes
  discovery, and rejects input/replies even from a cached endpoint (503).
  A staging view has a live transport but no input lease (409). Neither state
  implies the shell exited. The API exposes `isConnected` and `acceptsInput`.
* **Live state:** reconnect previously freed assigned shortcuts and lost the
  floating panel. Binding IDs, arguments, global-key status and live presentation
  now follow the workspace. Native registration waits for ownership. Moves check
  prefix conflicts before commit. Cold restart and layout cloning do not inherit
  these registrations. A UI-only upgrade cannot add fields to an older host.
* **Launch:** the previous tool returned 0 and no diagnostic for an absent host.
  The launcher now waits for a route, loaded window or committed handoff, with
  bounded failure for a missing receipt. Changing shortcuts during an upgrade
  deliberately aborted the candidate: the original UI kept control, the reason
  reached `dotnet dnx` with exit 2 and retry succeeded. The installed `dnx.cmd`
  printed the same missing-host error but returned 0. Use `dotnet dnx` in scripts.
  An older rollback target is checked by its actual controller PID and generation.
* **Moves and storage:** a rejected project previously returned success. A
  supporting source UI and host now confirm commit or return the rejection to
  the caller; cancelling releases the staged set. Further failures reproduced
  locked temporary state, checkpoint writes racing shutdown, competing preference
  saves and a host ignoring policy edits without a connected main UI. The last
  test replaced the shared checkpoint interval of 300 s with 1 s while the only
  UI was disconnected. The new pending request was on disk before host loss.

### Verification

Release x64, warnings as errors: **699 .NET tests**, no failures or skips. Private
desktop results under `artifacts/selftest/fix-final/`:

| Run | Result |
|---|---|
| `dnx/launch-fc969710397c44dc9ddc5be592f17e4e` | 12 checks including real `dotnet dnx`, `dnx.cmd`, redirected pipe EOF, refusal, successful retry and batch replacement |
| `lifecycle/live-e38192e1d1e84ee29305fc6da831456d` | 86 checks; PowerShell worker PID 89804 survived disconnect, UI death, replacement, rollback, project rejection, move and merge, then received the addressed reply |
| `wpf/` | 246 checks over aliases, navigation, floats, two cold-restore phases, triage, settings, hints, resilience and MCP |
| `workload/mixed-d1899d5796a24308b7c6fceb3cd1fbf7` | 50 terminals, 73.08 active seconds, 20 actions across two decks. All ID/PID pairs preserved, 189,865 lines and 170 fixture replies including setup. Two forced UI exits, two disconnects and two swaps to the `.1` UI and back. Sampled peak host private memory 96.60 MiB, handles 1,149. |

The first `.2` WPF run exposed two fixture problems. A nested MCP child could
inherit the launching tab's endpoint; its list/screen checks failed and the reply
call returned an error. The harness now removes the inherited channel. The MCP
test also checks the isolated endpoint and exact tab ID before follow-up calls.
The picker test checks actual native focus in the owner's HWND and dismissal,
rather than relying on the last WPF activation flag of a closed picker. Both
passed in the `.3` rerun. No test binaries remained running after verification.

```powershell
dotnet test OverShell.slnx -c Release -p:Platform=x64 -warnaserror
dotnet pack src\OverShell.App\OverShell.App.csproj -c Release -p:Platform=x64 -p:Version=0.9.0-latency.3 -p:ArtifactsPath="$PWD\artifacts\latency-3-build" -o artifacts\latency-feed -warnaserror
$ui = 'artifacts\latency-3-build\publish\OverShell.App\release_win-x64\OverShell.exe'
tools\Invoke-ToolLaunchTests.ps1 -Source artifacts\latency-feed -Version 0.9.0-latency.3
tools\Invoke-LiveSessionTests.ps1 -Exe artifacts\bin\OverShell.App\release_win-x64\OverShell.exe -UpgradeExe $ui
tools\Invoke-QuickAccessTests.ps1 -Modes aliases,quicknav,floats,quickrestore1,quickrestore2,triage,settings,hints,resilience,mcp -Exe $ui
tools\Invoke-ConcurrentWorkload.ps1 -Exe $ui -UpgradeExe artifacts\latency-build\publish\OverShell.App\release_win-x64\OverShell.exe -Size Full -Seconds 40 -Seed 20261219
```

The last command uses the earlier `.1` publish as the other executable. This
short run used fixture agents and real shells and editors. The multi-day soak,
physical suspend/resume and visible-desktop rendering checks remain separate gates.

## Workspace chrome qualification

Local `0.9.0-polish.1` (`adefdb1`), SHA-256
`222CDA7AD61F8EF6A89F9E536407E872FCCE5AF2963A6DFE1B5351362C519BED`.
All 12 published files matched their package entries. `dotnet dnx` selected that
version and commit from the local feed in a separate package cache.

* Release x64 with warnings as errors: **706 .NET tests passed**, none skipped.
  Checks include contrast across the built-in palettes and overridden accents,
  system color pairs, grouping and address resolution, floating placement and
  bounds on a simulated negative-coordinate secondary display.
* The private-desktop WPF suite passed **322 checks** in eight modes. The new
  `workspacechrome` fixture drives real controls with a synthetic directory. It
  checks selection after live reorder, keyboard search and activation, tiled
  navigation, safe default focus, saving appearance without renaming, and the
  original terminal PID. The separate 35-tab fixture uses live discovery.
* WPF renders cover dark and light, modern and classic, comfortable, compact and
  adaptive layouts, wide and tiled windows, and 100/125/150/175/200% raster scales.
  The review caught truncated shortcut instructions and a stale narrow-window
  Escape hint. Captures now render the full client presenter to avoid double
  margins. Raster scaling is not a physical per-monitor DPI transition. Two
  visible-desktop checks (DWM/on-screen pixels and native switcher pixels) skipped.
* 12 DNX and 86 lifecycle checks passed. Worker PID 81556 survived moving between
  `0.9.0-latency.3` and the new UI, rollback, disconnection, forced UI exit and
  project moves. With the new host, one 50-terminal workload deck kept every
  original ID/PID pair through ten actions including replacement with the earlier
  UI and rollback. 29.63 active seconds; 85,251 lines and 82 fixture replies
  including setup. This is a short regression run, not endurance qualification.

### Matched interaction samples

Same private desktop harness, 12 tabs, 20 warm rounds, adaptive WPF, both ending
in software mode. p95 milliseconds to a WPF rendering callback, or timer delay.

| Operation | latency.3 | polish.1 | Budget |
|---|---:|---:|---:|
| Tab switch | 3.80 | 4.50 | 50 |
| Palette open | 124.24 | 87.78 | 100 |
| Palette filter | 31.41 | 18.22 | 30 |
| View change | 15.17 | 15.11 | 100 |
| Dashboard navigation | 1.24 | 1.80 | 50 |
| Global dashboard | 75.60 | 118.35 | 200 |
| Dispatcher delay | 61.67 | 57.51 | 100 |

The richer global dashboard took longer to open. UI CPU per round was 486.7 vs
557.0 ms. Neither run missed a frame callback; **both had one dispatcher stall**
over 100 ms. The new build peaked at 198.17 ms dispatcher delay and 227.47 ms
palette open. Five-second idle host CPU samples were 0.62% vs 1.25% of a core.
The candidate met p95 budgets but missed the zero-stall and below-1% idle gates.
These are samples, not hardware input-to-pixel latencies or a causal comparison.

Local evidence: `artifacts/selftest/polish/bench-before/` and
`artifacts/selftest/polish-final/` (`wpf/workspacechrome/*.png`, `bench/`,
`lifecycle/`, `dnx/`, `workload/`). Keep fixture state directories private.

```powershell
dotnet pack src\OverShell.App\OverShell.App.csproj -c Release -p:Platform=x64 -p:Version=0.9.0-polish.1 -p:ArtifactsPath="$PWD\artifacts\polish-build" -o artifacts\polish-feed -warnaserror
$ui = 'artifacts\polish-build\publish\OverShell.App\release_win-x64\OverShell.exe'
$previous = 'artifacts\latency-3-build\publish\OverShell.App\release_win-x64\OverShell.exe'
tools\Invoke-QuickAccessTests.ps1 -Exe $ui -Modes workspacechrome,appearance,floats,aliases,quicknav,hints,switcherpreviews,resilience -Tag chrome-qa -Output artifacts\selftest\chrome-qa
tools\Invoke-InteractionBench.ps1 -Exe $ui -Tabs 12 -Rounds 20
tools\Invoke-ToolLaunchTests.ps1 -Source artifacts\polish-feed -Version 0.9.0-polish.1
tools\Invoke-LiveSessionTests.ps1 -Exe $previous -UpgradeExe $ui
tools\Invoke-ConcurrentWorkload.ps1 -Exe $ui -UpgradeExe $previous -Size Full -Seconds 1 -Seed 20261219
```

## Preview and background workspace follow-up

Local package `0.9.0-polish.2` (`7720f36`), SHA-256
`2DB50189771202D0AC9DA679F8C6B3923C108B423F3CCBE1F680C5898A8FE5EB`.
The 12 published files matched the package. Release x64 with warnings as errors
passed 709 .NET tests. The host checks include rejecting an outdated confirmation
after a tab is added or a detached workspace reconnects, and ending only a
reviewed background workspace while another shell still accepts input.

Private desktop evidence under `artifacts/selftest/polish-2-final/`:

- `wpf/`: 170 passing checks in workspace chrome, tab switcher previews, dashboard
  and enlarged previews, MRU and settings. The two visible pixel checks skipped.
  The fixture exercises a real native popup menu against a synthetic inventory
  without posting an icon to the user's Explorer. Actual tray placement, clicks
  and Explorer restart remain visible-desktop checks.
- `live/live-ecf83e116be34aab8d462e24bef09e74`: 86 checks with the `.1` host and
  `.2` UI, including rollback and a continuous worker (PID 31520).
- `dnx/launch-5ae190051668433fada8becfb14d50da`: 12 launch checks passed.
- `measure/`: [framing and preview work](DASHBOARD-PREVIEWS.md#content-aware-framing-090-polish2).

Tray functionality is part of the session host. An older host remains in place
during a UI-only upgrade. Use an independent host pool to try the new menu.
