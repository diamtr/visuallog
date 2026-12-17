using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using VisualLog.Core.Search;

namespace VisualLog.Core.Test
{
  [TestFixture]
  public class SearchEngineFixture
  {
    private const string TestLogsDirName = @"test_logs";

    private static int[] MatchIndexes(SearchQuery query, string line)
    {
      var entry = SearchEngine.Search(new Message(line), query);
      return entry?.Matches.Select(x => x.Index).ToArray() ?? Array.Empty<int>();
    }

    [Test]
    public void MatchCaseIsTrueByDefault()
    {
      Assert.That(SearchQuery.Parse("x").MatchCase, Is.True);
    }

    [Test]
    public void MatchCaseTrueFindsOnlyExactCase()
    {
      Assert.That(MatchIndexes(SearchQuery.Parse("test", matchCase: true), "test Test TEST"), Is.EqualTo(new[] { 0 }));
    }

    [Test]
    public void MatchCaseFalseIgnoresCase()
    {
      Assert.That(MatchIndexes(SearchQuery.Parse("test", matchCase: false), "test Test TEST"), Is.EqualTo(new[] { 0, 5, 10 }));
    }

    [Test]
    public void MatchCaseFalseWithLiteralText()
    {
      Assert.That(MatchIndexes(SearchQuery.Parse("a.b", useRegex: false, matchCase: false), "A.B axb"), Is.EqualTo(new[] { 0 }));
    }

    [Test]
    public void RegexErrorForInvalidPattern()
    {
      var query = SearchQuery.Parse("a(b");

      Assert.That(query.Error, Is.Not.Null.And.Not.Empty);
      Assert.That(query.HasRegexError, Is.True);
    }

    [Test]
    public void InvalidPatternFallsBackToLiteralSearch()
    {
      Assert.That(MatchIndexes(SearchQuery.Parse("a(b"), "xx a(b ab"), Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public void RegexErrorIsNullForValidPattern()
    {
      Assert.That(SearchQuery.Parse(@"a\d+b").Error, Is.Null);
    }

    [Test]
    public void RegexErrorIsNullWhenUseRegexIsFalse()
    {
      Assert.That(SearchQuery.Parse("a(b", useRegex: false).Error, Is.Null);
    }

    [Test]
    public void RegexErrorOfAnyTermIsReported()
    {
      var query = SearchQuery.Parse("ok AND a(b");

      Assert.That(query.Error, Is.Not.Null);
      Assert.That(query.HasRegexError, Is.True);
      Assert.That(query.Terms[1].RegexError, Is.Not.Null);
    }

    [Test]
    public void SearchMessagesNumbersLinesByIndexAndSkipsNulls()
    {
      var messages = new List<Message>()
      {
        new Message("foo"),
        null,
        new Message("bar"),
        new Message("foo bar"),
        null,
      };

      var response = SearchEngine.Search(messages, SearchQuery.Parse("bar"));

      Assert.That(response.LogPath, Is.Null);
      Assert.That(response.Entries.Select(x => x.LineNumber), Is.EqualTo(new[] { 3, 4 }));
      Assert.That(response.Entries[0].Message, Is.SameAs(messages[2]));
      Assert.That(response.Entries[1].Matches, Is.EqualTo(new[] { new MatchEntry() { Index = 4, Length = 3 } }));
    }

    [Test]
    public void SearchMessagesWithPreCancelledTokenThrows()
    {
      var messages = new List<Message>() { new Message("foo") };
      using var cts = new CancellationTokenSource();
      cts.Cancel();

      Assert.That(() => SearchEngine.Search(messages, SearchQuery.Parse("foo"), cts.Token),
        Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public void SearchMessagesWithNullArgumentsReturnsEmptyResponse()
    {
      Assert.That(SearchEngine.Search((IReadOnlyList<Message>)null, SearchQuery.Parse("x")).Entries, Is.Empty);
      Assert.That(SearchEngine.Search(new List<Message>() { new Message("x") }, null).Entries, Is.Empty);
    }

    [Test]
    public void EmptyOrInvalidQueryFindsNothing()
    {
      var messages = new List<Message>() { new Message("a AND b") };

      Assert.That(SearchEngine.Search(messages, SearchQuery.Parse("")).Entries, Is.Empty);
      Assert.That(SearchEngine.Search(messages, SearchQuery.Parse("   ")).Entries, Is.Empty);
      Assert.That(SearchEngine.Search(messages, SearchQuery.Parse("a AND")).Entries, Is.Empty);
    }

    [Test]
    public void SearchLogDelegatesAndSetsLogPath()
    {
      var path = Path.Combine(TestLogsDirName, "searchstringstatic.log");
      var log = new Log(path);
      log.Read();

      var query = SearchQuery.Parse("test");
      var fromLog = SearchEngine.Search(log, query);
      var fromList = SearchEngine.Search(log.Messages, query);

      Assert.That(fromLog.LogPath, Is.EqualTo(log.SourceFilePath));
      Assert.That(fromLog.Entries, Is.EqualTo(fromList.Entries));
      Assert.That(fromLog.Entries.Select(x => x.LineNumber), Is.EqualTo(new[] { 2, 3, 5 }));
    }

    [Test]
    public void AndRequiresAllTerms()
    {
      var messages = new List<Message>() { new Message("error"), new Message("timeout"), new Message("error: timeout") };

      var response = SearchEngine.Search(messages, SearchQuery.Parse("error AND timeout"));

      Assert.That(response.Entries.Select(x => x.LineNumber), Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public void OrRequiresAnyTerm()
    {
      var messages = new List<Message>() { new Message("error"), new Message("info"), new Message("fatal") };

      var response = SearchEngine.Search(messages, SearchQuery.Parse("error OR fatal"));

      Assert.That(response.Entries.Select(x => x.LineNumber), Is.EqualTo(new[] { 1, 3 }));
    }

    [Test]
    public void NotExcludesLines()
    {
      var messages = new List<Message>() { new Message("error heartbeat"), new Message("error db"), new Message("info") };

      Assert.That(SearchEngine.Search(messages, SearchQuery.Parse("error NOT heartbeat")).Entries.Select(x => x.LineNumber),
        Is.EqualTo(new[] { 2 }));
      Assert.That(SearchEngine.Search(messages, SearchQuery.Parse("NOT heartbeat")).Entries.Select(x => x.LineNumber),
        Is.EqualTo(new[] { 2, 3 }));
    }

    [Test]
    public void LineMatchedOnlyByNotHasNoHighlights()
    {
      var entry = SearchEngine.Search(new Message("info"), SearchQuery.Parse("NOT heartbeat"));

      Assert.That(entry, Is.Not.Null);
      Assert.That(entry.Matches, Is.Empty);
    }

    [Test]
    public void NegatedTermsAreNotHighlighted()
    {
      var entry = SearchEngine.Search(new Message("error db error"), SearchQuery.Parse("error NOT heartbeat"));

      Assert.That(entry.Matches.Select(x => x.Index), Is.EqualTo(new[] { 0, 9 }));
    }

    [Test]
    public void MatchesOfAllTermsAreSortedByIndexWithTermIndex()
    {
      var entry = SearchEngine.Search(new Message("aaa bbb ccc aaa"), SearchQuery.Parse("ccc OR aaa OR bbb"));

      Assert.That(entry, Is.Not.Null);
      Assert.That(entry.Matches.Select(x => x.Index), Is.EqualTo(new[] { 0, 4, 8, 12 }));
      Assert.That(entry.Matches.Select(x => x.TermIndex), Is.EqualTo(new[] { 1, 2, 0, 1 }));
    }

    [Test]
    public void OverlappingMatchesAreKeptAndSorted()
    {
      var entry = SearchEngine.Search(new Message("abcd"), SearchQuery.Parse("bc OR abc"));

      Assert.That(entry.Matches, Is.EqualTo(new[]
      {
        new MatchEntry() { Index = 0, Length = 3, TermIndex = 1 },
        new MatchEntry() { Index = 1, Length = 2, TermIndex = 0 },
      }));
    }

    [Test]
    public void RegexAlternationInsideTermStillWorks()
    {
      var messages = new List<Message>() { new Message("warn"), new Message("error"), new Message("info") };

      var response = SearchEngine.Search(messages, SearchQuery.Parse("warn|error"));

      Assert.That(response.Entries.Select(x => x.LineNumber), Is.EqualTo(new[] { 1, 2 }));
    }
  }
}
