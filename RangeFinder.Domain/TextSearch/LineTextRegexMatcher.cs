namespace RangeFinder.Domain.TextSearch;

public class LineTextRegexMatcher(RegexTextMatch RegexMatch) : ILineTextMatcher
{
    public bool IsExclusion => false;
    public bool HasMatchOnLine(string line)
    {
        return RegexMatch.HasMatchOnLine(line);
    }

    public IFileLineDisplay? GetMatch(string? line, int lineNumber)
    {
        if (line == null)
        {
            return null;
        }
        var multiMatch = RegexMatch.FindInLine(line, lineNumber);
        return multiMatch;
    }
}