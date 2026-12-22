using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OverShell.Core.Blocks;

public sealed record OpenMatch(string[]? Scheme = null, string[]? Host = null, string[]? Extensions = null, bool? Directory = null);
public sealed record OpenRule(OpenMatch Match, string Intent, string? App = null, string? Presentation = null);

public static partial class SmartOpen
{
    [GeneratedRegex(@"^(.*?):([1-9]\d{0,7})(?::([1-9]\d{0,7}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Location();

    [GeneratedRegex(@"(?<![\w:/])(?:[A-Za-z]:[\\/]|\.{1,2}[\\/]|[\w.-]+[\\/])[^\s<>""'`|?*]+|(?<![\w.-])[\w-]+(?:\.[\w-]+)*\.[a-zA-Z][a-zA-Z0-9]{0,10}(?::\d+(?::\d+)?)?", RegexOptions.CultureInvariant)]
    public static partial Regex Paths();

    [GeneratedRegex(@"\bhttps?://(?:localhost|127\.0\.0\.1|\[::1\]):[0-9]{1,5}(?=$|[\s\x00-\x1f/\?#,;)])(?:[/\?#][^\s\x00-\x1f<>\""'`]*)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LocalUrl();

    [GeneratedRegex(@"\x1b\[[0-9;:]*m", RegexOptions.CultureInvariant)]
    private static partial Regex Colour();

    public static string? Server(string text)
    {
        if (!text.Contains("://", StringComparison.Ordinal)) return null;
        if (text.Contains('\x1b')) text = Colour().Replace(text, "");
        foreach (Match match in LocalUrl().Matches(text))
        {
            var url = match.Value.TrimEnd('.', ',', ';', ')');
            if (WebPolicy.Allowed(url, true) && new Uri(url).Port > 0) return url;
        }
        return null;
    }

    public static OpenBlock Resolve(string target, string directory, IEnumerable<OpenRule>? rules = null, bool localOnly = false, bool localFilesOnly = false)
    {
        static bool Matches(string[]? options, string? key) => options is null || key is not null && options.Contains(key, StringComparer.OrdinalIgnoreCase);
        var raw = target.Trim().Trim('"', '\'');
        if (raw.Length == 0 || raw.Any(char.IsControl)) throw new ArgumentException("Choose a file, directory or URL");
        var input = new JsonObject();
        string? scheme = null, host = null, extension = null;
        string intent;
        var folder = false;
        if (raw.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(raw, UriKind.Absolute, out var file)) raw = file.LocalPath;
        if (raw.Contains("://", StringComparison.Ordinal))
        {
            if (!WebPolicy.Allowed(raw, localOnly)) throw new ArgumentException("This URL is not permitted");
            var url = new Uri(raw);
            scheme = url.Scheme; host = url.Host;
            input["url"] = raw;
            intent = "web.browse";
        }
        else
        {
            var match = Location().Match(raw);
            if (match.Success)
            {
                raw = match.Groups[1].Value;
                input["line"] = int.Parse(match.Groups[2].Value);
                input["column"] = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 1;
            }
            var path = Path.GetFullPath(raw, directory);
            if (localOnly || localFilesOnly) AppCatalog.CheckLocal(path);
            folder = Directory.Exists(path);
            if (!folder && !File.Exists(path)) throw new ArgumentException($"Path not found: {raw}");
            extension = Path.GetExtension(path).ToLowerInvariant();
            scheme = "file";
            input["path"] = path;
            intent = folder ? "files.browse" : match.Success ? "code.view" : extension switch
            {
                ".md" or ".markdown" or ".mdx" => "markdown.preview",
                ".png" or ".jpg" or ".bmp" or ".jpeg" or ".gif" or ".ico" or ".tiff" => "image.view",
                ".json" or ".yaml" or ".yml" or ".jsonc" => "data.inspect",
                ".csv" or ".tsv" => "table.view", ".log" or ".jsonl" => "logs.view",
                ".sqlite" or ".sqlite3" or ".db" => "database.view", ".pdf" => "document.view",
                ".trx" or ".junit" => "tests.inspect", ".mmd" or ".mermaid" => "diagram.view", ".ipynb" => "notebook.view",
                ".cs" or ".ps1" or ".ts" or ".tsx" or ".lua" or ".js" or ".mjs" or ".py" or ".rs" or ".go" => "code.view",
                _ => "files.preview"
            };
        }
        var rule = rules?.FirstOrDefault(r => r?.Match is { } m && Matches(m.Scheme, scheme) && Matches(m.Host, host) && Matches(m.Extensions, extension) && (m.Directory is null || m.Directory == folder));
        return new(rule?.App, rule?.Intent ?? intent, Cwd: directory, Input: input, Presentation: rule?.Presentation is { } placement ? AppCatalog.CompanionPlacement(placement, "45%") : null);
    }
}
