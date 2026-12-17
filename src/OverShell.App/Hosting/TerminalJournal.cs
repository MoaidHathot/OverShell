using System.Text;
using System.Text.RegularExpressions;

namespace OverShell.App.Hosting;

/// <summary>In-memory VT history, in stream order. The session lock also serializes replay/live cutover.</summary>
internal sealed partial class TerminalJournal(int capacity = 4 * 1024 * 1024)
{
    private const int Block = 16384;
    private readonly Queue<string> _blocks = new();
    private readonly StringBuilder _tail = new();
    private int _length;
    public long Bytes => (long)Volatile.Read(ref _length) * sizeof(char);
    private bool _trimmed;
    private readonly Dictionary<int, char> _modes = new();
    private string _carry = "";

    [GeneratedRegex("\u001b(?:c|\\[\\?([0-9;]{1,96})([hl]))", RegexOptions.NonBacktracking)]
    private static partial Regex ModeChanges { get; }

    private void Retire(string block)
    {
        // Long-lived TUIs turn on alternate screen, paste, focus or mouse reporting
        // only once. Remember the modes at the retained boundary, not at the live end.
        var text = _carry + block;
        foreach (Match match in ModeChanges.Matches(text))
        {
            if (match.Index + match.Length <= _carry.Length) continue;
            if (match.Value == "\u001bc") { _modes.Clear(); continue; }
            foreach (var parameter in match.Groups[1].Value.Split(';'))
                if (int.TryParse(parameter, out var mode) && mode is 1 or 6 or 7 or 12 or 25 or 47 or 1000 or 1002 or 1003 or 1004 or 1006 or 1047 or 1049 or 2004)
                    _modes[mode] = match.Groups[2].Value[0];
        }
        _carry = text[^Math.Min(104, text.Length)..];
        _length -= block.Length;
        _trimmed = true;
    }

    public void Append(string text)
    {
        var blockSize = Math.Clamp(capacity / 4, 4, Block);
        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            var n = Math.Min(blockSize - _tail.Length, remaining.Length);
            if (n < remaining.Length && char.IsHighSurrogate(remaining[n - 1])) n--;
            _tail.Append(remaining[..n]);
            _length += n;
            remaining = remaining[n..];
            if (!remaining.IsEmpty || _tail.Length >= blockSize)
            {
                _blocks.Enqueue(_tail.ToString());
                _tail.Clear();
            }
        }
        while (_length > capacity && _blocks.Count > 1)
        {
            Retire(_blocks.Dequeue());
        }
    }

    public IEnumerable<string> Replay()
    {
        if (_modes.Count > 0) yield return string.Concat(_modes.Select(p => $"\u001b[?{p.Key}{p.Value}"));
        var first = true;
        foreach (var block in _blocks)
        {
            // On overflow, prefer the beginning of a line to the middle of an escape sequence.
            var start = first && _trimmed ? block.IndexOf('\n') + 1 : 0;
            if (start < block.Length) yield return block[start..];
            first = false;
        }
        if (_tail.Length > 0) yield return _tail.ToString();
    }
}
