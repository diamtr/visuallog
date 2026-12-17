using System;
using VisualLog.Desktop.LogManager;

namespace VisualLog.Desktop.Search
{
  /// <summary>An opened log in the list of logs to search in; checked - searched.</summary>
  public sealed class LogChoice : ViewModelBase
  {
    public LogViewModel Log { get; }
    public string Title => this.Log.DisplayName;
    public string LogPath => this.Log.LogPath;

    /// <summary>Raised when the user checks or unchecks the log (not by <see cref="SetSelected"/>).</summary>
    public event Action<LogChoice> SelectionChanged;

    public bool IsSelected
    {
      get { return this.isSelected; }
      set
      {
        if (this.isSelected == value)
          return;
        this.isSelected = value;
        this.OnPropertyChanged();
        this.SelectionChanged?.Invoke(this);
      }
    }
    private bool isSelected;

    public LogChoice(LogViewModel log, bool isSelected)
    {
      this.Log = log;
      this.isSelected = isSelected;
    }

    /// <summary>Changes the choice without <see cref="SelectionChanged"/>: for changing many at once.</summary>
    internal void SetSelected(bool value)
    {
      if (this.isSelected == value)
        return;
      this.isSelected = value;
      this.OnPropertyChanged(nameof(this.IsSelected));
    }
  }
}
