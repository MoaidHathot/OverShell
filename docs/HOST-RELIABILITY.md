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

### 3. History

The host apportions retained UTF-16 text across all terminals. Budgeting is for
journal contents, not the entire process. Only evicted blocks enter a bounded
worker queue. Optional Brotli/AES-GCM overflow uses ephemeral keys and delete-on-close
files; a slow/unavailable disk may shorten history, never block the child. Replay
includes modes at the boundary and skips obsolete output after a full terminal
reset. The native viewport cannot export complete emulator state, so no bitmap
is passed off as an interactive checkpoint. Tests exercise live budget changes,
split reset, Unicode, cutoff, cleanup and modes surviving eviction.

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
