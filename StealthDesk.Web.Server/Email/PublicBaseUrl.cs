namespace StealthDesk.Web.Server.Email;

/// <summary>
/// The base URL the server puts in the links it sends out (account emails and invitations). A configured public
/// URL is used as-is, so those links never depend on the request's <c>Host</c> header, which a caller controls.
/// With none, the request decides, which is safe only behind a proxy that sets a fixed host or with
/// <c>AllowedHosts</c> restricted to the real host.
/// </summary>
public static class PublicBaseUrl
{
  public static string For(EmailOptions options, HttpRequest request) =>
    string.IsNullOrWhiteSpace(options.PublicUrl)
      ? $"{request.Scheme}://{request.Host}{request.PathBase}".TrimEnd('/')
      : options.PublicUrl.TrimEnd('/');
}
