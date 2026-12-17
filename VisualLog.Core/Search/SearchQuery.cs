using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace VisualLog.Core.Search
{
  /// <summary>
  /// A search query typed by the user, parsed.
  /// <para>
  /// Syntax: terms joined by the operators AND, OR, NOT. Operators are recognized only in uppercase
  /// and separated by whitespace, so "or", "ORDER" or "a_OR_b" are plain text. NOT binds tightest,
  /// then AND, then OR: "a AND b OR c" = (a AND b) OR c. "a NOT b" is short for "a AND NOT b".
  /// A term is the text between operators, trimmed; spaces inside it are kept ("connection refused").
  /// A term wrapped entirely in double quotes is taken as is, operators inside are text ("a OR b");
  /// a quote inside a quoted term is doubled (""). Quotes elsewhere are ordinary characters.
  /// </para>
  /// </summary>
  public sealed class SearchQuery
  {
    private const string AndWord = "AND";
    private const string OrWord = "OR";
    private const string NotWord = "NOT";

    private readonly List<QueryTerm> terms = new List<QueryTerm>();

    public string Text { get; }
    public bool UseRegex { get; }
    public bool MatchCase { get; }

    public IReadOnlyList<QueryToken> Tokens { get; }

    /// <summary>The expression to match lines with; null when the query is empty or has a syntax error.</summary>
    public QueryNode Root { get; private set; }

    /// <summary>All terms in the order they are written.</summary>
    public IReadOnlyList<QueryTerm> Terms => this.terms;

    /// <summary>Syntax error, otherwise the regex error of the first invalid term; null - the query is fine.</summary>
    public string Error { get; private set; }

    /// <summary>The query is not valid as a regex, but its syntax is fine (terms fall back to literal text).</summary>
    public bool HasRegexError { get; private set; }

    /// <summary>Nothing to search for: no text, or only whitespace.</summary>
    public bool IsEmpty => this.Tokens.Count == 0;

    private SearchQuery(string text, bool useRegex, bool matchCase)
    {
      this.Text = text ?? string.Empty;
      this.UseRegex = useRegex;
      this.MatchCase = matchCase;
      this.Tokens = Tokenize(this.Text);
    }

    public static SearchQuery Parse(string text, bool useRegex = true, bool matchCase = true)
    {
      var query = new SearchQuery(text, useRegex, matchCase);
      if (!query.IsEmpty)
        new Parser(query).Run();
      return query;
    }

    public bool IsMatch(string line)
    {
      return this.Root != null && this.Root.IsMatch(line ?? string.Empty);
    }

    /// <summary>
    /// Adds the highlights of a line: every occurrence of every term that is not under NOT,
    /// ordered by position (equal positions - by term order).
    /// </summary>
    public void CollectMatches(string line, List<MatchEntry> into)
    {
      line ??= string.Empty;
      var start = into.Count;
      foreach (var term in this.terms)
      {
        if (term.IsNegated)
          continue;
        foreach (System.Text.RegularExpressions.Match match in term.Matches(line))
          into.Add(new MatchEntry() { Index = match.Index, Length = match.Length, TermIndex = term.Index });
      }
      if (this.terms.Count > 1 && into.Count - start > 1)
      {
        // Stable: equal positions keep term order
        var sorted = into.Skip(start).OrderBy(x => x.Index).ToList();
        into.RemoveRange(start, sorted.Count);
        into.AddRange(sorted);
      }
    }

    /// <summary>
    /// Makes a query that searches for the text as one term: wraps it in quotes
    /// when it would be read otherwise (operators, leading quote, spaces around).
    /// </summary>
    public static string QuoteIfNeeded(string text)
    {
      if (string.IsNullOrEmpty(text))
        return text;
      var tokens = Tokenize(text);
      if (tokens.Count == 1 && !tokens[0].IsOperator && !tokens[0].IsQuoted && tokens[0].Value == text)
        return text;
      return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>
    /// Adds a term to a query with an operator, as the user would type it.
    /// OR: appended ("a OR b" → "a OR b OR c"). AND / NOT: there are no parentheses, so the term is
    /// added to every OR group to narrow all the results: "a OR b" AND c → "a AND c OR b AND c",
    /// which is (a OR b) AND c. An empty query gives the term alone ("c", "NOT c").
    /// </summary>
    /// <param name="term">The term as it goes into the query, e.g. made by <see cref="QuoteIfNeeded"/>.</param>
    public static string Combine(string query, QueryTokenKind op, string term)
    {
      if (op == QueryTokenKind.Term)
        throw new System.ArgumentException("An operator is expected", nameof(op));
      query ??= string.Empty;
      var tokens = Tokenize(query);
      var notTerm = $"{NotWord} {term}";
      if (tokens.Count == 0)
        return op == QueryTokenKind.Not ? notTerm : term;
      if (op == QueryTokenKind.Or)
        return $"{query.Trim()} {OrWord} {term}";

      var addition = op == QueryTokenKind.And ? $" {AndWord} {term}" : $" {notTerm}";
      var groups = new List<string>();
      var start = 0;
      foreach (var token in tokens.Where(x => x.Kind == QueryTokenKind.Or))
      {
        groups.Add(query.Substring(start, token.Start - start).Trim());
        start = token.Start + token.Length;
      }
      groups.Add(query.Substring(start).Trim());
      return string.Join($" {OrWord} ", groups.Select(x => x + addition));
    }

    public override string ToString() => this.Text;

    #region Tokenizer

    public static IReadOnlyList<QueryToken> Tokenize(string text)
    {
      var tokens = new List<QueryToken>();
      if (string.IsNullOrEmpty(text))
        return tokens;

      var i = 0;
      var n = text.Length;
      while (true)
      {
        while (i < n && char.IsWhiteSpace(text[i]))
          i++;
        if (i >= n)
          break;

        var op = OperatorAt(text, i);
        if (op != null)
        {
          tokens.Add(op);
          i += op.Length;
          continue;
        }

        if (text[i] == '"' && TryReadQuoted(text, i, out var quoted))
        {
          tokens.Add(quoted);
          i += quoted.Length;
          continue;
        }

        // Plain term: up to the whitespace before the next operator
        var end = i;
        while (end < n)
        {
          if (!char.IsWhiteSpace(text[end]))
          {
            end++;
            continue;
          }
          var next = end;
          while (next < n && char.IsWhiteSpace(text[next]))
            next++;
          if (next >= n || OperatorAt(text, next) != null)
            break;
          end = next;
        }
        tokens.Add(new QueryToken(QueryTokenKind.Term, i, end - i, text.Substring(i, end - i)));
        i = end;
      }
      return tokens;
    }

    /// <summary>Operator token at the position: the word followed by whitespace or the end of the text.</summary>
    private static QueryToken OperatorAt(string text, int index)
    {
      if (IsWordAt(text, index, AndWord))
        return new QueryToken(QueryTokenKind.And, index, AndWord.Length);
      if (IsWordAt(text, index, OrWord))
        return new QueryToken(QueryTokenKind.Or, index, OrWord.Length);
      if (IsWordAt(text, index, NotWord))
        return new QueryToken(QueryTokenKind.Not, index, NotWord.Length);
      return null;
    }

    private static bool IsWordAt(string text, int index, string word)
    {
      if (string.CompareOrdinal(text, index, word, 0, word.Length) != 0)
        return false;
      var after = index + word.Length;
      return after >= text.Length || char.IsWhiteSpace(text[after]);
    }

    /// <summary>
    /// A quoted term: "..." with "" for a quote inside, not empty, followed by the end of the text
    /// or by an operator. Otherwise the quote is an ordinary character (e.g. "level":"Error").
    /// </summary>
    private static bool TryReadQuoted(string text, int start, out QueryToken token)
    {
      token = null;
      var value = new StringBuilder();
      var i = start + 1;
      var n = text.Length;
      while (true)
      {
        if (i >= n)
          return false; // not closed
        if (text[i] == '"')
        {
          if (i + 1 < n && text[i + 1] == '"')
          {
            value.Append('"');
            i += 2;
            continue;
          }
          break;
        }
        value.Append(text[i]);
        i++;
      }

      var end = i + 1;
      var next = end;
      while (next < n && char.IsWhiteSpace(text[next]))
        next++;
      if (value.Length == 0)
        return false;
      if (next < n && (next == end || OperatorAt(text, next) == null))
        return false;

      token = new QueryToken(QueryTokenKind.Term, start, end - start, value.ToString(), isQuoted: true);
      return true;
    }

    #endregion

    #region Parser

    /// <summary>
    /// query := and (OR and)*
    /// and   := unary ((AND unary) | (NOT-prefixed unary))*
    /// unary := NOT unary | term
    /// </summary>
    private sealed class Parser
    {
      private readonly SearchQuery query;
      private readonly IReadOnlyList<QueryToken> tokens;
      private int position;

      public Parser(SearchQuery query)
      {
        this.query = query;
        this.tokens = query.Tokens;
      }

      public void Run()
      {
        var root = this.ParseOr();
        if (root == null)
        {
          this.query.terms.Clear();
          return;
        }
        this.query.Root = root;
        MarkNegated(root, false);
        var invalid = this.query.terms.FirstOrDefault(x => x.RegexError != null);
        if (invalid != null)
        {
          this.query.Error = invalid.RegexError;
          this.query.HasRegexError = true;
        }
      }

      private static void MarkNegated(QueryNode node, bool negated)
      {
        switch (node)
        {
          case QueryTerm term:
            term.IsNegated = negated;
            break;
          case NotNode not:
            MarkNegated(not.Item, !negated);
            break;
          case AndNode and:
            foreach (var item in and.Items)
              MarkNegated(item, negated);
            break;
          case OrNode or:
            foreach (var item in or.Items)
              MarkNegated(item, negated);
            break;
        }
      }

      private QueryToken Peek => this.position < this.tokens.Count ? this.tokens[this.position] : null;

      private QueryNode ParseOr()
      {
        var items = new List<QueryNode>();
        string after = null;
        while (true)
        {
          var item = this.ParseAnd(after);
          if (item == null)
            return null;
          items.Add(item);
          if (this.Peek == null)
            break;
          // ParseAnd stops only at OR or at the end
          this.position++;
          after = OrWord;
        }
        return items.Count == 1 ? items[0] : new OrNode(items);
      }

      /// <param name="after">The operator before this group (OR), for the error message; null - start of the query.</param>
      private QueryNode ParseAnd(string after)
      {
        var items = new List<QueryNode>();
        var first = this.ParseUnary(after);
        if (first == null)
          return null;
        items.Add(first);
        while (true)
        {
          var next = this.Peek;
          if (next == null || next.Kind == QueryTokenKind.Or)
            break;
          QueryNode item;
          if (next.Kind == QueryTokenKind.And)
          {
            this.position++;
            item = this.ParseUnary(AndWord);
          }
          else
          {
            // NOT right after a term: "a NOT b" = "a AND NOT b"
            item = this.ParseUnary(null);
          }
          if (item == null)
            return null;
          items.Add(item);
        }
        return items.Count == 1 ? items[0] : new AndNode(items);
      }

      /// <param name="after">The operator just read, for the error message; null - none.</param>
      private QueryNode ParseUnary(string after)
      {
        var token = this.Peek;
        if (token == null)
          return this.Fail($"Missing search text after {after ?? NotWord}");
        switch (token.Kind)
        {
          case QueryTokenKind.Term:
            this.position++;
            var term = new QueryTerm(token.Value, this.query.terms.Count, this.query.UseRegex, this.query.MatchCase);
            this.query.terms.Add(term);
            return term;
          case QueryTokenKind.Not:
            this.position++;
            var negated = this.ParseUnary(NotWord);
            if (negated == null)
              return null;
            return new NotNode(negated);
          default:
            var word = token.Kind == QueryTokenKind.And ? AndWord : OrWord;
            return after != null
              ? this.Fail($"Missing search text between {after} and {word}")
              : this.Fail($"Missing search text before {word}");
        }
      }

      private QueryNode Fail(string error)
      {
        this.query.Error = error;
        return null;
      }
    }

    #endregion
  }
}
