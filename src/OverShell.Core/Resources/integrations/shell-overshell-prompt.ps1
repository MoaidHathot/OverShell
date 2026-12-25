# OverShell integration v1 - written by `OverShell integrations install shell`; safe to delete this block.
# Tells the terminal the current directory after every command (OSC 9;9, the sequence Windows
# Terminal documents for PowerShell), so an OverShell tab follows `cd` exactly and a restored tab
# reopens where you were. Wraps whatever prompt is defined above this block; does nothing outside
# OverShell and Windows Terminal.
if (($env:OVERSHELL_TAB_ID -or $env:WT_SESSION) -and -not $global:__OverShellPromptWrapped) {
    $global:__OverShellPromptWrapped = $true
    $global:__OverShellInnerPrompt = (Get-Command prompt -CommandType Function -ErrorAction SilentlyContinue).ScriptBlock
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
        $ok = $?
        $marks = ''
        if ($env:OVERSHELL_TAB_ID) {
            if ($global:__OverShellRunning) {
                $global:__OverShellRunning = $false
                $code = 0
                if (!$ok) {
                    $code = 1
                    # LASTEXITCODE survives subsequent cmdlets, even a failed one.
                    $last = Get-History -Count 1
                    if ((!$Error.Count -or $Error[0].InvocationInfo.HistoryId -ne $last.Id) -and
                        (Test-Path Variable:LASTEXITCODE) -and $LASTEXITCODE) { $code = $LASTEXITCODE }
                }
                $marks = "$([char]27)]133;D;$code$([char]7)"
            }
            $marks += "$([char]27)]133;A$([char]7)"
        }
        $location = $ExecutionContext.SessionState.Path.CurrentLocation
        $inner = if ($global:__OverShellInnerPrompt) { @(& $global:__OverShellInnerPrompt) -join '' } else { "PS $location> " }
        # OSC 133;B tells the session host that PowerShell is accepting input
        # again, including after a silent command with no child process.
        if ($env:OVERSHELL_TAB_ID) { $inner += "$([char]27)]133;B$([char]7)" }
        if ($location.Provider.Name -eq 'FileSystem') { "$marks$([char]27)]9;9;$($location.ProviderPath)$([char]7)$inner" } else { "$marks$inner" }
    }
}
# /OverShell integration
