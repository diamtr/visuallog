using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using VisualLog.Core;
using VisualLog.Core.Search;
using VisualLog.Desktop.LogManager;

namespace VisualLog.Desktop.Search
{
  /// <summary>
  /// Search in opened logs (home view): the same query as in a log, in the chosen opened logs (all by default);
  /// results are grouped by log, a found line opens in its log with the query in its search box.
  /// </summary>
  public class SearchViewModel : ViewModelBase
  {
    private static readonly NLog.Logger log = NLog.LogManager.GetCurrentClassLogger();

    public Command SearchCommand { get; private set; }
    public Command ClearCommand { get; private set; }
    public Command UseHistoryCommand { get; private set; }

    /// <summary>Recent queries, shared with the search in a log.</summary>
    public ObservableCollection<string> History => LogManager.SearchViewModel.SharedHistory;

    private MainViewModel mainViewModel;
    public MainViewModel MainViewModel
    {
      get { return this.mainViewModel; }
      set
      {
        if (this.mainViewModel != null)
          this.mainViewModel.Logs.CollectionChanged -= this.Logs_CollectionChanged;
        this.mainViewModel = value;
        if (this.mainViewModel != null)
          this.mainViewModel.Logs.CollectionChanged += this.Logs_CollectionChanged;
        this.UpdateLogChoices();
        this.OnPropertyChanged();
      }
    }

    /// <summary>Query text, see <see cref="SearchQuery"/> for the syntax.</summary>
    public string StringToSearch
    {
      get { return this.stringToSearch; }
      set
      {
        if (this.stringToSearch == value)
          return;
        this.stringToSearch = value;
        this.OnPropertyChanged();
        this.OnPropertyChanged(nameof(this.HasQuery));
      }
    }
    private string stringToSearch;

    public bool HasQuery => !string.IsNullOrEmpty(this.stringToSearch);

    public bool UseRegex
    {
      get { return this.useRegex; }
      set
      {
        if (this.useRegex == value)
          return;
        this.useRegex = value;
        this.OnPropertyChanged();
        this.SearchAgainIfSearched();
      }
    }
    private bool useRegex = true;

    public bool MatchCase
    {
      get { return this.matchCase; }
      set
      {
        if (this.matchCase == value)
          return;
        this.matchCase = value;
        this.OnPropertyChanged();
        this.SearchAgainIfSearched();
      }
    }
    private bool matchCase;

    /// <summary>Opened logs to choose from; the checked ones are searched.</summary>
    public ObservableCollection<LogChoice> LogChoices { get; } = new ObservableCollection<LogChoice>();

    /// <summary>The "All opened logs" check: true - all logs are chosen, false - none, null - some.</summary>
    public bool? AllLogsSelected
    {
      get
      {
        var selected = this.LogChoices.Count(x => x.IsSelected);
        if (selected == 0)
          return false;
        return selected == this.LogChoices.Count ? true : null;
      }
      set
      {
        // A click on the partly checked box checks all
        var select = value != false;
        foreach (var choice in this.LogChoices)
          choice.SetSelected(select);
        this.OnLogChoiceChanged();
      }
    }

    /// <summary>What the log picker shows: "All opened logs (3)", "app.log", "2 of 3 logs", "No logs chosen".</summary>
    public string ScopeText
    {
      get
      {
        var total = this.LogChoices.Count;
        var chosen = this.LogChoices.Where(x => x.IsSelected).ToList();
        if (total == 0)
          return "No opened logs";
        if (chosen.Count == 0)
          return "No logs chosen";
        if (chosen.Count == total)
          return $"All opened logs ({total})";
        if (chosen.Count == 1)
          return chosen[0].Title;
        return $"{chosen.Count} of {total} logs";
      }
    }

    public bool HasChosenLogs => this.LogChoices.Any(x => x.IsSelected);

    public ObservableCollection<LogSearchResultsViewModel> Results { get; } = new ObservableCollection<LogSearchResultsViewModel>();

    public bool HasResults => this.Results.Count > 0;

    public SearchStatus Status
    {
      get { return this.status; }
      private set
      {
        this.status = value;
        this.OnPropertyChanged();
        this.OnPropertyChanged(nameof(this.HasQueryError));
        this.OnPropertyChanged(nameof(this.SummaryText));
      }
    }
    private SearchStatus status;

    /// <summary>Syntax or regex error of the query; null - none.</summary>
    public string QueryError
    {
      get { return this.queryError; }
      private set
      {
        this.queryError = value;
        this.OnPropertyChanged();
      }
    }
    private string queryError;

    public bool HasQueryError => this.status == SearchStatus.InvalidQuery;

    public long ElapsedMilliseconds { get; private set; }

    public string SummaryText
    {
      get
      {
        switch (this.status)
        {
          case SearchStatus.Searching:
            return "Searching…";
          case SearchStatus.NoMatches:
            return "No matches";
          case SearchStatus.InvalidQuery:
            return this.queryError;
          case SearchStatus.Found:
            var matches = this.Results.Sum(x => x.MatchCount);
            var lines = this.Results.Sum(x => x.SearchEntries.Count);
            var logs = this.Results.Count;
            return $"{matches:N0} {Plural(matches, "match", "matches")} in {lines:N0} {Plural(lines, "line", "lines")}"
              + $" of {logs:N0} {Plural(logs, "log", "logs")} · {this.ElapsedMilliseconds:N0} ms";
          default:
            return string.Empty;
        }
      }
    }

    // The query the shown results were found with; null - nothing searched yet
    private SearchQuery searchedQuery;
    private CancellationTokenSource searchCancellation;

    public SearchViewModel(MainViewModel mainViewModel) : this()
    {
      this.MainViewModel = mainViewModel;
    }

    public SearchViewModel()
    {
      this.Results.CollectionChanged += (s, e) => this.OnPropertyChanged(nameof(this.HasResults));
      this.SearchCommand = new Command(x => _ = this.SearchAsync(), x => this.HasChosenLogs);
      this.ClearCommand = new Command(x => this.Clear());
      this.UseHistoryCommand = new Command(x => {
        if (x is string query && query.Length > 0)
        {
          this.StringToSearch = query;
          _ = this.SearchAsync();
        }
      });
      this.UpdateLogChoices();
    }

    #region Search

    /// <summary>Searches the logs of the selected scope on a background thread; a newer search cancels this one.</summary>
    public async Task SearchAsync()
    {
      this.searchCancellation?.Cancel();
      this.searchCancellation = null;

      var query = SearchQuery.Parse(this.StringToSearch, this.UseRegex, this.MatchCase);
      if (query.Error != null)
      {
        log.Debug($"Search in logs: '{query.Text}' is not a valid query: {query.Error}");
        this.searchedQuery = null;
        this.Results.Clear();
        this.QueryError = query.Error;
        this.Status = SearchStatus.InvalidQuery;
        return;
      }
      this.QueryError = null;
      var logs = this.LogsToSearch();
      if (query.IsEmpty || logs.Count == 0)
      {
        this.searchedQuery = null;
        this.Results.Clear();
        this.Status = SearchStatus.Idle;
        return;
      }

      // The lines are taken on this (UI) thread, the same ones the log view shows and numbers
      var targets = logs.Select(x => (Log: x, Messages: x.LogMessages.Select(m => m.Message as Message).ToArray())).ToList();
      var cancellation = new CancellationTokenSource();
      this.searchCancellation = cancellation;
      log.Debug($"Search in logs: '{query.Text}' (regex {query.UseRegex}, case {query.MatchCase}) in {targets.Count} logs");
      this.Status = SearchStatus.Searching;
      var watch = Stopwatch.StartNew();
      var dispatcher = Application.Current?.Dispatcher;
      if (dispatcher != null && !dispatcher.CheckAccess())
        dispatcher = null;

      List<(LogViewModel Log, SearchResponse Response)> responses;
      try
      {
        responses = await Task.Run(() => targets
          .Select(x => (x.Log, SearchEngine.Search(x.Messages, query, cancellation.Token)))
          .ToList(), cancellation.Token);
      }
      catch (OperationCanceledException)
      {
        return;
      }
      catch (Exception ex)
      {
        log.Error(ex, $"Search in logs: '{query.Text}' failed");
        responses = new List<(LogViewModel, SearchResponse)>();
      }

      void Apply()
      {
        if (cancellation.IsCancellationRequested)
          return;
        this.searchCancellation = null;
        this.ElapsedMilliseconds = watch.ElapsedMilliseconds;
        this.searchedQuery = query;
        this.Results.Clear();
        foreach (var (logViewModel, response) in responses)
          if (response.Entries.Count > 0)
            this.Results.Add(new LogSearchResultsViewModel(logViewModel, response, (group, entry) => _ = this.OpenEntryAsync(group, entry)));
        LogManager.SearchViewModel.AddToSharedHistory(query.Text);
        this.Status = this.Results.Count > 0 ? SearchStatus.Found : SearchStatus.NoMatches;
        log.Debug($"Search in logs: '{query.Text}' found lines in {this.Results.Count} logs in {this.ElapsedMilliseconds} ms");
      }

      if (dispatcher != null && !dispatcher.CheckAccess())
        await dispatcher.InvokeAsync(Apply);
      else
        Apply();
    }

    private List<LogViewModel> LogsToSearch()
    {
      var opened = this.MainViewModel?.Logs;
      if (opened == null)
        return new List<LogViewModel>();
      // In the order of the opened logs (tabs)
      return opened.Where(log => this.LogChoices.Any(x => x.IsSelected && x.Log == log)).ToList();
    }

    private void SearchAgainIfSearched()
    {
      if (this.searchedQuery != null || this.status == SearchStatus.NoMatches || this.status == SearchStatus.InvalidQuery)
        _ = this.SearchAsync();
    }

    public void Clear()
    {
      this.searchCancellation?.Cancel();
      this.searchCancellation = null;
      this.searchedQuery = null;
      this.StringToSearch = string.Empty;
      this.QueryError = null;
      this.Results.Clear();
      this.Status = SearchStatus.Idle;
    }

    #endregion

    #region Open in log

    /// <summary>
    /// Shows the log of the found line with the query the line was found with in its search box,
    /// and moves the log to the line.
    /// </summary>
    public async Task OpenEntryAsync(LogSearchResultsViewModel group, SearchEntryViewModel entry)
    {
      var logViewModel = group?.LogViewModel;
      var lineNumber = entry?.SearchEntry?.LineNumber ?? 0;
      var query = this.searchedQuery;
      if (logViewModel == null || lineNumber <= 0 || query == null || this.MainViewModel?.Logs.Contains(logViewModel) != true)
        return;

      log.Debug($"Search in logs: open line {lineNumber} of '{logViewModel.LogPath}'");
      this.MainViewModel.ShowLog(logViewModel);
      await logViewModel.SearchViewModel.SearchForQueryAsync(query.Text, query.UseRegex, query.MatchCase);

      // The log view of the log may only now be created: move it once the layout is done
      void GoToLine()
      {
        if (!logViewModel.SearchViewModel.GoToResultAt(lineNumber))
          logViewModel.GoToLine(lineNumber);
      }
      var dispatcher = Application.Current?.Dispatcher;
      if (dispatcher != null && dispatcher.CheckAccess())
        await dispatcher.InvokeAsync(GoToLine, DispatcherPriority.Loaded);
      else
        GoToLine();
    }

    #endregion

    #region Logs to search

    private void Logs_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
      this.UpdateLogChoices();
      // Results of closed logs are of no use
      var logs = this.MainViewModel?.Logs;
      foreach (var group in this.Results.Where(x => logs == null || !logs.Contains(x.LogViewModel)).ToList())
        this.Results.Remove(group);
      if (this.status == SearchStatus.Found && this.Results.Count == 0)
        this.Status = SearchStatus.NoMatches;
      else
        this.OnPropertyChanged(nameof(this.SummaryText));
    }

    /// <summary>
    /// Follows the opened logs, keeping the choice of the logs that stay. A newly opened log is chosen
    /// when all logs were (so "all" stays all), otherwise it is not. Does not search again.
    /// </summary>
    private void UpdateLogChoices()
    {
      var logs = this.MainViewModel?.Logs.ToList() ?? new List<LogViewModel>();
      var allWereChosen = this.LogChoices.All(x => x.IsSelected);
      var previous = this.LogChoices.ToList();
      foreach (var choice in previous)
        choice.SelectionChanged -= this.LogChoice_SelectionChanged;
      this.LogChoices.Clear();
      foreach (var logViewModel in logs)
      {
        var old = previous.FirstOrDefault(x => x.Log == logViewModel);
        var choice = new LogChoice(logViewModel, old?.IsSelected ?? allWereChosen);
        choice.SelectionChanged += this.LogChoice_SelectionChanged;
        this.LogChoices.Add(choice);
      }
      this.OnPropertyChanged(nameof(this.AllLogsSelected));
      this.OnPropertyChanged(nameof(this.ScopeText));
      this.OnPropertyChanged(nameof(this.HasChosenLogs));
    }

    private void LogChoice_SelectionChanged(LogChoice choice)
    {
      this.OnLogChoiceChanged();
    }

    private void OnLogChoiceChanged()
    {
      this.OnPropertyChanged(nameof(this.AllLogsSelected));
      this.OnPropertyChanged(nameof(this.ScopeText));
      this.OnPropertyChanged(nameof(this.HasChosenLogs));
      this.SearchAgainIfSearched();
    }

    #endregion

    private static string Plural(int count, string one, string many) => count == 1 ? one : many;
  }
}
