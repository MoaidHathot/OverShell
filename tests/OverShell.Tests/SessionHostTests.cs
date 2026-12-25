using System.Text;
using System.Threading.Channels;
using OverShell.App.Hosting;
using OverShell.App.Terminal;
using OverShell.Config;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public sealed class SessionHostTests : IAsyncLifetime
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private readonly InstanceRoots _roots;
    private readonly SessionHost _host;
    private readonly Task _run;
    private readonly List<LiveClient> _clients = [];
    private readonly Dictionary<LiveClient, Channel<Packet>> _events = [];
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(12);

    public SessionHostTests()
    {
        _roots = new(_folder.FullName, null);
        _host = new(_roots);
        _run = _host.RunAsync();
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync()
    {
        foreach (var client in _clients) client.Dispose();
        _host.Dispose();
        await _run.WaitAsync(Deadline);
        _folder.Delete(recursive: true);
    }

    private async Task<LiveClient> Open(string name, bool upgrade = false)
    {
        var client = await LiveClient.Open(_roots, new(upgrade ? LaunchAction.Upgrade : LaunchAction.Start, name), false, upgrade ? "next" : "old");
        return Listen(client);
    }

    private LiveClient Listen(LiveClient client)
    {
        _clients.Add(client);
        Assert.Equal("welcome", client.Welcome.Kind);
        var events = _events[client] = Channel.CreateUnbounded<Packet>();
        client.Received += p => events.Writer.TryWrite(p);
        client.Listen();
        return client;
    }

    private async Task<Packet> Wait(LiveClient client, string kind)
    {
        using var limit = new CancellationTokenSource(Deadline);
        while (true)
        {
            var packet = await _events[client].Reader.ReadAsync(limit.Token);
            Assert.True(packet.Error is null || kind == packet.Kind, packet.Error);
            if (packet.Kind == kind) return packet;
        }
    }

    private sealed class Shell
    {
        private readonly StringBuilder _text = new();
        public string Text { get { lock (_text) return _text.ToString(); } }
        public RemoteSession Session { get; }

        public Shell(LiveClient client, string id, bool attach)
        {
            Session = client.Session(id, new SessionDescriptor { CommandLine = "cmd.exe /d /q", WorkingDirectory = Environment.SystemDirectory }, attach);
            Session.Describe = () => new(new SavedTab { Id = id, Label = "build" }, new TerminalProfile { Id = "test", Name = "test" },
                new ColorScheme { Name = "test", Foreground = "#ffffff", Background = "#000000", Palette = [] });
            Session.OutputReceived += (_, s) => { lock (_text) _text.Append(s); };
            Session.Start(180, 30);
        }

        public async Task Until(string marker)
        {
            var start = Environment.TickCount64;
            while (!Text.Contains(marker, StringComparison.Ordinal) && Environment.TickCount64 - start < Deadline.TotalMilliseconds)
                await Task.Delay(30);
            Assert.Contains(marker, Text);
        }
    }

    private static async Task<Shell> Start(LiveClient client, string id, bool attach = false)
    {
        var shell = new Shell(client, id, attach);
        for (var i = 0; i < 300 && !shell.Session.HasStarted && shell.Session.ExitCode is null; i++) await Task.Delay(30);
        Assert.True(shell.Session.IsRunning, shell.Text);
        return shell;
    }

    [Fact]
    public void Replay_keeps_the_tail_of_large_bursts_and_never_splits_a_unicode_scalar()
    {
        var history = new TerminalJournal(1024);
        history.Append(new string('x', 8191) + "🙂scrollback\nend");
        var replay = string.Concat(history.Replay());
        Assert.True(replay.Length <= 1024);
        Assert.EndsWith("🙂scrollback\nend", replay);
        Assert.All(history.Replay(), block => Assert.Equal(block, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(block))));
    }

    [Fact]
    public async Task A_burst_of_tiny_frames_keeps_order_without_disconnect_or_cross_tab_coalescing()
    {
        using var buffer = new MemoryStream();
        var sender = new Outbox(buffer);
        for (var i = 0; i < 40000; i++) Assert.True(sender.Send(new("output", "a", "x")));
        Assert.True(sender.Send(new("output", "b", "marker")));
        Assert.True(sender.Send(new("output", "a", "after")));
        sender.Complete();
        await sender.Pump();
        Assert.Equal(0, sender.PendingBytes);
        buffer.Position = 0;
        var text = new StringBuilder();
        while (buffer.Position < buffer.Length)
        {
            var packet = await LiveProtocol.Read(buffer);
            if (packet.Id == "b") { Assert.Equal(40000, text.Length); Assert.Equal("marker", packet.Text); }
            text.Append(packet.Text);
        }
        Assert.Equal(new string('x', 40000) + "markerafter", text.ToString());
    }

    [Fact]
    public async Task Bounded_overflow_round_trips_unicode_and_never_replays_future_output()
    {
        var directory = _folder.CreateSubdirectory("archive");
        using var archive = new HistoryArchive(directory.FullName, 1);
        archive.Archive("\u001b[?2004h", "retained 🗃");
        var atAttach = archive.Snapshot();
        archive.Archive("", "future");
        for (var i = 0; i < 100 && archive.Stored != 2; i++) await Task.Delay(20);
        Assert.Equal("\u001b[?2004hretained 🗃", string.Concat(atAttach()));
        Assert.Equal("\u001b[?2004hretained 🗃future", string.Concat(archive.Snapshot()()));
        Assert.InRange(archive.Size, 1, 1024 * 1024);
        archive.Dispose();
        for (var i = 0; i < 100 && directory.GetFiles().Length > 0; i++) await Task.Delay(20);
        Assert.Empty(directory.GetFiles());
    }

    [Fact]
    public void History_rebalances_at_runtime_and_keeps_the_newest_screen()
    {
        var settings = new SessionHostSettings { MemoryMiB = 8, HistoryMiB = 4 };
        var journal = new TerminalJournal(settings.HistoryCapacity(1));
        journal.Append(new string('x', 1048576) + "latest");
        journal.Configure(settings.HistoryCapacity(40), 0, _folder.FullName);
        Assert.True(40 * journal.Bytes <= 8 * 1024 * 1024);
        Assert.EndsWith("latest", string.Concat(journal.Replay()));
        var atAttach = journal.Snapshot()!;
        journal.Append("\u001b");
        journal.Append("cnew screen");
        Assert.Equal("\u001bcnew screen", string.Concat(journal.Replay()));
        Assert.EndsWith("latest", string.Concat(atAttach()));
        Assert.Empty(_folder.GetFiles());
    }

    [Fact]
    public void Eviction_inside_a_colour_or_cursor_sequence_cannot_print_its_suffix_as_text()
    {
        foreach (var control in new[] { "\u001b[38;2;99;185;144m", "\u001b[25;71H", "\u001b[?1049h" })
        {
            for (var cut = 1; cut < control.Length; cut++)
            {
                // The oldest 32-character block ends in this control. The next
                // line is still using its attributes or private mode.
                using var history = new TerminalJournal(128);
                history.Append(new string('x', 32 - cut) + control[..cut]);
                history.Append((control[cut..] + "text\nfollowing").PadRight(120));
                Assert.StartsWith(control + "text\nfollowing", string.Concat(history.Snapshot()!()));
            }
        }
    }

    [Fact]
    public void Active_input_and_screen_modes_survive_scrollback_eviction()
    {
        var journal = new TerminalJournal(128);
        journal.Append(new string('x', 30) + "\u001b[?1049h\u001b[?2004;1004h\u001b[?1004l");
        journal.Append(new string('a', 600) + "current screen");
        var text = string.Concat(journal.Replay());
        Assert.Contains("\u001b[?1049h", text);
        Assert.Contains("\u001b[?2004h", text);
        Assert.DoesNotContain("\u001b[?1004h", text);
        Assert.EndsWith("current screen", text);
    }

    [Fact]
    public async Task A_live_rename_keeps_its_lease_and_cannot_overwrite_saved_work()
    {
        var source = await Open("work");
        var original = await Start(source, "one");
        var oldPath = _roots.For("work");
        var request = new InstanceRequest(null, source.Welcome.Generation!, InstanceOperation.Rename, "renamed");
        Directory.CreateDirectory(_roots.For("existing"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, new(LaunchAction.List), false, management: request with { Name = "existing" }));
        using var renamed = await LiveClient.Open(_roots, new(LaunchAction.List), false, management: request);
        await Wait(source, "renamed");
        Assert.Equal("renamed", source.Name);
        Assert.Equal(oldPath, _roots.For("renamed"));
        Assert.NotEqual(oldPath, _roots.For("work"));
        source.Finish(true);
        var destination = await Open("renamed");
        Assert.Equal(original.Session.ProcessId, (await Start(destination, "one", true)).Session.ProcessId);
        destination.Finish(false);
    }

    [Fact]
    public async Task Confirmation_cannot_end_a_reconnected_or_changed_workspace_and_detached_end_is_scoped()
    {
        var owner = await Open("dev");
        var original = await Start(owner, "build");
        var other = await Open("other");
        var untouched = await Start(other, "other-shell");
        async Task<DirectoryInstance> InspectDev()
        {
            using var snapshot = await LiveClient.Open(_roots, new(LaunchAction.List), false, inventory: true);
            return snapshot.Welcome.Directory!.Instances.Single(i => i.Name == "dev");
        }
        Task<LiveClient> End(DirectoryInstance snapshot) => LiveClient.Open(_roots, new(LaunchAction.List), false,
            management: InstanceRequest.ForWorkspace(null, snapshot, InstanceOperation.Terminate));
        var before = await InspectDev();
        await Start(owner, "new-job");
        await Assert.ThrowsAsync<InvalidOperationException>(() => End(before));
        owner.Finish(true);
        var detached = await InspectDev();
        Assert.Null(detached.UiPid);
        var reattached = await Open("dev");
        var resumed = await Start(reattached, "build", true);
        Assert.Equal(original.Session.ProcessId, resumed.Session.ProcessId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => End(detached));
        reattached.Finish(true);
        using var ended = await End(await InspectDev());
        var directory = _roots.For("dev");
        for (var i = 0; i < 100 && SessionHistory.List(directory).Count == 0; i++) await Task.Delay(20);
        var history = Assert.Single(SessionHistory.List(directory));
        Assert.Equal(SessionCloseReason.Closed, history.CloseReason);
        Assert.Equal(["build", "new-job"], history.Tabs.Select(t => t.Id!).Order().ToArray());
        Assert.Equal(SessionCloseReason.Closed, SessionSnapshot.Load(Path.Combine(directory, "session.json"), out _)?.CloseReason);
        using var final = await LiveClient.Open(_roots, new(LaunchAction.List), false, inventory: true);
        Assert.Equal("other", Assert.Single(final.Welcome.Directory!.Instances).Name);
        untouched.Session.WriteInput("echo still-open\r");
        await untouched.Until("still-open");
        other.Finish(false);
    }

    [Fact]
    public async Task Restart_rechecks_drafts_deliveries_and_conversation_at_disconnect_and_stop()
    {
        var ui = await Open("main");
        var original = await Start(ui, "a");
        var tab = original.Session.Describe!() with { PendingDelivery = false };
        async Task Publish(LiveTab info, string id, long seq)
        {
            ui.Send(new("publish", Tabs: [info]));
            ui.Send(new("report", "a", Report: new IntegrationReport("a", "bridge", seq, AgentState.Idle, "fixture", null, null, id, null, false)));
            ui.Send(new("ping"));
            await Wait(ui, "pong");
        }
        async Task<DirectoryInstance> Inspect()
        {
            using var snapshot = await LiveClient.Open(_roots, new(LaunchAction.List), false, inventory: true);
            return Assert.Single(snapshot.Welcome.Directory!.Instances);
        }
        Task<LiveClient> Manage(InstanceRequest request) => LiveClient.Open(_roots, new(LaunchAction.List), false, management: request);
        await Publish(tab, "one", 1);
        var space = await Inspect();
        var disconnect = InstanceRequest.ForWorkspace(null, space, InstanceOperation.Disconnect) with
            { HostUpgrade = [InstanceRequest.RestartTarget.For(Assert.Single(space.Tabs))] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Manage(disconnect));
        using var retiring = await Manage(InstanceRequest.ForWorkspace(null, space, InstanceOperation.Retire));
        await Publish(tab with { UnsentDraft = true }, "one", 2);
        Assert.True(Assert.Single((await Inspect()).Tabs).PendingInput);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Manage(disconnect));
        await Publish(tab with { PendingDelivery = true }, "one", 3);
        Assert.True(Assert.Single((await Inspect()).Tabs).PendingInput);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Manage(disconnect));
        await Publish(tab, "two", 4);
        Assert.False(Assert.Single((await Inspect()).Tabs).PendingInput);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Manage(disconnect));
        ui.Finish(true);
        var detached = await Inspect();
        var stop = InstanceRequest.ForWorkspace(null, detached, InstanceOperation.Terminate) with { HostUpgrade = disconnect.HostUpgrade };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Manage(stop));
        using var cancel = await Manage(InstanceRequest.ForWorkspace(null, detached, InstanceOperation.CancelRetirement));
        var next = await Open("main");
        var shell = await Start(next, "a", attach: true);
        Assert.Equal(original.Session.ProcessId, shell.Session.ProcessId);
        shell.Session.WriteInput("echo preserved\r");
        await shell.Until("preserved");
        next.Finish(false);
    }

    [Fact]
    public async Task Strict_attach_never_restores_a_missing_or_replaced_instance()
    {
        var request = new InstanceLaunch(LaunchAction.Attach, "work");
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, request, false));
        Assert.False(Directory.Exists(_roots.For("work")));
        var original = await Open("work");
        var session = await Start(original, "active");
        original.Send(new("ping"));
        Assert.Equal(1, (await Wait(original, "pong")).Health!.Terminals);
        original.Finish(true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, request with { Expected = "stale" }, false));
        using var reattached = await LiveClient.Open(_roots, request with { Expected = original.Welcome.Generation }, false);
        reattached.Listen();
        Assert.Equal(session.Session.ProcessId, (await Start(reattached, "active", true)).Session.ProcessId);
        reattached.Finish(false);
    }

    [Fact]
    public async Task A_host_checkpoint_keeps_agent_identity_but_never_replaces_a_clean_shutdown()
    {
        var ui = await Open("main");
        await Start(ui, "first");
        ui.Send(new("report", "first", Report: new IntegrationReport("first", "bridge", 1, AgentState.Blocked, "opencode", null, null, "restore-this", null, false)));
        await Wait(ui, "report");
        ui.Finish(true);
        using var inventory = await LiveClient.Open(_roots, new(LaunchAction.List), false, inventory: true);
        var instance = Assert.Single(inventory.Welcome.Directory!.Instances);
        Assert.Null(instance.UiPid);
        var waiting = Assert.Single(instance.Tabs);
        Assert.True(waiting.Waiting);
        Assert.Equal("1", waiting.Hint);
        Assert.Equal("first", waiting.Address.Id);
        SessionSnapshot? snapshot = null;
        for (var i = 0; i < 80 && snapshot?.Tabs.FirstOrDefault()?.SessionId != "restore-this"; i++)
        {
            await Task.Delay(30);
            snapshot = HostCheckpoint.Latest(_folder.FullName, null);
        }
        Assert.Equal("restore-this", Assert.Single(snapshot!.Tabs).SessionId);
        var closed = new SessionSnapshot { StartedAt = snapshot.StartedAt, CloseReason = SessionCloseReason.Closed };
        Assert.Same(closed, HostCheckpoint.Latest(_folder.FullName, closed));
    }

    [Fact]
    public async Task Program_and_running_command_snapshot_survive_a_live_reattach()
    {
        using var ui = await Open("main");
        var a = await Start(ui, "build");
        var script = "[Console]::Write(([string][char]27 + ']133;C' + [char]7 + [char]27 + ']7501;state=blocked:app=deploy:kind=permission:progress=23' + [char]7 + 'STATUS-READY'))";
        a.Session.WriteInput("pwsh.exe -NoLogo -NoProfile -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) + "\r");
        await a.Until("STATUS-READY");
        ui.Finish(true);
        using var next = await Open("main");
        var b = await Start(next, "build", true);
        Assert.Equal(a.Session.ProcessId, b.Session.ProcessId);
        Assert.NotNull(b.Session.InitialCommand);
        var program = Assert.Single(b.Session.InitialPrograms!);
        Assert.Equal("permission", program.Kind);
        Assert.Equal(AgentState.Blocked, program.State);
        Assert.Equal(23, program.Progress);
        next.Finish(false);
    }

    [Fact]
    public async Task A_real_shell_keeps_its_pid_state_and_scrollback_when_no_UI_is_connected()
    {
        using var ui = await Open("main");
        var a = await Start(ui, "first");
        a.Session.WriteInput("set LIVE_VALUE=12345\recho journal-marker\r");
        await a.Until("journal-marker");
        ui.Send(new("report", "first", Report: new IntegrationReport("first", "client", 3, AgentState.Blocked, "opencode", null, null, "job", null, false, RequestId: "request-1")));
        await Wait(ui, "report");
        ui.Finish(keep: true);
        using var other = await Open("main");
        var b = await Start(other, "first", true);
        Assert.Equal("request-1", (await Wait(other, "report")).Report?.RequestId);
        Assert.Equal(a.Session.ProcessId, b.Session.ProcessId);
        Assert.Contains("journal-marker", b.Text);
        b.Session.WriteInput("echo preserved-%LIVE_VALUE%\r");
        await b.Until("preserved-12345");
        other.Finish(false);
    }

    [Fact]
    public async Task Replacement_is_read_only_until_ready_and_failure_leaves_the_old_UI_in_control()
    {
        var owner = await Open("main");
        var a = await Start(owner, "shell");
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, new(LaunchAction.Upgrade, "main"), false, protocol: 999));
        using (var failed = await Open("main", true))
        {
            failed.Send(new("commit", Ticket: failed.Welcome.Ticket));
            await Wait(failed, "aborted");
            await Wait(owner, "error");
        }
        using (var crashed = await Open("main", true))
        {
            var standby = await Start(crashed, "shell", true);
            Assert.Equal(a.Session.ProcessId, standby.Session.ProcessId);
        }
        await Wait(owner, "error");
        a.Session.WriteInput("echo after-candidate-crash\r");
        await a.Until("after-candidate-crash");
        var candidate = await Open("main", true);
        var b = await Start(candidate, "shell", true);
        Assert.True(a.Session.AcceptsInput);
        Assert.False(b.Session.AcceptsInput);
        Assert.False(b.Session.RequestRedraw(180, 30));
        Assert.False(b.Session.Reply("question", "test", "wrong-owner"));
        b.Session.WriteInput("echo wrong-owner\r");
        a.Session.WriteInput("echo old-owner\r");
        await b.Until("old-owner");
        candidate.Send(new("commit", Ticket: candidate.Welcome.Ticket));
        await Wait(candidate, "committed");
        await Wait(owner, "replaced");
        Assert.False(a.Session.AcceptsInput);
        Assert.False(a.Session.RequestRedraw(180, 30));
        Assert.True(b.Session.AcceptsInput);
        Assert.Equal(a.Session.ProcessId, b.Session.ProcessId);
        Assert.DoesNotContain("wrong-owner", b.Text);
        a.Session.WriteInput("echo stale-owner\r");
        owner.Finish(false);
        b.Session.WriteInput("echo new-owner\r");
        await b.Until("new-owner");
        Assert.DoesNotContain("stale-owner", b.Text);
        candidate.Finish(false);
    }

    [Fact]
    public async Task A_user_resize_during_redraw_wins_over_the_old_size()
    {
        var owner = await Open("main");
        var shell = await Start(owner, "shell");
        shell.Session.WriteInput("echo awaiting-resize\r");
        await shell.Until("awaiting-resize");
        Assert.True(shell.Session.RequestRedraw(180, 30));
        shell.Session.Resize(137, 41);
        // Ask the actual attached console after the deferred restore is due.
        await Task.Delay(350);
        var before = shell.Text.Length;
        shell.Session.WriteInput("mode con\recho inspected-grid\r");
        await shell.Until("inspected-grid");
        var report = shell.Text[before..];
        Assert.Contains("137", report);
        Assert.Contains("41", report);
        owner.Finish(false);
    }

    [Fact]
    public async Task A_failed_renderer_releases_the_connection_and_an_immediate_attach_keeps_the_process()
    {
        var old = await Open("work");
        var shell = await Start(old, "test");
        shell.Session.OutputReceived += (_, _) => throw new InvalidOperationException("renderer stopped");
        shell.Session.WriteInput("echo caused-callback\r");
        var lost = await _events[old].Reader.ReadAsync().AsTask().WaitAsync(Deadline);
        Assert.Equal("lost", lost.Kind);
        Assert.False(shell.Session.IsRunning);
        Assert.Null(shell.Session.ExitCode); // disconnection is not evidence of process exit
        Assert.False(old.Send(new("input", "test", "echo must-not-be-delivered\r")));
        using var check = await LiveClient.Open(_roots, new(LaunchAction.List), false, inventory: true);
        Assert.Null(Assert.Single(check.Welcome.Directory!.Instances).UiPid);
        var restored = await Open("work");
        Assert.Equal(shell.Session.ProcessId, (await Start(restored, "test", true)).Session.ProcessId);
        restored.Finish(false);
    }

    [Fact]
    public async Task Failed_move_during_staging_returns_the_entire_batch_to_the_source()
    {
        var source = await Open("work");
        var destination = await Open("target");
        var a = await Start(source, "a");
        var b = await Start(source, "b");
        await Start(destination, "existing");
        source.Send(new("move", "target", Ids: ["a", "b"], Generation: destination.Welcome.Generation));
        await Wait(destination, "offer");
        await Start(destination, "a", true);
        destination.Dispose();
        await Wait(source, "error");
        a.Session.WriteInput("echo retained-a\r");
        b.Session.WriteInput("echo retained-b\r");
        await Task.WhenAll(a.Until("retained-a"), b.Until("retained-b"));
        using var view = await LiveClient.Open(_roots, new(LaunchAction.List), false, inventory: true);
        var inventory = view.Welcome.Directory!.Instances;
        Assert.Equal(2, inventory.Single(i => i.Name == "work").Tabs.Count);
        Assert.Equal("existing", Assert.Single(inventory.Single(i => i.Name == "target").Tabs).Address.Id);
        source.Finish(false);
    }

    [Fact]
    public async Task Simultaneous_preference_edits_preserve_other_windows_values_and_comments()
    {
        var file = Path.Combine(_folder.FullName, "settings.jsonc");
        File.WriteAllText(file, "{\n  // keep me\n  \"tabs\": {}\n}\n");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            Assert.True(SettingsFiles.SetAt(file, ["tabs", $"edit{i}"], "true", "test", out var reason), reason);
        })));
        var settings = Core.Jsonc.ReadFile(file, out _);
        Assert.Equal(8, settings!["tabs"]!.AsObject().Count);
        Assert.Contains("// keep me", File.ReadAllText(file));
    }

    [Fact]
    public void Recovery_uses_a_valid_backup_when_primary_is_missing_or_incomplete()
    {
        var backup = new SessionSnapshot { SavedAt = DateTimeOffset.Now, Tabs = [new SavedTab { Label = "saved" }] };
        var path = Path.Combine(_folder.FullName, HostCheckpoint.FileName);
        Assert.True(backup.Save(path + ".bak", out _));
        Assert.Equal("saved", HostCheckpoint.Latest(_folder.FullName, null)?.Tabs.Single().Label);
        File.WriteAllText(path, """{"tabs":null}""");
        Assert.Equal("saved", HostCheckpoint.Latest(_folder.FullName, null)?.Tabs.Single().Label);
        var newer = new SessionSnapshot { SavedAt = backup.SavedAt.AddSeconds(1) };
        Assert.Same(newer, HostCheckpoint.Latest(_folder.FullName, newer));
    }

    [Fact]
    public void Exact_block_reset_and_tail_rebudgeting_do_not_resurrect_old_output()
    {
        using var journal = new TerminalJournal(128);
        journal.Append(new string('x', 31) + "\u001b");
        journal.Append("cnew");
        Assert.Equal("\u001bcnew", string.Concat(journal.Replay()));
        journal.Append(new string('a', 20) + "🙂last");
        journal.Configure(7, 0, _folder.FullName);
        Assert.True(journal.Bytes <= 14);
        Assert.EndsWith("🙂last", string.Concat(journal.Replay()));
    }

    [Fact]
    public async Task Quarantine_releases_the_public_name_before_recursive_cleanup_and_keeps_a_reused_path()
    {
        var original = _folder.CreateSubdirectory("retry").FullName;
        var marker = Path.Combine(original, ".live.lock");
        File.WriteAllText(marker, "cancelled");
        var gate = new Lock();
        await SessionHost.RetireTemporaryAsync(original, "cancelled", gate, () =>
        {
            Assert.True(gate.IsHeldByCurrentThread);
            Assert.False(Directory.Exists(original));
            Assert.True(Directory.Exists(original + ".retired-cancelled"));
            Directory.CreateDirectory(original);
            File.WriteAllText(marker, "second-attempt");
        });
        Assert.Equal("second-attempt", File.ReadAllText(marker));
        Assert.False(Directory.Exists(original + ".retired-cancelled"));
    }

    [Fact]
    public async Task Temporary_cleanup_retries_locked_files_without_deleting_a_new_lease()
    {
        var path = _folder.CreateSubdirectory("transient").FullName;
        var marker = Path.Combine(path, ".live.lock");
        File.WriteAllText(marker, "first");
        Task cleanup;
        using (File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            cleanup = SessionHost.RetireTemporaryAsync(path, "first");
            Assert.False(cleanup.IsCompleted);
        }
        await cleanup.WaitAsync(Deadline);
        Assert.False(Directory.Exists(path));
        Directory.CreateDirectory(path);
        File.WriteAllText(marker, "next");
        await SessionHost.RetireTemporaryAsync(path, "first");
        Assert.Equal("next", File.ReadAllText(marker));
    }

    [Fact]
    public async Task A_recycled_destination_name_cannot_take_an_in_flight_project()
    {
        var source = await Open("source");
        var shell = await Start(source, "one");
        var target = await Open("dest");
        var generation = target.Welcome.Generation;
        target.Finish(false);
        var replacement = await Open("dest");
        Assert.NotEqual(generation, replacement.Welcome.Generation);
        source.Send(new("move", "dest", Ids: ["one"], Generation: generation));
        source.Send(new("ping"));
        var next = await _events[source].Reader.ReadAsync().AsTask().WaitAsync(Deadline);
        Assert.Equal("error", next.Kind);
        shell.Session.WriteInput("echo still-mine\r");
        await shell.Until("still-mine");
        source.Finish(false);
        replacement.Finish(false);
    }

    [Fact]
    public async Task Routed_move_waits_for_commit_and_returns_a_cancelled_offers_reason()
    {
        var source = await Open("work");
        var target = await Open("home");
        var original = await Start(source, "build");
        await Start(target, "existing");
        var move = new InstanceLaunch(LaunchAction.MoveTab, "work", Destination: "home", SourceTab: "build");
        var request = LiveClient.Open(_roots, move, false);
        var dispatch = await Wait(source, "activate");
        Assert.NotNull(dispatch.Ticket);
        source.Send(new("move", "home", Ids: ["build"], Generation: dispatch.Generation, Ticket: dispatch.Ticket));
        var offer = await Wait(target, "offer");
        Assert.False(request.IsCompleted);
        target.Send(new("abort", Ticket: offer.Ticket, Text: "Cancelled by destination"));
        var cancelled = await Assert.ThrowsAsync<InvalidOperationException>(() => request.WaitAsync(Deadline));
        Assert.Equal("Cancelled by destination", cancelled.Message);
        await Wait(source, "error");
        await Wait(target, "aborted");
        original.Session.WriteInput("echo retained-after-abort\r");
        await original.Until("retained-after-abort");

        var retry = LiveClient.Open(_roots, move, false);
        var next = await Wait(source, "activate");
        Assert.NotEqual(dispatch.Ticket, next.Ticket);
        // A delayed response to an older request cannot complete the new one.
        source.Send(new("move", "home", Ids: ["build"], Generation: dispatch.Generation, Ticket: dispatch.Ticket));
        await Wait(source, "error");
        source.Send(new("move", "home", Ids: ["build"], Generation: next.Generation, Ticket: next.Ticket));
        var replacement = await Wait(target, "offer");
        var moved = await Start(target, "build", true);
        Assert.False(retry.IsCompleted);
        target.Send(new("commit", Ticket: replacement.Ticket));
        using var receipt = await retry.WaitAsync(Deadline);
        Assert.Equal("ok", receipt.Welcome.Kind);
        Assert.Equal(original.Session.ProcessId, moved.Session.ProcessId);
        await Wait(source, "moved");
        source.Finish(false);
        target.Finish(false);
    }

    [Fact]
    public async Task Cancelling_a_move_caller_during_staging_revokes_the_offer()
    {
        var source = await Open("work");
        var target = await Open("home");
        var original = await Start(source, "build");
        await Start(target, "existing");
        using var cancellation = new CancellationTokenSource();
        var pending = LiveClient.Open(_roots, new(LaunchAction.Merge, "work", Destination: "home"), false, cancellation: cancellation.Token);
        var dispatch = await Wait(source, "activate");
        source.Send(new("move", "home", Ids: ["build"], Generation: dispatch.Generation, Ticket: dispatch.Ticket));
        var offer = await Wait(target, "offer");
        await Start(target, "build", true);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(Deadline));
        Assert.Equal(offer.Ticket, (await Wait(target, "aborted")).Ticket);
        target.Send(new("commit", Ticket: offer.Ticket));
        target.Send(new("ping"));
        await Wait(target, "pong");
        original.Session.WriteInput("echo retained-after-cancel\r");
        await original.Until("retained-after-cancel");
        source.Finish(false);
        target.Finish(false);
    }

    [Fact]
    public async Task Parking_releases_input_and_collect_or_explicit_stop_is_bound_to_the_reviewed_terminal()
    {
        var source = await Open("main");
        var a = await Start(source, "parked-a");
        await Start(source, "parked-b");
        var resident = await Start(source, "stays");
        source.Send(new("park", Generation: "stale", Ids: ["parked-a"]));
        await Wait(source, "error");
        Assert.True(a.Session.AcceptsInput);
        source.Send(new("park", Generation: source.Welcome.Generation, Ids: ["parked-a", "parked-b"]));
        await Wait(source, "moved");
        Assert.False(a.Session.AcceptsInput);
        Assert.True(resident.Session.AcceptsInput);
        using var inspect = await LiveClient.Open(_roots, new(LaunchAction.List), false, inventory: true);
        var parked = inspect.Welcome.Directory!.Instances.Single(i => i.Parked);
        Assert.Null(parked.UiPid);
        var target = await Open("target");
        var ticket = Guid.NewGuid().ToString("N");
        target.Send(new("collect", parked.Name, Generation: parked.Generation, Ticket: ticket, Ids: ["parked-a"]));
        Assert.Equal(ticket, (await Wait(target, "offer")).Ticket);
        var attached = await Start(target, "parked-a", true);
        Assert.False(attached.Session.AcceptsInput);
        target.Send(new("commit", Ticket: ticket));
        await Wait(target, "committed");
        Assert.True(attached.Session.AcceptsInput);
        Assert.Equal(a.Session.ProcessId, attached.Session.ProcessId);
        var stale = InstanceRequest.ForWorkspace(null, parked, InstanceOperation.CloseSavedTab) with { Name = "parked-b" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, new(LaunchAction.List), false, management: stale));
        using var refreshed = await LiveClient.Open(_roots, new(LaunchAction.List), false, inventory: true);
        var current = refreshed.Welcome.Directory!.Instances.Single(i => i.Parked);
        var request = InstanceRequest.ForWorkspace(null, current, InstanceOperation.CloseSavedTab) with { Name = "parked-b" };
        using var end = await LiveClient.Open(_roots, new(LaunchAction.List), false, management: request);
        target.Send(new("list"));
        Assert.DoesNotContain((await Wait(target, "list")).Instances!, i => i.Name == parked.Name);
        source.Finish(false);
        target.Finish(false);
    }

    [Fact]
    public async Task Splitting_stages_only_the_selected_live_processes_then_changes_the_input_owner_once()
    {
        var source = await Open("main");
        var a = await Start(source, "a");
        var b = await Start(source, "b");
        var c = await Start(source, "c");
        var first = a.Session.Describe!();
        var shortcut = new Core.Input.RuntimeBinding(Guid.NewGuid(), "a", new("ctrl+alt+f5", "tab.activate"), false);
        source.Send(new("publish", "c", Tabs: [first with { Alias = "compile", Shortcuts = [shortcut], Saved = first.Saved with { Detached = true } },
            b.Session.Describe!(), c.Session.Describe!()]));
        source.Send(new("split", Ids: ["a", "c"], Generation: source.Welcome.Generation));
        var offer = await Wait(source, "startSplit");
        Assert.Equal(2, WorkspaceIdentity.Number(offer.Id!));
        source.Send(new("list"));
        var pending = await Wait(source, "list");
        Assert.True(pending.Health?.Capabilities?.MoveToNewWindow);
        Assert.Equal(0, pending.Health?.BackgroundWorkspaces);
        Assert.Equal("main", Assert.Single(pending.Instances!).Name);
        var claim = Claim(offer);
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, claim with { MoveTicket = null }, false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, claim with { MoveTicket = Guid.NewGuid().ToString("N") }, false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, claim with { Expected = "stale" }, false));
        var target = Listen(await LiveClient.Open(_roots, claim, false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, claim, false));
        Assert.Equal("c", target.Welcome.Text);
        Assert.Collection(target.Welcome.Tabs!, t =>
        {
            Assert.Equal("a", t.Id);
            Assert.Equal("compile", t.Alias);
            Assert.Equal(shortcut.Id, Assert.Single(t.Shortcuts!).Id);
            Assert.False(t.Saved.Detached);
        }, t => Assert.Equal("c", t.Id));
        var movedA = await Start(target, "a", true);
        var movedC = await Start(target, "c", true);
        Assert.False(movedA.Session.AcceptsInput);
        Assert.False(movedC.Session.AcceptsInput);
        Assert.True(a.Session.AcceptsInput);
        a.Session.WriteInput("set split_fixture=preserved\recho still-here\r");
        await movedA.Until("still-here");
        target.Send(new("commit", Ticket: offer.Ticket));
        await Wait(target, "committed");
        await Wait(source, "moved");
        Assert.False(a.Session.AcceptsInput);
        Assert.False(c.Session.AcceptsInput);
        Assert.True(b.Session.AcceptsInput);
        Assert.True(movedA.Session.AcceptsInput);
        Assert.True(movedC.Session.AcceptsInput);
        Assert.Equal(a.Session.ProcessId, movedA.Session.ProcessId);
        Assert.Equal(c.Session.ProcessId, movedC.Session.ProcessId);
        movedA.Session.WriteInput("echo split-%split_fixture%\r");
        await movedA.Until("split-preserved");
        source.Send(new("cancelSplit", Ticket: offer.Ticket)); // stale cancellation after commit
        source.Send(new("list"));
        var after = (await Wait(source, "list")).Instances!;
        Assert.Equal(2, after.Length);
        Assert.Equal(["a", "c"], after.Single(i => i.Generation == offer.Generation).Tabs.Select(t => t.Id));
        Assert.Equal("b", Assert.Single(after.Single(i => i.Name == "main").Tabs).Id);
        target.Finish(false);
        source.Finish(false);
    }

    private static InstanceLaunch Claim(Packet offer) =>
        InstanceLaunch.Parse(["--attach", offer.Id!, "--expect", offer.Generation!, "--receive-tabs", offer.Ticket!]);

    [Fact]
    public async Task A_cancelled_or_failed_new_window_cannot_steal_input_or_overwrite_saved_work()
    {
        var source = await Open("main");
        var original = await Start(source, "a");
        var other = await Start(source, "b");
        var saved = Path.Combine(Directory.CreateDirectory(_roots.For("saved")).FullName, "session.json");
        File.WriteAllText(saved, "untouched");
        var request = new Packet("split", "review", Ids: ["a", "b"], Generation: source.Welcome.Generation);
        source.Send(request with { Id = "saved" });
        Assert.Contains("saved work", (await Wait(source, "error")).Error);
        Assert.Equal("untouched", File.ReadAllText(saved));
        source.Send(request with { Ids = ["a", "missing"] });
        await Wait(source, "error");
        Assert.False(Directory.Exists(_roots.For("review")));
        source.Send(request);
        var first = await Wait(source, "startSplit");
        source.Send(new("cancelSplit", Ticket: first.Ticket, Text: "launch failed"));
        Assert.Equal("launch failed", (await Wait(source, "error")).Error);
        await WaitUntilRetired();
        source.Send(request);
        var retry = await Wait(source, "startSplit");
        Assert.NotEqual(first.Generation, retry.Generation);
        await Assert.ThrowsAsync<InvalidOperationException>(() => LiveClient.Open(_roots, Claim(first), false));
        var target = Listen(await LiveClient.Open(_roots, Claim(retry), false));
        var staged = await Start(target, "a", true);
        target.Send(new("commit", Ticket: retry.Ticket)); // missing b
        await Wait(target, "aborted");
        await Wait(source, "error");
        Assert.False(staged.Session.AcceptsInput);
        await WaitUntilRetired();
        source.Send(request);
        var third = await Wait(source, "startSplit");
        var abandoned = Listen(await LiveClient.Open(_roots, Claim(third), false));
        await Start(abandoned, "b", true);
        abandoned.Dispose();
        await Wait(source, "error");
        await WaitUntilRetired();
        Assert.True(original.Session.AcceptsInput && other.Session.AcceptsInput);
        original.Session.WriteInput("echo still-mine\r");
        await original.Until("still-mine");
        source.Send(new("list"));
        Assert.Equal(2, Assert.Single((await Wait(source, "list")).Instances!).Tabs.Length);
        source.Finish(false);

        async Task WaitUntilRetired()
        {
            for (var i = 0; i < 100 && Directory.Exists(_roots.For("review")); i++) await Task.Delay(50);
            Assert.False(Directory.Exists(_roots.For("review")));
        }
    }

    [Fact]
    public async Task Disconnecting_the_source_revokes_a_staged_new_window_and_keeps_its_shell_attachable()
    {
        var source = await Open("main");
        var original = await Start(source, "build");
        source.Send(new("split", Ids: ["build"], Generation: source.Welcome.Generation));
        var offer = await Wait(source, "startSplit");
        var target = Listen(await LiveClient.Open(_roots, Claim(offer), false));
        var view = await Start(target, "build", true);
        source.Finish(true);
        await Wait(target, "aborted");
        target.Send(new("commit", Ticket: offer.Ticket));
        Assert.False(view.Session.AcceptsInput);
        var restored = await Open("main");
        var shell = await Start(restored, "build", true);
        Assert.Equal(original.Session.ProcessId, shell.Session.ProcessId);
        Assert.True(shell.Session.AcceptsInput);
        restored.Finish(false);
    }

    [Fact]
    public async Task Moving_a_project_commits_all_selected_terminals_and_preserves_the_rest()
    {
        var source = await Open("work");
        var target = await Open("personal");
        var one = await Start(source, "one");
        var two = await Start(source, "two");
        var three = await Start(source, "three");
        source.Send(new("move", "personal", Ids: ["one", "two"]));
        var offer = await Wait(target, "offer");
        var first = await Start(target, "one", true);
        var second = await Start(target, "two", true);
        Assert.False(first.Session.AcceptsInput);
        Assert.True(one.Session.AcceptsInput);
        target.Send(new("commit", Ticket: offer.Ticket));
        await Wait(target, "committed");
        await Wait(source, "moved");
        Assert.False(one.Session.AcceptsInput);
        Assert.True(three.Session.AcceptsInput);
        Assert.True(first.Session.AcceptsInput);
        Assert.Equal(one.Session.ProcessId, first.Session.ProcessId);
        Assert.Equal(two.Session.ProcessId, second.Session.ProcessId);
        three.Session.WriteInput("echo stayed-here\r");
        await three.Until("stayed-here");
        source.Finish(false);
        first.Session.WriteInput("echo moved-here\r");
        await first.Until("moved-here");
        target.Finish(false);
    }
}
