# OverShell integration v1 - written by `OverShell integrations install shell`; safe to delete this block.
# Tells the terminal the current directory after every command (OSC 9;9, the sequence Windows
# Terminal documents for PowerShell), so an OverShell tab follows `cd` exactly and a restored tab
# reopens where you were. Wraps whatever prompt is defined above this block; does nothing outside
# OverShell and Windows Terminal.
# Use the session's own variable/function tables. Discovering the module that
# exports Test-Path can take tens of seconds on a cold Windows PowerShell host.
if (($env:OVERSHELL_TAB_ID -or $env:WT_SESSION) -and $null -eq $ExecutionContext.SessionState.PSVariable.Get('global:__OverShellCommandMarks')) {
    $global:__OverShellCommandMarks = $true
    # The old Test-Path guard also loaded Management (cd, dir, ...). On 5.1 a
    # cold lookup by cmdlet name scans the whole module path. Load the inbox
    # manifest directly instead, without replacing profile commands or
    # overriding a user's module-loading preference.
    if ($PSVersionTable.PSVersion.Major -eq 5 -and $env:OVERSHELL_TAB_ID -and
        $ExecutionContext.SessionState.PSVariable.GetValue('PSModuleAutoLoadingPreference', 'All') -eq 'All' -and
        !(Microsoft.PowerShell.Core\Get-Module Microsoft.PowerShell.Management)) {
        Microsoft.PowerShell.Core\Import-Module "$PSHOME\Modules\Microsoft.PowerShell.Management\Microsoft.PowerShell.Management.psd1" -NoClobber -ErrorAction SilentlyContinue
    }
    # An earlier profile snippet may already have saved the user's actual prompt.
    if ($null -eq $ExecutionContext.SessionState.PSVariable.Get('global:__OverShellInnerPrompt')) {
        $global:__OverShellInnerPrompt = $function:prompt
    }
    if (!$global:__OverShellInnerPrompt) { $global:__OverShellInnerPrompt = { "PS $pwd> " } }
    $global:__OverShellPromptWrapped = $true
    $global:__OverShellRunning = $false
    # Preserve the active line editor, including user handlers, history policy and
    # custom bindings. Only a submitted command starts output (not Ctrl+C or a redraw).
    if ($env:OVERSHELL_TAB_ID -and $function:PSConsoleHostReadLine) {
        $global:__OverShellReadLine = $function:PSConsoleHostReadLine
        function global:PSConsoleHostReadLine {
            $line = & $global:__OverShellReadLine @args
            if (![string]::IsNullOrWhiteSpace($line)) {
                $global:__OverShellRunning = $true
                [Console]::Write("$([char]27)]133;C$([char]7)")
            }
            return $line
        }
    }
    function global:prompt {
        # Keep the original status visible to the prompt theme. A separate
        # assignment before invoking the prompt would reset $? to True.
        $ok, $nativeCode, $original = $?, $ExecutionContext.SessionState.PSVariable.GetValue('LASTEXITCODE'), @(& $global:__OverShellInnerPrompt)
        $marks = ''
        if ($env:OVERSHELL_TAB_ID) {
            if ($global:__OverShellRunning) {
                $global:__OverShellRunning = $false
                $code = 0
                if (!$ok) {
                    $code = 1
                    # LASTEXITCODE survives subsequent cmdlets, even a failed one.
                    $last = Get-History -Count 1
                    if ($nativeCode -and (!$Error.Count -or !$last -or !$Error[0].InvocationInfo -or $Error[0].InvocationInfo.HistoryId -ne $last.Id)) { $code = $nativeCode }
                }
                $marks = "$([char]27)]133;D;$code$([char]7)"
            }
            $marks += "$([char]27)]133;A$([char]7)"
        }
        $location = $ExecutionContext.SessionState.Path.CurrentLocation
        $inner = $original -join ''
        # OSC 133;B tells the session host that PowerShell is accepting input
        # again, including after a silent command with no child process.
        if ($env:OVERSHELL_TAB_ID) { $inner += "$([char]27)]133;B$([char]7)" }
        if ($location.Provider.Name -eq 'FileSystem') { "$marks$([char]27)]9;9;$($location.ProviderPath)$([char]7)$inner" } else { "$marks$inner" }
    }
}
# /OverShell integration
