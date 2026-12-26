# Automate a terminal

Run a command in a second PowerShell tab, carry on working in the first, and
collect the result by ID. This walkthrough uses OverShell 0.18 or newer, two
ordinary PowerShell prompts and no agent or project files.

If you've upgraded only the window, an older session host may not forward
result requests. [Target the upgraded workspace](#choose-the-workspace) directly.

## Give the second tab an address

1. Open **two** PowerShell tabs in the same OverShell window. Right-click the
   second tab, choose **Set alias…** and enter `build`. Leave its prompt empty.
2. Return to the **first** tab. Run the examples below from there. A terminal
   running the CLI is busy, so it can't be its own target for `run`.
3. If you're using the ZIP, replace `overshell` with the path to your copy,
   for example `& 'C:\Tools\OverShell\OverShell.exe'`. For the global tool,
   `overshell version` shows which executable is on PATH.

```powershell
(overshell tabs | ConvertFrom-Json).tabs |
    Format-Table id, alias, label, state, promptReady

overshell wait alias:build --prompt --timeout 10
```

Look for `build` in the alias column and `promptReady: true` in the wait
response. The state of an ordinary shell may be `Unknown` even at a ready
prompt. If readiness stays false, clear unfinished input in the second tab and
press Enter at its empty prompt. Check **Ctrl+Shift+E → shell** for integration
details. [How prompt marks work](GUIDE.md#shell-commands).

## Run once and collect the result

Paste this single line into the first tab. In the review window, confirm the
destination and select **Allow once**. The clock includes time spent reviewing.

```powershell
$job = overshell run alias:build --timeout 15 -- 'Start-Sleep 20; Write-Output (6 * 7)' | ConvertFrom-Json
```

If you approve within 15 seconds, the first wait ends before the command does.
PowerShell's `$LASTEXITCODE` is **3**: the wait timed out. Inspect `$job`.
Look for `submitted: true`, `completed: false`, the resolved `tab` and a
`runId`. If you have that receipt, collect the result:

```powershell
if ($job.submitted -and !$job.completed) {
    $result = overshell wait $job.tab --run $job.runId --timeout 60 | ConvertFrom-Json
    $result | Format-List
}
```

Expect `completed: true`, `exitCode: 0` and `output: 42`. To retrieve the same
result again, repeat **only the wait**. A command you run later in `build` has
its own output. Use `--timeout 0` on `wait` for an immediate check.

| Response | Next step |
|---|---|
| `completed: true` | Read `exitCode`, `durationMs` and `output`. A nonzero exit is still a verified result. |
| `submitted: true`, `completed: false` | Wait again with the same `tab` and `runId`. |
| Declined or cancelled before submission | No input went to the terminal. Check the destination and the proposed text. |
| No receipt, interrupted tracking or an unverifiable result | Visit the tab and inspect the original job before considering another run. |

The window verifies the marked command and exit code against the renderer.
Output is the retained rendered text, including soft-wrapped lines. Typing in
the destination can interrupt tracking even though the job keeps running.
The window tracks up to 64 active runs for up to 24 hours. Completed results
expire after 30 minutes or sooner under the shared cap of 64 results and
4,194,304 UTF-16 code units. Closing the tab, transferring it to another
workspace, replacing the UI or turning off control can make a receipt
unavailable. A live shell can outlast the UI that issued a receipt.

## Watch without reading the screen

```powershell
$batch = overshell events | ConvertFrom-Json
$batch.events | Where-Object kind -eq 'command.finished' |
    Format-Table id, tab, exitCode, durationMs
overshell events --after $batch.cursor --follow
```

Run `Get-Date` in the second tab. Watch for `command.finished` in the first.
Use Ctrl+C to stop following. `events` returns a JSON batch; `--follow` prints
one JSON object per line. Events cover tab lifecycle, state, client actions
and command outcomes. They omit input text and screen contents.

The window keeps the latest 512 events. `trimmed: true` in a batch or
`history.trimmed` in a stream means earlier events fell out of that history.
Start a fresh subscription after replacing a window. Use `overshell tabs` for
current state. For the text visible now, use `overshell capture alias:build --text`.

## Send interactive input

```powershell
overshell send alias:build --no-enter -- 'Get-Date'
```

After approval, the text appears at the second prompt. Press Enter there to
execute it, or clear the line. `send` normally includes Enter. Use `run` when
you need a verified shell result. Pass the entire command or input as **one
argument after `--`**. Single quotes keep PowerShell variables literal until
they reach the other shell.

## Choose the workspace

Inside an OverShell terminal the CLI follows the tab's window. Outside, it
targets Main. Use `overshell --instances` to check the UI and host versions.
An explicit target goes straight to that window. This is useful after a live
UI upgrade if an older host doesn't forward `/result` or `/v1/events`. Use
the same target on `run` and each `wait`.

```powershell
overshell tabs --instance main
overshell wait alias:build --instance main --prompt --timeout 10
overshell events --host lab --instance work
```

Use `--host` and `--instance` before the `--` delimiter. `TAB` accepts a live
terminal ID, `alias:name` or a unique label. Prefer the returned ID when following
up. A label can change, and an alias ends with the tab.

## Command reference

| CLI | Result | MCP equivalent |
|---|---|---|
| `overshell tabs` | List accessible terminals in this workspace | `overshell_list_tabs` |
| `overshell wait TAB --prompt` | Wait for an empty integrated prompt | `overshell_wait` with `untilPrompt: true` |
| `overshell run TAB -- 'COMMAND'` | Submit one command line, up to 8,192 characters | `overshell_run` |
| `overshell wait TAB --run ID` | Collect that run's result | `overshell_wait` with `runId` |
| `overshell wait TAB --states Blocked,Done,Error` | Wait for a tab state or closure | `overshell_wait` with `states` |
| `overshell capture TAB [--text]` | Read the visible rows | `overshell_read_screen` |
| `overshell send TAB [--no-enter] -- 'TEXT'` | Request interactive input | `overshell_send` |
| `overshell events [--after N] [--follow]` | Read event metadata | CLI or `GET /v1/events` |

`run` and `wait` default to 60 seconds. `--timeout` takes 1–115 seconds for
`run`, 0–115 for `wait` and 0–30 for `events` (positive with `--follow`).
With no condition, `wait` returns for Idle, Done, Blocked, Error, Exited or a
closed tab. Check `closed`, `state` and `promptReady` before sending input.

| CLI exit | Meaning |
|---|---|
| `0` | Request succeeded. Inspect the JSON for the tab state. |
| `1` | Request or connection error. Read `error`. |
| `2` | Usage error. See `overshell help`. |
| `3` | Wait timed out. Use the receipt if one was returned. |
| `4` | The command completed with a nonzero `exitCode`. |

## Review client activity

Press **Ctrl+Shift+P → AI and client activity…**. Search by client, terminal
or input and use ↑/↓ to inspect a request. The client supplies its display
name. The list includes opens, commands, typed input and replies. It keeps 150
entries in this window's memory. Common credential labels hide previews; other
sensitive text may still appear. **Clear** empties the list. Setting
`endpoint.recordActivity` to `false` clears it and stops collection.

![Activity shows the sending client, time, destination and input preview](images/client-activity.png)

`endpoint.confirmInput` controls review of external `run` and `send` requests.
CLI invocations request approval by default. An MCP client can use a terminal
it created until ownership changes or you type there. An MCP receipt belongs
to the original connection and, when supplied, conversation. Ask the same
client to collect it. [Control API](GUIDE.md#the-control-api-and-overshell-mcp)
· [Connect your AI](https://moaidhathot.github.io/OverShell/mcp/)
· [Command blocks and local history](GUIDE.md#shell-commands)
