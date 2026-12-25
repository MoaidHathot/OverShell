using System.Globalization;
using System.Text;

namespace OverShell.Core.Agents;

/// <summary>One OSC 7501 record. A null state means clear, and an empty id means the root.</summary>
public sealed record ProgramStatus(string Id, AgentState? State, string? App = null, string? Kind = null,
    int? Progress = null, string? Title = null, string? Message = null)
{
    public const string Reply = "\u001b]7501;?:states=idle,working,done,blocked,error:kinds=permission,question,auth\u001b\\";
    internal bool Acknowledged { get; init; }

    // https://www.superlogical.com/rex/docs/build/program-status
    public static ProgramStatus? Parse(string body, bool bel = false)
    {
        if (body.Length > 4096 - (bel ? 8 : 9) || Encoding.UTF8.GetByteCount(body) > 4096 - (bel ? 8 : 9)) return null;
        string? state = null, app = null, kind = null, msg = null, title = null;
        int? progress = null;
        var id = "";
        var text = body.AsSpan();
        foreach (var range in text.Split(':'))
        {
            var pair = text[range];
            var equals = pair.IndexOf('=');
            if (equals <= 0) continue;
            var key = pair[..equals].Trim();
            var value = pair[(equals + 1)..].Trim();
            if (key.Length > 16) return null;
            if (key is "id" && !ValidId(value)) return null; // never redirect a broken id to the root
            if (value.ContainsAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_.,+/=-")) continue;
            switch (key)
            {
                case "state": state = value.ToString(); break;
                case "id": id = value.ToString(); break;
                case "app":
                    if (value.Length > 32) return null;
                    app = Segment(value) ? value.ToString() : null;
                    break;
                case "kind": kind = value is "permission" or "question" or "auth" ? value.ToString() : null; break;
                case "progress":
                    progress = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p <= 100 ? p : null;
                    break;
                case "title":
                    if (!ProgramText.TryDecode(value, 192, out var label)) return null;
                    title = ProgramText.Display(label);
                    break;
                case "msg":
                    if (!ProgramText.TryDecode(value, 2048, out var message)) return null;
                    msg = ProgramText.Display(message);
                    break;
            }
        }
        if (state == "clear") return new(id, null);
        var activity = state switch
        {
            "idle" => AgentState.Idle, "working" => AgentState.Working, "blocked" => AgentState.Blocked,
            "done" => AgentState.Done, "error" => AgentState.Error, _ => AgentState.Unknown
        };
        return activity == AgentState.Unknown ? null : new(id, activity, app,
            activity == AgentState.Blocked ? kind : null,
            activity is AgentState.Working or AgentState.Blocked ? progress : null, title, msg);
    }

    private static bool Segment(ReadOnlySpan<char> part) => part.Length is > 0 and <= 32 &&
        !part.ContainsAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_.+-");

    private static bool ValidId(ReadOnlySpan<char> id)
    {
        if (id.Length > 128) return false;
        var depth = 0;
        foreach (var range in id.Split('/'))
            if (!Segment(id[range]) || ++depth > 8) return false;
        return depth != 0;
    }
}

/// <summary>Per terminal, in update order. No timer or screen scraping. At most 64 records.</summary>
internal sealed class ProgramRecords
{
    private const int Capacity = 64;
    private readonly List<ProgramStatus> _records = [];
    public ProgramStatus? Primary { get; private set; }
    public ProgramStatus[] Snapshot() => _records.Where(r => !r.Acknowledged).ToArray();

    public void Apply(ProgramStatus item)
    {
        if (item.State == null)
        {
            if (item.Id.Length == 0) _records.Clear();
            else
            {
                var prefix = item.Id + "/";
                _records.RemoveAll(r => r.Id == item.Id || r.Id.StartsWith(prefix, StringComparison.Ordinal));
            }
        }
        else
        {
            var index = _records.FindIndex(r => r.Id == item.Id);
            if (index >= 0) _records.RemoveAt(index);
            if (_records.Count == Capacity) _records.RemoveAt(0);
            _records.Add(item);
        }
        SelectPrimary();
    }

    public void EndJob()
    {
        _records.RemoveAll(r => r.State is AgentState.Working or AgentState.Blocked or AgentState.Idle);
        SelectPrimary();
    }

    public void Acknowledge()
    {
        for (var i = 0; i < _records.Count; i++)
            if (_records[i] is { State: AgentState.Done or AgentState.Error, Acknowledged: false } result)
                _records[i] = result with { Acknowledged = true };
        SelectPrimary();
    }

    private void SelectPrimary()
    {
        // Surface a blocked worker even if the root is idle. Newest wins ties.
        static int Priority(AgentState? state) => state switch
        {
            AgentState.Blocked => 5, AgentState.Error => 4, AgentState.Working => 3,
            AgentState.Done => 2, AgentState.Idle => 1, _ => 0
        };
        ProgramStatus? primary = null;
        foreach (var record in _records)
            if (!record.Acknowledged && Priority(record.State) >= Priority(primary?.State)) primary = record;
        if (primary is { App: null })
        {
            var key = primary.Id;
            while (key.Length != 0)
            {
                var slash = key.LastIndexOf('/');
                key = slash == -1 ? "" : key[..slash];
                if (_records.Find(r => r.Id == key)?.App is not { } parent) continue;
                primary = primary with { App = parent };
                break;
            }
        }
        Primary = primary;
    }
}
