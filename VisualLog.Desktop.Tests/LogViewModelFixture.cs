using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using VisualLog.Core;
using VisualLog.Desktop.LogManager;

namespace VisualLog.Desktop.Tests
{
  [TestFixture]
  public class LogViewModelFixture
  {
    [Test]
    public void NewLogViewModel()
    {
      var vm = new LogViewModel();
      Assert.That(vm.LogMessages, Is.Empty);
      Assert.That(vm.Encodings, Is.Not.Empty);
      Assert.That(vm.Encodings, Is.EquivalentTo(Encoding.GetEncodings().Select(x => vm.GetEncodingDisplayName(x.GetEncoding()))));
      Assert.That(vm.SelectedEncoding, Does.StartWith("65001"));
      Assert.That(vm.State, Is.Not.Null);
      Assert.That(vm.State.FollowTail, Is.True);
    }

    [Test]
    public void InitEncodings()
    {
      var vm = new LogViewModel();
      vm.Encodings = new List<string>();
      Assert.That(vm.Encodings, Is.Empty);
      vm.InitEncodings();
      Assert.That(vm.Encodings, Is.Not.Empty);
      Assert.That(vm.Encodings, Is.EquivalentTo(Encoding.GetEncodings().Select(x => vm.GetEncodingDisplayName(x.GetEncoding()))));
    }

    [Test]
    public void ReadLog()
    {
      var vm = new LogViewModel();
      Assert.That(vm.LogMessages, Is.Empty);
      vm.ReadLog();
      Assert.That(vm.LogMessages, Is.Empty);

      var logLines = new string[]
      {
        "line1",
        "line2",
        "line3"
      };
      File.WriteAllLines("testlog.log", logLines);

      var expectedMessages = new List<Message>();
      expectedMessages.Add(new Message("line1"));
      expectedMessages.Add(new Message("line2"));
      expectedMessages.Add(new Message("line3"));

      vm.ReadLog("testlog.log");
      Assert.That(vm.LogMessages, Is.Not.Empty);
      Assert.That(vm.LogMessages.Select(x => x.Message), Is.EqualTo(expectedMessages));

      vm.ReadLog();
      Assert.That(vm.LogMessages, Is.Not.Empty);
      Assert.That(vm.LogMessages.Select(x => x.Message), Is.EqualTo(expectedMessages));

      File.Delete("testlog.log");
    }

    [Test]
    public void ReadLogAsync()
    {
      var path = Path.Combine(Path.GetTempPath(), $"visuallog_async_{Guid.NewGuid():N}.log");
      var logLines = Enumerable.Range(1, 50000).Select(x => $"line{x}").ToArray();
      File.WriteAllLines(path, logLines);
      try
      {
        var vm = new LogViewModel(path);
        var loading = vm.ReadLogAsync();
        // Returns at once: the lines come later, on this (view) thread
        Assert.That(vm.IsLoading, Is.True);
        Assert.That(loading.IsCompleted, Is.False);

        WaitLoaded(vm);
        Assert.That(loading.IsCompleted, Is.True);
        Assert.That(vm.IsLoading, Is.False);
        Assert.That(vm.LogMessages.Select(x => x.Message.RawValue), Is.EqualTo(logLines));

        // A new read replaces the lines of the previous one, which is dropped
        var first = vm.ReadLogAsync();
        var second = vm.ReadLogAsync();
        Assert.That(first.IsCompleted, Is.True);
        WaitLoaded(vm);
        Assert.That(second.IsCompleted, Is.True);
        Assert.That(vm.LogMessages.Count, Is.EqualTo(logLines.Length));
        Assert.That(vm.LogMessages.Last().Message.RawValue, Is.EqualTo(logLines.Last()));

        // Closed while loading: stops, no lines come anymore
        vm.ReadLogAsync();
        vm.Dispose();
        Assert.That(vm.IsLoading, Is.False);
        var count = vm.LogMessages.Count;
        Pump(300);
        Assert.That(vm.LogMessages.Count, Is.EqualTo(count));
      }
      finally
      {
        try { File.Delete(path); } catch { }
      }
    }

    [Test]
    public void ReadLogAsyncEndsWhileLinesKeepComing()
    {
      var path = Path.Combine(Path.GetTempPath(), $"visuallog_live_{Guid.NewGuid():N}.log");
      File.WriteAllLines(path, Enumerable.Range(1, 20000).Select(x => $"line{x}"));
      var vm = new LogViewModel(path);
      using var stop = new System.Threading.CancellationTokenSource();
      try
      {
        vm.ReadLogAsync();
        // A log being written: new lines never stop coming from another thread (the file watcher)
        var writer = Task.Run(() =>
        {
          while (!stop.IsCancellationRequested)
            vm.OnNewLogMessageCatched(new Message("live line"));
        });
        WaitLoaded(vm);
        Assert.That(vm.IsLoading, Is.False);
        // Every line of the file is there, in order (the test's live lines come in between)
        Assert.That(vm.LogMessages.Select(x => x.Message.RawValue).Where(x => x != "live line"),
                    Is.EqualTo(Enumerable.Range(1, 20000).Select(x => $"line{x}")));
        stop.Cancel();
        writer.Wait();
      }
      finally
      {
        stop.Cancel();
        vm.Dispose();
        try { File.Delete(path); } catch { }
      }
    }

    /// <summary>Lets the dispatcher of this thread add the lines read in the background until the log is loaded.</summary>
    public static void WaitLoaded(LogViewModel vm, int timeoutMs = 10000)
    {
      var end = DateTime.Now.AddMilliseconds(timeoutMs);
      while (!vm.Loading.IsCompleted && DateTime.Now < end)
        Pump(10);
      Assert.That(vm.Loading.IsCompleted, Is.True, "The log was not loaded in time");
    }

    private static void Pump(int milliseconds)
    {
      var end = DateTime.Now.AddMilliseconds(milliseconds);
      do
      {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
          System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        System.Threading.Thread.Sleep(5);
      } while (DateTime.Now < end);
    }

    [Test]
    public void OnNewLogMessageCatched()
    {
      var vm = new LogViewModel();
      var logLines = new string[]
      {
        "line1",
        "line2",
        "line3"
      };
      File.WriteAllLines("testlog.log", logLines);

      Assert.That(vm.LogMessages, Is.Empty);

      var expectedMessages = new List<Message>();
      expectedMessages.Add(new Message("line1"));
      expectedMessages.Add(new Message("line2"));
      expectedMessages.Add(new Message("line3"));
      vm.ReadLog("testlog.log");
      Assert.That(vm.LogMessages, Is.Not.Empty);
      Assert.That(vm.LogMessages.Select(x => x.Message), Is.EqualTo(expectedMessages));

      expectedMessages.Add(new Message("line4"));
      Assert.DoesNotThrow(() => { vm.OnNewLogMessageCatched(new Message("line4")); });
      vm.FlushPendingMessages();
      Assert.That(vm.LogMessages, Is.Not.Empty);
      Assert.That(vm.LogMessages.Select(x => x.Message), Is.EqualTo(expectedMessages));
    }

    [Test]
    public void FollowTail()
    {
      var vm = new LogViewModel();
      var logLines = new string[]
      {
        "line1",
        "line2",
        "line3"
      };
      File.WriteAllLines("testlog.log", logLines);

      Assert.That(vm.LogMessages, Is.Empty);
      Assert.DoesNotThrow(() => { vm.FollowTail(); });
      Assert.That(vm.LogMessages, Is.Empty);

      var expectedMessages = new List<Message>();
      expectedMessages.Add(new Message("line1"));
      expectedMessages.Add(new Message("line2"));
      expectedMessages.Add(new Message("line3"));
      vm.ReadLog("testlog.log");
      Assert.That(vm.LogMessages, Is.Not.Empty);
      Assert.That(vm.LogMessages.Select(x => x.Message), Is.EqualTo(expectedMessages));

      expectedMessages.Add(new Message("line4"));
      File.AppendAllLines("testlog.log", new string[] { "line4" });
      Task.Run(() => { System.Threading.Thread.Sleep(TimeSpan.FromMilliseconds(FileWatcher.DefaultWatchInterval + 1300)); }).Wait();
      vm.FlushPendingMessages();
      Assert.That(vm.LogMessages, Is.Not.Empty);
      
      Task.Run(() => { System.Threading.Thread.Sleep(TimeSpan.FromMilliseconds(FileWatcher.DefaultWatchInterval + 1300)); }).Wait();
      vm.FlushPendingMessages();
      Assert.That(vm.LogMessages.Select(x => x.Message), Is.EqualTo(expectedMessages));

      TestContext.WriteLine($"Attempt: {TestContext.CurrentContext.CurrentRepeatCount}");
    }
  }
}