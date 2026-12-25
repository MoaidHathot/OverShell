#Requires -Version 7.6
# Measure just discovery, verification, registration and first activation. No
# WPF, user settings, git or network. Use the same machine for comparisons.
param([string]$Bin = "$PSScriptRoot/../artifacts/bin/OverShell.App/release_win-x64", [int]$Samples = 21)
$ErrorActionPreference='Stop'
$root=[IO.Directory]::CreateTempSubdirectory('OverShell-measure-')
$old=$env:OVERSHELL_STATE_DIR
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
    foreach ($target in 1,10,30) {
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
    $root.Delete($true)
}
