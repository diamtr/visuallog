using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VisualLog.Core
{
  public class LogReader
  {
    public string Path { get; private set; }
    public Encoding Encoding { get; private set; }
    public long ReadedBytesCount { get; private set; }
    public bool ReadingInProcess { get; private set; }

    private Action<string> lineReaded;
    public event Action<string> LineReaded
    {
      add
      {
        if (this.lineReaded == null ||
            !this.lineReaded.GetInvocationList().Contains(value))
          this.lineReaded += value;
      }
      remove
      {
        this.lineReaded -= value;
      }
    }

    public LogReader(string path)
    {
      this.Path = path;
      this.Encoding = Encoding.Default;
    }

    public void SetEncoding(Encoding encoding)
    {
      this.Encoding = encoding;
    }

    /// <summary>
    /// Reads the file from the start, then watches it for new lines.
    /// Cancelled - stops reading and does not watch.
    /// </summary>
    public void ReadAndSubscribeUpdates(CancellationToken cancellationToken = default)
    {
      this.ReadingInProcess = true;
      this.ReadedBytesCount = 0;
      try
      {
        this.ReadFromOffset(0, cancellationToken);
        if (!cancellationToken.IsCancellationRequested)
          this.SubscribeUpdates();
      }
      catch (Exception ex)
      {
        // TODO: !!!
      }
      finally
      {
        this.ReadingInProcess = false;
      }
    }

    public void SubscribeUpdates()
    {
      var fileInfo = new FileInfo(this.Path);
      // The watcher blocks its thread for the whole life of the log: a dedicated thread,
      // so that opened logs do not starve the thread pool
      Task.Factory.StartNew(() =>
      {
        using (var fileWatcher = new FileWatcher(fileInfo))
        {
          fileWatcher.FileSizeChanged += this.ReadUpdates;
          fileWatcher.StartWatch();
        }
      }, TaskCreationOptions.LongRunning);
    }

    public void ReadUpdates()
    {
      if (this.ReadingInProcess)
        return;

      this.ReadingInProcess = true;
      try
      {
        this.ReadFromOffset(this.ReadedBytesCount);
      }
      catch (Exception ex)
      {
        // TODO: !!!
      }
      finally
      {
        this.ReadingInProcess = false;
      }
    }

    public void ReadFromOffset(long offset, CancellationToken cancellationToken = default)
    {
      using (var fileStream = new FileStream(this.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
      using (var streamReader = new StreamReader(fileStream, this.Encoding))
      {
        streamReader.BaseStream.Seek(offset, SeekOrigin.Begin);
        while (streamReader.Peek() >= 0)
        {
          if (cancellationToken.IsCancellationRequested)
            return;
          var line = streamReader.ReadLine();
          if (string.IsNullOrEmpty(line))
            continue;
          if (this.lineReaded != null)
            this.lineReaded.Invoke(line);
        }
        this.ReadedBytesCount = streamReader.BaseStream.Length;
      }
    }
  }
}
