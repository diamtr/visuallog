using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace VisualLog.Core
{
  public class Log
  {
    public List<Message> Messages { get; private set; }
    public Encoding Encoding { get; private set; }
    public Format Format { get; set; }
    public string SourceFilePath { get; private set; }

    private Action<Message> messageCatched;
    public event Action<Message> MessageCatched
    {
      add
      {
        if (messageCatched == null ||
            !messageCatched.GetInvocationList().Contains(value))
          this.messageCatched += value;
      }
      remove
      {
        this.messageCatched -= value;
      }
    }

    private LogReader reader;

    #region ctors

    public Log(string path)
    {
      this.Messages = new List<Message>();
      this.SourceFilePath = path;
      this.reader = new LogReader(path);
    }

    public Log(string path, Encoding encoding) : this(path)
    {
      this.Encoding = encoding; // TODO: maybe remove this.Encoding
      this.reader.SetEncoding(encoding);
    }

    #endregion

    #region Reading

    /// <summary>
    /// Reads the file and then watches it for new lines. May run on a background thread:
    /// <see cref="MessageCatched"/> is raised on the reading thread.
    /// </summary>
    public void Read(CancellationToken cancellationToken = default)
    {
      this.reader.LineReaded += this.CatchMessage;
      this.reader.ReadAndSubscribeUpdates(cancellationToken);
    }

    public void CatchMessage(string s)
    {
      var message = new Message(s);
      message.Read();
      lock (this.Messages)
        this.Messages.Add(message);
      this.messageCatched?.Invoke(message);
    }

    /// <summary>Copy of the messages read so far; safe while the log is being read on another thread.</summary>
    public List<Message> GetMessagesSnapshot()
    {
      lock (this.Messages)
        return new List<Message>(this.Messages);
    }

    #endregion

    public void ApplyFormat()
    {
      if (this.Format == null)
        return;

      foreach (var message in this.Messages)
        message.Items = this.Format.Deserialize(message);
    }
  }
}
