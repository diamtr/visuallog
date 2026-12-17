using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using VisualLog.Core.Search;
using VisualLog.Desktop.Settings;

namespace VisualLog.Desktop.LogManager
{
  // Line N of the log text is LogMessages[N - 1]: the reader skips empty lines and a message never holds
  // a line break, so the lines map one to one. Only visible lines are styled, as before with the list.

  /// <summary>Text color, weight, style and strikethrough of a line by the highlighting rules.</summary>
  internal sealed class LineStyleColorizer : DocumentColorizingTransformer
  {
    private readonly Func<int, LineStyle> styleOfLine;

    /// <param name="styleOfLine">Look of a line by its 1-based number, null - default look.</param>
    public LineStyleColorizer(Func<int, LineStyle> styleOfLine)
    {
      this.styleOfLine = styleOfLine;
    }

    protected override void ColorizeLine(DocumentLine line)
    {
      if (line.Length == 0)
        return;
      var style = this.styleOfLine(line.LineNumber);
      if (style == null)
        return;
      this.ChangeLinePart(line.Offset, line.EndOffset, element =>
      {
        var properties = element.TextRunProperties;
        // No text color in the rule: keep the color of the log text
        if (!ReferenceEquals(style.Foreground, LineStyle.DefaultForeground))
          properties.SetForegroundBrush(style.Foreground);
        if (style.IsBold || style.IsItalic)
        {
          var typeface = properties.Typeface;
          properties.SetTypeface(new Typeface(typeface.FontFamily, style.FontStyle, style.FontWeight, typeface.Stretch));
        }
        if (style.TextDecorations != null)
          properties.SetTextDecorations(style.TextDecorations);
      });
    }
  }

  /// <summary>Background of a line by the highlighting rules, across the whole width of the view.</summary>
  internal sealed class LineBackgroundRenderer : IBackgroundRenderer
  {
    private readonly Func<int, LineStyle> styleOfLine;

    public LineBackgroundRenderer(Func<int, LineStyle> styleOfLine)
    {
      this.styleOfLine = styleOfLine;
    }

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
      if (!textView.VisualLinesValid)
        return;
      foreach (var visualLine in textView.VisualLines)
      {
        var style = this.styleOfLine(visualLine.FirstDocumentLine.LineNumber);
        if (style == null || ReferenceEquals(style.Background, LineStyle.DefaultBackground))
          continue;
        var top = visualLine.VisualTop - textView.ScrollOffset.Y;
        drawingContext.DrawRectangle(style.Background, null, new Rect(0, top, textView.ActualWidth, visualLine.Height));
      }
    }
  }

  /// <summary>
  /// The line of the current search result: a faint band across the whole width of the view. It is drawn in the coordinates of the view, not of the text, so it stays
  /// in sight however far the log is scrolled to the side.
  /// </summary>
  internal sealed class CurrentResultLineRenderer : IBackgroundRenderer
  {
    private static readonly Brush BandBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x14, 0x0F, 0x6C, 0xBD)));

    private readonly Func<int> currentLineNumber;

    /// <param name="currentLineNumber">1-based line of the current search result, 0 - none.</param>
    public CurrentResultLineRenderer(Func<int> currentLineNumber)
    {
      this.currentLineNumber = currentLineNumber;
    }

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
      var lineNumber = this.currentLineNumber();
      if (lineNumber < 1 || !textView.VisualLinesValid)
        return;
      foreach (var visualLine in textView.VisualLines)
      {
        if (visualLine.FirstDocumentLine.LineNumber != lineNumber)
          continue;
        var top = Math.Round(visualLine.VisualTop - textView.ScrollOffset.Y);
        var height = Math.Round(visualLine.Height);
        var width = textView.ActualWidth;
        drawingContext.DrawRectangle(BandBrush, null, new Rect(0, top, width, height));
        return;
      }
    }

    private static Brush Freeze(Brush brush)
    {
      brush.Freeze();
      return brush;
    }
  }

  /// <summary>
  /// Marks the search matches in the visible lines, each term in its own color
  /// (<see cref="Controls.SearchTermColors"/>); the matches of the current result stand out.
  /// </summary>
  internal sealed class SearchMatchRenderer : IBackgroundRenderer
  {
    private readonly Func<IList<SearchEntryViewModel>> entries;
    private readonly Func<SearchEntry> currentEntry;

    /// <param name="entries">Search results ordered by line number.</param>
    /// <param name="currentEntry">The result the log was moved to, null - none.</param>
    public SearchMatchRenderer(Func<IList<SearchEntryViewModel>> entries, Func<SearchEntry> currentEntry)
    {
      this.entries = entries;
      this.currentEntry = currentEntry;
    }

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
      var entries = this.entries();
      if (entries == null || entries.Count == 0 || !textView.VisualLinesValid)
        return;
      var current = this.currentEntry();
      // One geometry per palette slot: [slot] - other results, [slot + count] - the current one
      var count = Controls.SearchTermColors.Count;
      var builders = new BackgroundGeometryBuilder[count * 2];
      foreach (var visualLine in textView.VisualLines)
      {
        var line = visualLine.FirstDocumentLine;
        var entry = FindByLine(entries, line.LineNumber);
        if (entry == null)
          continue;
        var isCurrent = current != null && current.LineNumber == entry.LineNumber;
        foreach (var match in entry.Matches)
        {
          var start = Math.Clamp(match.Index, 0, line.Length);
          var length = Math.Clamp(match.Length, 0, line.Length - start);
          if (length == 0)
            continue;
          var slot = Controls.SearchTermColors.Slot(match.TermIndex) + (isCurrent ? count : 0);
          var builder = builders[slot] ??= new BackgroundGeometryBuilder { AlignToWholePixels = true, CornerRadius = 2 };
          builder.AddSegment(textView, new TextSegment { StartOffset = line.Offset + start, Length = length });
        }
      }
      // Other results first, so that the current one is drawn over them
      for (var slot = 0; slot < builders.Length; slot++)
      {
        var geometry = builders[slot]?.CreateGeometry();
        if (geometry == null)
          continue;
        var brush = slot < count ? Controls.SearchTermColors.Log(slot) : Controls.SearchTermColors.Current(slot - count);
        drawingContext.DrawGeometry(brush, null, geometry);
      }
    }

    /// <summary>Binary search by the line number; the results are kept in the order of the lines.</summary>
    internal static SearchEntry FindByLine(IList<SearchEntryViewModel> entries, int lineNumber)
    {
      int low = 0, high = entries.Count - 1;
      while (low <= high)
      {
        var middle = low + (high - low) / 2;
        var entry = entries[middle]?.SearchEntry;
        if (entry == null)
          return null;
        if (entry.LineNumber == lineNumber)
          return entry;
        if (entry.LineNumber < lineNumber)
          low = middle + 1;
        else
          high = middle - 1;
      }
      return null;
    }
  }
}
