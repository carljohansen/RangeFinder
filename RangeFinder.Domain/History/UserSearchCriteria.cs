using RangeFinder.Domain.TextSearch;

namespace RangeFinder.Domain.History;

public class UserSearchCriteria
{
    public UserSearchDto UserSearchDto { get; init; }

    public IReadOnlyCollection<AtomicTextMatch> TextSearches => _textSearches;
    private readonly List<AtomicTextMatch> _textSearches = [];

    public RegexTextMatch? RegexSearch => _regexSearch;
    private readonly RegexTextMatch? _regexSearch = null;

    public bool IsTextSearch => IsRegularTextSearch || IsRegExSearch;

    public bool IsRegularTextSearch => _textSearches.Count > 0;

    public bool IsRegExSearch => _regexSearch != null;

    public UserSearchCriteria(UserSearchDto search)
    {
        UserSearchDto = search;
        if (!search.HasTextSearch())
        {
            return;
        }

        if (search.TextMatchingOptions.HasFlag(TextMatchingOptions.RegularExpression))
        {
            var regexs = search.ParseRegexTextSearchPattern();
            _regexSearch = regexs.FirstOrDefault();
        }
        else
        {
            var matchFragments = search.ParseTextSearchPattern();
            _textSearches.AddRange(matchFragments);
        }
    }

    public FileMatcher CreateFileMatcher(string? directoryPath)
    {
        return RegexSearch != null
                ? new FileMatcher(directoryPath, RegexSearch)
                : new FileMatcher(directoryPath, TextSearches);
    }
}
