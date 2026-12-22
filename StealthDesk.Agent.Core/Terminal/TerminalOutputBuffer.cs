using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using StealthDesk.Contracts.Terminal;

namespace StealthDesk.Agent.Core.Terminal;

/// <summary>Where a terminal session's output goes: towards the browser that opened it.</summary>
public interface ITerminalOutputSink
{
  Task SendAsync(TerminalOutput output, CancellationToken cancellationToken);
}

/// <summary>
/// Gathers what a session writes and sends it in order. PowerShell writes line by line, often thousands of lines for
/// one command; sending each would mean a message per line, so writes of the same kind are joined and sent shortly
/// after, cut into pieces that fit in a message.
/// </summary>
/// <remarks>
/// The queue between the session and the sink is bounded: when a slow browser can't keep up, writing waits for room,
/// so the session slows down instead of piling output up in the agent's memory. The agent runs as a system service,
/// so unbounded growth there would hurt the machine's user. Closing the session drops whatever is still queued —
/// nobody will read it — and a send that gets stuck is abandoned after <see cref="SendTimeout"/> so it can never hang
/// the service.
/// </remarks>
internal sealed class TerminalOutputBuffer : IAsyncDisposable
{
  // Each piece is at most TerminalOutput.MaxTextBytes (16 KiB), so the queue holds at most ~4 MiB before a fast
  // producer has to wait for the browser.
  internal const int QueueCapacity = 256;

  // Long enough to join a burst of lines, short enough to look immediate.
  private static readonly TimeSpan FlushDelay = TimeSpan.FromMilliseconds(100);

  // A single send that takes longer than this is abandoned, so a stuck connection never pins the queue or the service.
  private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);

  private readonly Guid _terminalId;
  private readonly ITerminalOutputSink _sink;
  private readonly TimeProvider _clock;
  private readonly ILogger _logger;
  private readonly Channel<TerminalOutput> _queue = Channel.CreateBounded<TerminalOutput>(
    new BoundedChannelOptions(QueueCapacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
  private readonly CancellationTokenSource _ending = new();
  private readonly Lock _gate = new();
  private readonly StringBuilder _pending = new();
  private readonly ITimer _flushTimer;
  private readonly Task _sending;
  private TerminalOutputKind _pendingKind;
  private string? _endReason;
  private int _endSignaled;
  private bool _ended;

  public TerminalOutputBuffer(Guid terminalId, ITerminalOutputSink sink, TimeProvider clock, ILogger logger)
  {
    _terminalId = terminalId;
    _sink = sink;
    _clock = clock;
    _logger = logger;
    _flushTimer = clock.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    _sending = Task.Run(SendQueuedAsync);
  }

  /// <summary>How much is waiting to be sent. For tests: it never passes <see cref="QueueCapacity"/>.</summary>
  internal int QueuedCount => _queue.Reader.Count;

  public void Write(TerminalOutputKind kind, string text)
  {
    if (string.IsNullOrEmpty(text))
    {
      return;
    }

    lock (_gate)
    {
      if (_ended)
      {
        return;
      }

      if (_pending.Length > 0 && kind != _pendingKind)
      {
        QueuePending();
      }

      var startsBatch = _pending.Length == 0;
      _pendingKind = kind;
      _pending.Append(text);
      if (_pending.Length >= TerminalOutput.MaxTextBytes)
      {
        QueuePending();
      }
      else if (startsBatch)
      {
        _flushTimer.Change(FlushDelay, Timeout.InfiniteTimeSpan);
      }
    }
  }

  /// <summary>Sends what was written so far without waiting, e.g. before waiting for an answer.</summary>
  public void Flush()
  {
    lock (_gate)
    {
      QueuePending();
    }
  }

  /// <summary>Empties the screen: what wasn't sent yet would be cleared anyway, so it is dropped.</summary>
  public void Clear()
  {
    lock (_gate)
    {
      if (_ended)
      {
        return;
      }

      _flushTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
      _pending.Clear();
      Enqueue(new TerminalOutput(_terminalId, TerminalOutputKind.Cleared, string.Empty));
    }
  }

  /// <summary>
  /// Ends the session: sends <paramref name="reason"/> as its last output and stops. Output still queued is dropped —
  /// the session is over and nobody will read it — and nothing written afterwards is sent.
  /// </summary>
  public void End(string reason)
  {
    // Before the gate: releases a writer that is waiting for room on a full queue, which would otherwise hold the gate.
    if (Interlocked.Exchange(ref _endSignaled, 1) == 0)
    {
      _ending.Cancel();
    }

    lock (_gate)
    {
      if (_ended)
      {
        return;
      }

      _ended = true;
      _endReason = reason;
      _flushTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
      _pending.Clear();
    }

    _queue.Writer.TryComplete();
  }

  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _endSignaled, 1) == 0)
    {
      _ending.Cancel();
    }

    lock (_gate)
    {
      _ended = true;
    }

    _queue.Writer.TryComplete();
    await _flushTimer.DisposeAsync();
    await _sending;
    _ending.Dispose();
  }

  // Under _gate.
  private void QueuePending()
  {
    _flushTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    if (_pending.Length == 0)
    {
      return;
    }

    foreach (var piece in Pieces(_pending.ToString()))
    {
      if (!Enqueue(new TerminalOutput(_terminalId, _pendingKind, piece)))
      {
        break;
      }
    }

    _pending.Clear();
  }

  // Under _gate. Waits for room so a slow browser slows the session instead of piling up output; returns false once
  // the session is ending, so the caller stops queuing.
  private bool Enqueue(TerminalOutput output)
  {
    try
    {
      _queue.Writer.WriteAsync(output, _ending.Token).AsTask().GetAwaiter().GetResult();
      return true;
    }
    catch (OperationCanceledException)
    {
      return false;
    }
    catch (ChannelClosedException)
    {
      return false;
    }
  }

  private async Task SendQueuedAsync()
  {
    try
    {
      await foreach (var output in _queue.Reader.ReadAllAsync())
      {
        if (_ending.IsCancellationRequested)
        {
          // The session closed: drop the backlog nobody will read.
          break;
        }

        await SendOneAsync(output);
      }
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "The output loop of terminal {TerminalId} stopped.", _terminalId);
    }

    // Always let the browser know the session ended, and why, even after the backlog was dropped.
    if (_endReason is { } reason)
    {
      await SendOneAsync(new TerminalOutput(_terminalId, TerminalOutputKind.Ended, reason));
    }
  }

  private async Task SendOneAsync(TerminalOutput output)
  {
    try
    {
      // WaitAsync abandons the wait if the send gets stuck, so one bad connection never pins the service; the send is
      // the only way output reaches the browser, so it is given a generous timeout before being given up on.
      await _sink.SendAsync(output, CancellationToken.None).WaitAsync(SendTimeout, _clock);
    }
    catch (Exception ex)
    {
      // The browser may be gone or stuck; the session goes on, as a console does when nobody looks at it.
      _logger.LogWarning(ex, "Couldn't send output of terminal {TerminalId}.", _terminalId);
    }
  }

  /// <summary>The text cut into pieces of at most <see cref="TerminalOutput.MaxTextBytes"/>, never inside a character.</summary>
  internal static IEnumerable<string> Pieces(string text)
  {
    var start = 0;
    var bytes = 0;
    for (var i = 0; i < text.Length;)
    {
      var width = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
      var size = Encoding.UTF8.GetByteCount(text.AsSpan(i, width));
      if (bytes + size > TerminalOutput.MaxTextBytes)
      {
        yield return text[start..i];
        start = i;
        bytes = 0;
      }

      bytes += size;
      i += width;
    }

    if (start < text.Length)
    {
      yield return text[start..];
    }
  }
}
