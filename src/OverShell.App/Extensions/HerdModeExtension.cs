using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OverShell.Core.Extensibility;
using OverShell.Core.Input;

namespace OverShell.App.Extensions;

/// <summary>
/// Herd mode (DESIGN.md §12.16): one leader chord, then single keys for everything you do
/// to the herd - built on the engine's key sequences, as an extension. The navigation
/// keys <em>stay</em> (<c>j j j</c> walks three tabs); actions leave. While the leader is
/// pending a hint bar lists the continuations, generated from the key map, so a user's
/// own sequences appear in it too. Settings: <c>extensions.herd.mode</c>.
/// </summary>
public sealed class HerdModeExtension : IExtension
{
    public const string Leader = KeyProfile.DefaultHerd;

    private IShell _shell = null!;
    private HintBar? _bar;
    private HerdModeSettings _settings = new();

    public string Id => "herd.mode";

    public sealed class HerdModeSettings
    {
        /// <summary>Show the hint bar while a sequence is pending.</summary>
        public bool Hints { get; init; } = true;

        /// <summary>Which chord opens the mode (a chord, not a sequence).</summary>
        public string Leader { get; init; } = HerdModeExtension.Leader;
    }

    public void Initialize(IShell shell)
    {
        _shell = shell;
        _settings = shell.ExtensionSettings<HerdModeSettings>(Id);
        const string leader = "<herd>";

        shell.Commands.Register("herd.hints", "Herd mode: show the keys", "Herd", () => ShowHints(force: true),
            description: "Show the keys that follow your Herd leader");

        // The default sequences. Every one is overridable or removable in keybindings.jsonc.
        shell.Keys.AddDefaults(
        [
            new Keybinding($"{leader} j", "tab.next", Stay: true),
            new Keybinding($"{leader} k", "tab.previous", Stay: true),
            new Keybinding($"{leader} shift+j", "tab.moveRight", Stay: true),
            new Keybinding($"{leader} shift+k", "tab.moveLeft", Stay: true),
            new Keybinding($"{leader} b", "tab.nextBlocked", Stay: true),
            new Keybinding($"{leader} shift+b", "tab.previousBlocked", Stay: true),
            new Keybinding($"{leader} d", "tab.nextDone", Stay: true),
            new Keybinding($"{leader} l", "tab.last"),
            new Keybinding($"{leader} n", "tab.new"),
            new Keybinding($"{leader} x", "tab.close"),
            new Keybinding($"{leader} r", "tab.rename"),
            new Keybinding($"{leader} shift+r", "tab.alias"),
            new Keybinding($"{leader} shift+u", "tab.shortcut.assign"),
            new Keybinding($"{leader} o", "tab.float.toggle"),
            new Keybinding($"{leader} shift+o", "tab.float.attention"),
            new Keybinding($"{leader} shift+t", "tab.scratch.new"),
            new Keybinding($"{leader} shift+f", "tab.newFloating"),
            new Keybinding($"{leader} g", "tab.moveToGroup"),
            new Keybinding($"{leader} e", "tab.explain"),
            new Keybinding($"{leader} p", "prompt.toggle"),
            new Keybinding($"{leader} f", "terminal.find"),
            new Keybinding($"{leader} slash", "palette.tabs"),
            new Keybinding($"{leader} shift+slash", "herd.hints"),
            new Keybinding($"{leader} t", "tab.detach"),
            new Keybinding($"{leader} a", "tab.attach"),
            new Keybinding($"{leader} 1", "tab.switchTo.1"),
            new Keybinding($"{leader} 2", "tab.switchTo.2"),
            new Keybinding($"{leader} 3", "tab.switchTo.3"),
            new Keybinding($"{leader} 4", "tab.switchTo.4"),
            new Keybinding($"{leader} 5", "tab.switchTo.5"),
            new Keybinding($"{leader} 6", "tab.switchTo.6"),
            new Keybinding($"{leader} 7", "tab.switchTo.7"),
            new Keybinding($"{leader} 8", "tab.switchTo.8"),
            new Keybinding($"{leader} 9", "tab.switchTo.9"),
        ]);

        shell.Keys.PendingChanged += OnPendingChanged;
        shell.SettingsChanged += () => _settings = shell.ExtensionSettings<HerdModeSettings>(Id);
    }

    private void OnPendingChanged(IReadOnlyList<KeyChord> pending)
    {
        if (pending.Count == 0)
        {
            Hide();
            return;
        }

        if (_settings.Hints && _shell.Settings.Keys.Hints)
        {
            Show(pending);
        }
    }

    private void ShowHints(bool force)
    {
        var pending = _shell.Keys.Pending;
        if (pending.Count > 0)
        {
            Show(pending);
            return;
        }

        if (force)
        {
            // Not pending: show what the leader would offer, for a few seconds.
            Show([_shell.Keys.Map.Profile.Herd]);
            _shell.Post(async () =>
            {
                await Task.Delay(4000);
                if (_shell.Keys.Pending.Count == 0)
                {
                    Hide();
                }
            });
        }
    }

    private void Show(IReadOnlyList<KeyChord> pending)
    {
        _bar ??= new HintBar();
        var prefix = string.Join(' ', pending.Select(p => p.ToString()));
        // Staying in navigation should not rebuild dozens of controls, lose the
        // scroll position or resize the terminal on every repeated motion.
        if (_bar.IsVisible && _bar.Prefix == prefix) return;
        var all = _shell.Keys.Map.Continuations(pending)
            .GroupBy(c => c.Next.ToString())
            .ToDictionary(g => g.Key, g => g.Select(c => c.Binding).ToArray());
        var continuations = new List<(string Key, string Title, bool Stay)>();

        // Group only complete families. If one key is rebound, show each actual
        // command separately instead of advertising a binding that no longer exists.
        void Directions(string[] keys, string label, string operation, string title)
        {
            string[] directions = ["left", "below", "above", "right"];
            for (var i = 0; i < keys.Length; i++)
                if (all.GetValueOrDefault(keys[i]) is not [{ Stay: true } binding] || binding.Command != $"block.{operation}.{directions[i]}") return;
            foreach (var key in keys) all.Remove(key);
            continuations.Add((label, title, true));
        }
        Directions(["H", "J", "K", "L"], "H J K L", "focus", "Focus pane");
        Directions(["Shift+H", "Shift+J", "Shift+K", "Shift+L"], "Shift+H J K L", "swap", "Swap panes");
        Directions(["Left", "Down", "Up", "Right"], "← ↓ ↑ →", "focus", "Focus pane");
        Directions(["Shift+Left", "Shift+Down", "Shift+Up", "Shift+Right"], "Shift+← ↓ ↑ →", "swap", "Swap panes");
        var digits = Enumerable.Range(1, 9).Select(n => n.ToString()).ToArray();
        var tabs = digits.All(n => all.GetValueOrDefault(n) is [{ Stay: false } binding] && binding.Command == "tab.switchTo." + n);
        if (tabs) foreach (var n in digits) all.Remove(n);
        var hints = all.Select(pair =>
        {
            if (pair.Value.Length > 1) return (Key: pair.Key, Title: $"{pair.Value.Length} shortcuts…", Stay: false);
            var binding = pair.Value[0];
            return (Key: string.Join(" → ", binding.Keys.Chords.Skip(pending.Count)), Title: TitleOf(binding), binding.Stay);
        }).OrderBy(c => c.Key.Contains('+')).ThenBy(c => c.Key, StringComparer.OrdinalIgnoreCase).ToList();
        continuations.AddRange(hints.Where(c => c.Stay));
        if (tabs) continuations.Add(("1-9", "Switch to tab", false));
        continuations.AddRange(hints.Where(c => !c.Stay));

        _bar.Update(prefix, continuations);
        _shell.Ui.ShowBar(_bar);
    }

    private void Hide()
    {
        if (_bar is not null)
        {
            _shell.Ui.HideBar(_bar);
        }
    }

    private string TitleOf(BoundCommand binding) =>
        _shell.Commands.Find(binding.Command)?.Title ?? binding.Command;

    /// <summary>The bar's state, for the self-test.</summary>
    internal HintBar? Bar => _bar;

    public void Dispose()
    {
        if (_shell is not null)
        {
            _shell.Keys.PendingChanged -= OnPendingChanged;
        }

        Hide();
    }

    /// <summary>The which-key bar: the pending chords on the left, one chip per continuation.</summary>
    public sealed class HintBar : Border
    {
        private readonly TextBlock _prefix;
        private readonly WrapPanel _chips;
        private readonly ScrollViewer _scroll;

        public HintBar()
        {
            SetResourceReference(BackgroundProperty, "Surface.Chrome");
            SetResourceReference(BorderBrushProperty, "Surface.Border");
            BorderThickness = new Thickness(0, 1, 0, 0);
            Padding = new Thickness(10, 6, 10, 6);
            Focusable = false;

            _prefix = new TextBlock { MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold };
            _prefix.SetResourceReference(TextBlock.ForegroundProperty, "Accent.Base");
            _prefix.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Ui");
            _prefix.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Small");
            var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            caption.Children.Add(_prefix);
            var exit = new TextBlock { Text = "Esc to exit", Margin = new Thickness(0, 3, 0, 0) };
            exit.SetResourceReference(TextBlock.ForegroundProperty, "Text.Secondary");
            exit.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Detail");
            caption.Children.Add(exit);
            _chips = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _scroll = new ScrollViewer { Content = _chips, MaxHeight = 108, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(caption, Dock.Left);
            row.Children.Add(caption);
            row.Children.Add(_scroll);
            Child = row;
        }

        public string Prefix => _prefix.Text;

        public List<string> Keys { get; private set; } = [];

        public void Update(string prefix, IReadOnlyList<(string Key, string Title, bool Stay)> continuations)
        {
            _prefix.Text = prefix;
            _prefix.ToolTip = prefix;
            _scroll.ScrollToTop();
            Keys = continuations.Select(c => c.Key).ToList();
            _chips.Children.Clear();
            foreach (var (key, title, stay) in continuations)
            {
                var keyBox = new Border { CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
                keyBox.SetResourceReference(BackgroundProperty, "Surface.Raised");
                keyBox.SetResourceReference(BorderBrushProperty, "Surface.Border");
                keyBox.BorderThickness = new Thickness(1);
                var keyText = new TextBlock { Text = key, FontWeight = FontWeights.SemiBold, MaxWidth = 144, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = key };
                keyText.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
                keyText.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Mono");
                keyText.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Detail");
                keyBox.Child = keyText;

                var label = new TextBlock { Text = stay ? title + " \u21BB" : title, VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 205, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = stay ? title + " · Repeat without the leader" : title };
                label.SetResourceReference(TextBlock.ForegroundProperty, "Text.Secondary");
                label.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Ui");
                label.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Small");

                var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 16, 2) };
                chip.Children.Add(keyBox);
                chip.Children.Add(label);
                _chips.Children.Add(chip);
            }
        }
    }
}
