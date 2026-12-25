#Requires -Version 7.6
# Default: discovery, verification and registration. -WholeWindow measures
# independent app and host launches, first paint and the first marked prompt.
param([string]$Bin = "$PSScriptRoot/../artifacts/bin/OverShell.App/release_win-x64", [ValidateRange(1,500)][int]$Samples = 21,
      [switch]$WholeWindow, [string]$Output = "$PSScriptRoot/../artifacts/selftest/window-startup.json")
$ErrorActionPreference='Stop'
$root=[IO.Directory]::CreateTempSubdirectory('OverShell-measure-')
$old=$env:OVERSHELL_STATE_DIR
$oldTemp=$env:TEMP
$oldTmp=$env:TMP
try {
    $env:OVERSHELL_STATE_DIR=$root.CreateSubdirectory('state').FullName
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path "$Bin/OverShell.Core.dll").Path)
    $base=$root.CreateSubdirectory('base').FullName
    $src=$root.CreateSubdirectory('fixture').FullName
    [void][IO.Directory]::CreateDirectory("$src/modes")
    $lua=[IO.File]::ReadAllText("$PSScriptRoot/../docs/blocks/modes/pulse.lua")
    $measure = {
        param([string] $dir)
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $m=[OverShell.Core.Modes.WorkspacePackages]::Read($dir)
        $watch.Stop()
        if ($m.Problem -or $m.Modes.Plugins.All.Count -ne ($m.Modes.Commands.Count - 2)) {throw "Bad fixture: $($m.Problem)"}
        $watch.Elapsed.TotalMilliseconds
    }
    $config=$root.CreateSubdirectory('plugins-case').FullName
    $store=[OverShell.Core.Plugins.PluginStore]::new($config,$env:OVERSHELL_STATE_DIR)
    $count=0
    foreach ($target in $(if ($WholeWindow) { 30 } else { 1,10,30 })) {
        while ($count -lt $target) {
            $count++
            $id="bench$count"
            [IO.File]::WriteAllText("$src/plugin.jsonc",(@{ id=$id; name="Plugin $count"; version='1.0.0' } | ConvertTo-Json -Compress))
            [IO.File]::WriteAllText("$src/modes/$id.lua",$lua.Replace('pulse',$id))
            $plan=$store.InstallAsync($src,[NullString]::Value,[Threading.CancellationToken]::None).GetAwaiter().GetResult()
            $store.Accept($plan)
            [IO.File]::Delete("$src/modes/$id.lua")
        }
        $loaded=[OverShell.Core.Modes.WorkspacePackages]::Read($config)
        if ($loaded.Modes.Commands.Count -ne $target+2) { throw $loaded.Modes.Plugins.All.Status }
        if ($WholeWindow) {
            $env:TEMP=$env:TMP=$root.FullName
            $wt=Join-Path $root.FullName 'profiles.json'
            [IO.File]::WriteAllText($wt,'{"defaultProfile":"PowerShell","profiles":[{"name":"PowerShell","commandline":"powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass"}]}')
            foreach ($dir in $base,$config) {
                [IO.File]::WriteAllText((Join-Path $dir 'settings.jsonc'),'{"session":{"restore":false,"onWindowClose":"terminate"},"protocol":{"register":false},"extensions":{"summon":{"enabled":false}}}')
            }
            $results = foreach ($n in 0..$Samples) {
                $order = if ($n % 2) { $config,$base } else { $base,$config }
                foreach ($dir in $order) {
                    $envBlock = @{OVERSHELL_TRACE_AGENTS=''; OVERSHELL_WT_SETTINGS=$wt}
                    & "$PSScriptRoot/Invoke-SelfTest.ps1" -Mode startup -KeepState -Exe "$Bin/OverShell.exe" -StateDir $env:OVERSHELL_STATE_DIR -ConfigDir $dir -Desktop $root.Name -Env $envBlock -Quiet
                    if ($LASTEXITCODE -ne 0) { throw 'Startup check failed' }
                    $log = Get-Content (Join-Path $root.FullName 'overshell-selftest.log') | Where-Object {$_ -match ' startup: '}
                    $data = ($log -split ' startup: ')[1] | ConvertFrom-Json
                    $expected = if ($dir -eq $config) { $target } else { 0 }
                    if ($data.benchCommands -ne $expected) { throw "Expected $expected fixture commands, found $($data.benchCommands)" }
                    if ($n) { $data }
                }
            }
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Output)))
            [IO.File]::WriteAllText($Output, (ConvertTo-Json -InputObject @($results)).Replace("`r`n", "`n"))
            foreach ($group in ($results | Group-Object benchCommands)) {
                foreach ($metric in 'contentRenderedMs','promptMs') {
                    $values = $group.Group.$metric | Sort-Object
                    [pscustomobject]@{Plugins=$group.Name;Samples=$Samples;Metric=$metric;Median=@($values)[[math]::Floor($Samples/2)];P95=@($values)[[math]::Ceiling(.95*$Samples)-1]}
                }
            }
            continue
        }
        $a=@(); $b=@()
        foreach ($n in 1..($Samples+3)) {
            if ($n % 2) {
                $x=&$measure $base
                $y=&$measure $config
            } else {
                $y=&$measure $config
                $x=&$measure $base
            }
            if ($n -gt 3) { $a+=$x; $b+=$y }
        }
        $mid=[int][math]::Floor($Samples/2)
        $a=$a | Sort-Object
        $b=$b | Sort-Object
        [pscustomobject]@{Plugins=$target; Samples=$Samples; EmptyMedianMs=[math]::Round($a[$mid],2); WithPluginsMs=[math]::Round($b[$mid],2); DeltaMs=[math]::Round($b[$mid]-$a[$mid],2); P95Ms=[math]::Round($b[[math]::Ceiling($Samples*.95)-1],2)}
    }
} finally {
    $env:OVERSHELL_STATE_DIR=$old
    $env:TEMP=$oldTemp
    $env:TMP=$oldTmp
    $root.Delete($true)
}
