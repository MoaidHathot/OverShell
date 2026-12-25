using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using OverShell.App.Terminal;
using OverShell.Config;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Input;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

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
        var bytes = new System.Buffers.ArrayBufferWriter<byte>(512);
        bytes.AdvanceAfterHeader();
        using (var json = new Utf8JsonWriter(bytes)) JsonSerializer.Serialize(json, packet, Json);
        var length = bytes.WrittenCount - 4;
        if (length > MaxFrame) throw new InvalidDataException("Session frame too large");
        if (!System.Runtime.InteropServices.MemoryMarshal.TryGetArray(bytes.WrittenMemory, out var buffer)) throw new InvalidDataException("Missing frame buffer");
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(), length);
        await pipe.WriteAsync(bytes.WrittenMemory, cancellation).ConfigureAwait(false);
    }

    private static void AdvanceAfterHeader(this System.Buffers.ArrayBufferWriter<byte> bytes)
    {
        bytes.GetSpan(4).Slice(0, 4).Clear();
        bytes.Advance(4);
    }
}

// A float borrows its surface from a window in this workspace. It is live UI
// state, not a cold-start instruction or part of the terminal process.
internal sealed record LiveFloat(string? OwnerTabId, NavigationPoint Origin, bool Active, Chrome.PanelPlacement? Placement = null);

internal sealed record LiveTab(SavedTab Saved, TerminalProfile Profile, ColorScheme Scheme, bool OneShot = false,
    string? Alias = null, double? FontSize = null, string? Status = null, int? ProcessId = null,
    bool Attention = false, DateTimeOffset? WaitingSince = null, string? Message = null, bool Viewed = false,
    RuntimeBinding[]? Shortcuts = null, LiveFloat? Floating = null)
{
    [JsonIgnore] public string Id => Saved.Id ?? throw new InvalidDataException("Missing live terminal ID");
    public string? AppId { get; init; }
    public bool ControlDenied { get; init; }
    public bool Controlled { get; init; }
    // Null means this UI/host cannot vouch for its composer. No draft text travels here.
    public bool? PendingDelivery { get; init; }
    public bool UnsentDraft { get; init; }
}

internal sealed record InstanceInfo(string Name, string? Version, int? UiPid, LiveTab[] Tabs, bool Isolated, bool Temporary, string? Generation = null);

internal sealed record Packet(string Kind, string? Id = null, string? Text = null, int? X = null, int? Y = null,
    int? Protocol = null, string? Version = null, int? Pid = null, InstanceLaunch? Launch = null,
    SessionDescriptor? Descriptor = null, LiveTab? Tab = null, LiveTab[]? Tabs = null, string[]? Ids = null,
    SessionSnapshot? Layout = null, InstanceInfo[]? Instances = null, IntegrationReport? Report = null,
    TabCommand? Command = null, bool? Flag = null, string? Ticket = null, string? Error = null, EndpointInfo? Control = null,
    string? Generation = null, HostHealth? Health = null, DirectoryHost? Directory = null,
    InstanceRequest? Management = null, bool? MoveReceipts = null, string? PreviousVersion = null, bool? CanRollBack = null)
{
    [JsonIgnore] public Func<IEnumerable<string>>? Overflow { get; init; }
    // Only on the subscription's started frame. Missing means a legacy host;
    // a present but empty value supersedes any progress in the replay.
    public TerminalProgress? Progress { get; init; }
    public ProgramStatus[]? Programs { get; init; }
    public DateTimeOffset? CommandStarted { get; init; }
    public bool? SupportsProgramResume { get; init; }
    public string? ProgramTicket { get; init; }
}

/// <summary>One ordered writer per pipe. A stalled UI loses its connection, never the terminal.</summary>
internal sealed class Outbox(Stream pipe)
{
    private sealed class Frame(Packet first)
    {
        public readonly Packet First = first;
        public StringBuilder? Combined;
    }
    private readonly Lock _gate = new();
    private Frame? _tail;
    private readonly Channel<Frame> _queue = Channel.CreateBounded<Frame>(new BoundedChannelOptions(32768) { SingleReader = true });
    private long _pending;
    public long PendingBytes => Interlocked.Read(ref _pending);
    private int _closed;
    public bool IsOpen => Volatile.Read(ref _closed) == 0;

    public bool Send(Packet packet)
    {
        lock (_gate)
        {
            if (!IsOpen) return false;
            // Never wait to fill a batch. Only join bytes still queued behind the
            // writer, never across a different terminal, status change or input.
            if (packet is { Kind: "output", Text: { } text } && _tail is { First.Kind: "output" } last && last.First.Id == packet.Id &&
                (last.Combined?.Length ?? last.First.Text!.Length) + text.Length <= 32768)
            {
                (last.Combined ??= new StringBuilder(last.First.Text)).Append(text);
                if (Interlocked.Add(ref _pending, 2L * text.Length) < 128 * 1024 * 1024) return true;
            }
            else if (Interlocked.Add(ref _pending, Cost(packet)) < 128 * 1024 * 1024 && _queue.Writer.TryWrite(_tail = new Frame(packet))) return true;
        }
        Diagnostics.TraceLog.Agents.Write($"Live output queue saturated ({PendingBytes} bytes); disconnecting the stalled reader");
        Complete();
        pipe.Dispose();
        return false;
    }

    // Frames containing whole layouts are rare but cannot be allowed to build up indefinitely.
    private static long Cost(Packet packet) => 128L + (packet.Text?.Length ?? 0) * 2L +
        (packet.Programs?.Length ?? 0) * 5120L +
        (packet.Tabs?.Length ?? 0) * 4096L + (packet.Report is null ? 0 : 4096);

    public void Complete()
    {
        lock (_gate)
        {
            Interlocked.Exchange(ref _closed, 1);
            _queue.Writer.TryComplete();
        }
    }

    public async Task Pump()
    {
        try
        {
            await foreach (var frame in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                lock (_gate) if (ReferenceEquals(_tail, frame)) _tail = null;
                var packet = frame.Combined is null ? frame.First : frame.First with { Text = frame.Combined.ToString() };
                if (packet.Overflow is { } overflow)
                {
                    foreach (var chunk in overflow())
                    {
                        await LiveProtocol.Write(pipe, new("replay", packet.Id, chunk, Flag: packet.Flag)).ConfigureAwait(false);
                    }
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
