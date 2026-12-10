namespace RangeFinder.Domain.TextSearch;

public interface ILineTextMatcher
{
    bool IsExclusion { get; }
    bool HasMatchOnLine(string line);
    IFileLineDisplay? GetMatch(string? line, int lineNumber);
}

public class LineTextMatcher(AtomicTextMatch TextMatch) : ILineTextMatcher
{
    // TODO: Put this behind an interface ILineTextMatcher that exposes HasMatchOnLine and GetMatch and IsExclusion.
    // Then a new impl: SameLineTextMatcher, where GetMatch returns a FileLineTextMultiMatch

    // FileMatcher.Matchers will be a set of ILineTextMatchers

    public bool IsExclusion => TextMatch.IsExclusion;

    public bool HasMatchOnLine(string line)
    {
        return TextMatch.FindInLine(line) >= 0;
    }

    public IFileLineDisplay? GetMatch(string? line, int lineNumber)
    {
        if (line == null
            || TextMatch.IsExclusion)
        {
            return null;
        }

        int startPos = TextMatch.FindInLine(line);
        if (startPos >= 0)
        {
            return new FileLineTextMatch(line, lineNumber, startPos, TextMatch.Length, TextMatch.Index);
        }
        else
        {
            return null;
        }
    }
}