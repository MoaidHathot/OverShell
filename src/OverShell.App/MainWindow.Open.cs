using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using OverShell.App.Blocks;
using OverShell.Core;
using OverShell.Core.Blocks;
using OverShell.Core.Extensibility;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow
{
    // Control callers cannot supply a chooser filename or convert a regular app to a picker.
    private sealed record PickerRequest(string Source, string? Session, string? Chooser, bool Controlled)
    {
        internal TaskCompletionSource<JsonObject> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void Cancel() => Reply.TrySetResult(new() { ["cancelled"] = true });
    }
    private readonly Dictionary<string, PickerRequest> _pickRequests = [];
    private readonly Dictionary<string, long> _serverVersions = [];
    private readonly HashSet<string> _autoPreview = [];
    private string? _offeredServer;

    private void InitializeSmartOpen()
    {
        _commands.Register("smart.open", "Open a file, directory or URL…", "Apps", async () =>
        {
            var source = CurrentBlock;
            var target = await _shell.Ui.PromptAsync("Open · path, file:line:column or URL");
            if (!string.IsNullOrWhiteSpace(target)) NotifyBlockResult(BlockRequest("smart", new() { ["source"] = source, ["target"] = target }));
        });
        _commands.Register("block.pick", "Choose files to open…", "Apps", invocation =>
        {
            var args = invocation.Arguments;
            args["source"] ??= CommandBlock(invocation);
            PickAndOpen(args);
            return true;
        });
        _commands.Register("server.preview", "Open development server beside", "Browser", () => OpenServer(CurrentBlock, "right"));
        _commands.Register("server.always", "Toggle automatic local preview for this terminal", "Browser", () =>
        {
            if (CurrentBlock is not { } id) return;
            if (!_autoPreview.Add(id)) _autoPreview.Remove(id);
            ShowStatusMessage(_autoPreview.Contains(id) ? "Auto preview on · loopback only" : "Auto preview off");
        });
        ServerPreview.Click += (_, _) =>
        {
            if (_offeredServer is not { } id) return;
            var menu = new ContextMenu { PlacementTarget = ServerPreview, Style = (Style)FindResource("ShellContextMenu") };
            foreach (var (name, mode) in new[] { ("Open beside", "right"), ("Open floating", "floating"), ("Open in a tab", "tab"), ("Always for this terminal", "always") })
            {
                var item = new MenuItem { Header = name, Style = (Style)FindResource("ShellMenuItem") };
                item.Click += (_, _) => OpenServer(id, mode);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
    }

    private async void PickAndOpen(JsonObject args)
    {
        var result = await PickResult(args, false, _workspaceLifetime.Token);
        if (NotifyBlockResult(result) && result["paths"] is JsonArray paths)
            foreach (var path in paths.Take(32)) NotifyBlockResult(BlockRequest("smart", new() { ["target"] = path?.ToString(), ["source"] = args["source"]?.ToString() }));
    }

    private JsonObject OpenSmart(JsonObject args, bool controlled)
    {
        var request = ResolveSmart(args, controlled);
        return DescribeBlock(OpenPrepared(PrepareOpen(request, controlled, false) with { Controller = Core.Integrations.ShellControl.Controller(args) }));
    }

    private OpenBlock ResolveSmart(JsonObject args, bool controlled, AppCatalog? catalog = null)
    {
        var source = SourceId(args);
        var cwd = Path.GetFullPath(Field(args, "cwd") ?? ".", source is null ? Environment.CurrentDirectory : Block(source).Directory);
        if (controlled) AppCatalog.CheckLocal(cwd);
        var target = Required(args, "target");
        catalog ??= CatalogFor(cwd);
        var open = catalog.Intents.Any(i => i.Id.Equals(target, StringComparison.OrdinalIgnoreCase)) && !File.Exists(Path.Combine(cwd, target)) && !Directory.Exists(Path.Combine(cwd, target))
            ? new OpenBlock(Intent: target, Cwd: cwd) : SmartOpen.Resolve(target, cwd, catalog.OpenRules, controlled && !catalog.Settings.AllowRemoteWeb, localFilesOnly: controlled);
        var request = args.Deserialize<OpenBlock>(Jsonc.SerializerOptions)!;
        return open with { Source = source, App = request.App ?? open.App, Presentation = request.Presentation ?? open.Presentation, Position = request.Position,
            Title = request.Title, Activate = request.Activate, New = request.New, Companion = request.Companion, Content = request.Content,
            Input = Jsonc.Merge(open.Input ?? new JsonObject(), request.Input ?? new())!.AsObject() };
    }

    private void OpenServer(string? id, string mode, bool automatic = false)
    {
        if (id is null || !_serverUrls.TryGetValue(id, out var url)) { ShowStatusMessage("No local server detected here yet"); return; }
        if (mode == "always") { _autoPreview.Add(id); mode = "right"; }
        var request = new OpenBlock(Intent: "web.browse", Source: id, Title: "Preview", Input: new() { ["url"] = url },
            Presentation: AppCatalog.CompanionPlacement(mode, "47%"), Companion: new(Key: "preview"), Activate: !automatic);
        NotifyBlockResult(BlockRequest("open", Node(request)!.AsObject()));
    }

    private void DetectServers()
    {
        foreach (var tab in Tabs)
        {
            if (!tab.IsRunning) { _serverUrls.Remove(tab.Id); continue; }
            if (tab.OutputVersion == _serverVersions.GetValueOrDefault(tab.Id)) continue;
            _serverVersions[tab.Id] = tab.OutputVersion;
            if (tab.TakeLocalServer() is not { } url || _serverUrls.GetValueOrDefault(tab.Id) == url) continue;
            _serverUrls[tab.Id] = url;
            QueueBlockEvent(tab.Id, "server.ready", new() { ["url"] = url });
            if (_autoPreview.Contains(tab.Id)) Dispatcher.BeginInvoke(() => { if (_blocks.ContainsKey(tab.Id)) OpenServer(tab.Id, "right", automatic: true); });
        }
        _offeredServer = CurrentBlock;
        if (_offeredServer is { } source && _serverUrls.TryGetValue(source, out var server))
        {
            ServerPreview.Content = "↗  :" + new Uri(server).Port;
            ServerPreview.ToolTip = server;
            ServerPreview.Visibility = Visibility.Visible;
        }
        else ServerPreview.Visibility = Visibility.Collapsed;
    }

    private async Task<JsonObject> PickResult(JsonObject args, bool controlled, CancellationToken cancellation)
    {
        var requestId = Guid.NewGuid().ToString("N");
        string? id = null, chooser = null;
        try
        {
            EnsureBlockAccess(controlled);
            cancellation.ThrowIfCancellationRequested();
            var source = SourceId(args) ?? throw new ArgumentException("No picker source");
            var origin = Block(source);
            if (controlled) CheckControl(origin);
            if (origin.Picker || _pickRequests.Values.Any(p => p.Source == source)) throw new ArgumentException("This source already has an open picker");
            var session = origin.Terminal?.SessionId;
            var intent = Field(args, "intent") ?? "files.pick";
            if (intent == "files") intent = "files.pick";
            var request = args.Deserialize<OpenBlock>(Jsonc.SerializerOptions)!;
            var seconds = Math.Clamp(args["timeoutSeconds"]?.GetValue<int>() ?? 110, 1, 115);
            var prepared = PrepareOpen(request with { Source = source, Intent = intent, New = true, Companion = null,
                Presentation = request.Presentation ?? new("floating", Width: "62%", Height: "72%"), Activate = true }, controlled, false);
            var app = prepared.Plan.App;
            if (app.Adapter == "yazi") chooser = Path.Combine(AppPaths.StateRoot, "pick-" + requestId + ".txt");
            else if (app.Host is not ("files" or "ui") && (AppCatalog.BuiltIn(app.Host) || app.Events?.Any(e => e is "submit" or "file.opened") != true))
                throw new ArgumentException("Choose a file, form or submit-capable picker provider");
            var pending = new PickerRequest(source, session, chooser, controlled);
            var block = OpenPrepared(prepared, pending);
            id = block.Id;
            _pickRequests.Add(id, pending);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _workspaceLifetime.Token);
            lifetime.CancelAfter(TimeSpan.FromSeconds(seconds));
            var answer = await pending.Reply.Task.WaitAsync(lifetime.Token);
            if (chooser is not null && File.Exists(chooser) && new FileInfo(chooser).Length < 131072)
            {
                var paths = (await File.ReadAllLinesAsync(chooser, lifetime.Token)).Where(File.Exists)
                    .Take(request.Input?["multiple"]?.GetValue<bool>() == true ? 5000 : 1).ToArray();
                if (paths.Length > 0) answer = new() { ["path"] = paths[0], ["paths"] = Node(paths) };
            }
            if (!_blocks.ContainsKey(source) || origin.Terminal?.SessionId != session || !HostConnected ||
                controlled && (!BlockControlEnabled || !Controllable(origin))) answer = new() { ["cancelled"] = true };
            answer["requestId"] = requestId;
            return answer;
        }
        catch (OperationCanceledException) { return new() { ["requestId"] = requestId, ["cancelled"] = true }; }
        catch (Exception e) when (e is not OutOfMemoryException) { return new() { ["error"] = e.Message }; }
        finally
        {
            if (id is not null) { if (!_closingBlocks) CloseBlock(id); _pickRequests.Remove(id); }
            if (chooser is not null) try { File.Delete(chooser); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _trace.Write("picker cleanup: " + e.Message); }
        }
    }
}
