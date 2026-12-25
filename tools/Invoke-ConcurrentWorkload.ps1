<#
.SYNOPSIS
Run a reproducible, continuous mixed workload against isolated, real OverShell windows.
.DESCRIPTION
Requires PowerShell 7, Node 22+ and Neovim. The small profile uses 8 terminals.
Full uses 50: 10 PowerShell, 10 simulated agents, 5 streams, 5 jobs, 5 editors,
10 idle shells and 5 additional idle slots replaceable by -RealClients 5.
Real OpenCode clients use separate scratch roots and private servers, with no prompts.
Always executes at least one complete randomized deck. Seconds extends the active
period by repeating decks, not by sleeping between idle reconnects.
#>
[CmdletBinding()]
param(
    [string] $Exe = (Join-Path $PSScriptRoot '..\artifacts\bin\OverShell.App\release_win-x64\OverShell.exe'),
    [string] $UpgradeExe,
    [ValidateSet('Small','Full')] [string] $Size = 'Small',
    [ValidateRange(0,5)] [int] $RealClients = 0,
    [ValidateRange(1,604800)] [int] $Seconds = 60,
    [ValidateRange(1,5000)] [int] $BurstRows = 250,
    [int] $Seed = 1984,
    [string] $Output = (Join-Path $PSScriptRoot '..\artifacts\selftest\mixed')
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path -LiteralPath $Exe).Path
if ($UpgradeExe) {
    $UpgradeExe = (Resolve-Path -LiteralPath $UpgradeExe).Path
    if ($UpgradeExe -eq $Exe) { throw 'Rollback needs a different executable path' }
}
$node = (Get-Command node.exe).Source
$editor = (Get-Command nvim.exe).Source
$ps = (Get-Command powershell.exe).Source
if ($RealClients) { $null = Get-Command opencode.exe }
$worker = (Resolve-Path -LiteralPath "$PSScriptRoot\fixtures\host-load.mjs").Path
& "$PSScriptRoot\Invoke-SelfTest.ps1" -LoadDesktopOnly
$tag = 'mixed-' + [guid]::NewGuid().ToString('N')
$root = [IO.Directory]::CreateDirectory((Join-Path $Output $tag)).FullName
$config = [IO.Directory]::CreateDirectory("$root\config").FullName
$state = [IO.Directory]::CreateDirectory("$root\state").FullName
$scratch = [IO.Directory]::CreateDirectory("$env:LOCALAPPDATA\Temp\opencode\$tag").FullName
$project = [IO.Directory]::CreateDirectory("$scratch\project").FullName
$secondary = "$state\instances\id-side"
$random = [Random]::new($Seed)
$counts = if ($Size -eq 'Full') {
    [ordered]@{job=5;agent=10;stream=5;editor=5;ps=10;idle=13-$RealClients;client=$RealClients}
} else { [ordered]@{job=1;agent=2;stream=1;editor=1;ps=1;idle=0;client=$RealClients} }
$total = 2 + ($counts.Values | Measure-Object -Sum).Sum
$settings = @{ protocol=@{register=$false}; session=@{onWindowClose='terminate';confirmCloseWithAgents=$false;restore=$false};
    extensions=@{summon=@{enabled=$false}}; sessionHost=@{memoryMiB=32;historyMiB=2;diskMiB=1;checkpointSeconds=2};
    notifications=@{sinks=@{toast=@{enabled=$false};sound=@{enabled=$false};overlay=@{enabled=$false}}} }
function Write-Settings([bool]$control) {
    $settings.endpoint = @{control=$control;confirmInput=$false}
    [IO.File]::WriteAllText("$config\settings.tmp", ($settings | ConvertTo-Json -Depth 8 -Compress))
    [IO.File]::Move("$config\settings.tmp", "$config\settings.jsonc", $true)
}
Write-Settings $true
[IO.File]::WriteAllText("$root\fixture",$tag)
[IO.File]::WriteAllText("$root\profiles.json",'{"defaultProfile":"Test","profiles":{"list":[{"guid":"302a0b80-f71f-49ed-83d2-057c26d389db","name":"Test","commandline":"cmd.exe /d /q"}]}}')
$variables = @{ OVERSHELL_STATE_DIR=$state; OVERSHELL_CONFIG_DIR=$config; OVERSHELL_WT_SETTINGS="$root\profiles.json";
    OVERSHELL_SELFTEST_INSTANCE=$tag; OVERSHELL_SELFTEST=''; OVERSHELL_TRACE_AGENTS=''; TEMP=$scratch; TMP=$scratch }
$tracked = [Collections.Generic.List[Diagnostics.Process]]::new()
$ids = @{}
$sent = @{}
$clock = [Diagnostics.Stopwatch]::StartNew()
$actions = @{}
$started = Get-Date
function Start-Window([string[]]$options,[string]$image=$Exe) {
    $id = [OverShellSelfTest.Desktop]::Start($tag,$image,[string[]](@('--no-detach') + $options),$variables)
    $p = [Diagnostics.Process]::GetProcessById($id)
    [void]$p.Handle
    $tracked.Add($p)
    return $p
}
function Command([string[]]$options) {
    $p = Start-Window $options
    if (!$p.WaitForExit(15000) -or $p.ExitCode -ne 0) { throw "Controller failed: $options" }
    [void]$tracked.Remove($p)
    $p.Dispose()
}
function Require([scriptblock]$test, $label) {
    $until = $clock.Elapsed.TotalSeconds + 45
    while ($clock.Elapsed.TotalSeconds -lt $until) {
        try { if (& $test) { return } } catch { $reason=$_.Exception.Message }
        Start-Sleep -Milliseconds 120
    }
    throw "Timeout: $label ($reason)"
}
function Endpoint($path) { [IO.File]::ReadAllText("$path\endpoint.json") | ConvertFrom-Json }
function Api($route='', $body=$null, $path=$state, $method='') {
    $ep = Endpoint $path
    if ($ep.url -notmatch '^http://127\.0\.0\.1:\d+$') { throw 'Expected a fixture endpoint' }
    $options = @{ Uri=$ep.url+'/v1/tabs'+$route; Headers=@{Authorization='Bearer '+$ep.token}; NoProxy=$true; TimeoutSec=8 }
    if ($null -ne $body) { $options.Method='Post'; $options.Body=($body | ConvertTo-Json -Depth 8 -Compress); $options.ContentType='application/json' }
    if ($method) { $options.Method=$method }
    Invoke-RestMethod @options
}
function Text($id) { (Api "/$id/screen").rows -join ' ' }
function Pulse($name) {
    # Workers atomically replace the progress file. File.ReadAllText would deny
    # the writer delete-sharing on Windows and intermittently crash the producer.
    $stream = [IO.File]::Open("$root\$name.json",'Open','Read',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    $reader = [IO.StreamReader]::new($stream)
    try { $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
}
function Inventory {
    $info = [Diagnostics.ProcessStartInfo]::new($Exe)
    $info.UseShellExecute=$false
    $info.RedirectStandardOutput=$true
    $info.CreateNoWindow=$true
    $info.ArgumentList.Add('--instances')
    foreach ($entry in $variables.GetEnumerator()) { $info.Environment[$entry.Key]=$entry.Value }
    $p = [Diagnostics.Process]::Start($info)
    try { $p.StandardOutput.ReadToEnd() } finally { $p.Dispose() }
}
function Identities {
    $lines = [regex]::Matches((Inventory),'(?m)^  ([0-9a-f]+)  PID (\d+)  ')
    if ($lines.Count -ne $total) { throw "Expected $total live terminals, found $($lines.Count)" }
    return ($lines | ForEach-Object { $_.Value } | Sort-Object) -join ','
}
function New-Client($path) {
    # Do not start, stop or reuse the user's shared OpenCode server.
    [void][IO.Directory]::CreateDirectory("$path\config\opencode")
    [IO.File]::WriteAllText("$path\config\opencode\opencode.json",'{"$schema":"https://opencode.ai/config.json","update":"disable","warming":false}')
    [IO.File]::WriteAllText("$path\client.ps1", @'
Get-ChildItem Env:OPENCODE_* | Remove-Item
$env:XDG_CONFIG_HOME = "$PSScriptRoot\config"
$env:XDG_DATA_HOME = "$PSScriptRoot\data"
$env:XDG_STATE_HOME = "$PSScriptRoot\state"
$env:XDG_CACHE_HOME = "$PSScriptRoot\cache"
$env:OPENCODE_DB = "$PSScriptRoot\fixture.sqlite"
& opencode.exe --standalone (Get-Location).Path
'@)
}
function Add-Fixture($role,$n) {
    $name = "$role$n"
    $folder = if ($role -eq 'agent' -and $n -le 2) { $project } else { [IO.Directory]::CreateDirectory("$scratch\$name").FullName }
    $request = @{label=$name;cwd=$folder;group=$role}
    switch ($role) {
        { $_ -in @('job','stream','agent') } { $request.process=@{executable=$node; arguments=@($worker,$role,$name,$root,[string]$random.Next(),[string]$BurstRows)} }
        'editor' { $request.process=@{executable=$editor;arguments=@('--clean','-n','-i','NONE','-c',"call setline(1, '$name-ready')")} }
        'ps' { $request.process=@{executable=$ps;arguments=@('-NoProfile','-NoLogo')} }
        'client' {
            New-Client $folder
            $request.cwd = [IO.Directory]::CreateDirectory("$root\$name-project").FullName
            $request.process=@{executable=$ps;arguments=@('-NoProfile','-ExecutionPolicy','Bypass','-File',"$folder\client.ps1")}
        }
    }
    $ids[$name] = (Api '' $request).id
}
function Respond {
    foreach ($path in @($state,$secondary)) {
        $tabs = (Api '' $null $path).tabs
        foreach ($tab in $tabs) {
            # Only respond to this run's synthetic agents, never an interactive client.
            if ($tab.label -notmatch '^agent\d+$' -or $ids[$tab.label] -ne $tab.id -or $tab.replyChannel -ne 'Integration') { continue }
            $rid = $tab.request.id
            if (!$rid -or !$rid.StartsWith("fixture-$($tab.id)-") -or $sent[$tab.id] -eq $rid) { continue }
            $body = if ($tab.request.kind -eq 'question') { @{text=$rid} } else { @{answer='deny'} }
            [void](Api "/$($tab.id)/reply" $body $path)
            $sent[$tab.id]=$rid
        }
    }
}
function Live-Set {
    $set = @((Api).tabs) + @((Api '' $null $secondary).tabs)
    $set.Count -eq $total -and !($set | Where-Object { !$_.isRunning })
}
function Sample($phase,$latency) {
    $owner.Refresh()
    $main.Refresh()
    $probe = [Diagnostics.Stopwatch]::StartNew()
    $null = Api
    $ms = $probe.ElapsedMilliseconds
    $stats = foreach ($name in $ids.Keys.Where({ $_ -match '^(job|agent|stream)\d+$' })) {
        $data = Pulse $name
        if ($data.error -or $data.tab -ne $ids[$name]) { throw "Worker $name failed: $($data.error)" }
        $data
    }
    $item = [pscustomobject]@{ phase=$phase; time=[Math]::Round($clock.Elapsed.TotalSeconds,2); actionMs=$latency; controlMs=$ms;
        hostMiB=[Math]::Round($owner.PrivateMemorySize64/1MB,2); hostHandles=$owner.HandleCount; cpuSeconds=$owner.TotalProcessorTime.TotalSeconds;
        uiMiB=[Math]::Round($main.WorkingSet64/1MB,2); lines=($stats.lines | Measure-Object -Sum).Sum;
        replies=($stats.replies | Measure-Object -Sum).Sum; transfers=($stats.transfers | Measure-Object -Sum).Sum }
    $item | Export-Csv -Append -NoTypeInformation -LiteralPath "$root\samples.csv"
    return $item
}
function Stop-Window($process) {
    if (!$process.HasExited) {
        [void][OverShellSelfTest.Desktop]::CloseWindows($tag,$process.Id,[string[]]@())
        if (!$process.WaitForExit(10000)) { $process.Kill(); [void]$process.WaitForExit(5000) }
    }
}
$desktop = [OverShellSelfTest.Desktop]::Create($tag)
Write-Host "Evidence: $root ($total terminals, seed $Seed)"
try {
    $main = Start-Window @()
    Require { (Api).tabs[0].isRunning } 'main workspace'
    $hostPid = [int]([regex]::Match((Inventory),'\(PID (\d+), protocol').Groups[1].Value)
    $owner = [Diagnostics.Process]::GetProcessById($hostPid)
    if ($owner.Id -lt 1 -or $owner.Path -ne $Exe -or $owner.StartTime -lt $started) { throw 'Host does not belong to this run' }
    $side = Start-Window @('--instance','side')
    Require { (Api '' $null $secondary).tabs[0].isRunning } 'second workspace'
    foreach ($role in $counts.Keys) { for ($i=1; $i -le $counts[$role]; $i++) { Add-Fixture $role $i } }
    Require { Live-Set } 'all terminal processes started'
    Require { (Text $ids.editor1).Contains('editor1-ready') } 'interactive screen'
    if ($RealClients) {
        Require { @((Api).tabs | Where-Object { $_.label -like 'client*' -and $_.harness -eq 'opencode' }).Count -eq $RealClients } 'real clients detected'
    }
    Require { Respond; (Pulse 'agent1').replies -gt 0 } 'first synthetic request roundtrip'
    $identity = Identities
    Set-Content -LiteralPath "$root\pids.txt" -Value $identity
    $first = Sample 'ready' 0
    $active = [Diagnostics.Stopwatch]::StartNew()
    $deck = @('resize','churn','reload','paste','editor','move','detach','crash','powershell')
    if ($UpgradeExe) { $deck += 'replace' }
    $round = 0
    do {
        $round++
        foreach ($phase in ($deck | Sort-Object { $random.Next() })) {
            $watch = [Diagnostics.Stopwatch]::StartNew()
            Respond
            switch ($phase) {
                'churn' {
                    $added = 1..$random.Next(1,5) | ForEach-Object { (Api '' @{label="ephemeral-$_";scratch=$true}).id }
                    foreach ($id in $added) { [void](Api "/$id" $null $state 'Delete') }
                }
                'resize' {
                    if (![OverShellSelfTest.Desktop]::Resize($tag,$main.Id,$random.Next(840,1250),$random.Next(520,850))) { throw 'Window resize failed' }
                }
                'reload' {
                    Write-Settings $false
                    Require { !(Test-Path "$state\endpoint.json") -and !(Test-Path "$secondary\endpoint.json") } 'control disabled in both windows'
                    Write-Settings $true
                }
                'paste' {
                    $previous = (Pulse 'job1').transfers
                    [void](Api "/$($ids.job1)/input" @{text=(('Z' * 70000)+'!');enter=$false})
                    Require { (Pulse 'job1').transfers -gt $previous -or (Pulse 'job1').error } '70,000 characters via the paste path'
                }
                'editor' {
                    $marker="editor-verified-$round"
                    [void](Api "/$($ids.editor1)/input" @{text=":call setline(1, '$marker')"; enter=$true})
                    Require { (Text $ids.editor1).Contains($marker) } 'interactive editor updated'
                }
                'powershell' {
                    [void](Api "/$($ids.ps1)/input" @{text="'probe-' + '$round-ok'"; enter=$true})
                    Require { (Text $ids.ps1).Contains("probe-$round-ok") } 'interactive PowerShell input'
                }
                'move' {
                    Command @('--instance','main','--move-project',$ids.agent1,'--to','side')
                    Require { (Api '' $null $secondary).tabs.Count -eq 3 -and (Api).tabs.Count -eq $total - 3 } 'project moved together'
                    Respond
                    Command @('--instance','side','--move-project',$ids.agent1,'--to','main')
                    Require { (Api).tabs.Count -eq $total - 1 -and (Api '' $null $secondary).tabs.Count -eq 1 } 'project returned'
                }
                'replace' {
                    $next = Start-Window @('--upgrade','--instance','main') $UpgradeExe
                    Require { $main.HasExited -and (Endpoint $state).pid -eq $next.Id -and (Live-Set) } 'upgrade'
                    Command @('--rollback','main')
                    Require { $next.HasExited -and (Endpoint $state).pid -ne $next.Id -and (Live-Set) } 'rollback'
                    $main = [Diagnostics.Process]::GetProcessById((Endpoint $state).pid)
                    $tracked.Add($main)
                    if ($main.Path -ne $Exe) { throw 'Rollback did not use original binary' }
                }
                { $_ -in @('detach','crash') } {
                    if ($phase -eq 'crash') { $main.Kill() } else { Command @('--disconnect','--instance','main') }
                    if (!$main.WaitForExit(15000)) { throw 'Window did not exit' }
                    $before = Pulse 'stream1'
                    Require { (Pulse 'stream1').lines -gt $before.lines + $BurstRows } 'output while disconnected'
                    $main = Start-Window @('--attach','main')
                }
            }
            Require { (Endpoint $state).pid -eq $main.Id -and (Live-Set) } "healthy after $phase"
            $duration = $watch.ElapsedMilliseconds
            if ((Identities) -ne $identity) { throw "Terminal identity changed during $phase" }
            Respond
            $last = Sample $phase $duration
            $actions[$phase]++
            Write-Host "Round $round $phase ${duration}ms - $($last.lines) lines - $($last.replies) replies"
            foreach ($p in $tracked.ToArray()) { if ($p.HasExited) { [void]$tracked.Remove($p); $p.Dispose() } }
        }
    } while ($active.Elapsed.TotalSeconds -lt $Seconds)
    foreach ($name in $ids.Keys.Where({ $_ -like 'agent*' })) {
        Require { Respond; (Pulse $name).replies -ge 2 } "question and permission in $name"
    }
    $last = Sample 'finished' 0
    if ($last.lines -le $first.lines -or $last.transfers -ne $round) { throw 'Insufficient workload or missing transfers' }
    $result = [ordered]@{ seed=$Seed; mix=$counts; terminals=$total; activeSeconds=$active.Elapsed.TotalSeconds; rounds=$round;
        actions=$actions; first=$first; last=$last; identitiesPreserved=$true }
    $result | ConvertTo-Json -Depth 5 | Tee-Object -FilePath "$root\result.json"
} finally {
    [IO.File]::WriteAllText("$root\stop",'')
    foreach ($path in @($state,$secondary)) {
        try { [void][OverShellSelfTest.Desktop]::CloseWindows($tag,(Endpoint $path).pid,[string[]]@()) } catch { }
    }
    foreach ($p in $tracked) { Stop-Window $p; $p.Dispose() }
    if ($owner -and !$owner.HasExited -and $owner.Path -eq $Exe -and $owner.StartTime -ge $started -and !$owner.WaitForExit(6000)) {
        $owner.Kill(); [void]$owner.WaitForExit(5000)
    }
    [OverShellSelfTest.Desktop]::Close($desktop)
}
