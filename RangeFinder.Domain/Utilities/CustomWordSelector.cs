namespace RangeFinder.Domain.Utilities;

public static class CustomWordSelector
{
    public static (int start, int length) GetWordAtPosition(string text, int position)
    {
        // First, look at the character at position.
        // If it's alphanumeric (or underscore), then the boundaries are the first non-alphanumeric (or whitespace) character to the left and right.
        // If it's not alphanumeric, then the boundaries are the first alphanumeric (or whitespace) character to the left and right.

        if (position < 0 || position >= text.Length)
        {
            return (-1, 0);
        }
        var c = text[position];

        // Find the start of the word
        int startPos = position;
        while (startPos > 0 && !IsBoundaryChar(text[startPos - 1], c))
        {
            startPos--;
        }

        // Find the end of the word
        int endPos = position;
        while (endPos < text.Length && !IsBoundaryChar(text[endPos], c))
        {
            endPos++;
        }

        return (startPos, endPos - startPos);
    }

    private static bool IsWordChar(char c)
    {
        return char.IsLetterOrDigit(c) || c == '_';
    }

    private static bool IsNonWordChar(char c)
    {
        return !IsWordChar(c);
    }

    private static bool IsBoundaryChar(char c, char originalChar)
    {
        if (char.IsWhiteSpace(originalChar))
        {
            return !char.IsWhiteSpace(c);
        }
        else if (IsWordChar(originalChar))
        {
            return IsNonWordChar(c) || char.IsWhiteSpace(c);
        }
        else
        {
            return IsWordChar(c) || char.IsWhiteSpace(c);
        }
    }
}