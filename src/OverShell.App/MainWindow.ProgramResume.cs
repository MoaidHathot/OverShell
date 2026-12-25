using System.IO;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow
{
    private bool CanResumePrograms => _settings.Session is { Restore: true, ProgramResume: true } &&
        _live.Welcome.SupportsProgramResume == true && !_live.Launch.Temporary && ProgramResumeStore.Available;

    private ReviewedLaunch? ReviewProgram(SavedTab saved, out string note)
    {
        note = "program resume unavailable";
        if (!CanResumePrograms || saved.Id == null || saved.ProgramTicket == null || saved.ClosedAt != null ||
            saved.Lifetime is { Restore: false } or { Scratch: true } || saved.AgentRunning && !_settings.Session.ResumeAgents) return null;
        var roots = new InstanceRoots(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, _live.Launch.Pool);
        var proposal = new ProgramResumeStore(roots.Root).Take(saved.Id, saved.ProgramTicket);
        if (proposal == null) return null;
        var executable = ProgramResumeStore.Resolve(proposal, _settings.Compatibility.ReloadEnvironmentVariables);
        if (executable == null)
        {
            note = "program not resumed · executable or folder unavailable";
            return null;
        }
        var launch = new ReviewedLaunch(executable, proposal);
        var review = new ProgramReviewWindow(launch, saved.Label ?? saved.ProfileName ?? "Terminal");
        review.Loaded += (_, _) => (System.Windows.Application.Current as App)?.ProgramReviewShown();
        note = "program resume skipped";
        if (review.ShowDialog() != true || !HostConnected || _superseded || _handoff != null ||
            !File.Exists(executable) || !Directory.Exists(proposal.Directory)) return null;
        note = "reviewed program resume (OSC 7577)";
        return launch;
    }
}
