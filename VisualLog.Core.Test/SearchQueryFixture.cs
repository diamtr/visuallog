using NUnit.Framework;
using System.Linq;
using VisualLog.Core.Search;

namespace VisualLog.Core.Test
{
  [TestFixture]
  public class SearchQueryFixture
  {
    /// <summary>The tree as text: terms in [], operators in uppercase with parentheses.</summary>
    private static string Describe(QueryNode node)
    {
      switch (node)
      {
        case QueryTerm term:
          return $"[{term.Text}]";
        case NotNode not:
          return $"NOT {Describe(not.Item)}";
        case AndNode and:
          return "(" + string.Join(" AND ", and.Items.Select(Describe)) + ")";
        case OrNode or:
          return "(" + string.Join(" OR ", or.Items.Select(Describe)) + ")";
        default:
          return "null";
      }
    }

    private static string Tree(string text)
    {
      var query = SearchQuery.Parse(text);
      Assert.That(query.Error, Is.Null, $"'{text}'");
      return Describe(query.Root);
    }

    [TestCase("error", "[error]")]
    [TestCase("  error  ", "[error]")]
    [TestCase("connection refused", "[connection refused]")]
    [TestCase("a AND b", "([a] AND [b])")]
    [TestCase("a OR b", "([a] OR [b])")]
    [TestCase("a AND b AND c", "([a] AND [b] AND [c])")]
    [TestCase("a AND b OR c", "(([a] AND [b]) OR [c])")]
    [TestCase("a OR b AND c", "([a] OR ([b] AND [c]))")]
    [TestCase("a NOT b", "([a] AND NOT [b])")]
    [TestCase("a AND NOT b", "([a] AND NOT [b])")]
    [TestCase("NOT b", "NOT [b]")]
    [TestCase("NOT NOT b", "NOT NOT [b]")]
    [TestCase("a AND b OR c NOT d", "(([a] AND [b]) OR ([c] AND NOT [d]))")]
    [TestCase("a  \t AND\tb", "([a] AND [b])")]
    public void Precedence(string text, string expected)
    {
      Assert.That(Tree(text), Is.EqualTo(expected));
    }

    [TestCase("error or timeout", "[error or timeout]")]
    [TestCase("ORDER BY id", "[ORDER BY id]")]
    [TestCase("a_OR_b", "[a_OR_b]")]
    [TestCase("ANDROID", "[ANDROID]")]
    [TestCase("NOTICE x", "[NOTICE x]")]
    [TestCase("a ORb", "[a ORb]")]
    public void OperatorsOnlyAsSeparateUppercaseWords(string text, string expected)
    {
      Assert.That(Tree(text), Is.EqualTo(expected));
    }

    [TestCase("\"a OR b\"", "[a OR b]")]
    [TestCase("\"a OR b\" OR c", "([a OR b] OR [c])")]
    [TestCase("\" spaced \"", "[ spaced ]")]
    [TestCase("\"say \"\"hi\"\"\"", "[say \"hi\"]")]
    [TestCase("\"OR\"", "[OR]")]
    public void QuotedTerms(string text, string expected)
    {
      Assert.That(Tree(text), Is.EqualTo(expected));
    }

    [TestCase("\"level\":\"Error\"", "[\"level\":\"Error\"]")]
    [TestCase("key=\"value\"", "[key=\"value\"]")]
    [TestCase("\"unclosed", "[\"unclosed]")]
    [TestCase("\"a\" b", "[\"a\" b]")]
    [TestCase("\"\"", "[\"\"]")]
    [TestCase("\"level\":\"Error\" AND x", "([\"level\":\"Error\"] AND [x])")]
    public void QuotesNotWrappingTheWholeTermAreText(string text, string expected)
    {
      Assert.That(Tree(text), Is.EqualTo(expected));
    }

    [TestCase("AND")]
    [TestCase("a AND")]
    [TestCase("a OR")]
    [TestCase("a NOT")]
    [TestCase("NOT")]
    [TestCase("OR a")]
    [TestCase("AND a")]
    [TestCase("a AND OR b")]
    [TestCase("a OR OR b")]
    [TestCase("a AND AND b")]
    public void SyntaxErrors(string text)
    {
      var query = SearchQuery.Parse(text);

      Assert.That(query.Error, Is.Not.Null.And.Not.Empty);
      Assert.That(query.HasRegexError, Is.False);
      Assert.That(query.Root, Is.Null);
      Assert.That(query.Terms, Is.Empty);
    }

    [Test]
    public void ErrorMessagesNameTheOperator()
    {
      Assert.That(SearchQuery.Parse("a AND").Error, Is.EqualTo("Missing search text after AND"));
      Assert.That(SearchQuery.Parse("OR a").Error, Is.EqualTo("Missing search text before OR"));
      Assert.That(SearchQuery.Parse("a AND OR b").Error, Is.EqualTo("Missing search text between AND and OR"));
    }

    [TestCase("")]
    [TestCase(null)]
    [TestCase("   ")]
    public void EmptyQuery(string text)
    {
      var query = SearchQuery.Parse(text);

      Assert.That(query.IsEmpty, Is.True);
      Assert.That(query.Error, Is.Null);
      Assert.That(query.Root, Is.Null);
      Assert.That(query.IsMatch("anything"), Is.False);
    }

    [Test]
    public void TermsAreIndexedInOrderAndNegationIsMarked()
    {
      var query = SearchQuery.Parse("a OR NOT b AND c NOT NOT d");

      Assert.That(query.Terms.Select(x => x.Text), Is.EqualTo(new[] { "a", "b", "c", "d" }));
      Assert.That(query.Terms.Select(x => x.Index), Is.EqualTo(new[] { 0, 1, 2, 3 }));
      Assert.That(query.Terms.Select(x => x.IsNegated), Is.EqualTo(new[] { false, true, false, false }));
    }

    [Test]
    public void RegexWithSpacesAndAlternationIsOneTerm()
    {
      var query = SearchQuery.Parse(@"user \d+ (login|logout)");

      Assert.That(query.Error, Is.Null);
      Assert.That(query.Terms.Count, Is.EqualTo(1));
      Assert.That(query.IsMatch("user 42 logout"), Is.True);
    }

    [Test]
    public void OptionsApplyToEveryTerm()
    {
      var query = SearchQuery.Parse("A.B AND c", useRegex: false, matchCase: false);

      Assert.That(query.IsMatch("x a.b C"), Is.True);
      Assert.That(query.IsMatch("x axb C"), Is.False);
    }

    [Test]
    public void TokensKeepPositionsForColoring()
    {
      var tokens = SearchQuery.Tokenize("err  AND \"a OR b\"");

      Assert.That(tokens.Select(x => (x.Kind, x.Start, x.Length)), Is.EqualTo(new[]
      {
        (QueryTokenKind.Term, 0, 3),
        (QueryTokenKind.And, 5, 3),
        (QueryTokenKind.Term, 9, 8),
      }));
      Assert.That(tokens[2].IsQuoted, Is.True);
      Assert.That(tokens[2].Value, Is.EqualTo("a OR b"));
    }

    [TestCase("", QueryTokenKind.And, "c")]
    [TestCase("  ", QueryTokenKind.Or, "c")]
    [TestCase("", QueryTokenKind.Not, "NOT c")]
    [TestCase("a", QueryTokenKind.And, "a AND c")]
    [TestCase("a ", QueryTokenKind.Or, "a OR c")]
    [TestCase("a", QueryTokenKind.Not, "a NOT c")]
    [TestCase("a OR b", QueryTokenKind.Or, "a OR b OR c")]
    [TestCase("a OR b", QueryTokenKind.And, "a AND c OR b AND c")]
    [TestCase("a  OR  b NOT x", QueryTokenKind.Not, "a NOT c OR b NOT x NOT c")]
    [TestCase("\"x OR y\" OR b", QueryTokenKind.And, "\"x OR y\" AND c OR b AND c")]
    public void Combine(string query, QueryTokenKind op, string expected)
    {
      Assert.That(SearchQuery.Combine(query, op, "c"), Is.EqualTo(expected));
    }

    [Test]
    public void CombinedQueryMeansTheOldOneNarrowed()
    {
      var lines = new[] { "a", "b", "a c", "b c", "c", "a x c" };
      var old = SearchQuery.Parse("a OR b");
      var and = SearchQuery.Parse(SearchQuery.Combine(old.Text, QueryTokenKind.And, "c"));
      var not = SearchQuery.Parse(SearchQuery.Combine(old.Text, QueryTokenKind.Not, "c"));

      foreach (var line in lines)
      {
        Assert.That(and.IsMatch(line), Is.EqualTo(old.IsMatch(line) && line.Contains('c')), line);
        Assert.That(not.IsMatch(line), Is.EqualTo(old.IsMatch(line) && !line.Contains('c')), line);
      }
    }

    [TestCase("plain text", "plain text")]
    [TestCase("a OR b", "\"a OR b\"")]
    [TestCase("NOT", "\"NOT\"")]
    [TestCase(" padded", "\" padded\"")]
    [TestCase("\"x\"", "\"\"\"x\"\"\"")]
    [TestCase("\"level\":\"Error\"", "\"level\":\"Error\"")]
    public void QuoteIfNeeded(string text, string expected)
    {
      var quoted = SearchQuery.QuoteIfNeeded(text);

      Assert.That(quoted, Is.EqualTo(expected));
      var query = SearchQuery.Parse(quoted);
      Assert.That(query.Terms.Single().Text, Is.EqualTo(text));
    }
  }
}
