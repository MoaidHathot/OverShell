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
