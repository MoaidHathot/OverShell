using System.Text.RegularExpressions;

namespace OverShell.Core.Search;

/// <summary>Search immutable rendered text. Off the UI thread, bounded in time, work and result count.</summary>
public sealed record OutputSource(string Id, string Label, string Text, bool Clipped);
public sealed record OutputHit(OutputSource Source, int Index, int Length, string Preview)
{
    public string Label => Source.Label;
}

public sealed record OutputSearch(OutputHit[] Hits, bool Limited, string? Problem = null)
{
    public const int Limit = 500;

    public static OutputSearch Find(IEnumerable<OutputSource> sources, string query, bool matchCase, bool regex, CancellationToken stop = default)
    {
        if (query.Length == 0) return new([], false);
        if (query.Length > 512) return new([], false, "Search up to 512 characters");
        var hits = new List<OutputHit>();
        try
        {
            var pattern = regex ? new Regex(query, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant |
                RegexOptions.Multiline | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase), TimeSpan.FromMilliseconds(150)) : null;
            foreach (var source in sources)
            {
                stop.ThrowIfCancellationRequested();
                var text = source.Text;
                bool Add(int index, int length)
                {
                    if (length == 0) return true;
                    if (hits.Count == Limit) return false;
                    var start = Math.Max(0, index - 28);
                    var end = Math.Min(text.Length, index + 120);
                    if (start > 0 && char.IsLowSurrogate(text[start])) start--;
                    if (end < text.Length && char.IsLowSurrogate(text[end])) end++;
                    var excerpt = text[start..end];
                    var before = excerpt.LastIndexOf('\n', index - start);
                    var after = excerpt.IndexOf('\n', index - start);
                    var line = excerpt[(before < 0 || before == index - start ? 0 : before + 1)..(after < 0 ? excerpt.Length : after)];
                    hits.Add(new(source, index, length, line.Trim()));
                    return true;
                }

                if (pattern != null)
                {
                    foreach (var match in pattern.EnumerateMatches(text))
                    {
                        stop.ThrowIfCancellationRequested();
                        if (!Add(match.Index, match.Length)) return new([.. hits], true);
                    }
                }
                else
                {
                    var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                    for (var i = 0; (i = text.IndexOf(query, i, comparison)) >= 0; i += query.Length)
                    {
                        stop.ThrowIfCancellationRequested();
                        if (!Add(i, query.Length)) return new([.. hits], true);
                    }
                }
            }
        }
        catch (RegexMatchTimeoutException) { return new([], false, "Search timed out · narrow the pattern"); }
        catch (RegexParseException e) { return new([], false, $"Invalid pattern at {e.Offset}"); }
        catch (NotSupportedException) { return new([], false, "Use a simpler pattern without lookarounds or backreferences"); }
        catch (ArgumentException) { return new([], false, "Invalid pattern"); }
        return new([.. hits], false);
    }
}
