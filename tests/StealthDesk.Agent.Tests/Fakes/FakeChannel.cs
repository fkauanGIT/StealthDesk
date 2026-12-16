using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using StealthDesk.Contracts.Messaging;
using StealthDesk.Contracts.Realtime;
using StealthDesk.Contracts.Terminal;
using StealthDesk.Realtime;

namespace StealthDesk.Agent.Tests.Fakes;

/// <summary>A realtime channel with a scripted server: it records every report and terminal output, and answers as told.</summary>
internal sealed class FakeChannel : IRealtimeChannel<IAgentGateway>, IAgentGateway
{
  private readonly Queue<bool> _openResults = new();

  public HubConnectionState State { get; set; } = HubConnectionState.Connected;
  public IAgentGateway Server => this;
  public List<SignedEnvelope<DeviceReport>> Received { get; } = [];
  public List<Uri> OpenedEndpoints { get; } = [];
  public int OpenAttempts { get; private set; }

  /// <summary>What the server answers; by default it accepts and echoes the device's identity.</summary>
  public Func<DeviceReport, GatewayReply<ReportReceipt>> Answer { get; set; } =
    report => GatewayReply.Accept(new ReportReceipt(report.DeviceId, report.TenantId, DateTimeOffset.UtcNow));

  public event Func<Task>? Restored;
  public event Func<Exception?, Task>? Lost;

  /// <summary>The next <see cref="OpenAsync"/> calls fail this many times before succeeding.</summary>
  public void FailOpens(int times)
  {
    for (var i = 0; i < times; i++)
    {
      _openResults.Enqueue(false);
    }
  }

  public Task<bool> OpenAsync(Uri endpoint, Action<HttpConnectionOptions>? configure = null, CancellationToken cancellationToken = default)
  {
    OpenAttempts++;
    OpenedEndpoints.Add(endpoint);
    var opened = !_openResults.TryDequeue(out var result) || result;
    State = opened ? HubConnectionState.Connected : HubConnectionState.Disconnected;
    return Task.FromResult(opened);
  }

  public Task<GatewayReply<ReportReceipt>> SubmitReport(SignedEnvelope<DeviceReport> envelope)
  {
    lock (Received)
    {
      Received.Add(envelope);
    }

    return Task.FromResult(Answer(envelope.Payload));
  }

  public List<SignedEnvelope<UpdateFailureReport>> UpdateFailures { get; } = [];

  /// <summary>What the server answers a <see cref="SubmitUpdateFailure"/> call with; accepts by default.</summary>
  public Func<UpdateFailureReport, GatewayReply<bool>> UpdateFailureAnswer { get; set; } = _ => GatewayReply.Accept(true);

  public Task<GatewayReply<bool>> SubmitUpdateFailure(SignedEnvelope<UpdateFailureReport> envelope)
  {
    lock (UpdateFailures)
    {
      UpdateFailures.Add(envelope);
    }

    return Task.FromResult(UpdateFailureAnswer(envelope.Payload));
  }

  public List<TerminalOutput> TerminalOutput { get; } = [];

  public Task SendTerminalOutput(TerminalOutput output)
  {
    lock (TerminalOutput)
    {
      TerminalOutput.Add(output);
    }

    return Task.CompletedTask;
  }

  public List<(Guid TransferId, byte[] Bytes)> FileChunks { get; } = [];

  public async Task SendFileChunks(Guid transferId, IAsyncEnumerable<byte[]> chunks)
  {
    using var buffer = new MemoryStream();
    await foreach (var chunk in chunks)
    {
      buffer.Write(chunk);
    }

    lock (FileChunks)
    {
      FileChunks.Add((transferId, buffer.ToArray()));
    }
  }

  /// <summary>What the server answers a <see cref="ReadUploadChunks"/> call with; a test sets this per transfer.</summary>
  public Func<Guid, IAsyncEnumerable<byte[]>> UploadChunks { get; set; } = _ => EmptyChunks();

  public IAsyncEnumerable<byte[]> ReadUploadChunks(Guid transferId, CancellationToken cancellationToken) => UploadChunks(transferId);

  public List<(Guid TransferId, string? Error)> UploadResults { get; } = [];

  public Task ReportUploadResult(Guid transferId, string? error)
  {
    lock (UploadResults)
    {
      UploadResults.Add((transferId, error));
    }

    return Task.CompletedTask;
  }

  private static async IAsyncEnumerable<byte[]> EmptyChunks()
  {
    yield break;
  }

  public int Closes { get; private set; }

  public Task CloseAsync()
  {
    Closes++;
    State = HubConnectionState.Disconnected;
    return Task.CompletedTask;
  }

  public Task SimulateRestoredAsync() => Restored?.Invoke() ?? Task.CompletedTask;

  public Task SimulateLostAsync() => Lost?.Invoke(null) ?? Task.CompletedTask;

  public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
