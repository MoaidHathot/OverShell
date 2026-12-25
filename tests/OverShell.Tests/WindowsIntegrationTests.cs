using Microsoft.Win32;
using OverShell.App;
using OverShell.App.Hosting;
using OverShell.Config;
using OverShell.Config.Generators;
using OverShell.Core.Integrations;
using Xunit;

namespace OverShell.Tests;

public sealed class WindowsIntegrationTests
{
    [Fact]
    public void Ssh_aliases_match_terminal_stubs_preserve_case_and_never_turn_options_or_patterns_into_profiles()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var config = Path.Combine(folder.FullName, "config");
            File.WriteAllText(config, """
                Host * !private *.apps -option host? # ignore this
                Host QA-Box staging
                    HostName other.example
                    User deploy
                Host = "Build.3" QA-BOX
                Host "not a hostname" *.example
                Match host test
                Include other.config
                """);
            var profiles = SshHostGenerator.Read(@"C:\Program Files\OpenSSH\ssh.exe", [config]);
            Assert.Equal(["SSH - QA-Box", "SSH - staging", "SSH - Build.3"], profiles.Select(t => t.Name));
            Assert.Equal("\"C:\\Program Files\\OpenSSH\\ssh.exe\" QA-Box", profiles[0].CommandLine);
            var settings = Path.Combine(folder.FullName, "settings.json");
            File.WriteAllText(settings, """{"profiles":[{"name":"SSH - QA-Box","source":"Windows.Terminal.SSH","guid":"f5f81b55-b573-42c6-8c10-a8e1c45cf56b"}]}""");
            var catalog = ProfileCatalog.Load(new(), folder.FullName, folder.FullName, settings, profiles);
            Assert.Equal(profiles[0].CommandLine, catalog.FindById("f5f81b55-b573-42c6-8c10-a8e1c45cf56b")?.CommandLine);
            Assert.Equal("fallback:powershell", catalog.DefaultProfile?.Id);
            File.WriteAllText(settings, """{"disabledProfileSources":["Windows.Terminal.SSH"]}""");
            Assert.Single(ProfileCatalog.Load(new(), folder.FullName, folder.FullName, settings, profiles).Profiles);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void Explorer_registration_is_scoped_reversible_and_avoids_other_registry_entries()
    {
        var root = @"Software\OverShell-Explorer-Test-" + Guid.NewGuid().ToString("N");
        const string exe = @"C:\Apps and Tools\OverShell.exe";
        var path = root + @"\Directory\shell\OverShell.OpenHere";
        try
        {
            Assert.Contains("not registered", ExplorerMenu.Apply("status", exe, root));
            ExplorerMenu.Apply("register", exe, root);
            Assert.Contains("registered for C:", ExplorerMenu.Apply("status", exe, root));
            using (var command = Registry.CurrentUser.OpenSubKey(path + @"\command"))
                Assert.Equal($"\"{exe}\" --open-directory \"%1\\.\"", command?.GetValue(null));
            ExplorerMenu.Apply("unregister", exe, root);
            Assert.Null(Registry.CurrentUser.OpenSubKey(path));
            using (var other = Registry.CurrentUser.CreateSubKey(path)) other.SetValue(null, "user setting");
            Assert.Throws<InvalidOperationException>(() => ExplorerMenu.Apply("unregister", exe, root));
            using var unchanged = Registry.CurrentUser.OpenSubKey(path);
            Assert.Equal("user setting", unchanged?.GetValue(null));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, false); }
    }

    [Fact]
    public void Directory_launch_carries_one_literal_path_through_the_legacy_routing_protocol()
    {
        var folder = Directory.CreateTempSubdirectory("OverShell-#%TEMP% +&-");
        try
        {
            var request = InstanceLaunch.Parse(["--open-directory", Path.Combine(folder.FullName, ".")]);
            Assert.Equal(LaunchAction.Reuse, request.Action);
            var link = ProtocolRequest.Parse(Assert.Single(request.Links!));
            Assert.Equal(ProtocolAction.New, link!.Action);
            Assert.Equal(folder.FullName, link.Query["cwd"]);
            Assert.Throws<ArgumentException>(() => InstanceLaunch.Parse(["--open-directory", "."]));
        }
        finally { folder.Delete(true); }
    }
}
