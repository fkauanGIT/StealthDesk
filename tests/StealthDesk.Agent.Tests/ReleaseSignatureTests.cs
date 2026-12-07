using System.Security.Cryptography;
using StealthDesk.Agent.Core.Updates;
using StealthDesk.Contracts.Agents;

namespace StealthDesk.Agent.Tests;

public sealed class ReleaseSignatureTests : IDisposable
{
  private static readonly byte[] Zip = [80, 75, 3, 4, 1, 2, 3];

  private readonly ECDsa _publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
  private readonly ECDsa _other = ECDsa.Create(ECCurve.NamedCurves.nistP256);

  private string Trusted => _publisher.ExportSubjectPublicKeyInfoPem();

  public void Dispose()
  {
    _publisher.Dispose();
    _other.Dispose();
  }

  [Fact]
  public void TheGenuineBuild_IsAccepted() => Assert.True(Verify(Zip, Signed(), Trusted));

  [Fact]
  public void AChangedZip_IsRefused()
  {
    byte[] changed = [.. Zip, 0];

    Assert.False(Verify(changed, Signed(), Trusted));
  }

  [Fact]
  public void AnotherVersionName_IsRefused() => Assert.False(Verify(Zip, Signed() with { Version = "9.9.9" }, Trusted));

  [Theory]
  [InlineData("")]
  [InlineData("not base64!")]
  [InlineData("AAAA")]
  [InlineData(null)]
  public void ABrokenSignature_IsRefused(string? signature) => Assert.False(Verify(Zip, Signed() with { Signature = signature! }, Trusted));

  [Fact]
  public void AChangedSignature_IsRefused()
  {
    var bytes = Convert.FromBase64String(Signed().Signature);
    bytes[^1] ^= 1;

    Assert.False(Verify(Zip, Signed() with { Signature = Convert.ToBase64String(bytes) }, Trusted));
  }

  [Fact]
  public void AnotherKeysSignature_IsRefused()
  {
    var forged = ReleaseSignature.Sign(new MemoryStream(Zip), "1.4.0", _other);

    Assert.False(Verify(Zip, forged, Trusted));
  }

  [Fact]
  public void WhileAKeyIsReplaced_EitherKeysBuildsAreAccepted()
  {
    var both = new[] { Trusted, _other.ExportSubjectPublicKeyInfoPem() };

    Assert.True(Verify(Zip, Signed(), both));
    Assert.True(Verify(Zip, ReleaseSignature.Sign(new MemoryStream(Zip), "1.4.0", _other), both));
  }

  [Fact]
  public void WithoutAnyKey_NothingIsAccepted() => Assert.False(Verify(Zip, Signed(), []));

  [Fact]
  public void TheAgentCarries_OneOrTwoPublicKeys()
  {
    Assert.InRange(ReleaseSignature.TrustedKeys.Count, 1, 2);
    Assert.All(ReleaseSignature.TrustedKeys, pem => Assert.DoesNotContain("PRIVATE", pem, StringComparison.Ordinal));
  }

  private AgentSignature Signed() => ReleaseSignature.Sign(new MemoryStream(Zip), "1.4.0", _publisher);

  private static bool Verify(byte[] zip, AgentSignature signature, params string[] keys) =>
    ReleaseSignature.Verify(new MemoryStream(zip), signature, keys);
}
