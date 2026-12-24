using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using OverShell.App.Hosting;
using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public class UiUpdateTests
{
    [Fact]
    public async Task Nuget_folder_feed_and_flat_releases_share_one_picker_and_keep_the_root_as_source()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var versions = dir.CreateSubdirectory("overshell");
            var nested = versions.CreateSubdirectory("0.13.0");
            var file = Path.Combine(nested.FullName, "overshell.0.13.0.nupkg");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("OverShell.nuspec").Open()))
                writer.Write("<package><metadata><id>OverShell</id><version>0.13.0</version></metadata></package>");
            var settings = new UpdateSettings { LocalFeed = dir.FullName };
            var item = Assert.Single(await UpdateCatalog.DiscoverAsync(settings));
            Assert.Equal("0.13.0", item.Version);
            Assert.Equal(dir.FullName, item.Source);
            File.Copy(file, Path.Combine(dir.FullName, "OverShell.0.13.0.nupkg"));
            Assert.Single(await UpdateCatalog.DiscoverAsync(settings));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task An_offline_feed_is_inspected_without_installing_and_a_preferred_prerelease_can_be_pinned()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var version in new[] { "1.2.0", "1.10.0", "1.11.0-beta.2", "1.11.0-beta.10" })
            {
                using var zip = ZipFile.Open(Path.Combine(dir.FullName, $"OverShell.{version}.nupkg"), ZipArchiveMode.Create);
                using var writer = new StreamWriter(zip.CreateEntry("OverShell.nuspec").Open());
                writer.Write($"<package><metadata><id>OverShell</id><version>{version}</version><releaseNotes>Faster reconnect</releaseNotes></metadata></package>");
            }
            var stable = await UpdateCatalog.DiscoverAsync(new() { LocalFeed = dir.FullName });
            Assert.Equal(["1.10.0", "1.2.0"], stable.Select(r => r.Version));
            var all = await UpdateCatalog.DiscoverAsync(new() { LocalFeed = dir.FullName, Prerelease = true });
            Assert.Equal("1.11.0-beta.10", all.First().Version);
            var pinned = await UpdateCatalog.DiscoverAsync(new() { LocalFeed = dir.FullName, PreferredVersion = "1.11.0-beta.2" });
            Assert.Equal("1.11.0-beta.2", pinned.First().Version);
            Assert.Equal("Faster reconnect", pinned.First().Notes);
            var info = UiUpdates.Package(pinned.First(), "lab", "dev", "generation", false);
            Assert.Contains("OverShell@1.11.0-beta.2", info.ArgumentList);
            Assert.Contains("generation", info.ArgumentList);
            Assert.Contains(dir.FullName, info.ArgumentList);
            Assert.False(info.UseShellExecute);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task Version_picker_surfaces_the_launch_diagnostic_even_with_a_full_stderr_pipe()
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", """
                [Console]::Error.WriteLine('x' * 100000)
                [Console]::WriteLine('OverShell: The original instance is no longer live')
                [Console]::WriteLine('other SDK output')
                exit 2
                """ },
        };
        var error = await UiUpdates.RunPackageAsync(start).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal("OverShell: The original instance is no longer live (DNX exit 2)", error);
    }

    [Fact]
    public void Upgrade_preview_distinguishes_an_older_host_from_an_explicit_capability_report()
    {
        var host = new Core.Extensibility.HostHealth(10, "0.9.0-local", LiveProtocol.Major, "", DateTimeOffset.Now, 0, 0, 1, 3, 0, 0, null);
        Assert.Contains("unverified", UiUpdates.Capabilities(host));
        var partial = UiUpdates.Capabilities(host with { Capabilities = new(true, true, false, false) });
        Assert.Contains("panel geometry", partial);
        Assert.DoesNotContain("live shortcuts", partial);
        Assert.Contains("Incompatible", UiUpdates.Capabilities(host with { Protocol = 42 }));
    }

    [Fact]
    public void Registration_ignores_unlisted_packages_and_does_not_launch_arbitrary_version_text()
    {
        using var page = JsonDocument.Parse("""[{"catalogEntry":{"version":"0.9.0","listed":false}},{"catalogEntry":{"version":"0.8.0","listed":true}}]""");
        var items = new List<UiRelease>();
        UpdateCatalog.ReadPage(page.RootElement, items);
        Assert.Equal("0.8.0", Assert.Single(items).Version);
        Assert.Throws<ArgumentException>(() => UiUpdates.Package(new("0.9.0 --extra", ""), null, null, null, false));
    }
}
