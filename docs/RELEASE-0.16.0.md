# OverShell 0.16.0 · Know when to come back

See which job needs your answer, tell a failed build from a successful one,
and check what a program wants to run after a restart. OverShell now understands
the open Program Status and Program Resume protocols.

## Start at a PowerShell prompt

Run `Start-Sleep 6; cmd /c exit 17`, then switch tabs. The first tab reports
a failure. Visit it to clear the mark. Short failures count too; successful
commands keep the five-second threshold. Programs can send ordinary desktop
notifications without being classified as agents.

Tools that speak **OSC 7501** can report progress or ask for permission, a
decision or sign-in. A waiting worker can surface even when its parent is idle.
Use **Ctrl+Shift+E** to see the source. Answer in the terminal. Try the
[PowerShell example](https://moaidhathot.github.io/OverShell/manual/guide/#live-program-status).

![A program requesting approval beside PowerShell](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.16.0/docs/images/program-status.png)

## Protect running work

**Ctrl+Shift+W** and the close button ask before interrupting a busy terminal
or discarding an unseen result. **Keep open** has focus. Set
`session.confirmCloseBusyTabs` to `false` to skip the check.

After a cold restart, **OSC 7577** lets a local program suggest how to reopen.
Check the executable, folder and arguments. Choose **Run once** or **Start fresh**.
The default is Start fresh. The proposal is protected for your Windows user
and consumed once. Turn this off with `session.programResume: false`.

![Review a program's executable, directory and arguments](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.16.0/docs/images/program-review.png)

## Also fixed

* A long OSC clipboard write split between reads no longer rings a false bell.
  Split notifications retain their text.
* Profiles requiring administrator rights are skipped with an explanation.
* The first Windows PowerShell prompt on Arm64 avoids a slow module search.
* Explain identifies live, replayed and host-restored progress.

## Upgrade

Install `dotnet tool install -g OverShell --version 0.16.0` or choose the x64 or
Arm64 ZIP. To replace a live window from a separate PowerShell prompt:

```powershell
dotnet dnx OverShell@0.16.0 -- --upgrade --instance main
dotnet dnx OverShell@0.16.0 -- --instances
```

This preserves the host and existing processes. A 0.16 host and **new tabs**
enable program resume. The new host also handles status probes and reconnects.
Try `dotnet dnx OverShell@0.16.0 -- --host trial --instance demo` for a separate
pool. [Review a host restart](https://moaidhathot.github.io/OverShell/multiplex/)
when ready to start new processes.
