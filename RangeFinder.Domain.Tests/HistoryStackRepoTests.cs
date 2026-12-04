using RangeFinder.Domain.History;
using RangeFinder.Domain.Utilities;

namespace RangeFinder.Domain.Tests;

public class HistoryStackRepoTests
{
    [Fact]
    public void LoadsFromFile()
    {
        var actual = UserSearchStackRepository.LoadSavedSearches();
    }
}
public class WordFinderTests
{
    [Theory]
    [InlineData("if (position < 0 || position >= text.Length)", 10, "position")]
    [InlineData("if (position < 0 || position >= text.Length)", 17, "||")]
    public void FindsWordAtPosition(string text, int position, string expectedWord)
    {
        var (start, length) = CustomWordSelector.GetWordAtPosition(text, position);
        var actualWord = text.Substring(start, length);
        Assert.Equal(expectedWord, actualWord);
    }
}