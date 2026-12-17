using NUnit.Framework;
using System.Linq;
using System.Threading.Tasks;
using VisualLog.Core;
using VisualLog.Desktop.LogManager;
using HomeSearch = VisualLog.Desktop.Search.SearchViewModel;

namespace VisualLog.Desktop.Tests
{
  /// <summary>Search in opened logs (home view).</summary>
  [TestFixture]
  public class LogsSearchViewModelFixture
  {
    private MainViewModel mvm;
    private LogViewModel app;
    private LogViewModel db;

    private static LogViewModel CreateLog(params string[] lines)
    {
      var log = new LogViewModel();
      foreach (var line in lines)
        log.OnNewLogMessageCatched(new Message(line));
      log.FlushPendingMessages();
      return log;
    }

    [SetUp]
    public void SetUp()
    {
      SearchViewModel.SharedHistory.Clear();
      this.mvm = new MainViewModel();
      this.app = CreateLog("INFO start", "ERROR timeout", "ERROR heartbeat timeout", "INFO stop");
      this.app.LogPath = @"C:\logs\app.log";
      this.db = CreateLog("db open", "ERROR db timeout");
      this.db.LogPath = @"C:\logs\db.log";
      this.mvm.Logs.Add(this.app);
      this.mvm.Logs.Add(this.db);
    }

    private HomeSearch Search => this.mvm.DashboardViewModel.SearchViewModel;

    [Test]
    public async Task SearchesAllOpenedLogsGroupedByLog()
    {
      var search = this.Search;
      search.StringToSearch = "timeout NOT heartbeat";
      await search.SearchAsync();

      Assert.That(search.Status, Is.EqualTo(SearchStatus.Found));
      Assert.That(search.Results.Select(x => x.LogViewModel), Is.EqualTo(new[] { this.app, this.db }));
      Assert.That(search.Results[0].SearchEntries.Select(x => x.SearchEntry.LineNumber), Is.EqualTo(new[] { 2 }));
      Assert.That(search.Results[1].SearchEntries.Select(x => x.SearchEntry.LineNumber), Is.EqualTo(new[] { 2 }));
      Assert.That(search.SummaryText, Does.StartWith("2 matches in 2 lines of 2 logs"));
      Assert.That(search.Results[0].CountText, Is.EqualTo("1 match in 1 line"));
      Assert.That(SearchViewModel.SharedHistory, Is.EqualTo(new[] { "timeout NOT heartbeat" }));
    }

    [Test]
    public async Task LogsWithoutMatchesAreNotListed()
    {
      var search = this.Search;
      search.StringToSearch = "start OR stop";
      await search.SearchAsync();

      Assert.That(search.Results.Select(x => x.LogViewModel), Is.EqualTo(new[] { this.app }));
      Assert.That(search.Results[0].SearchEntries.Select(x => x.SearchEntry.LineNumber), Is.EqualTo(new[] { 1, 4 }));
    }

    private Search.LogChoice Choice(LogViewModel log) => this.Search.LogChoices.Single(x => x.Log == log);

    [Test]
    public void AllLogsAreChosenByDefault()
    {
      var search = this.Search;

      Assert.That(search.LogChoices.Select(x => x.Log), Is.EqualTo(new[] { this.app, this.db }));
      Assert.That(search.LogChoices.All(x => x.IsSelected), Is.True);
      Assert.That(search.AllLogsSelected, Is.True);
      Assert.That(search.HasChosenLogs, Is.True);
    }

    [Test]
    public async Task SearchInChosenLogs()
    {
      var third = CreateLog("ERROR third timeout");
      this.mvm.Logs.Add(third);
      var search = this.Search;

      this.Choice(this.app).IsSelected = false;
      Assert.That(search.AllLogsSelected, Is.Null, "some");
      Assert.That(search.ScopeText, Is.EqualTo("2 of 3 logs"));

      search.StringToSearch = "timeout";
      await search.SearchAsync();
      Assert.That(search.Results.Select(x => x.LogViewModel), Is.EqualTo(new[] { this.db, third }));

      this.Choice(third).IsSelected = false;
      // One log chosen: its name
      Assert.That(search.ScopeText, Is.EqualTo("db.log"));
    }

    [Test]
    public void AllLogsCheckChoosesAllOrNone()
    {
      var search = this.Search;
      this.Choice(this.app).IsSelected = false;

      // A click on the partly checked box sets true: all
      search.AllLogsSelected = true;
      Assert.That(search.LogChoices.All(x => x.IsSelected), Is.True);
      Assert.That(search.ScopeText, Is.EqualTo("All opened logs (2)"));

      search.AllLogsSelected = false;
      Assert.That(search.LogChoices.Any(x => x.IsSelected), Is.False);
      Assert.That(search.AllLogsSelected, Is.False);
      Assert.That(search.HasChosenLogs, Is.False);
      Assert.That(search.ScopeText, Is.EqualTo("No logs chosen"));
      Assert.That(search.SearchCommand.CanExecute(null), Is.False);
    }

    [Test]
    public async Task UncheckingAllLogsDropsTheResults()
    {
      var search = this.Search;
      search.StringToSearch = "timeout";
      await search.SearchAsync();
      Assert.That(search.HasResults, Is.True);

      search.AllLogsSelected = false;
      for (var i = 0; i < 100 && search.HasResults; i++)
        await Task.Delay(20);

      Assert.That(search.HasResults, Is.False);
      Assert.That(search.Status, Is.EqualTo(SearchStatus.Idle));
    }

    [Test]
    public async Task InvalidQuery()
    {
      var search = this.Search;
      search.StringToSearch = "timeout OR";
      await search.SearchAsync();

      Assert.That(search.Status, Is.EqualTo(SearchStatus.InvalidQuery));
      Assert.That(search.HasQueryError, Is.True);
      Assert.That(search.QueryError, Is.EqualTo("Missing search text after OR"));
      Assert.That(search.SummaryText, Is.EqualTo(search.QueryError));
      Assert.That(search.Results, Is.Empty);
    }

    [Test]
    public async Task NoMatchesAndEmptyQuery()
    {
      var search = this.Search;
      search.StringToSearch = "nothing like this";
      await search.SearchAsync();
      Assert.That(search.Status, Is.EqualTo(SearchStatus.NoMatches));
      Assert.That(search.HasResults, Is.False);

      search.StringToSearch = "   ";
      await search.SearchAsync();
      Assert.That(search.Status, Is.EqualTo(SearchStatus.Idle));
    }

    [Test]
    public async Task ClosingALogUpdatesChoicesAndResults()
    {
      var search = this.Search;
      this.Choice(this.app).IsSelected = false;
      search.StringToSearch = "timeout";
      await search.SearchAsync();
      Assert.That(search.Results.Count, Is.EqualTo(1));

      this.mvm.Logs.Remove(this.db);

      Assert.That(search.LogChoices.Select(x => x.Log), Is.EqualTo(new[] { this.app }));
      Assert.That(this.Choice(this.app).IsSelected, Is.False, "the choice of the remaining log is kept");
      Assert.That(search.Results, Is.Empty);
      Assert.That(search.Status, Is.EqualTo(SearchStatus.NoMatches));
    }

    [Test]
    public void NewLogIsChosenOnlyWhenAllWere()
    {
      var search = this.Search;
      var second = CreateLog("x");
      this.mvm.Logs.Add(second);
      Assert.That(this.Choice(second).IsSelected, Is.True, "all were chosen: all stay chosen");

      this.Choice(this.app).IsSelected = false;
      var third = CreateLog("y");
      this.mvm.Logs.Add(third);
      Assert.That(this.Choice(third).IsSelected, Is.False);
      Assert.That(this.Choice(this.app).IsSelected, Is.False);
      Assert.That(this.Choice(this.db).IsSelected, Is.True);
    }

    [Test]
    public async Task ChangingAnOptionSearchesAgain()
    {
      var search = this.Search;
      search.StringToSearch = "error";
      await search.SearchAsync();
      Assert.That(search.Results.Sum(x => x.SearchEntries.Count), Is.EqualTo(3));

      search.MatchCase = true;
      // The search runs in the background; wait for it
      for (var i = 0; i < 100 && search.Status != SearchStatus.NoMatches; i++)
        await Task.Delay(20);

      Assert.That(search.Status, Is.EqualTo(SearchStatus.NoMatches));
    }

    [Test]
    public async Task OpenEntryShowsTheLogWithTheQueryAtTheLine()
    {
      var search = this.Search;
      search.StringToSearch = "ERROR AND timeout";
      search.MatchCase = true;
      await search.SearchAsync();
      var group = search.Results.Single(x => x.LogViewModel == this.app);
      var entry = group.SearchEntries.Single(x => x.SearchEntry.LineNumber == 3);
      // Typing another query after the search does not change what the found line opens with
      search.StringToSearch = "something else";

      await search.OpenEntryAsync(group, entry);

      Assert.That(this.mvm.IsLogManagerActive, Is.True);
      Assert.That(this.mvm.LogManagerViewModel.ActiveLog, Is.SameAs(this.app));
      var logSearch = this.app.SearchViewModel;
      Assert.That(logSearch.StringToSearch, Is.EqualTo("ERROR AND timeout"));
      Assert.That(logSearch.MatchCase, Is.True);
      Assert.That(logSearch.UseRegex, Is.True);
      Assert.That(logSearch.SearchEntries.Select(x => x.SearchEntry.LineNumber), Is.EqualTo(new[] { 2, 3 }));
      Assert.That(logSearch.CurrentLineNumber, Is.EqualTo(3));
      Assert.That(this.app.State.ShowSearchPanel, Is.True);
    }

    [Test]
    public async Task OpenEntryOfAClosedLogDoesNothing()
    {
      var search = this.Search;
      search.StringToSearch = "db";
      await search.SearchAsync();
      var group = search.Results.Single();
      var entry = group.SearchEntries[0];
      // Closed after the search, the results of the log are dropped, but a stale row may still be clicked
      this.mvm.Logs.Remove(this.db);

      await search.OpenEntryAsync(group, entry);

      Assert.That(this.mvm.LogManagerViewModel.ActiveLog, Is.Not.SameAs(this.db));
      Assert.That(this.db.SearchViewModel.StringToSearch, Is.Null);
    }
  }
}
