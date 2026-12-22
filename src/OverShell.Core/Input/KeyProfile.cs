using System.Text.Json.Nodes;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;

namespace OverShell.Core.Input;

/// <summary>One source for resolving symbolic prefixes in built-ins, extensions and dotfiles.
/// Only the effective map contains physical chords. Rebuilding it also updates the which-key bar.</summary>
public sealed record KeyProfile(KeyChord Leader, KeyChord Herd, bool AltFree, bool VimNavigation)
{
    public const string DefaultLeader = "ctrl+shift+semicolon";
    public const string DefaultHerd = "ctrl+shift+k";
    public static readonly KeyProfile Default = new(Chord(DefaultLeader), Chord(DefaultHerd), false, false);
    private static KeyChord Chord(string keys) => KeyChord.TryParse(keys, out var chord) ? chord : throw new ArgumentException(keys);

    public bool IsPrefix(KeyChord chord) => chord == Leader || chord == Herd;

    public static bool IsLeader(string? text) => KeyChord.TryParse(text, out var key) &&
        (key.Modifiers.HasFlag(ChordModifiers.Control) || key.Modifiers.HasFlag(ChordModifiers.Alt) ||
            key.Key.StartsWith('F') && int.TryParse(key.Key.AsSpan(1), out _)) &&
        key.Key is not ("LeftCtrl" or "RightCtrl" or "LeftAlt" or "RightAlt" or "LeftShift" or "RightShift" or "LWin" or "RWin" or "Escape");

    internal static KeyProfile Resolve(AppSettings settings, IEnumerable<Keybinding> bindings, List<string> problems)
    {
        var taken = new HashSet<KeyChord>();
        foreach (var binding in bindings)
        {
            if (!KeyChord.TryParse(binding.Keys, out var chord)) continue;
            if (string.IsNullOrWhiteSpace(binding.Command) || binding.Command.Equals("unbound", StringComparison.OrdinalIgnoreCase)) taken.Remove(chord);
            else taken.Add(chord);
        }
        KeyChord Read(string? value, KeyChord fallback, string name)
        {
            if (IsLeader(value) && KeyChord.TryParse(value, out var chord) && !(settings.Keys.AltFree && chord.Modifiers.HasFlag(ChordModifiers.Alt)))
            {
                if (chord == fallback || !taken.Contains(chord)) return chord;
                problems.Add($"{name}: {chord} already runs a command; using {fallback}");
            }
            else problems.Add($"{name}: use a free Ctrl chord or function key; using {fallback}");
            return fallback;
        }
        var herdSection = settings.Extensions.GetValueOrDefault("herd.mode") as JsonObject;
        var herd = Read(herdSection?["leader"]?.ToString() ?? DefaultHerd, Default.Herd, "extensions.herd.mode.leader");
        var leader = Read(settings.Keys.Leader, Default.Leader, "keys.leader");
        if (leader == herd)
        {
            problems.Add("Workspace and Herd leaders must differ; using their default chords");
            leader = Default.Leader;
            herd = Default.Herd;
        }
        return new(leader, herd, settings.Keys.AltFree, settings.Keys.VimNavigation);
    }

    // A compact suffix (<leader>lg) is a sequence of letters. Whitespace-delimited
    // suffixes (<leader> left, <leader> shift+j) use the ordinary chord grammar.
    public static string Normalize(string text)
    {
        text = text.Trim();
        var token = text.StartsWith("<leader>", StringComparison.OrdinalIgnoreCase) ? "<leader>" :
            text.StartsWith("<herd>", StringComparison.OrdinalIgnoreCase) ? "<herd>" : null;
        if (token == null) return text;
        var rest = text[token.Length..];
        return rest.Length == 0 ? token : token + " " + (char.IsWhiteSpace(rest[0]) ? rest.TrimStart() : string.Join(' ', rest.ToCharArray()));
    }

    public bool TryParse(string? keys, out KeySequence sequence)
    {
        var text = Normalize(keys ?? "");
        var prefix = text.StartsWith("<leader> ", StringComparison.Ordinal) ? Leader :
            text.StartsWith("<herd> ", StringComparison.Ordinal) ? Herd : (KeyChord?)null;
        if (prefix is not { } chord) return KeySequence.TryParse(text, out sequence);
        // Use the actual physical chord. Display names depend on the keyboard layout.
        if (!KeySequence.TryParse(text[(text.IndexOf(' ') + 1)..], out sequence)) return false;
        sequence = new KeySequence([chord, .. sequence.Chords]);
        return true;
    }

    internal IEnumerable<Keybinding> Defaults(IEnumerable<Keybinding> stock)
    {
        foreach (var binding in stock)
        {
            if (VimNavigation && binding.Command == "app.toggle.lazygit")
            {
                // L must be a complete motion; keeping L G would make one unreachable.
                yield return binding with { Keys = "<leader> g" };
                continue;
            }
            if (AltFree && binding.Keys.Contains("alt+", StringComparison.OrdinalIgnoreCase))
            {
                var suffix = binding.Command switch
                {
                    "tab.moveLeft" => "[", "tab.moveRight" => "]", "tab.float.attention" => "y", "tab.scratch.new" => "shift+n",
                    "instance.switch" => "space", "instances.manage" => "i", "instances.dashboard" => "shift+d",
                    "shelf.save" => "shift+s", "shelf.manage" => "shift+b",
                    string id when id.StartsWith("tab.switchTo.", StringComparison.Ordinal) => id["tab.switchTo.".Length..],
                    _ => null
                };
                if (suffix != null) yield return binding with { Keys = "<leader> " + suffix };
                continue;
            }
            yield return binding;
        }
        if (!VimNavigation) yield break;
        foreach (var (key, side) in new[] { ("h", "left"), ("j", "below"), ("k", "above"), ("l", "right") })
        {
            yield return new($"<leader> {key}", $"block.focus.{side}", Stay: true);
            yield return new($"<leader> shift+{key}", $"block.swap.{side}", Stay: true);
        }
    }

    public static bool IsVim(string program) => ShellLaunch.ProgramName(program) is "vim" or "nvim" or "vimdiff" or "nvimdiff" or "neovim";
}
