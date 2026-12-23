using System.Globalization;
using System.Text.Json.Nodes;
using OverShell.Core.Tabs;

namespace OverShell.Core.Blocks;

public sealed record Placement(string Mode = "tab", string Direction = "right", string Size = "50%",
    string Width = "80%", string Height = "75%")
{
    public static double Fraction(string value)
    {
        if (value is null || !value.EndsWith('%') || !double.TryParse(value.AsSpan(0, value.Length - 1),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent) || percent is not (>= 5 and <= 100))
            throw new ArgumentException("Size must be a percentage between 5% and 100%");
        return percent / 100;
    }

    public Placement Check()
    {
        if (Mode is not ("tab" or "split" or "floating" or "detached")) throw new ArgumentException("Expected tab, split, floating or detached");
        if (Direction is not ("left" or "right" or "above" or "below")) throw new ArgumentException("Expected left, right, above or below");
        if (Fraction(Size) > .95) throw new ArgumentException("A split must leave room for the other pane");
        Fraction(Width);
        Fraction(Height);
        return this;
    }
}

public sealed record InstancePolicy(string Scope = "new", bool Reuse = true, bool KeepAlive = true, bool Restore = true);
public sealed record IntentInput(string Type = "string", bool Required = false, JsonNode? Default = null, string? Description = null,
    string? Label = null, bool Multiline = false);
public sealed record IntentManifest(string Id, string? Name = null, string? Description = null,
    Dictionary<string, IntentInput>? Inputs = null, string? Default = null, string? Fallback = null);
public sealed record BlockConnection(string From, string Event, string To, string Action, JsonObject? Arguments = null);
public sealed record LayoutSpec(string? Id = null, string? App = null, string? Intent = null, JsonObject? Input = null,
    string? Split = null, LayoutSpec[]? Children = null, string? Size = null, string? Title = null);
public sealed record AppManifest(string Id, string Host, string? Name = null, string? Icon = null, string[]? Provides = null,
    ProcessLaunch? Process = null, string? Profile = null, string? Cwd = null, Placement? Presentation = null,
    InstancePolicy? Instance = null, TabExitBehavior OnExit = TabExitBehavior.CloseOnSuccess, JsonObject? Content = null,
    LayoutSpec? Layout = null, BlockConnection[]? Connections = null, string[]? Capabilities = null, string[]? Events = null,
    JsonObject? Input = null, bool AllowControl = true, string? Adapter = null, ProcessLaunch? DataSource = null,
    string? BrowserProfile = null, string? Accent = null);
public sealed record Companion(string Of = "self", string Key = "preview", bool Follow = true);
public sealed record CompanionWhen(string App, string? FileType = null);
public sealed record CompanionTarget(string Intent, string Placement = "right", bool Follow = true, string? Key = null);
public sealed record CompanionRule(CompanionWhen When, CompanionTarget Companion);
public sealed record CompanionDefaults(string Placement = "right", string Width = "45%", bool Activate = false,
    string BackgroundBehavior = "badge", bool PreserveState = true);
public sealed record CompanionSettings(CompanionDefaults? Defaults = null, CompanionRule[]? Rules = null);
public sealed record BlockSettings(string? Startup = null, string? NewTab = null, bool AllowRemoteWeb = false,
    bool AllowControl = true, Dictionary<string, Dictionary<string, string>>? WorkspaceDefaults = null, double FloatDim = .29,
    int SuspendAfterSeconds = 60, bool CompactHeaders = false, bool AutoHideActions = false, Dictionary<string, string>? Shortcuts = null);
public sealed record OpenBlock(string? App = null, string? Intent = null, string? Source = null, string? Cwd = null,
    JsonObject? Input = null, string? Title = null, Placement? Presentation = null, Companion? Companion = null,
    bool? Activate = null, bool New = false, JsonObject? Content = null)
{
    public TabPosition? Position { get; init; }
}

/// <summary>Capture the owner, directory and address before opening a picker or dispatching async work.</summary>
public sealed record BlockContext(string Source, string Tab, string Window, string Cwd, string? Workspace = null,
    bool Controlled = false, string? Session = null);
public sealed record LaunchPlan(AppManifest App, string Directory, JsonObject Input, Placement Placement, string? ReuseKey,
    string? Title, ProcessLaunch? Process, JsonObject? Content);

/// <summary>Host extension point. The Windows host expects a FrameworkElement; Core stays UI-independent.</summary>
public interface IBlockContent : IDisposable
{
    object View { get; }
    void Focus();
    bool Invoke(string action, JsonObject arguments) => false;
    IReadOnlyList<string> Capabilities => [];
}

public sealed record BlockHostContext(string Id, LaunchPlan Plan, Action<string, JsonObject> Emit)
{
    public bool IsPicker { get; init; }
    public bool Controlled { get; init; }
}
public sealed record BlockEvent(string Id, string Name, JsonObject Data);

public sealed record SavedBlock(string Id, string App, string Host, string? NamingId = null, string? Title = null,
    string? Directory = null, string? Path = null, string? Url = null, string? ReuseKey = null, bool Controlled = false, bool ControlDenied = false);
public sealed record SavedPage(PaneTree Root, string? Focused, Placement Placement, bool Pinned, bool Hidden, string? Name, string? ReturnTo)
{
    public string? Group { get; init; }
}
public sealed record SavedBlocks(SavedBlock[] Blocks, SavedPage[] Pages, string? Active,
    Dictionary<string, BlockLink> Links, BlockConnection[] Connections);
public interface IBlocks
{
    /// <summary>Whether the specified terminal may also be addressed through the legacy terminal control API.</summary>
    bool AllowsTerminalControl(string id) => true;
    JsonObject Execute(string operation, JsonObject arguments, bool controlled = false);
    Task<JsonObject> ExecuteAsync(string operation, JsonObject arguments, bool controlled = false, CancellationToken cancellation = default) =>
        Task.FromResult(Execute(operation, arguments, controlled));
    IDisposable RegisterHost(string name, Func<BlockHostContext, IBlockContent> create);
    event Action<BlockEvent>? Changed;
}
