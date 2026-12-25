# The hook runs in Windows PowerShell as well as pwsh. Do not discover modules
# just to decide whether functions or variables exist, even under StrictMode.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$env:OVERSHELL_TAB_ID = 'fixture'
$PSModuleAutoLoadingPreference = 'None'
$scriptPath = "$PSScriptRoot/../src/OverShell.Core/Resources/integrations/shell-overshell-prompt.ps1"
function global:prompt { "CUSTOM> " }
function global:PSConsoleHostReadLine { 'test command' }
. $scriptPath
. $scriptPath
$e = [char]27
$b = [char]7
$first = prompt
if (!$first.StartsWith("$e]133;A$b") -or !$first.EndsWith("CUSTOM> $e]133;B$b")) { throw "Missing interactive prompt: $first" }
$stdout = [Console]::Out
$marks = [IO.StringWriter]::new()
try {
    [Console]::SetOut($marks)
    if ((PSConsoleHostReadLine) -ne 'test command') { throw 'Line reader was replaced' }
} finally { [Console]::SetOut($stdout) }
if ($marks.ToString() -ne "$e]133;C$b") { throw 'Expected exactly one command marker' }
$next = prompt
if (!$next.StartsWith("$e]133;D;0$b$e]133;A$b")) { throw 'Missing successful command boundary' }
if ((prompt).Contains('133;D')) { throw 'A redraw completed the command twice' }
[Console]::WriteLine("PASS PowerShell $($PSVersionTable.PSVersion) - command marks with module auto-loading off")
