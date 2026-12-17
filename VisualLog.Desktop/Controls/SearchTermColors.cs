using System.Windows.Media;

namespace VisualLog.Desktop.Controls
{
  /// <summary>
  /// Highlight colors of the search terms: each term of a query (<see cref="Core.Search.QueryTerm.Index"/>)
  /// gets its own color, repeating after <see cref="Count"/>. The first one is the classic yellow,
  /// so a search for one term looks as it always did.
  /// </summary>
  public static class SearchTermColors
  {
    // Light: results list (solid); Log: over the log text (translucent); Current: the result the log was moved to
    private static readonly (Color Light, Color Log, Color Current)[] Palette =
    {
      (Rgb(0xFF, 0xE7, 0xA3), Argb(0x90, 0xFF, 0xD5, 0x4F), Argb(0xD0, 0xFF, 0x9E, 0x2C)), // yellow
      (Rgb(0xC8, 0xEF, 0xC4), Argb(0x90, 0x81, 0xD6, 0x7A), Argb(0xD0, 0x43, 0xB5, 0x3A)), // green
      (Rgb(0xCD, 0xE3, 0xFF), Argb(0x90, 0x85, 0xB8, 0xFF), Argb(0xD0, 0x3D, 0x8B, 0xFF)), // blue
      (Rgb(0xFF, 0xD1, 0xE8), Argb(0x90, 0xFF, 0x8C, 0xC6), Argb(0xD0, 0xFF, 0x4F, 0xA3)), // pink
      (Rgb(0xE2, 0xD4, 0xFF), Argb(0x90, 0xB7, 0x93, 0xFF), Argb(0xD0, 0x8B, 0x5C, 0xF6)), // violet
      (Rgb(0xC9, 0xF0, 0xEE), Argb(0x90, 0x70, 0xD6, 0xCF), Argb(0xD0, 0x20, 0xB2, 0xA8)), // teal
    };

    private static readonly Brush[] LightBrushes = Create(x => x.Light);
    private static readonly Brush[] LogBrushes = Create(x => x.Log);
    private static readonly Brush[] CurrentBrushes = Create(x => x.Current);

    public static int Count => Palette.Length;

    /// <summary>Background of a match in the results list.</summary>
    public static Brush Light(int termIndex) => LightBrushes[Slot(termIndex)];

    /// <summary>Background of a match over the log text.</summary>
    public static Brush Log(int termIndex) => LogBrushes[Slot(termIndex)];

    /// <summary>Background of a match on the line of the current result.</summary>
    public static Brush Current(int termIndex) => CurrentBrushes[Slot(termIndex)];

    /// <summary>The palette slot of the term: the same for all its brushes.</summary>
    public static int Slot(int termIndex) => (termIndex % Palette.Length + Palette.Length) % Palette.Length;

    private static Brush[] Create(System.Func<(Color Light, Color Log, Color Current), Color> pick)
    {
      var brushes = new Brush[Palette.Length];
      for (var i = 0; i < Palette.Length; i++)
      {
        var brush = new SolidColorBrush(pick(Palette[i]));
        brush.Freeze();
        brushes[i] = brush;
      }
      return brushes;
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    private static Color Argb(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);
  }
}
