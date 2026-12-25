#Requires -Version 7.6
# Two independent cold starts for each decision. Never uses the input desktop,
# the user's profiles, state, agents, clipboard, endpoints or live host pool.
param([string]$Exe = "$PSScriptRoot/../artifacts/bin/OverShell.App/debug_win-x64/OverShell.exe",
      [ValidateSet('clear','exit','Skip','Resume')][string[]]$Cases = @('clear','exit','Skip','Resume'))
$ErrorActionPreference = 'Stop'
if ([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run the fixture as a standard user.' }
$Exe = (Resolve-Path $Exe).Path
$python = (Get-Command python.exe -CommandType Application | Select-Object -First 1).Source
$offer = (Resolve-Path "$PSScriptRoot/../tests/program-resume.py").Path
$probe = (Resolve-Path "$PSScriptRoot/../tests/ReviewProgramFixture.ps1").Path
& "$PSScriptRoot/Invoke-SelfTest.ps1" -LoadDesktopOnly
$tag = 'resume-' + [guid]::NewGuid().ToString('N')
$out = [IO.Directory]::CreateDirectory("$PSScriptRoot/../artifacts/selftest/programs/$tag").FullName
$desktop = [OverShellSelfTest.Desktop]::Create($tag)
$processes = [Collections.Generic.List[Diagnostics.Process]]::new()
function Await([scriptblock]$condition, [string]$label) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $condition) { Write-Host "PASS  $label"; return }
        Start-Sleep -Milliseconds 100
    } while ($clock.Elapsed.TotalSeconds -lt 22)
    throw "Timed out: $label ($out)"
}
function Launch([string]$command) {
    $profile = @{name='Resume fixture';commandline=$command;startingDirectory=$folder}
    [IO.File]::WriteAllText($vars.OVERSHELL_WT_SETTINGS,(@{defaultProfile=$profile.name;profiles=@{list=@($profile)}} | ConvertTo-Json -Depth 6))
    $child = [OverShellSelfTest.Desktop]::Start($tag,$Exe,[string[]]@('--no-detach'),$vars)
    $p = [Diagnostics.Process]::GetProcessById($child)
    $processes.Add($p)
    $p
}
function Stop-Fixture([Diagnostics.Process]$p) {
    if (!$p.HasExited) {
        # The first snapshot can be written in the constructor, before Show().
        Await { [OverShellSelfTest.Desktop]::Windows($tag,$p.Id) -match 'OverShell' } 'fixture window visible'
        $sent = [OverShellSelfTest.Desktop]::CloseWindows($tag,$p.Id,[string[]]@())
        if (!$p.WaitForExit(10000)) { throw "Test window did not close (sent $sent): $([OverShellSelfTest.Desktop]::Windows($tag,$p.Id))" }
    }
    $hostProcess = Get-CimInstance Win32_Process -Filter "Name='OverShell.exe' AND ParentProcessId=$($p.Id)" | Where-Object { $_.ExecutablePath -eq $Exe -and $_.CommandLine -match '--session-host' }
    foreach ($item in $hostProcess) {
        $worker = Get-Process -Id $item.ProcessId -ErrorAction SilentlyContinue
        if ($worker -and !$worker.WaitForExit(8000)) { throw 'Test host did not stop' }
    }
}
function Snapshot { if (Test-Path $snapshot) { (Get-Content $snapshot -Raw | ConvertFrom-Json).tabs[0] } }
try {
    foreach ($decision in $Cases) {
        $folder = [IO.Directory]::CreateDirectory("$out/$decision").FullName
        $vars = @{OVERSHELL_SELFTEST_INSTANCE=[guid]::NewGuid().ToString('N');OVERSHELL_CONFIG_DIR=$folder;OVERSHELL_STATE_DIR="$folder/state";OVERSHELL_WT_SETTINGS="$folder/profiles.json";TEMP=$folder;TMP=$folder;OVERSHELL_TEST_PYTHON=$python;OVERSHELL_TEST_FOLDER=$folder}
        $snapshot = "$folder/state/session.json"
        [IO.File]::WriteAllText("$folder/settings.jsonc", '{"protocol":{"register":false},"session":{"onWindowClose":"terminate","confirmCloseWithAgents":false},"extensions":{"summon":{"enabled":false}}}')
        $launch = '"' + $python + '" -B "' + $offer + '" ' + $decision
        if ($decision -eq 'exit') { $launch = 'cmd.exe /d /k "' + $launch + '"' }
        $first = Launch $launch
        Await { (Snapshot).programTicket } "$decision : registered a protected proposal"
        $old = Snapshot
        if ((Get-Content $snapshot -Raw).Contains('one space')) { throw 'The argument list leaked into the session' }
        if ($decision -in 'clear','exit') {
            [IO.File]::WriteAllText("$folder/$decision-now",'')
            Await { (Snapshot).id -eq $old.id -and !(Snapshot).programTicket } "$decision : proposal removed"
            Stop-Fixture $first
            continue
        }
        Stop-Fixture $first
        $second = Launch 'cmd.exe /d /q'
        Await { [OverShellSelfTest.Desktop]::Windows($tag,$second.Id) -match '\|Resume a program' } "$decision : review before launching"
        if (Test-Path "$folder/resumed.json") { throw 'Ran before review' }
        $hwnd = [long](([OverShellSelfTest.Desktop]::Windows($tag,$second.Id) -match '\|Resume a program')[0].Split('|')[0])
        $args = [string[]]@('-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',$probe,[string]$hwnd,[string]$second.Id,$decision)
        $reader = [Diagnostics.Process]::GetProcessById([OverShellSelfTest.Desktop]::Start($tag,"$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe",$args,$vars))
        # Desktop.Start closes its process handle. Retain ours through exit
        # so GetExitCodeProcess still has a live kernel object to query.
        $null = $reader.SafeHandle
        if (!$reader.WaitForExit(18000)) { $reader.Kill(); throw "Review helper timed out: $folder" }
        if (Test-Path "$folder/review.log") { Get-Content "$folder/review.log" }
        if ($reader.ExitCode -ne 0) { throw "Could not verify the test program review (exit $($reader.ExitCode), $folder)" }
        $reader.Dispose()
        Await { (Snapshot).id -and (Snapshot).id -ne $old.id } "$decision : new process in restored pane"
        if ($decision -eq 'Resume') { Await { Test-Path "$folder/resumed.json" } 'exact argv, empty argument and literal environment references survived' }
        elseif (Test-Path "$folder/resumed.json") { throw 'Ran after decline' }
        if (Test-Path "$folder/state/program-resume/$($old.programTicket).bin") { throw 'Proposal was not consumed' }
        Stop-Fixture $second
    }
    Write-Output "Evidence: $out"
} finally {
    foreach ($p in $processes) {
        if (!$p.HasExited) {
            $workers = Get-CimInstance Win32_Process -Filter "Name='OverShell.exe' AND ParentProcessId=$($p.Id)" | Where-Object { $_.ExecutablePath -eq $Exe -and $_.CommandLine -match '--session-host' }
            $p.Kill()
            foreach ($item in $workers) { Stop-Process -Id $item.ProcessId -ErrorAction SilentlyContinue }
        }
        $p.Dispose()
    }
    [OverShellSelfTest.Desktop]::Close($desktop)
}
