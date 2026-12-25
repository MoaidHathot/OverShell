using System.Windows;
using OverShell.App.Chrome;
using OverShell.Core.Search;

namespace OverShell.App;

public partial class MainWindow
{
    internal ScrollbackWindow? Scrollback { get; private set; }

    private static bool IsTerminalScroll(string command) => command is "terminal.scrollUp" or "terminal.scrollDown" or
        "terminal.pageUp" or "terminal.pageDown" or "terminal.scrollTop" or "terminal.scrollBottom";

    private void RegisterOutputCommands()
    {
        void Scroll(string name, string title, Func<int, int> distance) => _commands.Register("terminal." + name, title, "Terminal", () =>
        {
            if (TargetTab is { } tab && !tab.Surface.Scroll(distance(Math.Max(tab.Grid.Rows - 1, 1)))) ShowStatusMessage("No scrollback in this terminal");
        }, () => TargetTab != null);
        Scroll("scrollUp", "Scroll up one line", _ => -1);
        Scroll("scrollDown", "Scroll down one line", _ => 1);
        Scroll("pageUp", "Scroll up a page", page => -page);
        Scroll("pageDown", "Scroll down a page", page => page);
        Scroll("scrollTop", "Scroll to top", _ => int.MinValue);
        Scroll("scrollBottom", "Scroll to bottom", _ => int.MaxValue);
        _commands.Register("terminal.copyMode", "Copy mode: select scrollback with the keyboard", "Terminal",
            () => { if (TargetTab is { } t) BrowseOutput(t, false, false, copy: true); }, () => TargetTab != null);
        _commands.Register("terminal.findAll", "Find in all terminals…", "Terminal",
            () => { if ((TargetTab ?? ActiveTab) is { } t) BrowseOutput(t, true, false); }, () => Tabs.Count != 0);
        _commands.Register("terminal.findRegex", "Find: regular expression…", "Terminal",
            () => { if (TargetTab is { } t) BrowseOutput(t, false, true); }, () => TargetTab != null);
        _commands.Register("terminal.commandBlocks", "Command blocks: review recent commands…", "Terminal", () => ShowCommandBlocks(false));
        _commands.Register("terminal.history", "Command history: all terminals…", "Terminal", () => ShowCommandBlocks(true));
        _commands.Register("terminal.activity", "AI and client activity…", "Terminal", ShowClientActivity,
            description: "Review recent external commands, input, replies and opened terminals");
        _commands.Register("terminal.clearHistory", "Clear command blocks in this window", "Terminal", ClearCommandBlocks, () => RecentCommands.Count != 0);
        _commands.Register("terminal.askFailure", "Ask an agent about the last failure…", "Terminal",
            () => AskFailure(RecentCommands.Items.FirstOrDefault(r => r.TabId == TargetTab?.Id && r.Failed)),
            description: "Choose a conversation and review a draft containing the failed command, exit code and retained output");
    }

    internal void BrowseOutput(TerminalTab source, bool all, bool regex, string text = "", bool matchCase = false, bool copy = false)
    {
        if (Scrollback is { IsVisible: true } current) { current.Activate(); return; }
        if (!Tabs.Contains(source)) return;
        var owner = OwnerForTab(source);
        var dialog = Scrollback = new ScrollbackWindow(owner, source.DisplayLabel, Read, all, regex, text, matchCase, copy);
        dialog.Closed += (_, _) =>
        {
            Scrollback = null;
            if (_closingBlocks) return;
            if (dialog.Destination is { } id && _tabsById.TryGetValue(id, out var tab))
            {
                ShowBlock(tab.Id, true);
                WindowChromeInterop.ActivateLocal(OwnerForTab(tab));
                RefocusOwner(OwnerForTab(tab));
            }
            else if (owner.IsVisible) RefocusOwner(owner);
        };
        ChromeRendering.Show(dialog);

        async Task<OutputSource[]> Read(bool every, CancellationToken stop)
        {
            // Read only on request. The cap is shared across tabs and the
            // provider is accessed off-thread, never by activating the panes.
            var targets = every ? Tabs.OrderByDescending(t => t == source).ToArray() : [source];
            var limit = Math.Clamp(8 * 1024 * 1024 / Math.Max(1, targets.Length), 1024, 1024 * 1024);
            var snapshots = new List<OutputSource>();
            foreach (var tab in targets)
            {
                stop.ThrowIfCancellationRequested();
                if (!Tabs.Contains(tab)) continue;
                try
                {
                    var capture = await _agents.Screen.ReadBufferAsync(tab.TerminalHwnd, limit).WaitAsync(TimeSpan.FromSeconds(5), stop);
                    if (Tabs.Contains(tab)) snapshots.Add(new(tab.Id, tab.DisplayLabel, capture.Text, capture.Truncated));
                }
                catch (Exception e) when (e is TimeoutException or InvalidOperationException or ArgumentException or
                    System.Runtime.InteropServices.COMException or System.Windows.Automation.ElementNotAvailableException)
                {
                    _trace.Write($"[{tab.Id}] scrollback unavailable ({e.GetType().Name})");
                }
            }
            return [.. snapshots];
        }
    }
}
