using System.Text;

namespace OverShell.App.Hosting;

/// <summary>In-memory VT history, in stream order. The session lock also serializes replay/live cutover.</summary>
internal sealed class TerminalJournal(int capacity = 4 * 1024 * 1024)
{
    private const int Block = 16384;
    private readonly Queue<string> _blocks = new();
    private readonly StringBuilder _tail = new();
    private int _length;
    private bool _trimmed;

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
            _length -= _blocks.Dequeue().Length;
            _trimmed = true;
        }
    }

    public IEnumerable<string> Replay()
    {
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
