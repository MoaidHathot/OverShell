# Invoked on the test's private desktop only. Verify the complete argument
# list of the local test program before exercising the window's buttons.
param([long] $Handle, [int] $ExpectedPid, [ValidateSet('Resume','Skip')] [string] $Decision)
$ErrorActionPreference = 'Stop'
$trace = Join-Path $env:OVERSHELL_TEST_FOLDER 'review.log'
function Note([string]$line) { [IO.File]::AppendAllText($trace,$line+"`n") }
trap { Note "Error at $($_.InvocationInfo.ScriptLineNumber): $($_.Exception.Message)"; exit 1 }
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$dialog = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]::new($Handle))
Note "Review PID $($dialog.Current.ProcessId), $($dialog.Current.ClassName), $($dialog.Current.Name)"
if ($dialog.Current.ProcessId -ne $ExpectedPid -or $dialog.Current.Name -notlike 'Resume a program*OverShell') { throw 'Wrong review window' }
function Element([string]$Id) {
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$Id)
    $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
}
$preview = (Element 'Preview').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
$exe = $env:OVERSHELL_TEST_PYTHON
$script = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'program-resume.py'))
$expected = @('EXECUTABLE', $exe, '', 'FOLDER', $env:OVERSHELL_TEST_FOLDER, '', 'ARGUMENTS', "[0]  `"$exe`"", '[1]  "-B"', "[2]  `"$script`"", '[3]  "resume"', '[4]  "one space"', '[5]  ""', '[6]  "%TEMP%"', '[7]  "argument <U+0022>quoted<U+0022>"', '[8]  "end\"') -join "`n"
if ($preview.Replace("`r`n", "`n") -ne $expected) { throw "Unexpected fixture preview: $preview" }
if (!(Element 'Skip').Current.HasKeyboardFocus) { throw 'Start fresh should have focus' }
Note 'Verified the full preview and default focus'
(Element $Decision).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Note "Chose $Decision"
exit 0
