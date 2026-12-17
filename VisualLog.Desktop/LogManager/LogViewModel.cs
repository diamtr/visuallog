using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using VisualLog.Core;
using VisualLog.Core.Search;
using VisualLog.Desktop.Settings;

namespace VisualLog.Desktop.LogManager
{
  public class LogViewModel : ViewModelBase, IDisposable, ILineNavigator
  {
    private static readonly NLog.Logger log = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>Ctrl+F. Parameter: text selected in the log - searched for if it is a part of one line.</summary>
    public Command ShowSearchPanelCommand { get; private set; }
    /// <summary>Searches for the text given as the parameter (a part of one line).</summary>
    public Command SearchTextCommand { get; private set; }
    public Command CloseCommand { get; private set; }
    public Command ShowCommand { get; private set; }
    public Command OpenInExplorerCommand { get; private set; }

    public event Action<LogViewModel> CloseRequested;
    public event Action<LogViewModel> ShowRequested;
    /// <summary>The view scrolls to the line of the entry and selects its first match.</summary>
    public event Action<SearchEntry> ShowLineRequested;
    public event Action SearchFocusRequested;
    /// <summary>The look of the lines changed (highlighting rules): the view redraws them.</summary>
    public event Action LinesRestyled;

    public LogMessageCollection LogMessages { get; set; }

    private readonly List<MessageInlineViewModel> pendingMessages = new List<MessageInlineViewModel>();
    private readonly DispatcherTimer batchTimer;
    private const int BatchSize = 1000;
    private const int BatchTimeoutMs = 500;

    /// <summary>Thread of the view: lines are added to <see cref="LogMessages"/> only on it.</summary>
    private readonly Dispatcher dispatcher;
    /// <summary>Lines read on other threads (the reading one, the file watcher), waiting to be added on the view thread.</summary>
    private readonly ConcurrentQueue<(int Generation, MessageInlineViewModel Message)> incomingMessages =
      new ConcurrentQueue<(int Generation, MessageInlineViewModel Message)>();
    /// <summary>1 - a portion is scheduled (posted or the timer runs): lines from other threads will be taken.</summary>
    private int drainScheduled;
    /// <summary>
    /// Portions of lines are added a few times a second, not as fast as they are read:
    /// each portion updates the text of the view, so the view would twitch and the view thread would be busy all the time.
    /// </summary>
    private readonly DispatcherTimer drainTimer;
    private const int DrainIntervalMs = 150;
    /// <summary>At most this many lines per portion: the rest waits for the next one.</summary>
    private const int DrainMaxLines = 50000;
    /// <summary>Every (re-)read gets a new number: lines of an older read that come late are dropped.</summary>
    private int readGeneration;
    private CancellationTokenSource readCancellation;
    private TaskCompletionSource<bool> loadingCompletion;
    private Action<Message> logMessageHandler;
    private System.Diagnostics.Stopwatch loadingWatch;

    /// <summary>True while the file is being read; its lines are shown as they come.</summary>
    public bool IsLoading
    {
      get { return this.isLoading; }
      private set
      {
        if (this.isLoading == value)
          return;
        this.isLoading = value;
        this.OnPropertyChanged();
      }
    }
    private bool isLoading;

    /// <summary>Completes when the current reading of the file is over and all its lines are in <see cref="LogMessages"/>.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    /// <summary>The line the log was last moved to by the search.</summary>
    public MessageInlineViewModel ShownLine
    {
      get { return this.shownLine; }
      private set
      {
        this.shownLine = value;
        this.OnPropertyChanged();
      }
    }
    private MessageInlineViewModel shownLine;

    /// <summary>Details of the line chosen in the log, shown in the panel beside it; null - the panel is closed.</summary>
    public MessageDetailsViewModel Details
    {
      get { return this.details; }
      private set
      {
        if (this.details is JsonMessageDetailsViewModel shownJson)
          this.jsonDetailsAsTree = shownJson.IsTreeView;
        if (this.details != null)
          this.details.CloseRequested -= this.HideDetails;
        this.details = value;
        if (this.details != null)
        {
          this.details.CloseRequested += this.HideDetails;
          this.details.Navigator = this;
        }
        // The chosen look of JSON lines (tree or text) is kept from line to line
        if (this.details is JsonMessageDetailsViewModel json)
          json.IsTreeView = this.jsonDetailsAsTree;
        this.OnPropertyChanged();
      }
    }
    private MessageDetailsViewModel details;
    private bool jsonDetailsAsTree = true;

    /// <summary>Application-wide look of the logs (line numbers...).</summary>
    public DisplaySettings Display
    {
      get { return this.display; }
      set
      {
        this.display = value;
        this.OnPropertyChanged();
      }
    }
    private DisplaySettings display = new DisplaySettings();

    public string DisplayName
    {
      get
      {
        return this.displayName;
      }
      set
      {
        this.displayName = value;
        this.OnPropertyChanged();
      }
    }
    private string displayName;
    /// <summary>
    /// True while this log is the one shown in the log manager.
    /// Every opened log has its own view; inactive ones are kept alive but hidden.
    /// </summary>
    public bool IsActive
    {
      get { return this.isActive; }
      set
      {
        if (this.isActive == value)
          return;
        this.isActive = value;
        this.OnPropertyChanged();
      }
    }
    private bool isActive;

    public List<string> Encodings { get; set; }
    public string LogPath
    {
      get
      {
        return this.logPath;
      }
      set
      {
        this.logPath = value;
        this.OnPropertyChanged();
        this.DisplayName = Path.GetFileName(this.logPath);
      }
    }
    private string logPath;
    public string SelectedEncoding
    {
      get
      {
        return this.selectedEncoding;
      }
      set
      {
        this.selectedEncoding = value;
        this.OnPropertyChanged();
      }
    }
    private string selectedEncoding;
    public List<Format> LogFormats { get; set; }
    public LogViewStateViewModel State { get; set; }
    public SearchViewModel SearchViewModel { get; set; }
    public Log Log { get; private set; }
    public Guid Guid { get; private set; }

    /// <summary>
    /// Application-wide line highlighting. When the rules change, the lines of this log are re-styled.
    /// </summary>
    public HighlightingService Highlighting
    {
      get { return this.highlighting; }
      set
      {
        if (ReferenceEquals(this.highlighting, value))
          return;
        if (this.highlighting != null)
          this.highlighting.Changed -= this.OnHighlightingChanged;
        this.highlighting = value;
        if (this.highlighting != null)
          this.highlighting.Changed += this.OnHighlightingChanged;
        this.OnHighlightingChanged();
      }
    }
    private HighlightingService highlighting;
    private readonly Func<LineHighlighter> highlighterSource;

    public LogViewModel(string path) : this()
    {
      this.LogPath = path;
    }
    
    public LogViewModel()
    {
      this.Guid = Guid.NewGuid();
      // Created on the view thread; lines read in the background are handed over to it
      this.dispatcher = Dispatcher.CurrentDispatcher;
      this.highlighterSource = () => this.highlighting?.Current;
      this.LogMessages = new LogMessageCollection();
      this.Encodings = new List<string>();
      this.LogFormats = new List<Format>();
      this.State = new LogViewStateViewModel();
      this.SearchViewModel = new SearchViewModel(this);
      this.InitEncodings();
      this.PropertyChanged += SelectedEncoding_PropertyChanged;
      this.InitCommands();
      this.batchTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(BatchTimeoutMs), DispatcherPriority.Background, this.ProcessBatch, this.dispatcher);
      this.batchTimer.Stop();
      this.drainTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(DrainIntervalMs), DispatcherPriority.Background, this.DrainTimer_Tick, this.dispatcher);
      this.drainTimer.Stop();
    }

    private void InitCommands()
    {
      // Ctrl+F: the view moves the focus to the query box; the results panel opens if there are results.
      // With a part of a line selected in the log, that text is searched for.
      this.ShowSearchPanelCommand = new Command(
        x => {
          if (SearchViewModel.IsSearchableText(x as string))
            _ = this.SearchViewModel.SearchForTextAsync((string)x);
          else if (this.SearchViewModel.HasQuery)
            this.State.ShowSearchPanel = true;
          this.SearchFocusRequested?.Invoke();
        },
        x => true
      );
      this.SearchTextCommand = new Command(
        x => _ = this.SearchViewModel.SearchForTextAsync(x as string),
        x => SearchViewModel.IsSearchableText(x as string)
      );
      this.CloseCommand = new Command(
        x => {
          this.CloseRequested?.Invoke(this);
        },
        x => true
      );
      this.ShowCommand = new Command(
        x => { 
          this.ShowRequested?.Invoke(this);
        },
        x => true
      );
      this.OpenInExplorerCommand = new Command(
        x => {
          var fileInfo = new FileInfo(this.LogPath);
          if (fileInfo.Exists)
            System.Diagnostics.Process.Start("explorer.exe", fileInfo.Directory.FullName);
        },
        x => true
      );
    }

    public void ReadLog()
    {
      if (string.IsNullOrWhiteSpace(this.logPath) ||
          !File.Exists(this.logPath))
        return;

      this.ReadLog(this.logPath);
    }

    /// <summary>Reads the whole file on the calling thread, which holds it until the end.</summary>
    public void ReadLog(string path)
    {
      if (string.IsNullOrWhiteSpace(path) ||
          !File.Exists(path))
        return;

      this.ResetReading();
      this.logPath = path;
      var encoding = this.GetSelectedEncoding();
      log.Debug($"Read: '{path}', encoding {encoding.WebName}");
      var watch = System.Diagnostics.Stopwatch.StartNew();
      try
      {
        this.Log = this.CreateLog(path, encoding);
        this.Log.Read();
        this.FlushPendingMessages();
      }
      catch (Exception ex)
      {
        log.Error(ex, $"Read failed: '{path}'");
        throw;
      }
      log.Info($"Read: '{path}', {this.LogMessages.Count:N0} lines in {watch.ElapsedMilliseconds} ms");
    }

    /// <summary>
    /// Reads the file on a background thread: the view stays responsive and the lines are shown as they are read.
    /// <see cref="IsLoading"/> is true until all of them are in <see cref="LogMessages"/>.
    /// A new read (e.g. another encoding) or closing the log cancels the current one.
    /// </summary>
    public Task ReadLogAsync()
    {
      var path = this.logPath;
      if (string.IsNullOrWhiteSpace(path) ||
          !File.Exists(path))
        return Task.CompletedTask;

      this.ResetReading();
      var encoding = this.GetSelectedEncoding();
      log.Debug($"Read in background: '{path}', encoding {encoding.WebName}");
      var generation = this.readGeneration;
      var cancellation = this.readCancellation = new CancellationTokenSource();
      this.loadingCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      this.Loading = this.loadingCompletion.Task;
      this.loadingWatch = System.Diagnostics.Stopwatch.StartNew();
      var reading = this.Log = this.CreateLog(path, encoding);
      this.IsLoading = true;

      // A dedicated thread: a big file may take long
      Task.Factory.StartNew(() =>
      {
        try
        {
          reading.Read(cancellation.Token);
        }
        catch (Exception ex)
        {
          log.Error(ex, $"Read failed: '{path}'");
        }
        // The end of the file as it was at opening. Lines written after it keep coming from the file watcher
        // (they may come before this mark too): a log that is being written is still loaded once its start is shown.
        this.incomingMessages.Enqueue((generation, null));
        this.ScheduleDrain();
      }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

      return this.Loading;
    }

    private Encoding GetSelectedEncoding()
    {
      if (string.IsNullOrWhiteSpace(this.SelectedEncoding))
        return Encoding.Default;
      return Encoding.GetEncoding(int.Parse(this.SelectedEncoding.Split(' ')[0]));
    }

    private Log CreateLog(string path, Encoding encoding)
    {
      var generation = this.readGeneration;
      var result = new Log(path, encoding);
      this.logMessageHandler = message => this.OnLogMessage(message, generation);
      result.MessageCatched += this.logMessageHandler;
      return result;
    }

    /// <summary>Stops the current reading (its late lines are dropped) and forgets the lines read so far.</summary>
    private void ResetReading()
    {
      this.StopReading();
      this.batchTimer.Stop();
      this.pendingMessages.Clear();
      this.LogMessages.Clear();
    }

    private void StopReading()
    {
      this.readCancellation?.Cancel();
      this.readCancellation = null;
      Interlocked.Increment(ref this.readGeneration);
      this.incomingMessages.Clear();
      if (this.Log != null)
      {
        this.Log.MessageCatched -= this.logMessageHandler;
        this.Log = null;
      }
      this.IsLoading = false;
      this.loadingCompletion?.TrySetResult(false);
      this.loadingCompletion = null;
    }

    public void FollowTail()
    {
      this.State.FollowTail = true;
      if (this.Log == null)
        return;
    }

    public void OnNewLogMessageCatched(Message message)
    {
      this.OnLogMessage(message, Volatile.Read(ref this.readGeneration));
    }

    /// <summary>A line of the read with the given number; called on the reading, the file watcher or the view thread.</summary>
    private void OnLogMessage(Message message, int generation)
    {
      if (message == null || generation != Volatile.Read(ref this.readGeneration))
        return;
      try
      {
        var messageViewModel = new MessageInlineViewModel(message);
        messageViewModel.HighlighterSource = this.highlighterSource;

        if (this.dispatcher.CheckAccess())
        {
          this.AddToBatch(messageViewModel);
          return;
        }
        // Never wait for the view thread here: the reading goes on while the view adds the lines in portions
        this.incomingMessages.Enqueue((generation, messageViewModel));
        this.ScheduleDrain();
      }
      catch (Exception ex)
      {
        // Called from a background thread: an exception here would be lost silently
        log.Error(ex, $"New line of '{this.logPath}' was not added");
      }
    }

    /// <summary>
    /// From any thread: the first lines are shown at once (Background priority: input and rendering go first),
    /// the next ones in portions by the timer.
    /// </summary>
    private void ScheduleDrain()
    {
      if (Interlocked.Exchange(ref this.drainScheduled, 1) == 0)
        this.dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(this.DrainPortion));
    }

    private void DrainTimer_Tick(object sender, EventArgs e)
    {
      this.drainTimer.Stop();
      this.DrainPortion();
    }

    /// <summary>On the view thread: adds a portion of lines; if more are coming, the next portion is taken by the timer.</summary>
    private void DrainPortion()
    {
      this.DrainIncoming(DrainMaxLines);
      if (!this.incomingMessages.IsEmpty)
      {
        this.drainTimer.Start();
        return;
      }
      // Nothing left: lines that come from now on schedule a portion themselves.
      // A line may have come just before the reset - then it is taken here.
      Volatile.Write(ref this.drainScheduled, 0);
      if (!this.incomingMessages.IsEmpty && Interlocked.Exchange(ref this.drainScheduled, 1) == 0)
        this.drainTimer.Start();
    }

    /// <summary>Adds up to the given number of lines read in the background (negative - all of them) with one notification.</summary>
    private void DrainIncoming(int maxLines)
    {
      var generation = this.readGeneration;
      var portion = new List<MessageInlineViewModel>();
      var loaded = false;
      while ((maxLines < 0 || portion.Count < maxLines) &&
             this.incomingMessages.TryDequeue(out var item))
      {
        if (item.Generation != generation)
          continue;
        if (item.Message == null)
          loaded = true;
        else
          portion.Add(item.Message);
      }
      this.LogMessages.AddRange(portion);

      if (loaded && this.IsLoading)
      {
        this.IsLoading = false;
        log.Info($"Read: '{this.logPath}', {this.LogMessages.Count:N0} lines in {this.loadingWatch?.ElapsedMilliseconds} ms");
        this.loadingCompletion?.TrySetResult(true);
        this.loadingCompletion = null;
      }
    }

    private void AddToBatch(MessageInlineViewModel messageViewModel)
    {
      this.pendingMessages.Add(messageViewModel);
      if (this.pendingMessages.Count >= BatchSize)
        this.ProcessBatchNow();
      else if (!this.batchTimer.IsEnabled)
        this.batchTimer.Start();
    }

    private void ProcessBatch(object sender, EventArgs e)
    {
      this.batchTimer.Stop();
      this.ProcessBatchNow();
    }

    private void ProcessBatchNow()
    {
      if (this.pendingMessages.Count == 0)
        return;

      var messagesToAdd = this.pendingMessages.ToList();
      this.pendingMessages.Clear();
      this.LogMessages.AddRange(messagesToAdd);
    }

    /// <summary>
    /// Adds all the lines that came so far to <see cref="LogMessages"/> right now.
    /// Meant for the view thread (the one the log was created on).
    /// </summary>
    public void FlushPendingMessages()
    {
      this.batchTimer.Stop();
      this.ProcessBatchNow();
      this.DrainIncoming(-1);
    }

    private void OnHighlightingChanged()
    {
      // Only lines that were already shown hold a computed look; the rest are matched lazily
      foreach (var message in this.LogMessages)
        message.RefreshHighlight();
      this.LinesRestyled?.Invoke();
    }

    public void Dispose()
    {
      // A big log may still be read: stop it, its lines are not needed anymore
      this.StopReading();
      this.FlushPendingMessages();
      this.batchTimer?.Stop();
      this.drainTimer?.Stop();
      // Don't let the application-wide service keep a closed log alive
      this.Highlighting = null;
    }

    /// <summary>Line of the log by its 1-based number, null if there is no such line.</summary>
    public MessageInlineViewModel GetLogLine(int lineNumber)
    {
      var index = lineNumber - 1;
      return index >= 0 && index < this.LogMessages.Count ? this.LogMessages[index] : null;
    }

    /// <summary>Opens the details panel for the line by its 1-based number; nothing if there is no such line.</summary>
    public void ShowDetails(int lineNumber)
    {
      var line = this.GetLogLine(lineNumber);
      if (line == null)
        return;
      this.Details = MessageDetailsViewModel.From(line.Message?.RawValue, lineNumber);
    }

    public void HideDetails()
    {
      this.Details = null;
    }

    /// <summary>
    /// The line the details go to from a line: by the search results if there are any, otherwise by all the lines.
    /// 0 - there is no line in that direction.
    /// </summary>
    public int FindLine(int fromLineNumber, int direction)
    {
      var entries = this.SearchViewModel.SearchEntries;
      if (entries.Count == 0)
      {
        var lineNumber = fromLineNumber + Math.Sign(direction);
        return this.GetLogLine(lineNumber) != null ? lineNumber : 0;
      }
      var index = NeighbourEntryIndex(entries, fromLineNumber, direction);
      return index >= 0 ? LineNumberOf(entries[index]) : 0;
    }

    /// <summary>Shows the details of the line and moves the log (and the current search result, if it is one) to it.</summary>
    public void GoToLine(int lineNumber)
    {
      var line = this.GetLogLine(lineNumber);
      if (line == null)
        return;
      this.ShowDetails(lineNumber);
      var entries = this.SearchViewModel.SearchEntries;
      var index = entries.Count == 0 ? -1 : NeighbourEntryIndex(entries, lineNumber - 1, 1);
      if (index >= 0 && LineNumberOf(entries[index]) == lineNumber)
      {
        // Moves the log to the line too
        this.SearchViewModel.CurrentEntry = entries[index];
        return;
      }
      this.State.FollowTail = false;
      this.ShownLine = line;
      this.ShowLineRequested?.Invoke(new SearchEntry { LineNumber = lineNumber });
    }

    /// <summary>
    /// Index of the first result after the line (direction &gt; 0) or of the last one before it; -1 - none.
    /// The results go by line number: the log is searched from the start, new lines are appended.
    /// </summary>
    private static int NeighbourEntryIndex(IList<SearchEntryViewModel> entries, int lineNumber, int direction)
    {
      // The first result after the line
      int low = 0, high = entries.Count;
      while (low < high)
      {
        var middle = low + (high - low) / 2;
        if (LineNumberOf(entries[middle]) <= lineNumber)
          low = middle + 1;
        else
          high = middle;
      }
      if (direction > 0)
        return low < entries.Count ? low : -1;
      var before = low - 1;
      while (before >= 0 && LineNumberOf(entries[before]) >= lineNumber)
        before--;
      return before;
    }

    private static int LineNumberOf(SearchEntryViewModel entry)
    {
      return entry?.SearchEntry?.LineNumber ?? 0;
    }

    public void ShowLogLine(SearchEntryViewModel searchEntryViewModel)
    {
      var entry = searchEntryViewModel?.SearchEntry;
      var line = entry == null ? null : this.GetLogLine(entry.LineNumber);
      if (line == null)
        return;
      this.State.FollowTail = false;
      this.ShownLine = line;
      this.ShowLineRequested?.Invoke(entry);
    }

    public void InitEncodings()
    {
      var encodings = Encoding.GetEncodings();
      this.Encodings.AddRange(encodings.Select(x => this.GetEncodingDisplayName(x.GetEncoding())));
      this.OnPropertyChanged(nameof(this.Encodings));
      this.SelectedEncoding = this.GetEncodingDisplayName(Encoding.UTF8);
    }

    public string GetEncodingDisplayName(Encoding encoding)
    {
      return $"{encoding.CodePage} {encoding.WebName} {encoding.EncodingName}";
    }
    
    private void SelectedEncoding_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
      if (sender == null || e.PropertyName != nameof(SelectedEncoding))
        return;

      // Re-read in the encoding: in the background, like the first reading
      _ = this.ReadLogAsync();
    }
  }
}
