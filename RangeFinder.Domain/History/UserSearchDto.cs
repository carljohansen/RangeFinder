using RangeFinder.Domain.TextSearch;

namespace RangeFinder.Domain.History;

public class UserSearchDto : IEquatable<UserSearchDto>
{
    public static string NormalizeDirectoryName(string directoryName)
    {
        var result = directoryName;

        if (directoryName.Length > 2 && directoryName.StartsWith('\"') && directoryName.EndsWith('\"'))
        {
            result = directoryName[1..^1];
        }

        if (result.StartsWith("<zip>"))
        {
            result = Path.Join(ZipExpander.GetZipTempFolderPath(), result[5..]);
        }

        if (!Path.EndsInDirectorySeparator(result))
        {
            // This matters because, e.g., "C:" is interpreted as "the current C: directory", which is not intuitive.
            result += Path.DirectorySeparatorChar;
        }

        return result;
    }

    public required string? RawIncludeFilesPattern { get; set; }

    public required string? RawExcludeFilesPattern { get; set; }

    public string GetExcludeFilesPattern()
    {
        return EnableFileExclusion ? RawExcludeFilesPattern ?? "" : "";
    }

    public int Id { get; set; }

    public string? TextSearchPattern { get; set; }

    public TextMatchingOptions TextMatchingOptions { get; set; } = TextMatchingOptions.None;

    public required string BaseDirectoriesPattern { get; set; }

    public string GetNormalizedBaseDirectory() => NormalizeDirectoryName(BaseDirectoriesPattern);

    public bool EnableFileExclusion { get; set; }

    public bool FilterByModifiedDate { get; set; }

    public ObjectSearchInclusion ObjectsToInclude { get; set; }

    public bool IncludeFolders => ObjectsToInclude is ObjectSearchInclusion.Folders or ObjectSearchInclusion.FilesAndFolders;

    public bool IncludeFiles => ObjectsToInclude is ObjectSearchInclusion.Files or ObjectSearchInclusion.FilesAndFolders;

    public float? ModifiedInLastQuantity { get; set; }

    public string? ModifiedInLastQuantityType { get; set; }

    public DateTimeOffset? ModifiedBefore { get; set; }

    public DateTimeOffset? ModifiedAfter
    {
        get
        {
            if (!FilterByModifiedDate
                || ModifiedInLastQuantity == null)
            {
                return null;
            }

            var dateFilterQty = ModifiedInLastQuantity.Value * -1;

            var dateFilterQtyType = ModifiedInLastQuantityType;
            if (string.IsNullOrEmpty(dateFilterQtyType))
            {
                return null;
            }

            var referenceTime = DateTimeOffset.UtcNow;
            var result = dateFilterQtyType switch
            {
                "hours" => referenceTime.AddHours(dateFilterQty),
                "days" => referenceTime.AddDays(dateFilterQty),
                "weeks" => referenceTime.AddDays(dateFilterQty * 7),
                "months" => referenceTime.AddMonths((int)dateFilterQty),
                "years" => referenceTime.AddYears((int)dateFilterQty),
                _ => throw new InvalidOperationException()
            };

            return result;
        }
    }

    public bool HasMetadataCriteria => ModifiedAfter.HasValue;

    public bool HasTextSearch() => !string.IsNullOrWhiteSpace(TextSearchPattern);

    public IReadOnlyCollection<AtomicTextMatch> ParseTextSearchPattern()
    {
        if (string.IsNullOrWhiteSpace(TextSearchPattern))
        {
            return [];
        }

        string[] parts = TextSearchPattern.Split([" AND "], StringSplitOptions.RemoveEmptyEntries);

        var result = new List<AtomicTextMatch>();
        var index = 1;
        foreach (string part in parts)
        {
            var isExclusion = false;
            string? exclusionPart = null;
            if (part.StartsWith("NOT ", StringComparison.Ordinal))
            {
                isExclusion = true;
                exclusionPart = part[4..]; // Remove the "NOT " prefix
            }
            var atomicMatch = new AtomicTextMatch(exclusionPart ?? part, TextMatchingOptions, isExclusion, isExclusion ? 0 : index++);
            result.Add(atomicMatch);
        }

        return result;
    }

    public IReadOnlyCollection<RegexTextMatch> ParseRegexTextSearchPattern()
    {
        if (string.IsNullOrWhiteSpace(TextSearchPattern))
        {
            return [];
        }
       
        var result = new List<RegexTextMatch>
        {
            new(TextSearchPattern, TextMatchingOptions.HasFlag(TextMatchingOptions.CaseSensitive) ? System.Text.RegularExpressions.RegexOptions.None : System.Text.RegularExpressions.RegexOptions.IgnoreCase, 1)
        };

        return result;
    }

    public bool IsValidBaseDir()
    {
        return !string.IsNullOrWhiteSpace(BaseDirectoriesPattern)
               && Directory.Exists(GetNormalizedBaseDirectory());
    }

    public bool IsValidCriteriaCombination()
    {
        if (HasTextSearch()
            && ObjectsToInclude != ObjectSearchInclusion.Files)
        {
            // Can't search for text in folders.
            return false;
        }
        return true;
    }

    public static UserSearchDto CreateDefault() => new()
    {
        Id = 0,
        BaseDirectoriesPattern = "",
        RawIncludeFilesPattern = "",
        RawExcludeFilesPattern = "",
        EnableFileExclusion = false,
        ObjectsToInclude = ObjectSearchInclusion.Files,
        FilterByModifiedDate = false
    };

    public string? AddFolderExclusion(string folderPath, string currentExclusions)
    {
        var folderRelativePath = GetRelativePath(folderPath);
        if (folderRelativePath == null)
        {
            return currentExclusions;
        }
        if (string.IsNullOrWhiteSpace(currentExclusions))
        {
            return folderRelativePath;
        }
        if (currentExclusions.Contains(folderRelativePath))
        {
            return currentExclusions;
        }
        else
        {
            currentExclusions = currentExclusions.TrimEnd().TrimEnd(';');
            return $"{currentExclusions};{folderRelativePath}";
        }
    }

    public string? GetRelativePath(string folderPath)
    {
        var baseDir = Path.GetFullPath(GetNormalizedBaseDirectory());
        var relativeFolder = Path.GetRelativePath(baseDir, folderPath);

        if (relativeFolder == ".")
        {
            // Excluding the base dir itself is not allowed (would guarantee no results).
            // To exclude the base dir, use the _inclusion_ pattern /*/**
            return null;
        }

        var normalized = relativeFolder.Replace(Path.DirectorySeparatorChar, '/');
        if (!normalized.EndsWith('/'))
        {
            normalized += "/";
        }
        return normalized;
    }

    public string GetDisplayTitle()
    {
        const int maxLength = 15;

        var unelidedResult = "New Search";

        if (!string.IsNullOrWhiteSpace(BaseDirectoriesPattern)
            && !string.IsNullOrWhiteSpace(RawIncludeFilesPattern))
        {
            var tryCombine = $"{BaseDirectoriesPattern} ({RawIncludeFilesPattern})";
            if (tryCombine.Length <= maxLength)
            {
                // Unlikely, but it could happen.
                return tryCombine;
            }
        }

        if (!string.IsNullOrWhiteSpace(TextSearchPattern))
        {
            var elidedSearchText = Elide(TextSearchPattern, maxLength - 2);
            return $"\"{elidedSearchText}\"";
        }
        else if (!string.IsNullOrWhiteSpace(BaseDirectoriesPattern))
        {
            var normalizedBaseDir = GetNormalizedBaseDirectory();
            if (Directory.Exists(normalizedBaseDir))
            {
                var leafDir = Path.GetFileName(normalizedBaseDir.TrimEnd(Path.DirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(leafDir))
                {
                    unelidedResult = leafDir;
                }
            }
            else
            {
                unelidedResult = BaseDirectoriesPattern;
            }
        }
        else if (!string.IsNullOrWhiteSpace(RawIncludeFilesPattern))
        {
            unelidedResult = RawIncludeFilesPattern;
        }

        if (unelidedResult.Length <= maxLength)
        {
            return unelidedResult;
        }

        return Elide(unelidedResult, maxLength);
    }

    private static string Elide(string str, int maxLength)
    {
        if (str.Length <= maxLength)
        {
            return str;
        }

        var visibleLength = Math.Max(0, maxLength - 1);
        return str[..visibleLength] + EliderConstants.Ellipsis;
    }

    public bool Equals(UserSearchDto? other)
    {
        if (other == null) return false;
        return BaseDirectoriesPattern == other.BaseDirectoriesPattern
               && RawIncludeFilesPattern == other.RawIncludeFilesPattern
               && RawExcludeFilesPattern == other.RawExcludeFilesPattern
               && EnableFileExclusion == other.EnableFileExclusion
               && ObjectsToInclude == other.ObjectsToInclude
               && FilterByModifiedDate == other.FilterByModifiedDate
               && ModifiedInLastQuantity == other.ModifiedInLastQuantity
               && ModifiedInLastQuantityType == other.ModifiedInLastQuantityType
               && ModifiedBefore == other.ModifiedBefore
               && TextSearchPattern == other.TextSearchPattern
               && TextMatchingOptions == other.TextMatchingOptions;
    }

    public override bool Equals(object? obj) => Equals(obj as UserSearchDto);

    public override int GetHashCode()
    {
        return Id.GetHashCode(); // Hmm... not really a good idea.
    }
}