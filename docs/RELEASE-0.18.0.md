# OverShell 0.18.0 · Run once, collect later

Run a command in another terminal and retrieve its result even if the wait times
out. See which client sent input, open a folder from Explorer, and pick your
OpenSSH hosts alongside other Windows Terminal profiles.

## Try it from PowerShell

Give a second PowerShell terminal the alias `build`. From your original prompt:

```powershell
overshell tabs
overshell wait alias:build --prompt
$job = overshell run alias:build --timeout 30 -- 'dotnet test' | ConvertFrom-Json
if ($job.submitted -and !$job.completed) {
    $job = overshell wait $job.tab --run $job.runId | ConvertFrom-Json
}
$job
```

Review external input in the target terminal. `capture` reads the viewport,
`send` requests interactive input and `events --follow` streams JSON events.
For MCP, pass the original `tab` and `runId` to `overshell_wait` from the same
connection and conversation. [Command reference and limits](https://moaidhathot.github.io/OverShell/manual/guide/#terminal-automation).

## See client input

In the palette choose **AI and client activity…**. Search recent requests by
client, terminal or input. This window keeps up to 150 previews in memory.
**Clear** forgets them. Turn collection off with `endpoint.recordActivity: false`.

![Reviewing client input](https://raw.githubusercontent.com/MoaidHathot/OverShell/v0.18.0/docs/images/client-activity.png)

## Windows shortcuts

* `overshell explorer register` adds **Open in OverShell** to the per-user
  Explorer menu. Check `explorer status` or remove with `explorer unregister`.
* `overshell --open-directory "C:\Work"` opens the default profile in an existing folder.
* **Ctrl+Shift+N** now includes explicit aliases from the Windows OpenSSH config.

## Install or upgrade

Choose the x64 or Arm64 ZIP, or install the .NET tool with
`dotnet tool install -g OverShell --version 0.18.0`. Replace a running window
from a separate prompt with:

```powershell
dotnet dnx OverShell@0.18.0 -- --upgrade --instance main
dotnet dnx OverShell@0.18.0 -- --instances
```

The UI upgrade keeps existing processes and conversations. New API routes called
through an inherited endpoint need a current host. Use `--instance main` to reach
the window directly, or [review a host restart](https://moaidhathot.github.io/OverShell/multiplex/)
when ready to restart processes.
