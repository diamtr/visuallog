using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VisualLog.Desktop.Search
{
  /// <summary>Search in opened logs on the home view.</summary>
  public partial class SearchVew : UserControl
  {
    public SearchVew()
    {
      InitializeComponent();
      this.PreviewKeyDown += this.SearchVew_PreviewKeyDown;
    }

    private void SearchVew_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (this.DataContext is not SearchViewModel vm)
        return;

      // Alt+key arrives as Key.System
      var key = e.Key == Key.System ? e.SystemKey : e.Key;
      if (Keyboard.Modifiers == ModifierKeys.Alt && key == Key.R)
      {
        vm.UseRegex = !vm.UseRegex;
        e.Handled = true;
      }
      else if (Keyboard.Modifiers == ModifierKeys.Alt && key == Key.C)
      {
        vm.MatchCase = !vm.MatchCase;
        e.Handled = true;
      }
      else if (Keyboard.Modifiers == ModifierKeys.Alt && key == Key.Down && this.QueryTextBox.IsKeyboardFocusWithin)
      {
        this.HistoryToggle.IsChecked = true;
        e.Handled = true;
      }
      else if (key == Key.Escape && (this.HistoryToggle.IsChecked == true || this.LogsToggle.IsChecked == true))
      {
        this.HistoryToggle.IsChecked = false;
        this.LogsToggle.IsChecked = false;
        e.Handled = true;
      }
    }

    private void HistoryItem_Click(object sender, RoutedEventArgs e)
    {
      this.HistoryToggle.IsChecked = false;
      this.QueryTextBox.Focus();
      Keyboard.Focus(this.QueryTextBox);
    }
  }
}
