namespace StealthDesk.Contracts.Agents;

/// <summary>What the publisher signed for an agent build, served next to its zip.</summary>
/// <param name="Version">The release the build belongs to.</param>
/// <param name="Signature">The signature of the version and the zip, in Base64.</param>
public sealed record AgentSignature(string Version, string Signature);
