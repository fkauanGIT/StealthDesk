using MessagePack;
using Microsoft.Extensions.Time.Testing;
using StealthDesk.Contracts.Messaging;
using StealthDesk.Core.Security;

namespace StealthDesk.Shared.Tests;

/// <summary>
/// Proves a newer server accepts a report signed by an older agent of the same major version: the signature covers
/// the exact bytes the agent sent, so a field the server later added to the contract doesn't change what it verifies.
/// This is the regression behind #326 — adding a field used to take every un-updated agent offline after a server
/// upgrade.
/// </summary>
public class CrossVersionSignatureTests
{
  // The report as an older agent knows it.
  [MessagePackObject(keyAsPropertyName: true)]
  public sealed record OldReport
  {
    public string MachineName { get; init; } = string.Empty;
    public int CpuCores { get; init; }
  }

  // The same report after a newer server added a field. MessagePack keys by property name, so the shared fields line
  // up and the new one is simply absent from an older agent's bytes.
  [MessagePackObject(keyAsPropertyName: true)]
  public sealed record NewReport
  {
    public string MachineName { get; init; } = string.Empty;
    public int CpuCores { get; init; }
    public string TimeZone { get; init; } = string.Empty;
  }

  private readonly MessageSigner _signer = new(new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)));

  [Fact]
  public void ANewerServer_AcceptsAndReads_AReportSignedByAnOlderAgent()
  {
    var keys = _signer.CreateKeys();

    // The older agent signs and sends its report.
    var sent = _signer.Sign(new OldReport { MachineName = "OFFICE-PC", CpuCores = 8 }, keys.PrivateKey);

    // What the newer server receives: the same signed bytes, signature, key and time; the typed copy is re-read as the
    // newer shape (as the MessagePack hub protocol would hand it over), with the new field defaulted.
    var atServer = new SignedEnvelope<NewReport>(
      MessagePackSerializer.Deserialize<NewReport>(sent.SignedPayload!, cancellationToken: TestContext.Current.CancellationToken),
      sent.SignedAt,
      sent.Signature,
      sent.SignerKey,
      sent.SignedPayload);

    Assert.True(_signer.HasValidSignature(atServer, keys.PublicKey));
    Assert.True(_signer.TryReadSignedPayload(atServer, out var read));
    Assert.Equal("OFFICE-PC", read.MachineName);
    Assert.Equal(8, read.CpuCores);
    // A field the older agent never sent arrives at its default: null for a string, whatever its initializer says.
    // Server-side readers already treat a missing string as empty (see DeviceRegistry.Fit).
    Assert.Null(read.TimeZone);
  }
}
