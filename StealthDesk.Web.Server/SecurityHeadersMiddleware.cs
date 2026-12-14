namespace StealthDesk.Web.Server;

/// <summary>
/// Adds the browser security headers to every response: a Content-Security-Policy that keeps scripts, styles and
/// connections on the server's own origin and forbids the page being framed, the nosniff guard, and HSTS once the
/// request arrives over HTTPS. Defense in depth against content injection and clickjacking; it isn't a login check.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
  // 'wasm-unsafe-eval' lets the Blazor WebAssembly runtime compile; the inline theme script was moved to its own
  // file so no 'unsafe-inline' is needed for scripts. Styles stay 'unsafe-inline': Blazor toggles the error UI's
  // display with an inline style. connect-src 'self' covers the SignalR WebSockets, which are same-origin.
  private const string ContentSecurityPolicy =
    "default-src 'self'; " +
    "base-uri 'self'; " +
    "object-src 'none'; " +
    "frame-ancestors 'none'; " +
    "script-src 'self' 'wasm-unsafe-eval'; " +
    "style-src 'self' 'unsafe-inline'; " +
    "img-src 'self' data:; " +
    "font-src 'self'; " +
    "connect-src 'self'";

  public Task InvokeAsync(HttpContext context)
  {
    var headers = context.Response.Headers;
    headers.ContentSecurityPolicy = ContentSecurityPolicy;
    headers.XContentTypeOptions = "nosniff";

    // Only over HTTPS: sending it on plain HTTP is ignored by browsers, and on a local http dev server it would
    // pin the browser to https for a host that has none. The forwarded-headers middleware runs first, so IsHttps
    // reflects the scheme the browser used, not the proxy's hop to this server.
    if (context.Request.IsHttps)
    {
      headers.StrictTransportSecurity = "max-age=63072000; includeSubDomains";
    }

    return next(context);
  }
}
