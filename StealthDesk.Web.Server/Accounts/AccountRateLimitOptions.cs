namespace StealthDesk.Web.Server.Accounts;

/// <summary>
/// Limits on the anonymous account endpoints, from the "RateLimit" configuration section. They keep one client from
/// spraying passwords across accounts or making the server send an account's emails over and over.
/// </summary>
public sealed class AccountRateLimitOptions
{
  public const string Section = "RateLimit";

  /// <summary>Turns the limits off entirely. On by default.</summary>
  public bool Enabled { get; set; } = true;

  /// <summary>Requests one client address may make to the anonymous account endpoints within its window.</summary>
  public int PerAddressPermits { get; set; } = 5;

  public int PerAddressWindowSeconds { get; set; } = 60;

  /// <summary>Emails one address may ask the server to send to a given address (password reset, confirmation) per window.</summary>
  public int PerEmailPermits { get; set; } = 2;

  public int PerEmailWindowMinutes { get; set; } = 15;
}
