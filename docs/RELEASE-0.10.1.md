# OverShell 0.10.1 — Clearer live upgrade diagnostics

If Main is running in OverShell 0.8.0 or earlier, `--upgrade --instance main`
now explains why a live upgrade is unavailable, even when no session host
is running. `--instances` also identifies a legacy Main in the default pool.
For a missing named host, the upgrade error shows which pool was queried
and how to list its workspaces.

Live upgrades require a workspace started on a compatible session host,
introduced in 0.9.0. To keep older terminals and jobs running, leave their
window open and start a separate workspace:

```powershell
dnx OverShell@0.10.1 -- --new-instance
```

When finished with the old processes, choose **Save session now** in the old
window and close it normally. `dnx OverShell@0.10.1 -- --instance main` then
opens Main with normal session restore. Restored shells are new processes.

See [live sessions and upgrades](GUIDE.md#live-instances-and-upgrades) for
the distinction between launching, reconnecting and replacing a window.
