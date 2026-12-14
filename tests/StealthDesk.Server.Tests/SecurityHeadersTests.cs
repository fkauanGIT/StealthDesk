using StealthDesk.Contracts;
using StealthDesk.Server.Tests.Infrastructure;

namespace StealthDesk.Server.Tests;

/// <summary>Every response carries the browser security headers; HSTS is added only once the request is HTTPS.</summary>
public sealed class SecurityHeadersTests
{
  private const string Proxy = "10.0.0.2";
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  [Fact]
  public async Task AResponse_CarriesTheContentSecurityPolicy_ForbiddingFraming()
  {
    using var server = ServerHost.InMemory();
    using var client = server.CreateClient();

    using var response = await client.GetAsync(Routes.ServerVersion, Cancel);

    var policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
    Assert.Contains("frame-ancestors 'none'", policy, StringComparison.Ordinal);
    Assert.Contains("default-src 'self'", policy, StringComparison.Ordinal);
  }

  [Fact]
  public async Task AResponse_CarriesTheNosniffGuard()
  {
    using var server = ServerHost.InMemory();
    using var client = server.CreateClient();

    using var response = await client.GetAsync(Routes.ServerVersion, Cancel);

    Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
  }

  [Fact]
  public async Task OverPlainHttp_TheResponse_HasNoStrictTransportSecurity()
  {
    using var server = ServerHost.InMemory();
    using var client = server.CreateClient();

    using var response = await client.GetAsync(Routes.ServerVersion, Cancel);

    Assert.False(response.Headers.Contains("Strict-Transport-Security"));
  }

  [Fact]
  public async Task BehindAProxyThatEndsTls_TheResponse_HasStrictTransportSecurity()
  {
    using var server = TestProxy.AddTo(ServerHost.InMemory()).With("ReverseProxy:TrustedProxies:0", Proxy);
    using var client = new TestProxy(Proxy) { ForwardedProto = "https" }.Client(server);

    using var response = await client.GetAsync(Routes.ServerVersion, Cancel);

    var hsts = Assert.Single(response.Headers.GetValues("Strict-Transport-Security"));
    Assert.Contains("max-age=", hsts, StringComparison.Ordinal);
  }
}
