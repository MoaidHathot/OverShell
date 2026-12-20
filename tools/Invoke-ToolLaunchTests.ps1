<#
.SYNOPSIS
Runs the packaged tool through DNX on a private desktop, with redirected output.
.EXAMPLE
tools\Invoke-ToolLaunchTests.ps1 -Source artifacts\latency-feed -Version 0.9.0-latency.2
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Source,
    [Parameter(Mandatory)] [string] $Version,
    [string] $Output = (Join-Path $PSScriptRoot '..\artifacts\selftest\tool-launch')
)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\Invoke-SelfTest.ps1" -LoadDesktopOnly
$tag = 'launch-' + [guid]::NewGuid().ToString('N')
$root = [IO.Directory]::CreateDirectory((Join-Path $Output $tag)).FullName
$config = [IO.Directory]::CreateDirectory("$root\config").FullName
$state = [IO.Directory]::CreateDirectory("$root\state").FullName
$packages = "$root\.nuget\packages"
$fixture = "$root\profiles.json"
[IO.File]::WriteAllText($fixture, '{"defaultProfile":"QA","profiles":{"list":[{"guid":"302a0b80-f71f-49ed-83d2-057c26d389db","name":"QA","commandline":"cmd.exe /d /q"}]}}')
function Set-LaunchPolicy($policy, $preferred = $null) {
    $settings = @{ protocol=@{register=$false}; session=@{onWindowClose='terminate'}; extensions=@{summon=@{enabled=$false}} }
    if ($policy) { $settings.instances = @{onLaunch=$policy;defaultInstance=$preferred} }
    [IO.File]::WriteAllText("$config\settings.jsonc", ($settings | ConvertTo-Json -Depth 6 -Compress))
}
Set-LaunchPolicy 'ask'
$envBlock = @{
    OVERSHELL_CONFIG_DIR=$config; OVERSHELL_STATE_DIR=$state; OVERSHELL_WT_SETTINGS=$fixture
    OVERSHELL_SELFTEST_INSTANCE=$tag; OVERSHELL_SELFTEST=''; OVERSHELL_TRACE_AGENTS='1'
    TEMP=$root; TMP=$root; NUGET_PACKAGES=$packages; DOTNET_NOLOGO='1'
}
$feed = (Resolve-Path -LiteralPath $Source).Path
if (!(Test-Path -LiteralPath "$feed\OverShell.$Version.nupkg")) { throw "Package $Version missing from $feed" }
$capture = "$root\capture.ps1"
# Running the capture process on the test desktop keeps all its DNX children
# there. Require EOF on both pipes while the window and host are still alive.
[IO.File]::WriteAllText($capture, @'
$ErrorActionPreference = 'Stop'
$call = Get-Content "$PSScriptRoot\call.json" -Raw | ConvertFrom-Json
$start = [Diagnostics.ProcessStartInfo]::new($call.launcher)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
foreach ($arg in $call.arguments) { $start.ArgumentList.Add($arg) }
$p = [Diagnostics.Process]::Start($start)
$stdout = $p.StandardOutput.ReadToEndAsync()
$stderr = $p.StandardError.ReadToEndAsync()
try {
    if (!$p.WaitForExit(70000)) { throw 'Launcher did not return' }
    if (!$stdout.Wait(4000) -or !$stderr.Wait(4000)) { throw 'A detached child retained an output handle' }
    @{code=$p.ExitCode; stdout=$stdout.Result; stderr=$stderr.Result} | ConvertTo-Json | Set-Content "$PSScriptRoot\result.json"
} catch { $_.Exception.Message | Set-Content "$PSScriptRoot\failure.txt"; exit 1 }
finally { $p.Dispose() }
'@)
function Check($condition, $label) {
    if (!$condition) { throw "FAIL: $label ($($script:last))" }
    [IO.File]::AppendAllText("$root\checks.log", "PASS: $label`n")
    Write-Host "PASS: $label"
}
function Launch([string[]]$Options, [switch]$Batch, [scriptblock]$DuringStartup) {
    $launcher = if ($Batch) { (Get-Command dnx.cmd).Source } else { (Get-Command dotnet.exe).Source }
    $arguments = @("OverShell@$Version",'--source',$feed,'--') + $Options
    if (!$Batch) { $arguments = @('dnx') + $arguments }
    @{launcher=$launcher; arguments=$arguments} | ConvertTo-Json | Set-Content "$root\call.json"
    Remove-Item "$root\result.json" -ErrorAction SilentlyContinue
    $child = [OverShellSelfTest.Desktop]::Start($tag, (Get-Command pwsh.exe).Source, @('-NoProfile','-NonInteractive','-File',$capture), $envBlock)
    $process = [Diagnostics.Process]::GetProcessById($child)
    if ($DuringStartup) { & $DuringStartup $process }
    if (!$process.WaitForExit(80000)) { throw 'Capture process did not finish' }
    if (Test-Path "$root\failure.txt") { throw (Get-Content "$root\failure.txt" -Raw) }
    $script:last = Get-Content "$root\result.json" -Raw | ConvertFrom-Json
    return $script:last
}
function Endpoint { Get-Content "$state\endpoint.json" -Raw | ConvertFrom-Json }
function Tabs {
    $e = Endpoint
    (Invoke-RestMethod -Uri "$($e.url)/v1/tabs" -Headers @{Authorization='Bearer '+$e.token} -TimeoutSec 5 -NoProxy).tabs
}
function Children {
    Get-CimInstance Win32_Process -Filter "name='OverShell.exe'" | Where-Object {
        $_.ExecutablePath -and $_.ExecutablePath.StartsWith("$packages\overshell\", [StringComparison]::OrdinalIgnoreCase)
    }
}
$desktop = [OverShellSelfTest.Desktop]::Create($tag)
Write-Host "Evidence: $root"
try {
    $r = Launch @('--attach','missing')
    Check ($r.code -eq 2 -and $r.stdout -match 'OverShell: No running host') 'dotnet dnx reports a missing host and returns exit 2'
    $r = Launch @('--attach','missing') -Batch
    Check ($r.stdout -match 'OverShell: No running host') "dnx.cmd displays the diagnostic (SDK wrapper exit $($r.code))"
    Check (!(Children)) 'failed attach allocated no session host'
    $r = Launch @() -DuringStartup {
        param($launcher)
        $watch = [Diagnostics.Stopwatch]::StartNew()
        while (!$launcher.HasExited -and $watch.Elapsed.TotalSeconds -lt 18) {
            foreach ($child in Children) {
                if ([OverShellSelfTest.Desktop]::Windows($tag,$child.ProcessId) -match 'Open workspace') {
                    [void][OverShellSelfTest.Desktop]::CloseWindows($tag,$child.ProcessId,@())
                    return
                }
            }
            Start-Sleep -Milliseconds 100
        }
        throw 'The DNX startup picker was not shown'
    }
    Check ($r.code -eq 0 -and !(Children)) 'cancelling the DNX picker returns without creating a host'
    Set-LaunchPolicy $null
    $r = Launch @()
    $first = (Endpoint).pid
    Check ($r.code -eq 0 -and [OverShellSelfTest.Desktop]::Windows($tag,$first).Count -gt 0) 'new window is loaded on the private desktop when DNX returns'
    $tab = (Tabs)[0].id
    $r = Launch @()
    Check ($r.code -eq 0 -and (Endpoint).pid -eq $first) 'a second plain DNX launch focuses Main'
    $originalUi = [Diagnostics.Process]::GetProcessById($first)
    $r = Launch @('--disconnect','--instance','main')
    Check ($r.code -eq 0 -and $originalUi.WaitForExit(12000)) 'Main is hidden and the launcher returns'
    $r = Launch @()
    Check ($r.code -eq 0 -and (Endpoint).pid -ne $first -and (Tabs)[0].id -eq $tab) 'a plain DNX launch reconnects hidden Main with the original terminal ID'
    $first = (Endpoint).pid
    $r = Launch @('--attach','missing')
    Check ($r.code -eq 2 -and $r.stdout -match "No matching live instance 'missing'") 'a live host refusal reaches the launcher'
    $r = Launch @('--upgrade','--instance','main','--expect','stale')
    Check ($r.code -eq 2 -and $r.stdout -match 'no longer live' -and (Endpoint).pid -eq $first) 'a stale upgrade fails without displacing the controller'
    $r = Launch @('--rollback','main')
    Check ($r.code -eq 2 -and $r.stdout -match 'previous UI executable is unavailable') 'missing rollback target is reported'
    # Change the source registrations after the host has offered its snapshot,
    # before the new window can commit. The launcher must wait past process start.
    $original = Endpoint
    $r = Launch @('--upgrade','--instance','main') -DuringStartup {
        param($launcher)
        $watch = [Diagnostics.Stopwatch]::StartNew()
        while (!$launcher.HasExited -and $watch.Elapsed.TotalSeconds -lt 15) {
            if (Select-String -LiteralPath "$root\overshell-agents.log" -SimpleMatch 'launch: staging UI replacement for main' -Quiet) {
                $headers = @{ Authorization='Bearer '+$original.token }
                $null = Invoke-RestMethod -Uri "$($original.url)/v1/tabs/$tab/shortcut" -Headers $headers -NoProxy -TimeoutSec 5 -Method Post -ContentType 'application/json' -Body '{"keys":"ctrl+alt+f11"}'
                return
            }
            Start-Sleep -Milliseconds 20
        }
        throw 'The launcher did not wait for staging'
    }
    Check ($r.code -eq 2 -and $r.stdout -match 'shortcuts changed during handoff' -and (Endpoint).pid -eq $first) 'an aborted handoff returns its reason and leaves the source UI in control'
    $r = Launch @('--upgrade','--instance','main')
    $second = (Endpoint).pid
    Check ($r.code -eq 0 -and $first -ne $second -and (Tabs)[0].id -eq $tab -and (Tabs)[0].shortcutHint -match 'f11') 'a retry returns after the new UI owns the same terminal and its updated shortcut'
    $r = Launch @('--upgrade-all')
    Check ($r.code -eq 0 -and (Endpoint).pid -ne $second -and (Tabs)[0].id -eq $tab) 'batch launch waits for ownership and releases both redirected pipes'
    $r = Launch @('--instance','dest')
    $dest = Get-Content "$state\instances\id-dest\endpoint.json" -Raw | ConvertFrom-Json
    $headers = @{ Authorization='Bearer '+$dest.token }
    $otherTab = (Invoke-RestMethod -Uri "$($dest.url)/v1/tabs" -Headers $headers -NoProxy -TimeoutSec 5).tabs[0].id
    $null = Invoke-RestMethod -Uri "$($dest.url)/v1/tabs/$otherTab/shortcut" -Headers $headers -NoProxy -TimeoutSec 5 -Method Post -ContentType 'application/json' -Body '{"keys":"ctrl+alt+f11"}'
    $r = Launch @('--instance','main','--move-tab',$tab,'--to','dest')
    Check ($r.code -eq 2 -and $r.stdout -match 'Shortcut conflicts' -and (Tabs)[0].id -eq $tab) 'rejected move reports the shortcut conflict through DNX'
    $other = [Diagnostics.Process]::GetProcessById($dest.pid)
    $r = Launch @('--disconnect','--instance','dest')
    Check ($r.code -eq 0 -and $other.WaitForExit(10000)) 'a named workspace can run in the background alongside Main'
    Set-LaunchPolicy 'smart' 'default/dest'
    $r = Launch @()
    $reopened = Get-Content "$state\instances\id-dest\endpoint.json" -Raw | ConvertFrom-Json
    $live = Invoke-RestMethod -Uri "$($reopened.url)/v1/tabs" -Headers @{Authorization='Bearer '+$reopened.token} -TimeoutSec 5 -NoProxy
    Check ($r.code -eq 0 -and $reopened.pid -ne $other.Id -and $live.tabs[0].id -eq $otherTab -and (Tabs)[0].id -eq $tab) 'Smart reconnects a preferred hidden workspace without displacing Main'
    $r = Launch @('--new-instance')
    $new = @(Get-ChildItem "$state\instances\id-window-2-*\endpoint.json")
    Check ($r.code -eq 0 -and $new.Count -eq 1 -and (Tabs)[0].id -eq $tab) 'explicit new instance overrides the DNX preference with an independent numbered window'
}
finally {
    foreach ($child in Children) {
        if ($child.CommandLine -notmatch '--session-host') {
            [void][OverShellSelfTest.Desktop]::CloseWindows($tag,$child.ProcessId,@())
        }
    }
    foreach ($child in Children) {
        $process = Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue
        if ($process -and !$process.WaitForExit(8000)) { $process.Kill() }
    }
    [OverShellSelfTest.Desktop]::Close($desktop)
}
