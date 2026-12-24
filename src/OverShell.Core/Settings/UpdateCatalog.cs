using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace OverShell.Core.Settings;

public sealed class UpdateSettings
{
    public string OnNewerLaunch { get; init; } = "ask";
    public string? PreferredVersion { get; init; }
    public bool Prerelease { get; init; }
    public string? LocalFeed { get; init; }
}

public sealed record UiRelease(string Version, string Notes, string? Source = null);

/// <summary>Discovery reads metadata only. The caller decides whether to launch a pinned DNX tool.</summary>
public static partial class UpdateCatalog
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 8 * 1024 * 1024 };
    [GeneratedRegex(@"^[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?(?:-[a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern { get; }

    public static bool Valid(string? value) => value is { Length: > 0 and < 128 } && VersionPattern.IsMatch(value) && Version.TryParse(value.Split('-')[0], out _);

    public static int Compare(string left, string right)
    {
        var a = left.Split('-', 2);
        var b = right.Split('-', 2);
        var major = Version.Parse(a[0]).CompareTo(Version.Parse(b[0]));
        if (major != 0) return major;
        if (a.Length != b.Length) return b.Length.CompareTo(a.Length);
        if (a.Length == 1) return 0;
        var first = a[1].Split('.');
        var second = b[1].Split('.');
        for (var i = 0; i < Math.Min(first.Length, second.Length); i++)
        {
            var numberA = long.TryParse(first[i], out var x);
            var numberB = long.TryParse(second[i], out var y);
            var delta = numberA != numberB ? (numberA ? -1 : 1) : numberA ? x.CompareTo(y) : StringComparer.OrdinalIgnoreCase.Compare(first[i], second[i]);
            if (delta != 0) return delta;
        }
        return first.Length.CompareTo(second.Length);
    }

    public static async Task<IReadOnlyList<UiRelease>> DiscoverAsync(UpdateSettings options, CancellationToken cancellation = default)
    {
        var items = new List<UiRelease>();
        if (!string.IsNullOrWhiteSpace(options.LocalFeed))
        {
            var directory = Path.GetFullPath(Environment.ExpandEnvironmentVariables(options.LocalFeed), AppPaths.ConfigRoot);
            await Task.Run(() =>
            {
                foreach (var file in LocalPackages(directory))
                {
                    cancellation.ThrowIfCancellationRequested();
                    using var package = ZipFile.OpenRead(file);
                    if (package.GetEntry("OverShell.nuspec") is not { Length: < 1048576 } spec) continue;
                    using var input = spec.Open();
                    using var xml = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var metadata = XDocument.Load(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "metadata");
                    string? Field(string name) => metadata?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
                    if (Field("id")?.Equals("OverShell", StringComparison.OrdinalIgnoreCase) == true && Field("version") is { } version)
                        items.Add(new(version, Field("releaseNotes") ?? Field("description") ?? "Local build", directory));
                }
            }, cancellation).ConfigureAwait(false);
        }
        else
        {
            const string registration = "https://api.nuget.org/v3/registration5-gz-semver2/overshell/";
            using var index = JsonDocument.Parse(await Client.GetByteArrayAsync(registration + "index.json", cancellation).ConfigureAwait(false));
            foreach (var page in index.RootElement.GetProperty("items").EnumerateArray())
            {
                if (page.TryGetProperty("items", out var inline)) ReadPage(inline, items);
                else if (page.GetProperty("@id").GetString() is { } url && url.StartsWith(registration, StringComparison.OrdinalIgnoreCase))
                {
                    using var doc = JsonDocument.Parse(await Client.GetByteArrayAsync(url, cancellation).ConfigureAwait(false));
                    ReadPage(doc.RootElement.GetProperty("items"), items);
                }
            }
        }
        return items.Where(i => Valid(i.Version) && (options.Prerelease || !i.Version.Contains('-') || i.Version == options.PreferredVersion))
            .DistinctBy(i => i.Version, StringComparer.OrdinalIgnoreCase).OrderByDescending(i => i.Version, Comparer<string>.Create(Compare)).ToList();
    }

    // Release directories are flat. `dotnet nuget push` also produces the
    // hierarchical <feed>/overshell/<version>/overshell.<version>.nupkg layout.
    // Keep the configured feed root as the DNX source in both cases.
    private static IEnumerable<string> LocalPackages(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "OverShell.*.nupkg")) yield return file;
        var packages = Path.Combine(directory, "overshell");
        if (!Directory.Exists(packages)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(packages, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            var version = Path.GetFileName(folder);
            if (!Valid(version)) continue;
            var candidate = Path.Combine(folder, $"overshell.{version}.nupkg");
            if (File.Exists(candidate)) yield return candidate;
        }
    }

    internal static void ReadPage(JsonElement page, List<UiRelease> items)
    {
        foreach (var leaf in page.EnumerateArray())
        {
            var entry = leaf.GetProperty("catalogEntry");
            if (entry.TryGetProperty("listed", out var listed) && listed.ValueKind == JsonValueKind.False) continue;
            var version = entry.GetProperty("version").GetString();
            if (version is null) continue;
            items.Add(new(version, entry.TryGetProperty("releaseNotes", out var notes) && notes.GetString() is { Length: > 0 } text
                ? text : $"Release notes: https://github.com/MoaidHathot/OverShell/releases/tag/v{version}"));
        }
    }
}
