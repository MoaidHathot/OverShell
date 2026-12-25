using OverShell.Core.Agents;

namespace OverShell.Core.Integrations;

public sealed record ClientAction(DateTimeOffset At, string Source, string Action, string Tab, string Detail)
{
    public string When => At.LocalDateTime.ToString("HH:mm:ss");
    public string Heading => $"{Source}  ·  {Action}";
}

/// <summary>Local input receipts; never part of an endpoint response, session file or program environment.</summary>
public sealed class ClientActivity
{
    private readonly List<ClientAction> _items = [];
    public IReadOnlyList<ClientAction> Items => _items;
    public void Clear() => _items.Clear();
    public static string SourceName(string? client, Guid owner)
    {
        var name = client is { Length: > 0 and <= 80 } ? ProgramText.Display(client) : "";
        return (owner == Guid.Empty ? "Local" : "MCP") + (name.Length == 0 ? "" : " · " + name);
    }

    public void Add(string label, string action, string? client, Guid owner, string text)
    {
        // Reduce the chance of retaining accidental credentials. This list is
        // deliberately a preview, not an archive of commands or responses.
        var preview = Sensitive.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase)) ? "Sensitive input hidden" :
            text.Length == 0 ? "No text" : ProgramText.Display(text.Length > 1024 ? text[..1024] + "…" : text);
        _items.Insert(0, new(DateTimeOffset.Now, SourceName(client, owner), action, ProgramText.Display(label), preview));
        if (_items.Count > 150) _items.RemoveAt(_items.Count - 1);
    }

    private static readonly string[] Sensitive = ["password", "passwd", "secret", "token", "authorization", "bearer ",
        "api_key", "api-key", "apikey", "private key", "github_pat_", "ghp_", "sk-"];
}
