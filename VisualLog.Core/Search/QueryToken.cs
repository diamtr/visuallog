namespace VisualLog.Core.Search
{
  public enum QueryTokenKind
  {
    Term,
    And,
    Or,
    Not,
  }

  /// <summary>
  /// A piece of the query text: a term or an operator, with its place in the text
  /// (for coloring the query in the search box).
  /// </summary>
  public sealed class QueryToken
  {
    public QueryTokenKind Kind { get; }

    /// <summary>Position of the token in the query text, quotes of a quoted term included.</summary>
    public int Start { get; }
    public int Length { get; }

    /// <summary>Text to search for: trimmed; for a quoted term without quotes and with "" unescaped. Null for operators.</summary>
    public string Value { get; }

    public bool IsQuoted { get; }

    public bool IsOperator => this.Kind != QueryTokenKind.Term;

    public QueryToken(QueryTokenKind kind, int start, int length, string value = null, bool isQuoted = false)
    {
      this.Kind = kind;
      this.Start = start;
      this.Length = length;
      this.Value = value;
      this.IsQuoted = isQuoted;
    }

    public override string ToString() => this.Kind == QueryTokenKind.Term ? $"Term({this.Value})" : this.Kind.ToString();
  }
}
