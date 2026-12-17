using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VisualLog.Core.Search;

namespace VisualLog.Desktop.LogManager
{
  /// <summary>Details of one line of the log: <see cref="MessageDetailsViewModel"/>.</summary>
  public partial class MessageDetailsView : UserControl
  {
    /// <summary>
    /// Searches the log for the text selected in a text box of the details (the text view, a value of the tree).
    /// Ctrl+F (parameter "focus") also moves the focus to the query box, as Ctrl+F in the log does.
    /// Not executable without a selection within one line: Ctrl+F then goes on to the log view.
    /// </summary>
    public static readonly RoutedUICommand SearchSelectionCommand =
      new RoutedUICommand("Search selected text", nameof(SearchSelectionCommand), typeof(MessageDetailsView));

    /// <summary>
    /// Adds the selected text to the query of the log with the operator given as the parameter
    /// ("And", "Or", "Not"; also in the Tag of the menu item) and searches.
    /// </summary>
    public static readonly RoutedUICommand CombineSelectionCommand =
      new RoutedUICommand("Add selected text to the search", nameof(CombineSelectionCommand), typeof(MessageDetailsView));

    public MessageDetailsView()
    {
      InitializeComponent();
      this.CommandBindings.Add(new CommandBinding(SearchSelectionCommand, SearchSelection_Executed, SearchSelection_CanExecute));
      this.CommandBindings.Add(new CommandBinding(CombineSelectionCommand, CombineSelection_Executed, CombineSelection_CanExecute));
      this.ContextMenuOpening += MessageDetailsView_ContextMenuOpening;
    }

    /// <summary>Ctrl+C in the tree: the selected part of a value if any, otherwise the whole value of the selected node.</summary>
    private void FieldsTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
      if (e.Key != Key.C || Keyboard.Modifiers != ModifierKeys.Control)
        return;
      if (Keyboard.FocusedElement is TextBox box && box.SelectionLength > 0)
        return;
      if ((sender as TreeView)?.SelectedItem is JsonNodeViewModel node)
      {
        node.CopyValueCommand.Execute(null);
        e.Handled = true;
      }
    }

    #region Search the selected text

    /// <summary>The searchable text selected in the text box the command is routed from, null if there is none.</summary>
    private string SearchableSelection(object source)
    {
      // From the menu the command is routed from its text box; from Ctrl+F from this view itself
      // (a key binding targets the element it is set on): then the text box with the focus
      var box = source as TextBox;
      if (box == null && Keyboard.FocusedElement is TextBox focused && this.IsAncestorOf(focused))
        box = focused;
      var text = box?.SelectedText;
      return SearchViewModel.IsSearchableText(text) ? text : null;
    }

    private void SearchSelection_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
      e.CanExecute = SearchableSelection(e.OriginalSource) != null && this.FindLogViewModel() != null;
      // Not executable: Ctrl+F is left to the binding of the log view
      e.ContinueRouting = !e.CanExecute;
    }

    private void SearchSelection_Executed(object sender, ExecutedRoutedEventArgs e)
    {
      var text = SearchableSelection(e.OriginalSource);
      var logViewModel = this.FindLogViewModel();
      if (text == null || logViewModel == null)
        return;
      if (e.Parameter as string == "focus")
        logViewModel.ShowSearchPanelCommand.Execute(text);
      else
        logViewModel.SearchTextCommand.Execute(text);
      e.Handled = true;
    }

    private void CombineSelection_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
      e.CanExecute = SearchableSelection(e.OriginalSource) != null && this.FindLogViewModel() != null
        && Enum.TryParse<QueryTokenKind>(e.Parameter as string, out _);
    }

    private void CombineSelection_Executed(object sender, ExecutedRoutedEventArgs e)
    {
      var text = SearchableSelection(e.OriginalSource);
      var logViewModel = this.FindLogViewModel();
      if (text == null || logViewModel == null || !Enum.TryParse<QueryTokenKind>(e.Parameter as string, out var op))
        return;
      _ = logViewModel.SearchViewModel.SearchCombinedAsync(text, op);
      e.Handled = true;
    }

    /// <summary>The menu items show the text they search for (and the query they make).</summary>
    private void MessageDetailsView_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
      // The menu that opens: of the nearest element under the mouse that has one
      var current = e.OriginalSource as DependencyObject;
      while (current != null && !(current is FrameworkElement fe && fe.ContextMenu != null))
        current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
      if (!(current is FrameworkElement owner))
        return;
      var text = SearchableSelection(owner);
      foreach (var item in owner.ContextMenu.Items)
      {
        if (item is MenuItem menuItem && menuItem.Command == SearchSelectionCommand)
        {
          // TextBlock: an underscore in the selected text is not an access key
          menuItem.Header = new TextBlock { Text = text != null ? $"Search “{LogView.Shorten(text, 40)}”" : "Search selected text" };
        }
        else if (item is MenuItem combineItem && combineItem.Command == CombineSelectionCommand)
        {
          LogView.SetupCombineMenuItem(combineItem, text, this.FindLogViewModel()?.SearchViewModel);
        }
      }
    }

    /// <summary>The log the details are of: the data context of the log view around this one.</summary>
    private LogViewModel FindLogViewModel()
    {
      DependencyObject current = this;
      while (current != null)
      {
        if (current is LogView view)
          return view.DataContext as LogViewModel;
        current = VisualTreeHelper.GetParent(current);
      }
      return null;
    }

    #endregion
  }
}
