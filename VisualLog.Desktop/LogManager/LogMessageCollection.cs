using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace VisualLog.Desktop.LogManager
{
  /// <summary>
  /// Lines of a log. A portion of lines is added with one notification instead of one per line:
  /// a big log is loaded in portions of thousands of lines.
  /// Not for an ItemsControl: WPF collection views do not support adding several items at once.
  /// </summary>
  public class LogMessageCollection : ObservableCollection<MessageInlineViewModel>
  {
    public void AddRange(IList<MessageInlineViewModel> items)
    {
      if (items == null || items.Count == 0)
        return;
      if (items.Count == 1)
      {
        this.Add(items[0]);
        return;
      }

      this.CheckReentrancy();
      var startIndex = this.Count;
      foreach (var item in items)
        this.Items.Add(item);
      this.OnPropertyChanged(new PropertyChangedEventArgs(nameof(this.Count)));
      this.OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
      this.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, (IList)new List<MessageInlineViewModel>(items), startIndex));
    }
  }
}
