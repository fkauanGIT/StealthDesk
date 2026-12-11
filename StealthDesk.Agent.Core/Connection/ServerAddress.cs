namespace StealthDesk.Agent.Core.Connection;

/// <summary>
/// The server address an agent joins and reports to. The installer key and the device's traffic ride on it, so a
/// remote address must use HTTPS; plain HTTP is allowed only to the loopback, where development servers listen.
/// </summary>
public static class ServerAddress
{
  /// <summary>Why this address isn't safe to use, phrased for a person, or null when it is fine.</summary>
  public static string? InsecureReason(Uri address)
  {
    if (address.Scheme == Uri.UriSchemeHttps)
    {
      return null;
    }

    if (address.Scheme == Uri.UriSchemeHttp)
    {
      return address.IsLoopback
        ? null
        : $"the server address must use https, not plain http, unless it's on this machine (localhost): '{address}'.";
    }

    return $"the server address must be an http or https URL: '{address}'.";
  }
}
