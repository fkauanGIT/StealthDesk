#:project ../../StealthDesk.Agent.Core/StealthDesk.Agent.Core.csproj
#:property PublishAot=false

// The publisher's side of agent signing (docs/explanation/agent-signing.md). Run from the repository's root.
//   dotnet run .github/scripts/agent-signing.cs -- new-key
//     Makes a key pair: the private key goes straight into the repository's AGENT_SIGNING_KEY secret, never to disk,
//     and the public key into the folder the agent is built with, to be committed.
//   dotnet run .github/scripts/agent-signing.cs -- sign <zip> <version>
//     Writes <zip>.sig with the private key in the AGENT_SIGNING_KEY variable, and fails if the agent wouldn't accept it.
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using StealthDesk.Agent.Core.Updates;

const string secret = "AGENT_SIGNING_KEY";
var keys = Path.Combine("StealthDesk.Agent.Core", "Updates", "Keys");

switch (args)
{
  case ["new-key"]:
  {
    if (!Directory.Exists(keys))
    {
      Console.Error.WriteLine("Run this from the repository's root.");
      return 1;
    }

    if (Directory.GetFiles(keys, "*.pem").Length >= 2)
    {
      Console.Error.WriteLine($"{keys} already has two keys: remove the retired one first.");
      return 1;
    }

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var start = new ProcessStartInfo("gh", ["secret", "set", secret, "--env", "release"]) { RedirectStandardInput = true };
    using var gh = Process.Start(start)!;
    gh.StandardInput.Write(key.ExportPkcs8PrivateKeyPem());
    gh.StandardInput.Close();
    gh.WaitForExit();
    if (gh.ExitCode != 0)
    {
      Console.Error.WriteLine("The secret wasn't stored, so no key was kept.");
      return 1;
    }

    var file = Path.Combine(keys, $"{DateTime.UtcNow:yyyy-MM-dd-HHmm}.pem");
    File.WriteAllText(file, key.ExportSubjectPublicKeyInfoPem() + "\n");
    Console.WriteLine($"Private key stored in the {secret} secret. Commit the public key: {file}");
    return 0;
  }

  case ["sign", var zip, var version]:
  {
    var pem = Environment.GetEnvironmentVariable(secret);
    if (string.IsNullOrWhiteSpace(pem))
    {
      Console.Error.WriteLine($"{secret} is empty: the build can't be signed.");
      return 1;
    }

    using var key = ECDsa.Create();
    key.ImportFromPem(pem);
    using var stream = File.OpenRead(zip);
    var signature = ReleaseSignature.Sign(stream, version, key);
    stream.Position = 0;
    if (!ReleaseSignature.Verify(stream, signature, ReleaseSignature.TrustedKeys))
    {
      Console.Error.WriteLine($"The agent doesn't have the public key of {secret}: it would refuse this build.");
      return 1;
    }

    File.WriteAllText(zip + ".sig", JsonSerializer.Serialize(signature, JsonSerializerOptions.Web));
    Console.WriteLine($"Signed {zip} as {version}.");
    return 0;
  }

  default:
    Console.Error.WriteLine("Usage: agent-signing.cs new-key | sign <zip> <version>");
    return 1;
}
