using System.Text.RegularExpressions;

namespace RangeFinder.Domain.TextSearch;

public class RegexTextMatch
{
    public readonly Regex regex;

    public readonly int Index; // 1-based

    public RegexTextMatch(string regexPattern, RegexOptions options, int index)
    {
        regex = new Regex(regexPattern, options | RegexOptions.Compiled);
        Index = index;
    }

    public bool HasMatchOnLine(string line)
    {
        return regex.IsMatch(line);
    }

    public FileLineTextMultiMatch? FindInLine(string line, int lineNumber)
    {
        var match = regex.Match(line);
        if (!match.Success)
        {
            return null;
        }

        if (match.Groups.Count == 1)
        {
            return new FileLineTextMultiMatch([new(line, lineNumber, match.Index, match.Length, AtomicTextMatch.MatchHighlightColourIndexBase)]);
        }
        else
        {
            // Emit every group except the first one (which is the entire match) as a separate AtomicTextMatch.
            var lineMatches = new List<FileLineTextMatch>();
            for (var i = 1; i < match.Groups.Count; i++)
            {
                var group = match.Groups[i];
                if (group.Success)
                {
                    lineMatches.Add(new FileLineTextMatch(line, lineNumber, group.Index, group.Length, i));
                }
            }
            return new FileLineTextMultiMatch(lineMatches);
        }
    }
}