# Host reliability, operations and endurance

## Research and constraints

Baseline `8612642`: window close presently calls `Finish(false)` unless an explicit
disconnect is in progress. Only a window writes `session.json`. A pipe timeout can
start a host even for a list operation. The per-tab journal retains up to 4 Mi UTF-16
code units (8 MiB) without a shared allocation limit. The UI serializes two full
snapshots every 1.5 seconds even when nothing changed. Native notifications and the
inbox live inside the window. `IShell`, `SettingsCatalog`, `CommandRegistry` and
replaceable keybindings are the existing configuration and extension boundaries.

* Microsoft [ConPTY](https://learn.microsoft.com/windows/console/creating-a-pseudoconsole-session)
  requires independent draining. [VT sequences](https://learn.microsoft.com/windows/console/console-virtual-terminal-sequences)
  can split at arbitrary boundaries; the alternate buffer has no scrollback. Preserve
  state across eviction and prevent replay from responding to old prompts.
* [.NET pipe options](https://learn.microsoft.com/dotnet/api/system.io.pipes.pipeoptions)
  and [backpressure](https://learn.microsoft.com/dotnet/standard/io/pipelines):
  stay local, current-user only and bounded. [WPF threading](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/threading-model):
  keep discovery, compression, disk writes and update checks off the input dispatcher.
* [Flush to disk](https://learn.microsoft.com/dotnet/api/system.io.filestream.flush)
  before same-directory replacement. A recovery file is data, never a live lease.
  [Brotli](https://learn.microsoft.com/dotnet/api/system.io.compression.brotlistream)
  is for optional history, not the interactive data path.
* [Windows notification area](https://learn.microsoft.com/windows/win32/shell/notification-area)
  needs a window and message pump, and [Explorer restart](https://learn.microsoft.com/windows/win32/shell/taskbar)
  requires re-registration. Reuse OverShell's toast infrastructure for notifications.
* [NuGet registration](https://learn.microsoft.com/nuget/api/registration-base-url-resource)
  has paged package metadata, unlisted versions and prereleases. Discovery should
  not execute a package. A version pin is distinct from a live host's compatibility.

## Work plan and review gates

Commit each feature separately. At each gate compare the actual diff with the
goal (preserving ongoing work), test the affected behavior and update this record.

1. Configurable safe close, explicit end and restart commands; preserve temporary,
   sign-out and test semantics.
2. Strict live attach, passive diagnostics, health/reconnect and host-owned durable
   recovery. Exercise dead pipes and distinguish live from cold restores.
3. Bounded history with shared memory, opt-in compressed storage, replay checkpoints
   and resource metrics. Test high output, Unicode, VT and cleanup.
4. Development preset with separate host, state and preferences.
5. Public instance directory, global dashboard, search, inbox, attention and floating.
6. Qualified hint/name lookup in the command palette, by stable tab ID.
7. Host background notification coordination, deduplication, persistent pending
   requests, native toasts and tray.
8. Instance and host manager: identity, preferences, runtime health, navigation and
   lifecycle actions.
9. Update discovery, release notes, UI pins, rollback, batch upgrade and retirement.
10. Reproducible endurance and failure harness, measured baselines, docs and package.
    Record actual duration separately from the 24–48 h endurance target. Keep all
    test work on private desktops and dedicated roots; don't suspend the user's PC.

### 1. Close policy

13 focused Release tests passed. Only closing the main window defaults to
disconnect; explicit tab close, sign-out and temporary lifetime retain their own
semantics. The ordinary live fixture now opts into termination for cleanup. The
resilience fixture continues exercising the busy-agent question.

### 2. Recovery

33 targeted tests passed including an actual ConPTY attach with the same PID,
rejection of a stale generation, telemetry, and checkpoint/clean-close precedence.
Host snapshots use their own file, rotate a backup and respect scratch retention.
There is no implicit cold start on a lost transport. Listing and strict attach
no longer start an empty host. A connection outage and a dead host are distinct:
only the original live generation qualifies for automatic renderer replacement.

#### Missing fonts and failed WPF layout

A running WPF process can retain a font collection after an application update
has removed its files. Selecting another face can then throw `FileNotFoundException`
inside DirectWrite during `TextBlock.MeasureOverride`. A font-family fallback list
alone cannot handle an exception after face selection. Marking every dispatcher
exception handled and logging every retry previously kept a broken layout alive.

Tab hints now default to Consolas and use dynamic font resources. A font fault
switches those resources in memory before the next render. A burst of three
render faults in five seconds fences input and retires the window with **keep
running** semantics. The native prompt appears after shutdown of its WPF surfaces.
An accepted retry uses `--attach NAME --expect GENERATION --safe-ui` in the same
pool; the command cannot create a new workspace. Safe UI skips the skin and uses
software WPF rendering. See the [recovery guide](GUIDE.md#recover-a-window-that-stops-drawing).

Crash logging deduplicates by origin, exception type, HRESULT and throw site
before formatting a trace. A bounded set limits distinct samples per minute.
An exclusive writer checks the length before each append and recycles the same
file at 1 MiB without reading an oversized log or creating a large backup.

`tools/Invoke-LiveSessionTests.ps1 -Exe <current-exe> -RenderRecoveryOnly`
loads private copies of a font into real tab badges, removes those copies and
requires another face. It verifies both in-place recovery and a deliberately
pinned broken face, exercises both answers to the reconnect prompt and checks
the original PowerShell PID, variable and input. With a different `-UpgradeExe`,
the fixture first upgrades the renderer on the selected source host. All of this
runs on a private desktop without changing installed fonts.

### 3. History

The host apportions retained UTF-16 text across all terminals. Budgeting is for
journal contents, not the entire process. Only evicted blocks enter a bounded
worker queue. Optional Brotli/AES-GCM overflow uses ephemeral keys and delete-on-close
files; a slow/unavailable disk may shorten history, never block the child. Replay
includes modes at the boundary and skips obsolete output after a full terminal
reset. The native viewport cannot export complete emulator state, so no bitmap
is passed off as an interactive checkpoint. Tests exercise live budget changes,
split reset, Unicode, cutoff, cleanup and modes surviving eviction.

When eviction cuts through a colour or cursor control, the replay prefix carries
the incomplete CSI so the terminal can finish parsing it. `replay` frames also
carry a trim flag. Older protocol-1 hosts send a separate private-mode checkpoint
on eviction, which the UI can recognise without replacing the host.

After attaching to a clipped alternate-screen or mouse-tracking session, the
UI waits for input ownership and the initial layout. It then asks the app to
repaint with a one-row height change followed by the original size. A real
resize supersedes the pending restore. A rejected destination cannot resize
the original terminal. `tools/Invoke-LiveSessionTests.ps1 -RedrawOnly` exercises
this with an inactive tab whose original frame has fallen out of history.

On a live subscription, the host captures terminal progress under the same lock
as history and the latest integration report. The `started` frame carries an
optional `Progress` value: a fraction (including zero), an indeterminate line,
or an explicit clear. Only a missing field permits fallback to the last OSC 9;4
in the retained stream. This is additive to protocol 1. The renderer applies the
line once after the restored report, without feeding past events to the detector
or the notification pipeline. Progress is never read from a cold session file.

`tools/Invoke-LiveSessionTests.ps1 -ProgressOnly` reads the actual WPF bars via
Windows UI Automation on a private desktop. Use a released `-Exe` and newer
`-UpgradeExe` for compatibility, or just `-Exe` with the current build to also
exercise eviction and a conversation change before reattaching.

#### Program status and resume (0.16)

The streaming observer keeps OSC framing past the payload cap. Shell marks,
bells, notifications, OSC 8 labels and program reports are observed in order.
Only the host responds to a live OSC 7501 query. It enqueues the fixed reply
before publishing the bytes to a renderer that might also reply to DA1.
`started` carries live records and the start of a running integrated command.
Integration reports outrank program state, which outranks inferred activity.
The UI does not offer approval actions based on a program report alone.

For OSC 7577 the host generates a fresh proof token per eligible PTY and
removes it from `WSLENV`. The host verifies a report before changing a ticket.
It retains one proposal per terminal and a handle to the owning process. The
session references a Windows current-user protected file under `program-resume/`
in the pool state root. A cold restore claims the file before showing the review.
It passes the approved full executable and separately quoted Windows arguments
to CreateProcess. A tab close, verified clear or owner exit retires the ticket.
Only a foreground cold restore can ask; a host upgrade refuses pending reviews.

Use `tools/Invoke-QuickAccessTests.ps1 -Modes programs` to exercise the ConPTY
handshake, Inbox status, busy tab review and shell exit handling. Run
`tools/Test-ProgramResume.ps1` as a standard user to exercise the complete
proposal, clear, owner exit, decline and approval paths on private desktops.
Both fixtures need Python 3. They make no model or agent requests.

#### What stays with the window (0.17–0.18)

The host keeps the terminal process and its bounded output. A new window can
recover current program state, but replay must not publish command events or
trigger Lua handlers. Command blocks, client input previews, event cursors
and run receipts belong to the window. An outstanding run can continue in
the shell even after its original receipt has gone. Inspect the job before
submitting more input. [Command tracking and verification](PROGRAMMABLE-WORKSPACE.md#terminal-workflows).

After a UI-only upgrade, a pre-0.18 relay may not forward `/result` or
`/v1/events`. Target the upgraded instance explicitly (`--instance NAME`)
to use those routes. [CLI targeting](AUTOMATION.md#choose-the-workspace).

### 4. Development preset

`--dev` uses `instances.developmentHost` and `instances.developmentName` from
the shared settings before selecting isolated roots. Explicit pool conflicts
are rejected. Inspection resolves the same pool without creating a workspace.

### 5. Directory and global supervision

`IShell.Instances` exposes read-only summaries and ID-bound presentation; it
doesn't export the command environment or terminal launch descriptors. Refresh
is asynchronous, non-overlapping and limited to visible views. The dashboard,
search, float, inbox and next-waiting commands share this API. A disconnected
instance is addressed using its live generation; stale actions cannot create
new processes as a side effect of looking for a tab.

### 6. Qualified addressing

`work:a`, `pool/work:backend` and `*:backend` use one asynchronous lookup per
palette. Plain hints retain local behavior. Exact hints outrank fuzzy labels,
and a row captures pool, instance generation and terminal ID. The preceding gate
passed nine session-host checks and 66 WPF checks with 35 terminals.

### 7. Disconnected attention

The host observes changes even when the desktop is detached. Only an unseen,
unmuted event can generate a background toast. Destinations include pool, generation
and terminal ID. Replayed reports don't fan out again; recovered prompts are
informational until the integration supplies a live request. The optional tray is
one dedicated STA per enabled pool, handles Explorer restart and reconnects to
the first waiting terminal or the most recent workspace. Both sinks default off.

### 8. Host and instance manager

Management operations target the selected generation, not a mutable name. A
durable address-to-directory mapping keeps log and session leases open across
renames. Main and disposable names are reserved. The manager stores appearance,
pin and default preferences through the normal JSONC editor. Explicit new launches
still override a preferred default. Retirement blocks new instances until the
host becomes idle; it does not terminate existing work.

### 9. Update management

Package discovery is user-initiated, using NuGet registration pages or metadata
inside a local feed. Versions have an allowlisted syntax and launch arguments
are passed separately. A rollback path is derived from Windows' actual named-pipe
client process, not supplied by a remote manifest. Only successful handoffs replace
the previous path. Upgrade requests include the generation and a batch applies
the same per-instance commit protocol. Public NuGet TLS negotiation failed in the
development environment, so local package metadata and registration fixtures are
tested separately from live two-binary replacement.

#### Full host replacement

`--upgrade-host` is an explicit cold restart. The [user guide](GUIDE.md#restart-the-host-and-restore-workspaces)
shows the review, scheduling and recovery UI. The process launched from the selected
build is independent of the original windows. The coordinator uses the same pool
and workspace-name mapping as the live directory. The minimum source is 0.12.4
with compatible protocol and management capabilities. A build older than the host
or an attached window is refused. A plain launch, `--upgrade`, `--upgrade-all`
and UI rollback do not request a host restart.

1. **Inspect.** `--preview` uses passive list and inventory requests. Compare the
   live terminals against the UI session, or the latest valid host checkpoint for
   a background workspace. Require matching terminal IDs, persistent naming IDs,
   profiles, directories, agent identities and an inspectable process tree. A
   temporary, parked, empty, controlled, non-restorable or one-shot workspace
   component blocks the batch. Only supported interactive shell launches and plain
   direct agent profiles qualify. Unknown child processes count as work.
2. **Review.** The user confirms the pool, including its hidden workspaces. A
   schedule requires three consecutive ready samples. Shell prompt marks and live
   delivery metadata distinguish quiet commands and pending messages from idle.
   Input invalidates a known prompt until the next shell mark. The injected
   PowerShell prompt emits OSC 133;B inside OverShell. Without prompt or delivery
   evidence, only an explicitly reviewed immediate restart is available. Agent
   states, subprocesses and prompts are signals, not a guarantee that another
   program has saved all of its state.
3. **Prepare.** Acquire an exclusive pool lock. Recheck the original host PID and
   start time, controller PIDs, generations, tabs, terminal PIDs, conversations and
   resolved launch plans. Save and read back each workspace's independent
   `sessions/host-upgrade-<guid>.json` in History. Request retirement, disconnect
   each UI and check for a released controller. A participating UI can veto the
   disconnect for unsaved drafts, pending deliveries, changed tabs or a failed
   final save. Recheck all work and save the final layouts before ending anything.
4. **Replace.** Reinspect the remaining pool and verify the recovery copy before
   each generation-checked, detached workspace termination. New hosts recheck
   conversation identity and activity when handling the request. Wait for the
   original host process to exit, including storage cleanup. Repeated probes here
   would themselves keep an empty host alive.
5. **Recover.** Reopen background workspaces first and check the selected host and
   UI builds. The private launch reference names a workspace-local copy, with a
   digest covering its contents and the resolved launch plans. Revalidate in the
   new window before opening any tab. Saved free-form commands and pending questions
   are removed; exact resumes use configured harness patterns and validated IDs.
   Never use the most-recent-session fallback. A seeded ID isn't proof: the running
   integration must report the expected harness and conversation. Check each new
   terminal process and directory. For hidden workspaces, wait for the new UI to
   report that its resume command has cleared. An integration can report the right
   session before the UI publishes that change. Recheck at disconnect, then
   check the complete pool again before reporting success.

The cutover is **not atomic across workspaces**. A preparation failure attempts to
cancel retirement and strictly reattach surviving original windows by generation.
After a process ends, only recovery from a copy is possible. A failed or ambiguous
launch is never retried automatically. Check the live inventory before reopening
missing items in History. The digest checks for changes between review and startup;
it does not make a local profile, integration script or agent rule trustworthy.

Use `tools/Invoke-LiveSessionTests.ps1 -Exe <current-exe> -HostUpgradeOnly` on a
private desktop for the review, cancellation, changed scope, silent PowerShell job,
idle checks, exact resumption of two different fixture conversations and background reattachment.
With different `-Exe` and `-UpgradeExe` versions, a 0.13.0 or newer source exercises
scheduling across the upgrade, and a 0.12.4 or 0.12.5 source exercises manual review
without activity reporting. `-HostUpgradeFailures` with the current executable changes a
resume rule after review, denies the final session write while a second window
is detached, and makes the restarted fixture report a different conversation.
The harness uses real ConPTY processes, UI Automation and private state roots.

### 10. Failure injection, throughput and endurance

On the first six-terminal run the 40,000-line burst disconnected a UI. The
host stayed alive and the automatic renderer replacement connected, but the
fixture correctly rejected the unexpected change of UI PID. This reproduced a
frame-count limit before the byte limit. `Outbox` now coalesces only adjacent
queued writes to the *same* terminal, never introducing a batching timer. A
40,000-frame regression test checks boundaries, ordering and pending-byte
accounting. The original six-terminal run then passed. Review also removed
unneeded regex scans on plain logs, streamed replay snapshots on the pipe
writer, deferred global palette discovery until a colon, and avoided rebuilding
unchanged UI metadata each heartbeat.

| Private desktop workload | Observed result |
|---|---|
| 30 terminals, including Neovim, 100 reconnects, every tenth UI forcibly terminated | 485.56 s, median 3,472 ms, p95 3,684 ms, control API p95 6 ms, all terminal IDs/PIDs preserved |
| 50 terminals on the optimized build, 10 reconnects, 1 forced UI exit | 54.60 s, median 2,716 ms, p95 2,871 ms, control API p95 5 ms. Also checked Neovim's alternate screen and changed its live buffer after reconnect. |
| Two real OpenCode v2.3.0 standalone clients with scratch data, no model requests | 12 checks passed, including independent session identities, metadata changes and navigating sessions |
| Cross-build lifecycle and failure checks | Legacy coexistence, mid-job detach/crash, rollback to previous executable, batch upgrade, move, merge, reply and host loss passed. Worker PID 61552 stayed constant until normal exit. A fresh isolated pool then recovered the pending request as non-actionable metadata. |
| Release verification | 681 .NET tests passed, 0 failures/skips. Private-desktop dashboard/manager/hint checks 69, settings 26, triage 13, and resilience passed. Builds used warnings as errors. |

For the 100-cycle workload the host's private memory was 55.90 MiB before
reconnecting, peaked at 73.25 MiB and ended at 69.80 MiB. Handles were 833 at
cycle 20 and 816 at cycle 100. These are sampled metrics, not a proof of no
leaks. Latency is elapsed launch to all terminal processes reporting running;
the control latency is an HTTP tab-list request, not a render-time measurement.
The workloads had different tab counts and shared a workstation with other
checks; they are not an A/B speedup claim.

Local evidence under `artifacts/selftest/`: `endurance/soak-89db7b3fbc4849c7bc3e8faba20aec90`,
`endurance/soak-035da702fe57446f9bbbe646ab51d682`, `ops/combined/live-79eaf200b41f4dbda7b8e047a14b191f`,
`ops/real-agent`, `ops/optimized`, `ops/palette-final`.

```powershell
tools\Invoke-HostEndurance.ps1 -Exe artifacts\ops-release\OverShell.exe -Terminals 30 -Cycles 100 -InteractiveEditor
# Extended gate: on a dedicated workstation, optionally sleep/resume during the run.
tools\Invoke-HostEndurance.ps1 -Exe artifacts\ops-release\OverShell.exe -Terminals 50 -Cycles 100 -InteractiveEditor -Hours 24
```

The 24–48 h soak, physical Windows suspend/resume, user-facing Windows toast/tray
delivery and public feed discovery remain manual verification gates. The tests
use private desktops, no physical input and no changes to the machine's power state.
