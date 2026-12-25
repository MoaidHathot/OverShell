# OverShell integration v1 - written by `OverShell integrations install shell`; safe to delete this block.
# Tells the terminal the current directory after every command (OSC 9;9, the sequence Windows
# Terminal documents for PowerShell), so an OverShell tab follows `cd` exactly and a restored tab
# reopens where you were. Wraps whatever prompt is defined above this block; does nothing outside
# OverShell and Windows Terminal.
if (($env:OVERSHELL_TAB_ID -or $env:WT_SESSION) -and !(Test-Path Variable:global:__OverShellCommandMarks)) {
    $global:__OverShellCommandMarks = $true
    # An earlier profile snippet may already have saved the user's actual prompt.
    if (!(Test-Path Variable:global:__OverShellInnerPrompt)) {
        $global:__OverShellInnerPrompt = $function:prompt
    }
    if (!$global:__OverShellInnerPrompt) { $global:__OverShellInnerPrompt = { "PS $pwd> " } }
    $global:__OverShellPromptWrapped = $true
    $global:__OverShellRunning = $false
    # Preserve the active line editor, including user handlers, history policy and
    # custom bindings. Only a submitted command starts output (not Ctrl+C or a redraw).
    if ($env:OVERSHELL_TAB_ID -and (Test-Path Function:PSConsoleHostReadLine)) {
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
