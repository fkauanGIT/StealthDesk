using Microsoft.Extensions.Time.Testing;
using StealthDesk.Contracts.Devices;
using StealthDesk.Core.Security;

namespace StealthDesk.Shared.Tests;

/// <summary>
/// Known-answer tests that pin the exact signed form of every payload an agent sends on the wire.
///
/// Why this exists: a signature covers <c>MessagePackSerializer.Serialize(payload)</c> (see
/// <see cref="MessageSigner"/>). Adding, removing or reordering a field on a signed contract changes those bytes,
/// which breaks signature verification between an old agent and a new server (and the other way round). That mistake
/// shipped once and only the slow "upgrade from the previous version" CI job caught it. These tests fail the moment
/// a signed contract's shape changes, right on the developer's machine.
///
/// When a signed contract MUST change, that is a wire-compatibility break: handle old and new agents deliberately
/// (e.g. a new message or a version gate), then regenerate the expected signatures below on purpose.
///
/// Ed25519 signatures are deterministic (RFC 8032), so a fixed key + fixed payload + fixed time always produces the
/// same signature. The key here is a throwaway test seed, never a real device key.
/// </summary>
public class SignedPayloadCompatibilityTests
{
  // Base64 of the 32 bytes 0x00..0x1F: a fixed Ed25519 seed so the signatures below are reproducible.
  private const string PrivateKey = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

  private static readonly DateTimeOffset SignedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

  private readonly MessageSigner _signer = new(new FakeTimeProvider(SignedAt));

  // A fully-populated report, so every field is part of the signed bytes and a change to any of them is caught.
  private static readonly DeviceReport Report = new()
  {
    DeviceId = new Guid("11111111-1111-1111-1111-111111111111"),
    TenantId = new Guid("22222222-2222-2222-2222-222222222222"),
    MachineName = "OFFICE-PC",
    DnsName = "office-pc.local",
    AgentVersion = "1.6.0",
    Platform = DevicePlatform.Windows,
    OsDescription = "Windows 11 Pro",
    OsArchitecture = System.Runtime.InteropServices.Architecture.X64,
    Is64BitOs = true,
    CpuCores = 8,
    CpuLoad = 0.25,
    MemoryTotalGb = 16,
    MemoryUsedGb = 8.5,
    StorageTotalGb = 512,
    StorageUsedGb = 240.75,
    LoggedOnUsers = ["alice", "bob"],
    MacAddresses = ["00:11:22:33:44:55"],
    LocalIpV4 = "192.168.1.10",
    LocalIpV6 = "fe80::1",
    Disks = [new DiskInfo { Name = @"C:\", SizeGb = 512, FreeGb = 271.25 }],
    InstallerKey = "key-id:key-secret",
  };

  private static readonly UpdateFailureReport Failure = new(
    new Guid("11111111-1111-1111-1111-111111111111"),
    new UpdateFailure
    {
      Version = "1.7.0",
      Reason = "The build wasn't signed by a trusted key.",
      At = new DateTimeOffset(2025, 12, 31, 23, 0, 0, TimeSpan.Zero),
    });

  [Fact]
  public void DeviceReport_HasAStableSignedForm()
  {
    // If this fails, a field on DeviceReport (or a type it contains) changed its serialized form. See the class summary.
    const string expected = "7cZeggzJ4416BpArRPU2JWlFkGqqF0Yl2nXHEu9VfFiIySoaGaVqA8rqEQWU8P6K9BMQAfoFg9a0YpDtOL6nBw==";

    var envelope = _signer.Sign(Report, PrivateKey);
    Assert.Equal(expected, Convert.ToBase64String(envelope.Signature));
    Assert.True(_signer.HasValidSignature(envelope, _signer.PublicKeyOf(PrivateKey)));
  }

  [Fact]
  public void UpdateFailureReport_HasAStableSignedForm()
  {
    // If this fails, a field on UpdateFailureReport or UpdateFailure changed its serialized form. See the class summary.
    const string expected = "PlGJlKtNYomi2UMCk5gO1p6TS50gdCcLZjWj797b1x8vYwdp+3r+XrQC44sQMjBKblY3kun4bZP/87d5HCttCQ==";

    var envelope = _signer.Sign(Failure, PrivateKey);
    Assert.Equal(expected, Convert.ToBase64String(envelope.Signature));
    Assert.True(_signer.HasValidSignature(envelope, _signer.PublicKeyOf(PrivateKey)));
  }
}
