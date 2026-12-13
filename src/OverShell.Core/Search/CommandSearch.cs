using OverShell.Core.Commands;

namespace OverShell.Core.Search;

/// <summary>
/// How the command palette ranks a command: the best fuzzy match over its title, category
/// and id, or over one of its keywords. A query that is exactly a keyword puts the command
/// ahead of fuzzy matches, so <c>zen</c> lists the Zen view before the layout of that name.
/// </summary>
public static class CommandSearch
{
    public const int ExactKeywordBonus = 1000;

    public static int? Score(string query, CommandDescriptor command)
    {
        var best = FuzzyMatcher.Score(query, command.Title, command.Category, command.Id);
        foreach (var keyword in command.Keywords)
        {
            if (FuzzyMatcher.Match(query, keyword) is not { } match)
            {
                continue;
            }

            var score = string.Equals(query, keyword, StringComparison.OrdinalIgnoreCase) ? match.Score + ExactKeywordBonus : match.Score;
            if (best is null || score > best)
            {
                best = score;
            }
        }

        return best;
    }
}
