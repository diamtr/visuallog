using System;
using System.Collections.ObjectModel;
using System.Linq;
using VisualLog.Core.Search;
using VisualLog.Desktop.LogManager;

namespace VisualLog.Desktop.Search
{
  /// <summary>Found lines of one log in the search in all opened logs.</summary>
  public class LogSearchResultsViewModel : ViewModelBase
  {
    public LogViewModel LogViewModel { get; }
    public ObservableCollection<SearchEntryViewModel> SearchEntries { get; }

    /// <summary>Opens a found line in its log; the parameter is a <see cref="SearchEntryViewModel"/>.</summary>
    public Command OpenEntryCommand { get; }

    public string Title => this.LogViewModel?.DisplayName;
    public string LogPath => this.LogViewModel?.LogPath;

    public int MatchCount { get; }

    /// <summary>"3 matches in 2 lines"</summary>
    public string CountText
    {
      get
      {
        var lines = this.SearchEntries.Count;
        return $"{this.MatchCount:N0} {(this.MatchCount == 1 ? "match" : "matches")} in {lines:N0} {(lines == 1 ? "line" : "lines")}";
      }
    }

    public bool IsExpanded
    {
      get { return this.isExpanded; }
      set
      {
        this.isExpanded = value;
        this.OnPropertyChanged();
      }
    }
    private bool isExpanded = true;

    public LogSearchResultsViewModel(LogViewModel logViewModel, SearchResponse searchResponse,
      Action<LogSearchResultsViewModel, SearchEntryViewModel> openEntry)
    {
      this.LogViewModel = logViewModel;
      this.SearchEntries = new ObservableCollection<SearchEntryViewModel>(
        searchResponse.Entries.Select(x => new SearchEntryViewModel(x)));
      this.MatchCount = searchResponse.Entries.Sum(x => x.Matches.Count);
      this.OpenEntryCommand = new Command(x => {
        if (x is SearchEntryViewModel entry)
          openEntry?.Invoke(this, entry);
      });
    }
  }
}
