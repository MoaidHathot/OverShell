using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using OverShell.App.Agents;
using OverShell.Core.Agents;

namespace OverShell.App.Hosting;

internal sealed partial class LiveTerminal
{
    private readonly ProgramResumeProtocol? _resumeProtocol;
    private readonly ProgramResumeStore? _resumeStore;
    private string? _programTicket;
    private Process? _ownerProcess;
    private long? _ownerEnded;
    private ResumeChange? _queuedProposal;
    private bool _savingProposal;

    // _gate serializes the stream and subscriptions. Verify only bounded data
    // here. Coalesce replacements while process and disk work run off the reader.
    private void ProgramReport(string body, DateTimeOffset at, bool bel)
    {
        if (_resumeProtocol?.Verify(body, at, bel) is not { } change) return;
        if (_ownerProcess?.Id == change.Owner) DropProgram();
        if (change.Proposal == null && _queuedProposal?.Owner != change.Owner) return;
        _queuedProposal = change.Proposal == null ? null : change;
        if (_savingProposal || _queuedProposal == null) return;
        _savingProposal = true;
        _ = Task.Run(SavePrograms);
    }

    private void SavePrograms()
    {
        while (true)
        {
            ResumeChange change;
            lock (_gate)
            {
                if (_disposed || _queuedProposal == null) { _savingProposal = false; return; }
                change = _queuedProposal;
            }
            Process? owner = null;
            string? ticket = null;
            try
            {
                if (_session.ProcessId is not { } root) continue;
                owner = Process.GetProcessById(change.Owner);
                // Retain a handle to this incarnation of the PID, not a new
                // process that happens to receive the same number later.
                _ = owner.SafeHandle;
                if (owner.HasExited || root != change.Owner && !ProcessTree.DescendantEntries(root).Any(e => e.Pid == change.Owner)) continue;
                var proposal = change.Proposal!;
                var directory = proposal.Directory ?? ProcessCwd.Read((uint)change.Owner) ?? _session.Descriptor.WorkingDirectory;
                if (directory == null || !ProgramResume.LocalPath(directory)) continue;
                ticket = _resumeStore!.Save(Id, proposal with { Directory = directory });
                lock (_gate)
                {
                    if (_disposed || !ReferenceEquals(_queuedProposal, change)) continue;
                    DropProgram();
                    _ownerProcess = owner;
                    owner = null;
                    _programTicket = ticket;
                    ticket = null;
                    PublishProgram();
                }
            }
            catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException or
                IOException or UnauthorizedAccessException or CryptographicException or NotSupportedException)
            {
                Diagnostics.TraceLog.Agents.Write($"[{Id}] program resume unavailable ({e.GetType().Name})");
            }
            finally
            {
                owner?.Dispose();
                if (ticket != null) _resumeStore!.Remove(ticket);
                lock (_gate) if (ReferenceEquals(_queuedProposal, change)) _queuedProposal = null;
            }
        }
    }

    private void CheckProgramOwner()
    {
        if (_ownerProcess == null) return;
        try { if (!_ownerProcess.HasExited) return; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        // During sign-out a process can disappear just before the window saves.
        _ownerEnded ??= Environment.TickCount64;
        if (Environment.TickCount64 - _ownerEnded >= 2000) DropProgram();
    }

    private void PublishProgram()
    {
        Interlocked.Exchange(ref _changed, 1);
        Broadcast(new("programTicket", Id, _programTicket));
    }

    private void DropProgram()
    {
        _ownerProcess?.Dispose();
        _ownerProcess = null;
        _ownerEnded = null;
        if (_programTicket is not { } prior) return;
        _programTicket = null;
        PublishProgram();
        _ = Task.Run(() => _resumeStore!.Remove(prior));
    }

    // Closing a tab deliberately is different from ending the entire host.
    public void ClosePermanently()
    {
        lock (_gate)
        {
            _queuedProposal = null;
            DropProgram();
        }
        Dispose();
    }
}
