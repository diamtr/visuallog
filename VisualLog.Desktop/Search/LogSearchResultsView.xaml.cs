using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VisualLog.Desktop.LogManager;

namespace VisualLog.Desktop.Search
{
  /// <summary>Found lines of one log in the search in opened logs.</summary>
  public partial class LogSearchResultsView : UserControl
  {
    public LogSearchResultsView()
    {
      InitializeComponent();
    }

    private void EntriesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
      // Only a double click on a row, not on the scrollbar
      var item = ItemsControl.ContainerFromElement(this.EntriesList, e.OriginalSource as DependencyObject) as ListViewItem;
      if (item?.DataContext is SearchEntryViewModel entry && this.DataContext is LogSearchResultsViewModel vm)
      {
        vm.OpenEntryCommand.Execute(entry);
        e.Handled = true;
      }
    }
  }
}
