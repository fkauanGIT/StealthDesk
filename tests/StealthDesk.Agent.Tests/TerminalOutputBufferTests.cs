using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using StealthDesk.Agent.Core.Terminal;
using StealthDesk.Contracts.Terminal;

namespace StealthDesk.Agent.Tests;

/// <summary>
/// The agent runs as a system service, so a terminal whose output comes faster than a slow browser takes it must not
/// pile that output up in memory, and closing the terminal must drop whatever nobody will read (#317).
/// </summary>
public sealed class TerminalOutputBufferTests
{
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  [Fact]
  public async Task OutputFasterThanASlowBrowser_StaysBounded_InsteadOfPilingUp()
  {
    var sink = new GatedSink(blocks: true);
    var clock = new FakeTimeProvider();
    await using var buffer = new TerminalOutputBuffer(Guid.NewGuid(), sink, clock, NullLogger.Instance);

    // Each write is one full-size piece, so each is one item in the queue.
    var piece = new string('x', TerminalOutput.MaxTextBytes);
    var written = 0;
    var writer = Task.Run(() =>
    {
      for (var i = 0; i < TerminalOutputBuffer.QueueCapacity * 8; i++)
      {
        buffer.Write(TerminalOutputKind.Output, piece);
        Interlocked.Increment(ref written);
      }
    }, Cancel);

    // The sink never takes anything, so the queue fills and the writer has to wait: it can't pour 2000 pieces in.
    await UntilAsync(() => buffer.QueuedCount >= TerminalOutputBuffer.QueueCapacity);

    Assert.Equal(TerminalOutputBuffer.QueueCapacity, buffer.QueuedCount);
    Assert.False(writer.IsCompleted);
    Assert.True(Volatile.Read(ref written) < TerminalOutputBuffer.QueueCapacity * 8);

    // Let it go so the writer and the sending loop can finish and the buffer can dispose.
    sink.ReleaseAll();
    buffer.End("done");
    await writer;
  }

  [Fact]
  public async Task AClosedSession_DropsTheQueuedBacklog_AndStopsSending()
  {
    var sink = new GatedSink(blocks: true);
    var clock = new FakeTimeProvider();
    var buffer = new TerminalOutputBuffer(Guid.NewGuid(), sink, clock, NullLogger.Instance);

    // Twenty pieces queue up while the sink holds the very first one: one is in the sending loop, the rest wait.
    var piece = new string('x', TerminalOutput.MaxTextBytes);
    for (var i = 0; i < 20; i++)
    {
      buffer.Write(TerminalOutputKind.Output, piece);
    }

    await UntilAsync(() => sink.Entered >= 1);

    // The user closes the terminal: the backlog is for a screen nobody looks at any more.
    buffer.End("closed");

    // The sink comes back; only the piece already in flight and the end marker should go out, not the backlog.
    sink.ReleaseAll();
    await buffer.DisposeAsync();

    var sent = sink.Sent;
    Assert.True(sent.Count(x => x.Kind == TerminalOutputKind.Output) <= 1, $"Sent {sent.Count(x => x.Kind == TerminalOutputKind.Output)} output pieces; the backlog wasn't dropped.");
    var ended = Assert.Single(sent, x => x.Kind == TerminalOutputKind.Ended);
    Assert.Equal("closed", ended.Text);
  }

  private static async Task UntilAsync(Func<bool> condition)
  {
    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
    while (!condition())
    {
      Assert.True(DateTime.UtcNow < deadline, "Condition wasn't met in time.");
      await Task.Delay(15, Cancel);
    }
  }

  /// <summary>A sink that can be told to hold every send until released, so a slow browser can be simulated.</summary>
  private sealed class GatedSink(bool blocks) : ITerminalOutputSink
  {
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<TerminalOutput> _sent = [];
    private int _entered;

    public int Entered => Volatile.Read(ref _entered);

    public IReadOnlyList<TerminalOutput> Sent
    {
      get
      {
        lock (_sent)
        {
          return [.. _sent];
        }
      }
    }

    public async Task SendAsync(TerminalOutput output, CancellationToken cancellationToken)
    {
      Interlocked.Increment(ref _entered);
      if (blocks)
      {
        await _release.Task;
      }

      lock (_sent)
      {
        _sent.Add(output);
      }
    }

    public void ReleaseAll() => _release.TrySetResult();
  }
}
