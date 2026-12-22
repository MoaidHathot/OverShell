using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OverShell.Core.Input;

namespace OverShell.App.Chrome;

/// <summary>The switcher and Hub have their own text inputs. Use the current map
/// but keep a separate, short-lived prefix and only offer navigation commands.</summary>
internal sealed class WorkspaceKeys
{
    private readonly MainWindow _main;
    private readonly TextBlock _hint;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Input);
    private KeySequenceDispatcher? _sequence;

    public WorkspaceKeys(MainWindow main, Window owner, TextBlock hint)
    {
        _main = main;
        _hint = hint;
        _timer.Tick += (_, _) => Cancel();
        owner.Deactivated += (_, _) => Cancel();
        owner.PreviewMouseDown += (_, _) => Cancel();
        owner.Closed += (_, _) => Cancel();
    }

    private void Cancel()
    {
        _timer.Stop();
        _sequence = null;
        _hint.Visibility = Visibility.Collapsed;
    }

    public bool Handle(Key key, ModifierKeys modifiers, out string? command)
    {
        command = null;
        if (ShortcutRouter.IsModifier(key)) return false;
        var map = _main.Keybindings;
        var now = DateTimeOffset.Now;
        if (_sequence is { } active && (active.Map != map || active.Expire(now))) Cancel();
        var chord = _main.ChordFor(key, modifiers);
        if (_sequence is null)
        {
            if ((command = _main.BoundHubCommand(key, modifiers)) != null) return true;
            if (!map.Profile.IsPrefix(chord) || !map.Continuations([chord]).Any(c => MainWindow.HubNavigation(c.Binding.Command))) return false;
            _sequence = new(map, _main.SequenceTimeout);
        }
        var decision = _sequence.Feed(chord, now);
        if (decision.Outcome == KeyOutcome.Pending)
        {
            var hints = map.Continuations(decision.Pending).Where(c => MainWindow.HubNavigation(c.Binding.Command))
                .Select(c => $"{c.Next}  {_main.Commands.Find(c.Binding.Command)?.Title ?? c.Binding.Command}").ToArray();
            if (hints.Length > 0)
            {
                _hint.Text = string.Join("    ·    ", hints);
                _hint.Visibility = _main.CurrentSettings.Keys.Hints ? Visibility.Visible : Visibility.Collapsed;
                _timer.Stop();
                _timer.Interval = _sequence.Timeout;
                _timer.Start();
                return true;
            }
        }
        if (decision.Command is { } binding && MainWindow.HubNavigation(binding.Command)) command = binding.Command;
        Cancel();
        return true;
    }
}
