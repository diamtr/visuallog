using System.Collections.Generic;
using System.Threading;

namespace VisualLog.Core.Search
{
  public class SearchEngine
  {
    private const int CancellationCheckInterval = 4096;

    public static SearchResponse Search(Log log, SearchQuery query)
    {
      if (log == null)
        return new SearchResponse();

      // The log may still be read (or followed) on another thread
      var response = Search(log.GetMessagesSnapshot(), query);
      response.LogPath = log.SourceFilePath;
      return response;
    }

    /// <summary>
    /// Searches the given messages. Line numbers are index + 1 within <paramref name="messages"/>;
    /// null messages are skipped. Only reads the list, so it can run on a background thread
    /// as long as the list is not modified concurrently.
    /// </summary>
    public static SearchResponse Search(IReadOnlyList<Message> messages, SearchQuery query, CancellationToken cancellationToken = default)
    {
      cancellationToken.ThrowIfCancellationRequested();

      var response = new SearchResponse();
      if (messages == null || query?.Root == null)
        return response;

      var messagesCount = messages.Count;
      for (var index = 0; index < messagesCount; index++)
      {
        if (index % CancellationCheckInterval == 0)
          cancellationToken.ThrowIfCancellationRequested();

        var message = messages[index];
        if (message == null)
          continue;

        var entry = Search(message, query);
        if (entry == null)
          continue;
        entry.LineNumber = index + 1;
        response.Entries.Add(entry);
      }

      return response;
    }

    /// <summary>
    /// The entry of a matching message with its highlights, otherwise null.
    /// A message matched only through NOT has no highlights.
    /// </summary>
    public static SearchEntry Search(Message message, SearchQuery query)
    {
      if (message == null || query == null || !query.IsMatch(message.RawValue))
        return null;

      var entry = new SearchEntry(message);
      query.CollectMatches(message.RawValue, entry.Matches);
      return entry;
    }
  }
}
