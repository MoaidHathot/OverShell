using System.Text;
using System.Text.Json;

namespace OverShell.Core.Shelf;

public interface IShelfProtection
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

/// <summary>One small, versioned index per scope. Output is immutable and
/// loaded separately. All writers (including MCP) lock read/change/replace.
/// A caller may close a tab only after SaveAsync returns successfully.</summary>
public sealed class ShelfStore(string directory, IShelfProtection protection)
{
    private string Index => Path.Combine(directory, "library.bin");
    private string Output(Guid key) => Path.Combine(directory, $"{key:N}.text");

    public Task<ShelfIndex> ReadAsync() => Task.Run(Read);
    private ShelfIndex Read()
    {
        byte[] bytes;
        try { bytes = ReadProtected(Index); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return new([], []); }
        var index = JsonSerializer.Deserialize<ShelfIndex>(bytes, Jsonc.SerializerOptions);
        if (index is not { Version: 1, Items: not null, Searches: not null }) throw new InvalidDataException("Unsupported saved-work library. Nothing was changed.");
        return index;
    }

    private byte[] ReadProtected(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return protection.Unprotect(bytes);
    }

    private void Install(string path, byte[] plain)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var bytes = protection.Protect(plain);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            if (!plain.AsSpan().SequenceEqual(ReadProtected(temp))) throw new IOException("Could not verify the saved copy");
            File.Move(temp, path, overwrite: true);
        }
        finally { DeleteFile(temp); }
    }

    private static void DeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* an orphan is never used to restore a tab */ }
    }

    private FileStream Lock(string file)
    {
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory, file), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    /// <summary>Hold across discovery and publication; a second renderer cannot resume the same item concurrently.</summary>
    public IDisposable Reserve(Guid id) => Lock($"{id:N}.resume");

    private async Task<ShelfIndex> Change(Func<ShelfIndex, ShelfIndex> edit, List<Guid>? prepared = null)
    {
        return await Task.Run(async () =>
        {
            FileStream gate;
            for (var n = 0; ; n++)
            {
                try { gate = Lock(".writing"); break; }
                catch (IOException) when (n < 60) { await Task.Delay(35).ConfigureAwait(false); }
            }
            using (gate)
            {
                var before = Read();
                ShelfIndex next;
                byte[] encoded;
                try
                {
                    next = edit(before);
                    encoded = JsonSerializer.SerializeToUtf8Bytes(next, Jsonc.SerializerOptions);
                    Install(Index, encoded);
                }
                catch
                {
                    // No index points at these immutable blobs yet. Once the
                    // replacement succeeds, never remove them on a read error.
                    if (prepared is not null) foreach (var key in prepared) DeleteFile(Output(key));
                    throw;
                }
                if (!encoded.AsSpan().SequenceEqual(ReadProtected(Index))) throw new IOException("Could not verify the saved library");
                var retained = next.Items.Select(i => i.Output?.Key).ToHashSet();
                foreach (var item in before.Items)
                    if (item.Output is { } old && !retained.Contains(old.Key)) DeleteFile(Output(old.Key));
                return next;
            }
        }).ConfigureAwait(false);
    }

    public Task<string> TextAsync(WorkOutput output) => Task.Run(() => Encoding.UTF8.GetString(ReadProtected(Output(output.Key))));

    public Task<ShelfIndex> SaveAsync(IReadOnlyList<SavedWork> items, IReadOnlyDictionary<Guid, CapturedOutput>? captures = null)
    {
        var prepared = new List<Guid>();
        return Change(before =>
        {
            var all = before.Items.ToDictionary(i => i.Id);
            foreach (var item in items)
            {
                var validated = item.Validate();
                if (all.TryGetValue(item.Id, out var prior) ? prior.Revision != item.Revision : item.Revision != Guid.Empty)
                    throw new InvalidOperationException("Saved work changed in another window. Refresh before saving again.");
                if (prior is null && all.Values.Any(i => i.SameTask(item.Tab)))
                    throw new InvalidOperationException("This task was already saved. Refresh before saving again.");
                var output = item.Output;
                if (captures?.TryGetValue(item.Id, out var text) == true)
                {
                    output = new(Guid.NewGuid(), text.Kind, text.Text.Length, text.Truncated, DateTimeOffset.Now);
                    prepared.Add(output.Key);
                    Install(Output(output.Key), Encoding.UTF8.GetBytes(text.Text));
                }
                else if (output is not null && output != prior?.Output) throw new InvalidOperationException("Unexpected saved output reference");
                all[item.Id] = validated with { Revision = Guid.NewGuid(), Output = output };
            }
            return before with { Items = all.Values.ToArray() };
        }, prepared);
    }

    public Task<ShelfIndex> RemoveAsync(SavedWork item) => Change(index =>
    {
        if (!index.Items.Any(i => i.Id == item.Id && i.Revision == item.Revision)) throw new InvalidOperationException("Saved work changed. Refresh before removing it.");
        return index with { Items = index.Items.Where(i => i.Id != item.Id).ToArray() };
    });

    public Task<ShelfIndex> SetSearchAsync(string name, string? query) => Change(index =>
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || query?.Length > 1024) throw new ArgumentException("Choose a short name and query");
        var searches = index.Searches.Where(s => !s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!string.IsNullOrWhiteSpace(query)) searches.Add(new(name, query));
        return index with { Searches = searches.ToArray() };
    });
}
