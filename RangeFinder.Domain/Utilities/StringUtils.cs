namespace RangeFinder.Domain.Utilities;

public static class StringUtils
{
    public static bool StringsDifferOnlyByCase(string a, string b)
    {
        return a.Equals(b, StringComparison.OrdinalIgnoreCase) && !a.Equals(b, StringComparison.Ordinal);
    }
}