using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using OverShell.App.Terminal;
using OverShell.Config;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

// Version the transport independently of both products. A hello is mandatory before any
// operation. Additive fields can be ignored; incompatible changes need a new major.
internal static class LiveProtocol
{
    public const int Major = 1;
    public const int MaxFrame = 16 * 1024 * 1024;
    internal static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static async ValueTask<Packet> Read(Stream pipe, CancellationToken cancellation = default)
    {
        var header = new byte[4];
        await pipe.ReadExactlyAsync(header, cancellation).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxFrame) throw new InvalidDataException("Invalid session frame length");
        var bytes = new byte[length];
        await pipe.ReadExactlyAsync(bytes, cancellation).ConfigureAwait(false);
        return JsonSerializer.Deserialize<Packet>(bytes, Json) ?? throw new InvalidDataException("Empty session frame");
    }

    public static async ValueTask Write(Stream pipe, Packet packet, CancellationToken cancellation = default)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(packet, Json);
        if (bytes.Length > MaxFrame) throw new InvalidDataException("Session frame too large");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await pipe.WriteAsync(header, cancellation).ConfigureAwait(false);
        await pipe.WriteAsync(bytes, cancellation).ConfigureAwait(false);
    }
}

internal sealed record LiveTab(SavedTab Saved, TerminalProfile Profile, ColorScheme Scheme, bool OneShot = false,
    string? Alias = null, double? FontSize = null, string? Status = null, int? ProcessId = null,
    bool Attention = false, DateTimeOffset? WaitingSince = null, string? Message = null, bool Viewed = false)
{
    [JsonIgnore] public string Id => Saved.Id ?? throw new InvalidDataException("Missing live terminal ID");
}

internal sealed record InstanceInfo(string Name, string? Version, int? UiPid, LiveTab[] Tabs, bool Isolated, bool Temporary, string? Generation = null);

internal sealed record Packet(string Kind, string? Id = null, string? Text = null, int? X = null, int? Y = null,
    int? Protocol = null, string? Version = null, int? Pid = null, InstanceLaunch? Launch = null,
    SessionDescriptor? Descriptor = null, LiveTab? Tab = null, LiveTab[]? Tabs = null, string[]? Ids = null,
    SessionSnapshot? Layout = null, InstanceInfo[]? Instances = null, IntegrationReport? Report = null,
    TabCommand? Command = null, bool? Flag = null, string? Ticket = null, string? Error = null, EndpointInfo? Control = null,
    string? Generation = null, HostHealth? Health = null, DirectoryHost? Directory = null,
    InstanceRequest? Management = null)
{
    [JsonIgnore] public Func<IEnumerable<string>>? Overflow { get; init; }
}

/// <summary>One ordered writer per pipe. A stalled UI loses its connection, never the terminal.</summary>
internal sealed class Outbox(Stream pipe)
{
    private readonly Channel<Packet> _queue = Channel.CreateBounded<Packet>(new BoundedChannelOptions(32768) { SingleReader = true });
    private long _pending;
    public long PendingBytes => Interlocked.Read(ref _pending);
    private int _closed;

    public bool Send(Packet packet)
    {
        if (Volatile.Read(ref _closed) != 0) return false;
        if (Interlocked.Add(ref _pending, Cost(packet)) < 128 * 1024 * 1024 && _queue.Writer.TryWrite(packet)) return true;
        Complete();
        pipe.Dispose();
        return false;
    }

    // Frames containing whole layouts are rare but cannot be allowed to build up indefinitely.
    private static long Cost(Packet packet) => 128L + (packet.Text?.Length ?? 0) * 2L +
        (packet.Tabs?.Length ?? 0) * 4096L + (packet.Report is null ? 0 : 4096);

    public void Complete()
    {
        Interlocked.Exchange(ref _closed, 1);
        _queue.Writer.TryComplete();
    }

    public async Task Pump()
    {
        try
        {
            await foreach (var packet in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                if (packet.Overflow is { } overflow)
                {
                    var restored = false;
                    foreach (var chunk in overflow())
                    {
                        restored = true;
                        await LiveProtocol.Write(pipe, new("replay", packet.Id, chunk)).ConfigureAwait(false);
                    }
                    if (!restored && packet.Text is { Length: > 0 }) await LiveProtocol.Write(pipe, packet).ConfigureAwait(false);
                }
                else await LiveProtocol.Write(pipe, packet).ConfigureAwait(false);
                Interlocked.Add(ref _pending, -Cost(packet));
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ObjectDisposedException or OperationCanceledException or JsonException)
        {
            Complete();
            pipe.Dispose();
        }
    }
}
