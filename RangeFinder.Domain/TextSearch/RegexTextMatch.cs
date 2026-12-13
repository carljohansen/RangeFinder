using System.Text.RegularExpressions;

namespace RangeFinder.Domain.TextSearch;

public class RegexTextMatch
{
    public readonly Regex regex;

    public readonly int Index; // 1-based

    public RegexTextMatch(string regexPattern, RegexOptions options, int index)
    {
        regex = new Regex(regexPattern, options | RegexOptions.Compiled, TimeSpan.FromMilliseconds(500));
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
            return new FileLineTextMultiMatch([new(line, lineNumber, match.Index, match.Length, 1)]);
        }
        else
        {
            // Emit every group except the first one (which is the entire match) as a separate AtomicTextMatch.
            var lineMatches = new List<FileLineTextMatch>();
            var nextIndex = 1;
            var ignoreGroup = new bool[match.Groups.Count];

            for (var i = 1; i < match.Groups.Count; i++)
            {
                for (var j = i + 1; j < match.Groups.Count; j++)
                {
                    if (GroupsOverlap(match.Groups[i], match.Groups[j]))
                    {
                        ignoreGroup[i] = true;
                    }
                }
            }

            for (var i = 1; i < match.Groups.Count; i++)
            {
                var group = match.Groups[i];
                if (!group.Success)
                {
                    nextIndex++;
                }
                else if (!ignoreGroup[i])
                {
                    if (group.Captures.Count() > 0)
                    {
                        for (var j = 0; j < group.Captures.Count; j++)
                        {
                            var capture = group.Captures[j];
                            lineMatches.Add(new FileLineTextMatch(line, lineNumber, capture.Index, capture.Length, nextIndex++));
                        }
                    }
                    else
                    {
                        lineMatches.Add(new FileLineTextMatch(line, lineNumber, group.Index, group.Length, nextIndex++));
                    }
                }
            }
            return new FileLineTextMultiMatch(lineMatches);
        }
    }

    private static bool GroupsOverlap(Group group1, Group group2)
    {
        if (!group1.Success || !group2.Success)
        {
            return false;
        }
        var start1 = group1.Captures.Count > 0 ? group1.Captures[0].Index : group1.Index;
        var end1 = group1.Captures.Count > 0 ? start1 + group1.Length : group1.Captures[^1].Index + group1.Captures[^1].Length;
        var start2 = group2.Captures.Count > 0 ? group2.Captures[0].Index : group2.Index;
        var end2 = group2.Captures.Count > 0 ? start2 + group2.Length : group2.Captures[^1].Index + group2.Captures[^1].Length;

        return start1 < end2 && start2 < end1;
    }
}