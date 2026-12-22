using System.Text.Json.Nodes;
using System.Windows;
using OverShell.Core.Blocks;

namespace OverShell.App.Blocks;

/// <summary>The lifetime owner of a non-terminal view. Terminal sessions are owned by the existing terminal registry.</summary>
internal sealed class LiveBlock(string id, TerminalTab? terminal, IBlockContent? content, LaunchPlan? plan = null)
{
    public string Id { get; } = id;
    public TerminalTab? Terminal { get; } = terminal;
    public IBlockContent? Content { get; } = content;
    public LaunchPlan? Plan { get; set; } = plan;
    public string AppId => Plan?.App.Id ?? "terminal";
    public string Host => Plan?.App.Host ?? "terminal";
    public string? Label { get; set; }
    public string Title => Label ?? Plan?.Title ?? Terminal?.DisplayLabel ?? Plan?.App.Name ?? AppId;
    public string? ContentDirectory { get; set; }
    public string Directory => ContentDirectory ?? Terminal?.WorkingDirectory ?? Plan?.Directory ?? Environment.CurrentDirectory;
    public string? ReuseKey { get; set; } = plan?.ReuseKey;
    public bool Unread { get; set; }
    public bool Controlled { get; set; }
    public bool ControlDenied { get; set; }
    public bool Picker { get; set; }
    public JsonObject? Result { get; set; }
    public string? Recipe { get; set; }
    public FrameworkElement View => Terminal?.View ?? (FrameworkElement)Content!.View;
    public string Glyph => Plan?.App.Icon is { Length: 1 } glyph ? glyph : (Plan?.App.Icon ?? Host) switch
    {
        "browser" => "\uE774", "files" => "\uE8B7", "preview" => "\uE8A5", "diff" or "git" => "\uE8C8",
        "ui" => "\uECA5", "terminal" => "\uE756", _ => "\uECAA"
    };
    public void Focus()
    {
        if (Terminal is { } tab) tab.Surface.Focus();
        else Content!.Focus();
    }
}
