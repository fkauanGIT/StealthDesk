using System.Security.Cryptography;
using System.Text;
using StealthDesk.Contracts.Agents;

namespace StealthDesk.Agent.Core.Updates;

/// <summary>
/// The publisher's signature of an agent build: ECDSA P-256 over the release's version and the zip's SHA-256. The
/// version is part of it so an older genuine build can't be passed off as a newer one.
/// </summary>
public static class ReleaseSignature
{
  private const string KeyResources = "SigningKeys/";

  /// <summary>The public keys this build accepts, in PEM: two while one replaces the other.</summary>
  public static IReadOnlyList<string> TrustedKeys { get; } = ReadTrustedKeys();

  public static AgentSignature Sign(Stream zip, string version, ECDsa privateKey) =>
    new(version, Convert.ToBase64String(privateKey.SignData(Payload(zip, version), HashAlgorithmName.SHA256)));

  /// <summary>Whether one of the keys signed exactly this zip as exactly that version.</summary>
  public static bool Verify(Stream zip, AgentSignature signature, IEnumerable<string> publicKeys)
  {
    // What a server sends is untrusted: anything unreadable is simply not a signature.
    var bytes = new byte[256];
    if (string.IsNullOrEmpty(signature.Version) || !Convert.TryFromBase64String(signature.Signature ?? string.Empty, bytes, out var length))
    {
      return false;
    }

    var payload = Payload(zip, signature.Version);
    foreach (var pem in publicKeys)
    {
      using var key = ECDsa.Create();
      key.ImportFromPem(pem);
      if (key.VerifyData(payload, bytes.AsSpan(0, length), HashAlgorithmName.SHA256))
      {
        return true;
      }
    }

    return false;
  }

  private static byte[] Payload(Stream zip, string version) =>
    Encoding.UTF8.GetBytes($"{version}\n{Convert.ToHexString(SHA256.HashData(zip))}\n");

  private static string[] ReadTrustedKeys()
  {
    var assembly = typeof(ReleaseSignature).Assembly;
    return [.. assembly.GetManifestResourceNames()
      .Where(name => name.StartsWith(KeyResources, StringComparison.Ordinal))
      .Order(StringComparer.Ordinal)
      .Select(name =>
      {
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
      })];
  }
}
