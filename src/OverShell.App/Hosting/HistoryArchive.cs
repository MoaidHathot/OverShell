using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace OverShell.App.Hosting;

/// <summary>Best-effort live scrollback overflow. The producer never waits for compression,
/// file I/O or a reader. A gap invalidates the older prefix, not the live stream.</summary>
internal sealed class HistoryArchive(string directory, int limitMiB) : IDisposable
{
    private sealed record Chunk(long Sequence, string Modes, string Text);
    private sealed record Location(long Sequence, long Offset, int Length, string Modes);
    private readonly Channel<Chunk> _pending = Channel.CreateBounded<Chunk>(new BoundedChannelOptions(16) { SingleReader = true });
    private readonly Lock _gate = new();
    private readonly Queue<Location> _index = new();
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly long _maxBytes = (long)limitMiB << 20;
    private FileStream? _file;
    private Task? _worker;
    private long _sequence, _stored, _size, _position;
    private long _checkpoint;
    public void Reset() => Interlocked.Exchange(ref _checkpoint, _sequence);
    private volatile bool _disposed;
    public int LimitMiB => limitMiB;
    public long Size => Interlocked.Read(ref _size);
    internal long Stored => Interlocked.Read(ref _stored);

    public void Archive(string modes, string text)
    {
        if (_disposed) return;
        _worker ??= Task.Run(Consume);
        _pending.Writer.TryWrite(new(++_sequence, modes, text));
    }

    private async Task Consume()
    {
        try
        {
            Directory.CreateDirectory(directory);
            using var file = new FileStream(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".vt"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.Delete, 1, FileOptions.DeleteOnClose | FileOptions.RandomAccess);
            using var aes = new AesGcm(_key, 16);
            await foreach (var item in _pending.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                if (_disposed) return;
                var raw = Encoding.Unicode.GetBytes(item.Text);
                var payload = new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
                if (!BrotliEncoder.TryCompress(raw, payload, out var count, quality: 1, window: 16)) continue;
                var record = new byte[28 + count];
                RandomNumberGenerator.Fill(record.AsSpan(0, 12));
                aes.Encrypt(record.AsSpan(0, 12), payload.AsSpan(0, count), record.AsSpan(28), record.AsSpan(12, 16));
                lock (_gate)
                {
                    if (_position + record.Length > _maxBytes) _position = 0;
                    if (_stored + 1 != item.Sequence) _index.Clear();
                    while (_index.TryPeek(out var old) && (_index.Count >= 1024 ||
                        old.Offset < _position + record.Length && old.Offset + old.Length > _position)) _index.Dequeue();
                    RandomAccess.Write(file.SafeFileHandle, record, _position);
                    _file = file;
                    _index.Enqueue(new(item.Sequence, _position, record.Length, item.Modes));
                    _position += record.Length;
                    Interlocked.Exchange(ref _size, Math.Max(_size, _position));
                    Interlocked.Exchange(ref _stored, item.Sequence);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Diagnostics.TraceLog.Agents.Write($"History overflow unavailable: {e.Message}");
        }
        finally { _disposed = true; _pending.Writer.TryComplete(); }
    }

    // Called on the pipe writer, not under the host or terminal lock. Stop at the
    // captured boundary even if further blocks were retired during the handoff.
    public Func<IEnumerable<string>> Snapshot()
    {
        var end = _sequence;
        return () => Read(end);
    }

    private IEnumerable<string> Read(long end)
    {
        Location[] items;
        var checkpoint = Interlocked.Read(ref _checkpoint);
        lock (_gate) items = _index.Where(i => i.Sequence > checkpoint && i.Sequence <= end).ToArray();
        if (items.Length == 0 || items[^1].Sequence != end) yield break;
        using var aes = new AesGcm(_key, 16);
        var raw = new byte[32768];
        foreach (var item in items)
        {
            var record = new byte[item.Length];
            int count;
            try
            {
                lock (_gate)
                {
                    if (_disposed || _file is null || !_index.TryPeek(out var first) || first.Sequence > item.Sequence ||
                        RandomAccess.Read(_file.SafeFileHandle, record, item.Offset) != record.Length) yield break;
                }
                var compressed = new byte[item.Length - 28];
                aes.Decrypt(record.AsSpan(0, 12), record.AsSpan(28), record.AsSpan(12, 16), compressed);
                if (!BrotliDecoder.TryDecompress(compressed, raw, out count)) yield break;
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or CryptographicException) { yield break; }
            if (item == items[0] && item.Modes.Length > 0) yield return item.Modes;
            yield return Encoding.Unicode.GetString(raw, 0, count);
        }
    }

    public void Dispose() { _disposed = true; _pending.Writer.TryComplete(); }
}
