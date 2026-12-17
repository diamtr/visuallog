using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using VisualLog.Core.Search;

namespace VisualLog.Desktop.Controls
{
  /// <summary>
  /// Marks the syntax of a search query in a text box: operators (AND, OR, NOT) get a tinted
  /// background; when the query has several terms, each term is underlined in its highlight color
  /// (<see cref="SearchTermColors"/>), excluded (NOT) terms with a gray dashed line.
  /// A plain one-term query is left as is.
  /// <code>&lt;TextBox controls:QuerySyntaxHighlight.IsEnabled="True"/&gt;</code>
  /// </summary>
  public static class QuerySyntaxHighlight
  {
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
      "IsEnabled", typeof(bool), typeof(QuerySyntaxHighlight), new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty AdornerProperty = DependencyProperty.RegisterAttached(
      "Adorner", typeof(QuerySyntaxAdorner), typeof(QuerySyntaxHighlight));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
      if (d is not TextBox textBox)
        return;
      if ((bool)e.NewValue)
      {
        textBox.Loaded += TextBox_Loaded;
        textBox.Unloaded += TextBox_Unloaded;
        if (textBox.IsLoaded)
          Attach(textBox);
      }
      else
      {
        textBox.Loaded -= TextBox_Loaded;
        textBox.Unloaded -= TextBox_Unloaded;
        Detach(textBox);
      }
    }

    private static void TextBox_Loaded(object sender, RoutedEventArgs e) => Attach((TextBox)sender);
    private static void TextBox_Unloaded(object sender, RoutedEventArgs e) => Detach((TextBox)sender);

    private static void Attach(TextBox textBox)
    {
      if (textBox.GetValue(AdornerProperty) != null)
        return;
      var layer = AdornerLayer.GetAdornerLayer(textBox);
      if (layer == null)
        return;
      var adorner = new QuerySyntaxAdorner(textBox);
      layer.Add(adorner);
      textBox.SetValue(AdornerProperty, adorner);
    }

    private static void Detach(TextBox textBox)
    {
      if (textBox.GetValue(AdornerProperty) is not QuerySyntaxAdorner adorner)
        return;
      adorner.Release();
      AdornerLayer.GetAdornerLayer(textBox)?.Remove(adorner);
      textBox.ClearValue(AdornerProperty);
    }

    private sealed class QuerySyntaxAdorner : Adorner
    {
      private static readonly Brush OperatorBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x30, 0x0F, 0x6C, 0xBD)));
      private static readonly Pen NegatedPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)), 1.5)
      {
        DashStyle = new DashStyle(new double[] { 2, 1.5 }, 0),
      });
      private const double UnderlineThickness = 2;

      private readonly TextBox textBox;

      public QuerySyntaxAdorner(TextBox textBox) : base(textBox)
      {
        this.textBox = textBox;
        this.IsHitTestVisible = false;
        textBox.TextChanged += this.Refresh;
        textBox.SizeChanged += this.Refresh;
        textBox.IsVisibleChanged += this.TextBox_IsVisibleChanged;
        textBox.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(this.Refresh));
        this.FollowVisibility();
      }

      public void Release()
      {
        this.textBox.TextChanged -= this.Refresh;
        this.textBox.SizeChanged -= this.Refresh;
        this.textBox.IsVisibleChanged -= this.TextBox_IsVisibleChanged;
        this.textBox.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(this.Refresh));
      }

      private void Refresh(object sender, EventArgs e) => this.InvalidateVisual();

      private void TextBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => this.FollowVisibility();

      /// <summary>
      /// The adorner layer belongs to the window and does not hide the marks of a text box that is hidden
      /// but still loaded (e.g. the log view while the home view is shown): they would stay over other content.
      /// </summary>
      private void FollowVisibility()
      {
        this.Visibility = this.textBox.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        this.InvalidateVisual();
      }

      protected override void OnRender(DrawingContext drawingContext)
      {
        if (!this.textBox.IsVisible)
          return;
        var text = this.textBox.Text;
        if (string.IsNullOrWhiteSpace(text))
          return;
        var query = SearchQuery.Parse(text);
        var hasOperators = false;
        foreach (var token in query.Tokens)
          hasOperators |= token.IsOperator;
        if (!hasOperators)
          return;

        drawingContext.PushClip(new RectangleGeometry(this.ContentBounds()));
        var termNumber = 0;
        foreach (var token in query.Tokens)
        {
          var rect = this.TokenRect(token);
          if (token.IsOperator)
          {
            if (!rect.IsEmpty)
            {
              rect.Inflate(2, 0);
              drawingContext.DrawRoundedRectangle(OperatorBrush, null, rect, 3, 3);
            }
            continue;
          }
          // Terms are numbered in the order they are written, like QueryTerm.Index; known only for a valid query
          var term = query.Root != null && termNumber < query.Terms.Count ? query.Terms[termNumber] : null;
          termNumber++;
          if (term == null || rect.IsEmpty)
            continue;
          var y = Math.Round(rect.Bottom) + 0.5;
          if (term.IsNegated)
            drawingContext.DrawLine(NegatedPen, new Point(rect.Left, y), new Point(rect.Right, y));
          else
            drawingContext.DrawRectangle(SearchTermColors.Current(term.Index), null,
              new Rect(rect.Left, y - 0.5, rect.Width, UnderlineThickness));
        }
        drawingContext.Pop();
      }

      /// <summary>The token in the coordinates of the text box; empty while the text is not laid out.</summary>
      private Rect TokenRect(QueryToken token)
      {
        if (token.Length <= 0 || token.Start + token.Length > this.textBox.Text.Length)
          return Rect.Empty;
        var start = this.textBox.GetRectFromCharacterIndex(token.Start);
        var end = this.textBox.GetRectFromCharacterIndex(token.Start + token.Length - 1, true);
        if (start.IsEmpty || end.IsEmpty || end.Right <= start.Left)
          return Rect.Empty;
        return new Rect(new Point(start.Left, Math.Min(start.Top, end.Top)), new Point(end.Right, Math.Max(start.Bottom, end.Bottom)));
      }

      /// <summary>Where the text is shown: marks of the scrolled out text are cut off.</summary>
      private Rect ContentBounds()
      {
        var bounds = new Rect(this.textBox.RenderSize);
        if (this.textBox.Template?.FindName("PART_ContentHost", this.textBox) is FrameworkElement host && host.IsVisible)
        {
          var hostBounds = host.TransformToAncestor(this.textBox).TransformBounds(new Rect(host.RenderSize));
          bounds = new Rect(hostBounds.Left, bounds.Top, hostBounds.Width, bounds.Height);
        }
        return bounds;
      }

      private static T Freeze<T>(T freezable) where T : Freezable
      {
        freezable.Freeze();
        return freezable;
      }
    }
  }
}
