using Microsoft.Extensions.FileSystemGlobbing;
using RangeFinder.Domain.History;
using RangeFinder.Domain.TextFileDetection;
using RangeFinder.Domain.TextSearch;
using System.Data;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace RangeFinder.Domain;

public class FileSearch
{
    public IReadOnlyCollection<AtomicTextMatch> TextSearches => _textSearches;
    private readonly List<AtomicTextMatch> _textSearches = [];

    public RegexTextMatch? RegexSearch => _regexSearch;
    private RegexTextMatch? _regexSearch = null;

    public readonly DataTable DataTable;

    private readonly FileLocationRepository _fileLocationRepository;

    private readonly IProgress<SearchProgressReportArgs>? _progressCallback = null;

    private readonly List<FileLineTextMatch> _currentAccumulation = [];
    private int _currentAccumulationLineNumber = -1;

    private int? _rawFileCount = null;

    public UserSearchDto? SearchCriteria { get; private set; }

    public FileSearch(DataTable dataTable, int locationDisplayLength, IProgress<SearchProgressReportArgs>? progressCallback)
    {
        DataTable = dataTable;
        _fileLocationRepository = new(locationDisplayLength);
        _progressCallback = progressCallback;
    }

    public void SetSearch(UserSearchDto search)
    {
        SearchCriteria = search;
        _textSearches.Clear();
        _regexSearch = null;

        _fileLocationRepository.Start(search.GetNormalizedBaseDirectory());

        if (search.HasTextSearch())
        {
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
    }

    private const int LocationDataTableColumnIndex = 3;

    public void SetLocationDisplayLength(int displayLength)
    {
        _fileLocationRepository.SetDisplayLength(displayLength);

        foreach (var row in DataTable.Rows)
        {
            if (row is DataRow dataRow)
            {
                if (dataRow["FileDisplay"] is FileDisplay fileDisplay)
                {
                    dataRow[LocationDataTableColumnIndex] = new LocationDisplayComparable(fileDisplay.Location);
                }
            }
        }
    }

    private string? _currentStatusReportingPath = null;
    private string? _currentStatusReportedDirectory = null;

    public void Reset()
    {
        _textSearches.Clear();
        _currentStatusReportedDirectory = null;
        _currentStatusReportingPath = null;
    }

    public async Task<SearchOutcome> SearchAndPopulateTableAsync(UserSearchDto searchDto, CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();

        var searchCompletionStatus = await OptimisticSearch(searchDto, cancellationToken);

        if (searchCompletionStatus == FileSearchStatus.UnauthorizedEx)
        {
            return new SearchOutcome("Encountered inaccessible folder", null, false, null, FileSearchStatus.UnauthorizedEx);
        }

        var wasCancelled = searchCompletionStatus == FileSearchStatus.Cancelled;

        string elapsedTimeMessage = $" in {SearchOutcome.GetElapsedTimeDisplay(timer.Elapsed)}";

        var finalState = wasCancelled ? FileSearchStatus.Cancelled : FileSearchStatus.Completed;
        var numMatches = DataTable.Rows.Count;

        TextFileDetectorRepository.Save();

        string finalMessage = wasCancelled ? "Cancelled" : "Done";

        return new SearchOutcome(finalMessage, numMatches, searchDto.IncludeFolders, timer.Elapsed, finalState);
    }

    private async Task<FileSearchStatus> OptimisticSearch(UserSearchDto searchDto,
                                                          CancellationToken cancellationToken)
    {
        var directoryPath = searchDto.GetNormalizedBaseDirectory();
        if (string.IsNullOrWhiteSpace(directoryPath)
            || !Path.IsPathFullyQualified(directoryPath)
            || !Directory.Exists(directoryPath))
        {
            throw new ArgumentException("Invalid directory path.", nameof(directoryPath));
        }

        List<string>? inaccessibleFolderExclusions = null;
        if (DirectoryEnumerator.Instance.HasCachedResult(directoryPath))
        {
            // We've got it; might as well use it.
            inaccessibleFolderExclusions = DirectoryEnumerator.Instance.GetInaccessibleSubdirectories(directoryPath, cancellationToken);
        }

        var firstSearchStatus = await SearchAndPopulateTableAsyncInternal(searchDto, inaccessibleFolderExclusions, cancellationToken);
        if (firstSearchStatus != FileSearchStatus.UnauthorizedEx)
        {
            return firstSearchStatus;
        }

        _progressCallback?.Report(new SearchProgressReportArgs { StatusMessage = "Verifying permissions", ProgressPercentage = -1 });

        inaccessibleFolderExclusions = await Task.Run(() => DirectoryEnumerator.Instance.GetInaccessibleSubdirectories(directoryPath, cancellationToken));

        if (cancellationToken.IsCancellationRequested)
        {
            return FileSearchStatus.Cancelled;
        }

        var secondSearchStatus = await SearchAndPopulateTableAsyncInternal(searchDto, inaccessibleFolderExclusions, cancellationToken);
        return secondSearchStatus;
    }

    private async Task<FileSearchStatus> SearchAndPopulateTableAsyncInternal(UserSearchDto searchDto,
                                                                            List<string>? inaccessibleFolderExclusions,
                                                                            CancellationToken cancellationToken)
    {
        var options = new FileSearchOptions { AutomaticTextSearchFileFiltering = true };

        var optionsForSearchPattern = (searchDto.HasTextSearch()
                                       && options.AutomaticTextSearchFileFiltering)
                                            ? PathCollectionOptions.None
                                            : PathCollectionOptions.AddGeneralWildcardIfBlank;

        var searchPatternCollection = PathCollection.Create(searchDto.RawIncludeFilesPattern ?? "", optionsForSearchPattern);
        var excludeSearchPatternCollection = PathCollection.Create(searchDto.RawExcludeFilesPattern ?? "", PathCollectionOptions.None);
        if (inaccessibleFolderExclusions != null)
        {
            excludeSearchPatternCollection.AddRange(inaccessibleFolderExclusions);
        }

        Reset();
        DataTable.Clear();

        SetSearch(searchDto);

        var wasCancelled = false;

        if (searchDto.IncludeFolders)
        {
            _progressCallback?.Report(new SearchProgressReportArgs { StatusMessage = "Building directory list", ProgressPercentage = -1 });

            var unfilteredFolderList = await Task.Run(() => DirectorySearch.GetAllSubdirectories(searchDto.GetNormalizedBaseDirectory(), cancellationToken));
            if (cancellationToken.IsCancellationRequested)
            {
                return FileSearchStatus.Cancelled;
            }

            var filteredFolderList = FileSearcher.FilterFolderPaths(unfilteredFolderList.DirectoryNames, searchPatternCollection, excludeSearchPatternCollection);
            foreach (var matchingDir in filteredFolderList.Files)
            {
                var folderDisplay = FileDisplay.CreateFolder(matchingDir.Path, searchDto.GetNormalizedBaseDirectory(), _fileLocationRepository);
                folderDisplay.AddToDataTable(DataTable);
            }
        }

        if (searchDto.IncludeFiles)
        {
            try
            {
                await foreach (var item in SearchFilesAsync(searchDto.GetNormalizedBaseDirectory(),
                                                                            searchPatternCollection,
                                                                            excludeSearchPatternCollection,
                                                                            cancellationToken))
                {
                    item.InitializeMetadata();
                    item.AddToDataTable(DataTable);
                }
            }
            catch (TaskCanceledException)
            {
                wasCancelled = true;
                if (_rawFileCount.HasValue)
                {
                    _progressCallback?.Report(new SearchProgressReportArgs
                    {
                        StatusMessage = "Cancelled",
                        SearchCompletionStats = new(_rawFileCount.Value),
                        ProgressPercentage = 0
                    });
                }
            }
            catch (UnauthorizedAccessException)
            {
                return FileSearchStatus.UnauthorizedEx;
            }
        }

        wasCancelled |= cancellationToken.IsCancellationRequested;

        return wasCancelled ? FileSearchStatus.Cancelled : FileSearchStatus.Completed;
    }

    public async IAsyncEnumerable<FileDisplay> SearchFilesAsync(string directoryPath,
                                                            PathCollection includePatterns,
                                                            PathCollection excludePatterns,
                                                            [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            throw new ArgumentException("Invalid directory path.", nameof(directoryPath));
        }

        FileMatcher fileMatcher = RegexSearch != null
                                    ? new FileMatcher(directoryPath, RegexSearch)
                                    : new FileMatcher(directoryPath, TextSearches);

        await foreach (var val in SearchFilesInternalAsync(directoryPath,
                                        includePatterns,
                                        excludePatterns,
                                        fileMatcher,
                                        cancellationToken))
        {
            yield return val;
        }
    }

    private async IAsyncEnumerable<FileDisplay> SearchFilesInternalAsync(string baseDirectory,
                                                                        PathCollection includePatterns,
                                                                        PathCollection excludePatterns,
                                                                        FileMatcher textChecks,
                                                                        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            yield break;
        }

        if (SearchCriteria == null)
            yield break; // Should not happen.

        var hasTextChecks = textChecks.HasTextChecks;

        _progressCallback?.Report(new SearchProgressReportArgs { StatusMessage = "Building file list", ProgressPercentage = -1 });

        var rawFiles = await Task.Run(() =>
        {
            if (includePatterns.Paths.Count == 0
                && hasTextChecks)
            {
                return FileSearcher.DoNotBinarySearch(baseDirectory, excludePatterns);
            }
            else
            {
                return FileSearcher.DoSearch(baseDirectory, includePatterns, excludePatterns);
            }
        });
        if (!rawFiles.HasMatches)
        {
            yield break;
        }

        _rawFileCount = rawFiles.Files.Count();

        await foreach (var match in ProcessFiles(baseDirectory, rawFiles.Files, textChecks, includePatterns.Paths.Count > 0, cancellationToken))
        {
            yield return match;
        }

        _progressCallback?.Report(new SearchProgressReportArgs
        {
            StatusMessage = "Finished",
            SearchCompletionStats = new(_rawFileCount.Value),
            ProgressPercentage = 100
        });
    }

    private async IAsyncEnumerable<FileDisplay> ProcessFiles(string baseDirectory,
                                                            IEnumerable<FilePatternMatch> files,
                                                            FileMatcher textChecks,
                                                            bool hasSpecifiedFileNamePattern,
                                                            [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var hasTextChecks = textChecks.HasTextChecks;
        var actionMsg = hasTextChecks ? "Searching in files" : "Annotating files";

        if (hasTextChecks)
        {
            _progressCallback?.Report(new SearchProgressReportArgs { StatusMessage = $"{actionMsg}", ProgressPercentage = 0 });
        }

        var eventStreamTimer = Stopwatch.StartNew();

        // Force text searching when they have specified a file name pattern.
        var defaultTextFileInference = (hasSpecifiedFileNamePattern && hasTextChecks) ? FileTextTreatment.InferredTextFile : FileTextTreatment.Indeterminate;

        FileDisplay? matchedItem = null;
        var numFilesProcessed = 0;
        var numFiles = files.Count();
        var numInclusiveChecks = textChecks.NumInclusiveChecks;
        var hasExclusiveChecks = textChecks.NumExclusiveChecks > 0;

        foreach (var match in files)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            var passesMetadataChecks = true;
            var textFileStatus = defaultTextFileInference;
            if (SearchCriteria.HasMetadataCriteria)
            {
                matchedItem = new FileDisplay(match.Path, TextFileDetection.FileTextTreatment.Indeterminate, _fileLocationRepository);
                matchedItem.InitializeMetadata();
                passesMetadataChecks = MeetsMetadataCriteria(matchedItem);
                textFileStatus = matchedItem.TextFileStatus;
            }

            var passesTextCheck = true;
            var canShortCircuit = false;
            if (hasTextChecks)
            {
                string filePath = Path.Combine(_fileLocationRepository.BaseDirectory, match.Path);
                if (textFileStatus == FileTextTreatment.Indeterminate)
                {
                    textFileStatus = TextFileDetector.Instance.Detect(filePath);
                }

                var checkerState = new bool[textChecks.NumTextChecks]; // false = still evaluating; true already found a match
                if (textFileStatus.IsConfirmedTextFile())
                {
                    var numInclusiveChecksSatisfied = 0;
                    try
                    {
                        foreach (var line in File.ReadLines(filePath))
                        {
                            for (var i = 0; i < textChecks.NumTextChecks; i++)
                            {
                                if (checkerState[i] == false)
                                {
                                    if (textChecks.Matchers[i].HasMatchOnLine(line))
                                    {
                                        if (textChecks.Matchers[i].IsExclusion)
                                        {
                                            passesTextCheck = false;
                                            canShortCircuit = true;
                                            break;
                                        }
                                        checkerState[i] = true;
                                        numInclusiveChecksSatisfied++;
                                        if (numInclusiveChecksSatisfied == numInclusiveChecks
                                            && !hasExclusiveChecks)
                                        {
                                            canShortCircuit = true;
                                            break;
                                        }
                                    }
                                }
                            }

                            if (canShortCircuit)
                            {
                                break;
                            }
                        }
                    }
                    catch (IOException)
                    {
                        // If we can't read the file, we just skip it.
                        passesTextCheck = false;
                    }

                    for (var i = 0; i < textChecks.NumTextChecks; i++)
                    {
                        if (textChecks.Matchers[i].IsExclusion)
                        {
                            checkerState[i] = true;
                        }
                    }
                }

                passesTextCheck &= checkerState.All(x => x == true); // If any of the text checks were not satisfied, we fail the file.
            }

            if (passesTextCheck
              && passesMetadataChecks)
            {
                yield return matchedItem ?? new FileDisplay(match.Path, textFileStatus, _fileLocationRepository);
            }

            numFilesProcessed++;

            if (eventStreamTimer.ElapsedMilliseconds > 150)
            {
                await Task.Delay(1, cancellationToken);
                eventStreamTimer.Restart();
                var percentComplete = (int)Math.Floor((numFilesProcessed * 100.0) / numFiles);
                _progressCallback?.Report(new SearchProgressReportArgs
                {
                    StatusMessage = $"{actionMsg} ({GetDirectoryForStatusReport(match.Path, baseDirectory)})",
                    ProgressPercentage = percentComplete
                });
            }
        }
    }

    private bool MeetsMetadataCriteria(FileDisplay item)
    {
        if (SearchCriteria!.ModifiedBefore.HasValue
            && item.LastModified > SearchCriteria.ModifiedBefore)
        {
            return false;
        }
        if (SearchCriteria!.ModifiedAfter.HasValue
            && item.LastModified < SearchCriteria.ModifiedAfter)
        {
            return false;
        }
        //if (!SearchCriteria.ShowHiddenItems
        //    && item.Attributes.HasFlag(FileAttributes.Hidden))
        //{
        //    return false;
        //}
        return true;
    }

    private string GetDirectoryForStatusReport(string path, string baseDirectory)
    {
        if (path != _currentStatusReportingPath)
        {
            _currentStatusReportingPath = path;
            _currentStatusReportedDirectory = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(baseDirectory, path)));
        }

        return _currentStatusReportedDirectory!;
    }

    public void GetMatches(string filePath, TextFilePreviewMode mode, Action<PreviewLineGeneratedEventArgs> matchAction)
    {
        if (TextSearches.Count == 0
            && RegexSearch == null
            && mode == TextFilePreviewMode.MatchPreview)
        {
            return;
        }

        var accumulatingMatchAction = CreateAccumulatedMatchFunction(matchAction);
        _currentAccumulationLineNumber = -1;
        _currentAccumulation.Clear();

        try
        {
            var matcher = RegexSearch != null
                            ? new FileMatcher(null, RegexSearch)
                            : new FileMatcher(null, TextSearches);
            matcher.GetMatches(filePath, accumulatingMatchAction);
            accumulatingMatchAction(null); // Publish the last line.
        }
        catch { }
    }

    private Action<PreviewLineGeneratedEventArgs?> CreateAccumulatedMatchFunction(Action<PreviewLineGeneratedEventArgs> forwardToAction)
    {
        return e => AccumulatedMatchAction(e, forwardToAction);
    }

    private void AccumulatedMatchAction(PreviewLineGeneratedEventArgs? singleMatchEvent, Action<PreviewLineGeneratedEventArgs> forwardToAction)
    {
        var atEof = singleMatchEvent == null;

        if (atEof
            || singleMatchEvent!.FileLineDisplay.LineNumber != _currentAccumulationLineNumber)
        {
            if (_currentAccumulation.Count == 1)
            {
                // 99% of the time this is the case
                var singleMatch = MatchingLineDisplayFactory.Create(_currentAccumulation); // Eliding happens here.
                forwardToAction(new(singleMatch));
                _currentAccumulation.Clear();
            }
            else if (_currentAccumulation.Count > 1)
            {
                var newMultiMatchItems = _currentAccumulation.OrderBy(x => x.StartPos).ToList();

                var multiMatch = MatchingLineDisplayFactory.Create(newMultiMatchItems);

                //FileLineTextMultiMatch multiMatch = new(newMultiMatchItems);
                // TODO: put this back.
                //if (multiMatch.HasOverlaps())
                //{
                //    // can't get fancy; will repeat the line for each match
                //    foreach (var match in newMultiMatchItems)
                //    {
                //        forwardToAction(new(match));
                //    }
                //}
                //else
                //{
                //    forwardToAction(new(multiMatch));
                //}
                forwardToAction(new(multiMatch));
                _currentAccumulation.Clear();
            }

            if (atEof)
            {
                return;
            }
        }

        if (singleMatchEvent!.FileLineDisplay is FileLineTextMultiMatch currentEventFileLineTextMultiMatch)
        {
            // This comes from a regex match.  Time to elide.
            var regexMatch = MatchingLineDisplayFactory.Create(currentEventFileLineTextMultiMatch);
            forwardToAction(new(regexMatch));
            return; // A line with a regex match will never have multiple matches on the same line, so we can return here.
        }

        if (singleMatchEvent.FileLineDisplay is not FileLineTextMatch currentEventFileLineTextMatch)
        {
            // Context line, not a match.
            forwardToAction(singleMatchEvent);
            return;
        }

        _currentAccumulationLineNumber = singleMatchEvent.FileLineDisplay.LineNumber;

        _currentAccumulation.Add(currentEventFileLineTextMatch);
    }
}
