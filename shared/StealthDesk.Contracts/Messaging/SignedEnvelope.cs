using MessagePack;

namespace StealthDesk.Contracts.Messaging;

/// <summary>
/// A payload plus the Ed25519 signature that proves who sent it and when.
/// </summary>
/// <param name="Payload">
/// The payload as a typed value, for a reader that predates <paramref name="SignedPayload"/>. A reader that has it
/// must read the payload from there instead: only those bytes are covered by the signature.
/// </param>
/// <param name="SignedAt">When the sender signed it (UTC). Part of the signature, so it can't be changed.</param>
/// <param name="Signature">Ed25519 signature over <paramref name="SignedPayload"/>, time and <paramref name="SignerKey"/>.</param>
/// <param name="SignerKey">The sender's public key (base64). Lets a new device introduce itself.</param>
/// <param name="SignedPayload">
/// The exact MessagePack bytes the signature covers. The authoritative copy of the payload: a verifier checks the
/// signature against these and reads the payload from them, so the signature binds to the data acted on, and a field
/// added to the contract on one side doesn't change the other side's view of what was signed. Null only from a sender
/// built before this field existed; such a payload is checked by re-serializing <paramref name="Payload"/>, which
/// matches as long as the contract hasn't changed between the two.
/// </param>
[MessagePackObject(keyAsPropertyName: true)]
public sealed record SignedEnvelope<T>(T Payload, DateTimeOffset SignedAt, byte[] Signature, string SignerKey, byte[]? SignedPayload = null);
