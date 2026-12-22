using OverShell.Core;
using OverShell.Core.Input;
using OverShell.Core.Modes;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public sealed class KeyProfileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(_root, true);
    private string FileAt(string filename, string text)
    {
        var path = Path.Combine(_root, filename);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static BoundCommand? Resolve(KeybindingMap map, string text)
    {
        Assert.True(KeySequence.TryParse(text, out var sequence));
        var dispatcher = new KeySequenceDispatcher(map, TimeSpan.FromSeconds(3));
        KeyDecision? result = null;
        foreach (var chord in sequence.Chords) result = dispatcher.Feed(chord, DateTimeOffset.UnixEpoch);
        return result?.Command;
    }

    [Fact]
    public void Alt_free_profile_keeps_every_stock_command_reachable_including_with_a_full_starter_file()
    {
        var defaults = KeybindingMap.Load(null);
        var copy = FileAt("keybindings.jsonc", EmbeddedResources.Read("keybindings.jsonc"));
        var map = KeybindingMap.LoadFor(new() { Keys = new() { AltFree = true, VimNavigation = true } }, copy);
        Assert.Empty(map.Problems);
        Assert.Equal("defaults", Resolve(map, "ctrl+v")?.Source);
        Assert.Equal("defaults", Resolve(map, "shift+enter")?.Source);
        Assert.DoesNotContain(map.Bindings.Keys, k => k.Chords.Any(c => c.Modifiers.HasFlag(ChordModifiers.Alt)));
        Assert.Empty(defaults.Bindings.Values.Select(x => x.Command).Except(map.Bindings.Values.Select(x => x.Command)));
        for (var n = 1; n <= 9; n++) Assert.Equal($"tab.switchTo.{n}", Resolve(map, $"ctrl+shift+; {n}")?.Command);
        Assert.Equal("instance.switch", Resolve(map, "ctrl+shift+; space")?.Command);
        Assert.Equal("app.toggle.lazygit", Resolve(map, "ctrl+shift+; g")?.Command);
        Assert.Equal("app.toggle.lazygit", Resolve(defaults, "ctrl+shift+; l g")?.Command);
        Assert.Equal("help.keys", Resolve(map, "ctrl+shift+/")?.Command);
        Assert.Null(Resolve(defaults, "ctrl+shift+; h"));
    }

    [Fact]
    public void A_generated_file_inherits_stock_entries_while_deliberate_overrides_remain_personal()
    {
        var file = Path.Combine(_root, "keybindings.jsonc");
        SettingsFiles.WriteDefault(file, "keybindings.jsonc", "tests");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"clipboard.paste\"", "\"my.paste\""));
        var settings = new AppSettings { Keys = new() { AltFree = true, VimNavigation = true } };
        var map = KeybindingMap.LoadFor(settings, file, [new("ctrl+shift+d", "my.duplicate")]);
        Assert.Equal("my.duplicate", Resolve(map, "ctrl+shift+d")?.Command);
        Assert.Equal("my.paste", Resolve(map, "ctrl+v")?.Command);
        Assert.Equal("keybindings.jsonc", Resolve(map, "ctrl+v")?.Source);
        Assert.Null(Resolve(map, "alt+1"));
        File.WriteAllText(file, """[{"keys":"alt+1","command":"tab.switchTo.1"},{"keys":"ctrl+v","command":"clipboard.paste"}]""");
        var explicitMap = KeybindingMap.LoadFor(settings, file);
        Assert.Equal("tab.switchTo.1", Resolve(explicitMap, "alt+1")?.Command);
        Assert.Equal("keybindings.jsonc", Resolve(explicitMap, "ctrl+v")?.Source);
    }

    [Fact]
    public void Configured_leaders_distinguish_the_extra_ISO_backslash_and_copy_the_right_key()
    {
        var map = KeybindingMap.LoadFor(new() { Keys = new() { Leader = "ctrl+oembackslash" } }, null);
        Assert.Empty(map.Problems);
        Assert.Equal("app.choose", Resolve(map, "ctrl+oembackslash a")?.Command);
        Assert.Equal("app.choose", Resolve(map, map.FirstChordFor("app.choose")!)?.Command);
        Assert.Null(Resolve(map, "ctrl+oem5 a"));
    }

    [Fact]
    public void Leaders_expand_on_each_load_across_stock_modes_apps_and_user_bindings_with_late_precedence()
    {
        FileAt("modes/test.lua", "overshell.keymap.set('<leader>vt', 'app.open.terminal')");
        FileAt("modes/log.jsonc", """{"id":"log", "name":"Log", "keys":"<leader> v l", "open":[{"app":"builtin.log"}]}""");
        var modes = ModeCatalog.Load(_root);
        var settings = AppSettings.Load(FileAt("settings.jsonc", """
            {"keys":{"leader":"ctrl+shift+period", "vimNavigation":true,"altFree":true},
             "extensions":{"herd.mode":{"leader":"ctrl+shift+f10"}}}
            """));
        var keys = FileAt("keybindings.jsonc", """
            [{"keys":"<leader> h","command":"unbound"},{"keys":"<leader> j","command":"mine"},
             {"keys":"<herd> i","command":"my-inbox"},{"keys":"alt+3","command":"user-alt"}]
            """);
        var map = KeybindingMap.LoadFor(settings, keys, [..modes.Keys, new("<herd> i", "inbox.open"), new("<leader> v b", "app.open.browser")]);
        Assert.Empty(map.Problems);
        Assert.Null(Resolve(map, "ctrl+shift+; e"));
        Assert.Equal("mode.review", Resolve(map, "ctrl+shift+. e")?.Command);
        Assert.Equal("mode.log", Resolve(map, "ctrl+shift+. v l")?.Command);
        Assert.Equal("app.open.terminal", Resolve(map, "ctrl+shift+. v t")?.Command);
        Assert.Equal("app.open.browser", Resolve(map, "ctrl+shift+. v b")?.Command);
        Assert.Equal("my-inbox", Resolve(map, "ctrl+shift+f10 i")?.Command);
        Assert.Equal("user-alt", Resolve(map, "alt+3")?.Command);
        Assert.Null(Resolve(map, "ctrl+shift+. h"));
        Assert.Equal("mine", Resolve(map, "ctrl+shift+. j")?.Command);
        Assert.Equal("block.swap.above", Resolve(map, "ctrl+shift+. shift+k")?.Command);
        Assert.True(Resolve(map, "ctrl+shift+. l")!.Stay);
        foreach (var letter in new[] { "space", "h", "j", "k", "l", "ctrl+h", "ctrl+j", "ctrl+k", "ctrl+l" }) Assert.Null(Resolve(map, letter));
    }

    [Theory]
    [InlineData("space")]
    [InlineData("a")]
    [InlineData("shift+j")]
    [InlineData("ctrl+shift+k")]
    [InlineData("ctrl+shift+p")]
    [InlineData("ctrl+shift+oem2")]
    [InlineData("ctrl+shift+; p")]
    [InlineData("alt+h")]
    public void A_typing_key_collision_or_reserved_leader_cannot_swallow_terminal_input(string key)
    {
        var map = KeybindingMap.LoadFor(new() { Keys = new() { Leader = key, AltFree = true } }, null);
        Assert.NotEmpty(map.Problems);
        Assert.Equal(KeyProfile.Default.Leader, map.Profile.Leader);
        Assert.Equal("block.split.right", Resolve(map, "ctrl+shift+; r")?.Command);
        Assert.Equal("palette.commands", Resolve(map, "ctrl+shift+p")?.Command);
        Assert.Null(Resolve(map, "space"));
    }

    [Theory]
    [InlineData("nvim.exe", true)]
    [InlineData(@"C:\Tools\Vim\VIM.EXE", true)]
    [InlineData("vimdiff", true)]
    [InlineData("nvim-qt-launcher.exe", false)]
    [InlineData("powershell", false)]
    public void Only_editor_image_names_enable_the_Vim_guard(string program, bool expected) => Assert.Equal(expected, KeyProfile.IsVim(program));
}
