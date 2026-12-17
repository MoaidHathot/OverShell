# Live sessions and replaceable OverShell windows

## Goal and evidence

An agent building OverShell should still be running, with the same process and
terminal input, after its user switches to the new build. Opening a test build must
not overwrite the main session. Disk restore remains a fallback for actual process
loss (including machine restart), never a way to simulate a live migration.

* `App.OnStartup` currently forwards even an empty launch to `SingleInstance`.
  `ToolLaunch` already starts the exact executable selected by the tool wrapper.
  `dnx --help` confirms package pinning with `@version` and forwarding arguments.
* `TerminalTab.Dispose` disposes both the surface and the session. Microsoft's
  [ConPTY lifecycle](https://learn.microsoft.com/windows/console/creating-a-pseudoconsole-session)
  and [close semantics](https://learn.microsoft.com/windows/console/closepseudoconsole)
  require a long-lived owner, continuous output draining and separate input handling.
  Transferring a tab definition or an agent conversation ID cannot do this.
* `ITerminalSession` is already independent of the visual tree. The native control
  owns the screen and scrollback (DESIGN §11.3); a replacement view needs output
  replay as well as a live connection. The old UI must retain input until replacement
  surfaces are ready. Historical output must not be sent back to a running process.
* Keep local IPC scoped to the Windows user, session and state root. .NET's
  [CurrentUserOnly](https://learn.microsoft.com/dotnet/api/system.io.pipes.pipeoptions)
  checks the Windows user and elevation on both ends. Tests must use private roots,
  identity and desktops. A protocol mismatch must not steal an existing session.

## Commit and review gates

1. Define launch policy, instance identities, storage, compatibility and routing.
   Check default versus explicit reuse, unsafe names, named and isolated roots.
2. Build a versioned background owner, bounded terminal history, exclusive input,
   durable integration channels and a session proxy. Test real ConPTY lifetimes,
   ordering, replay, disconnect and rejected handoffs before changing startup.
3. Connect the application, state and discovery to the host. Keep current session
   restore for cold starts. Test fresh, reused, named, isolated and temporary launches,
   protocol routing, clean exit and crash/reconnect on private desktops.
4. Implement transactional project/tab moves, merge, UI replacement, version
   reporting, rollback, instance pickers and layout-only cloning. Verify identity,
   input ownership, group/label continuity and failures with two distinct builds.
5. Review compatibility and cleanup. Document actual commands, limits and measured
   results, run Release builds and the relevant regression suites. Retain no test
   processes. Record evidence and adjustments at each gate.

### Gate 1 — launch policy

Nine Release tests passed (`InstanceLaunchTests`). A named address is distinct
from the binary launching it. Keep main at the original path for cold restore,
use non-device, single-component subdirectories for other names and an optional
`--host` pool for parallel host builds. Review found that a shared config root is
not an instance identity; the host namespace uses the *base state* root and private
test identity, before choosing the per-window path. Isolated copies exclude state.

### Gate 2 — live ownership

`SessionHostTests`: four Release checks passed. Actual ConPTY `cmd.exe` sessions
kept shell variables, terminal output and PIDs across disconnection, replacement
and a two-tab move. The checks reject a mismatched protocol and an incomplete
attachment, and exercise input from both a candidate and a superseded client.
Review added a bound even for single large replay bursts, Unicode block boundaries,
and refusal to reuse any existing directory for disposable state. This gate tests
the host on a separate pipe within the test process; WPF and process death are
separate gates below.

### Gate 3 — real processes

The isolated desktop run `live-f16d706ccc6e43acae161d244c7d3b0d` passed 21 checks
with an actual PowerShell shell and child (PID 42932), including a report while
disconnected, UI termination and replacement with the same build. The existing
application suite passed 109 checks and the hint fixture passed 64. The temporary
directory check initially failed on the herd log: release extensions before
asking the host to remove their directory. The worker fixture now uses shared
reads; its earlier `Add-Content` failed during a concurrent check. A stable
per-terminal integration endpoint relays UI control to the current window;
reporting and polling survive detachment. Control is not re-enabled by reconnecting
when disabled in settings. `--new-window` uses the running UI's native tear-off
path and therefore shares its process, session and tab list.

### Gate 4 — replacement and movement

`tools/Invoke-LiveSessionTests.ps1` run `live-6fefc8849042446abd387a0e38e6f6cb`
passed 29 checks, including terminal input after a live project move, individual
return, and merge. Worker PID 19928 survived all three. The two binaries are
**test builds** of the same protocol implementation with two product versions
(`0.8.0` and `0.9.0-live-test.2`), not a claim that a published pre-host process can
hand over its handles. An additional 132 application checks (profiles, labels,
quick navigation, aliases) and 665 .NET tests passed. Review kept foreground
grant and routing separate from target selection, and project identity uses the
repository path or directory rather than possibly duplicated project names.

### Gate 5 — lifecycle review

Review found that sending all journals at once could fill a shared UI queue.
Reattachment now streams them serially, with timeout progress per tab. Eviction
retains important private modes including alternate screen and paste. Inherited
environments come from the launching UI. A disconnected host continues observing
processes, stream signals and integration reports. The close question offers a
non-destructive disconnect first. The old unconditional handoff server was removed;
the incoming host probes its legacy name before allocating `main`.

The Release .NET suite passed 666 tests. Live run `live-3e84cb550a064d74af727294f98ac245`
passed all 29 checks. The private-desktop resilience, two-process sign-out, environment
and triage runs passed. The sign-out harness stops its own host as well as its UI to
exercise actual cold recovery rather than accidentally testing live reconnect.

### Final review and reproduction

The final Release suite passed 669 tests with warnings as errors. The host tests
also exercise a candidate that drops its connection *after* receiving history but
before committing. A local tool package, `0.9.0-live-test.3`, resolved with DNX's
`--source` option and returned the expected executable path and protocol 1 host
version (`version` and `--instances`). This is a local test package, not a release.

The private-desktop test `live-9155c021745a443f86a78ee562cc47a7` passed all 35
checks, including launching beside an actual pre-host binary, a child asking a
question with no UI, and a reply addressed to the original request ID after
reconnect, UI crash, UI replacement, two moves and a merge. The worker PID
was 34188. This uses a deterministic local PowerShell integration fixture, not
a paid model or a claim of testing every harness. Output: `checks.log` in the
run-specific folder under `artifacts/selftest/live-instances/`.

```powershell
dotnet test OverShell.slnx -c Release -p:Platform=x64 -warnaserror
dotnet publish src\OverShell.App\OverShell.App.csproj -c Release -p:Platform=x64 -p:Version=0.9.0-live-test.3 -o artifacts\live-package
tools\Invoke-LiveSessionTests.ps1 -Exe artifacts\bin\OverShell.App\release_win-x64\OverShell.exe -UpgradeExe artifacts\live-package\OverShell.exe
```

Pass `-LegacyExe <pre-host OverShell.exe>` for the three additional coexistence
checks. Use separate build roots or publish directories for binaries that will be
running concurrently. A running host owns its files until its last session ends.
For actual use, see [the guide](GUIDE.md#live-instances-and-upgrades).
