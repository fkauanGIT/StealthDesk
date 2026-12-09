using Microsoft.AspNetCore.SignalR.Client;
using StealthDesk.Server.Tests.Infrastructure;

namespace StealthDesk.Server.Tests;

/// <summary>The dashboard hub only accepts a browser connection from the server's own origin.</summary>
public class HubOriginTests
{
  [Fact]
  public async Task Dashboard_RefusesAConnectionFromASiblingOrigin()
  {
    using var server = ServerHost.InMemory();
    var cookie = await ViewerCookieAsync(server);

    await Assert.ThrowsAnyAsync<Exception>(() => TestDashboard.ConnectAsync(
      server, cookie, new Dictionary<string, string> { ["Origin"] = "http://evil.example" }));
  }

  [Fact]
  public async Task Dashboard_AcceptsAConnectionFromItsOwnOrigin()
  {
    using var server = ServerHost.InMemory();
    var cookie = await ViewerCookieAsync(server);
    var origin = $"{server.Server.BaseAddress.Scheme}://{server.Server.BaseAddress.Authority}";

    await using var dashboard = await TestDashboard.ConnectAsync(
      server, cookie, new Dictionary<string, string> { ["Origin"] = origin });

    Assert.Equal(HubConnectionState.Connected, dashboard.Connection.State);
  }

  private static async Task<string> ViewerCookieAsync(ServerHost server)
  {
    var email = $"viewer-{Guid.NewGuid():N}@example.com";
    await TestPermissions.AllowTenantDevicesAsync(server, await TestAccounts.CreateUserAsync(server, email));
    return await TestAccounts.SignInForCookieAsync(server, email);
  }
}
