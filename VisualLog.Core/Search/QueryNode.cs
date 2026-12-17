using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VisualLog.Core.Search
{
  /// <summary>A node of a parsed <see cref="SearchQuery"/>.</summary>
  public abstract class QueryNode
  {
    public abstract bool IsMatch(string line);
  }

  /// <summary>Text to find in a line: a regex, or a literal text when the query does not use regex.</summary>
  public sealed class QueryTerm : QueryNode
  {
    // RegexOptions.Compiled is intentionally not used: the query is rebuilt on every
    // keystroke in search-as-you-type scenarios, and compiling to IL costs far more than
    // the interpreter saves on a single pass over a log.
    private readonly Regex regex;

    public string Text { get; }

    /// <summary>Order of the term in the query, from 0; tells the highlights of different terms apart.</summary>
    public int Index { get; }

    /// <summary>The term is under NOT: lines must not contain it, so it is not highlighted.</summary>
    public bool IsNegated { get; internal set; }

    /// <summary>
    /// Parse error of the regex pattern; null when the pattern is valid or regex is not used.
    /// On error the term falls back to searching the literal text.
    /// </summary>
    public string RegexError { get; }

    public QueryTerm(string text, int index, bool useRegex, bool matchCase)
    {
      this.Text = text ?? string.Empty;
      this.Index = index;
      var options = matchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
      if (useRegex)
      {
        try
        {
          this.regex = new Regex(this.Text, options);
          return;
        }
        catch (RegexParseException ex)
        {
          this.RegexError = ex.Message;
        }
      }
      this.regex = new Regex(Regex.Escape(this.Text), options);
    }

    public override bool IsMatch(string line) => this.regex.IsMatch(line);

    public MatchCollection Matches(string line) => this.regex.Matches(line);
  }

  public sealed class AndNode : QueryNode
  {
    public IReadOnlyList<QueryNode> Items { get; }

    public AndNode(IReadOnlyList<QueryNode> items)
    {
      this.Items = items;
    }

    public override bool IsMatch(string line) => this.Items.All(x => x.IsMatch(line));
  }

  public sealed class OrNode : QueryNode
  {
    public IReadOnlyList<QueryNode> Items { get; }

    public OrNode(IReadOnlyList<QueryNode> items)
    {
      this.Items = items;
    }

    public override bool IsMatch(string line) => this.Items.Any(x => x.IsMatch(line));
  }

  public sealed class NotNode : QueryNode
  {
    public QueryNode Item { get; }

    public NotNode(QueryNode item)
    {
      this.Item = item;
    }

    public override bool IsMatch(string line) => !this.Item.IsMatch(line);
  }
}
