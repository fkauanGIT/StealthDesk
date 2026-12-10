using System.Net;
using System.Net.Http.Json;
using StealthDesk.Server.Tests.Infrastructure;

namespace StealthDesk.Server.Tests;

/// <summary>
/// The anonymous account endpoints are rate limited, by client address and by target email, so one caller can't spray
/// passwords across accounts, flood a mailbox, or keep a known account locked out.
/// </summary>
public sealed class AccountRateLimitTests
{
  private static Task<HttpResponseMessage> ForgotAsync(HttpClient client, string email) =>
    client.PostAsJsonAsync($"{Routes.Auth}/forgotPassword", new { email }, TestContext.Current.CancellationToken);

  private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email) =>
    client.PostAsJsonAsync($"{Routes.Auth}/register", new { email, password = TestAccounts.Password }, TestContext.Current.CancellationToken);

  [Fact]
  public async Task TheAddressLimit_RefusesAfterItsPermits_AndResetsAfterTheWindow()
  {
    using var server = ServerHost.InMemory()
      .With("RateLimit:Enabled", "true")
      .With("RateLimit:PerAddressPermits", "2")
      .With("RateLimit:PerAddressWindowSeconds", "1");
    using var client = TestAccounts.Client(server);

    // Registration is closed, so each call is turned away without side effects, but still spends a permit.
    Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "a@example.com")).StatusCode);
    Assert.NotEqual(HttpStatusCode.TooManyRequests, (await RegisterAsync(client, "b@example.com")).StatusCode);

    var refused = await RegisterAsync(client, "c@example.com");
    Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    Assert.True(refused.Headers.Contains("Retry-After"));

    await Task.Delay(TimeSpan.FromMilliseconds(1300), TestContext.Current.CancellationToken);

    var afterWindow = await RegisterAsync(client, "d@example.com");
    Assert.NotEqual(HttpStatusCode.TooManyRequests, afterWindow.StatusCode);
  }

  [Fact]
  public async Task AMailEndpoint_RefusesAfterThePerEmailLimit_ButOtherEmailsStillPass()
  {
    using var server = ServerHost.InMemory()
      .With("RateLimit:Enabled", "true")
      // High enough that the per-address limit doesn't get in the way of the per-email one under test.
      .With("RateLimit:PerAddressPermits", "100")
      .With("RateLimit:PerEmailPermits", "2");
    using var client = TestAccounts.Client(server);

    Assert.Equal(HttpStatusCode.OK, (await ForgotAsync(client, "victim@example.com")).StatusCode);
    Assert.Equal(HttpStatusCode.OK, (await ForgotAsync(client, "victim@example.com")).StatusCode);
    Assert.Equal(HttpStatusCode.TooManyRequests, (await ForgotAsync(client, "victim@example.com")).StatusCode);

    // A different target has its own budget.
    Assert.Equal(HttpStatusCode.OK, (await ForgotAsync(client, "someone-else@example.com")).StatusCode);
  }

  [Fact]
  public async Task SigningIn_StillWorks_UnderTheLimits()
  {
    using var server = ServerHost.InMemory().With("RateLimit:Enabled", "true");
    var email = $"user-{Guid.NewGuid():N}@example.com";
    await TestAccounts.CreateUserAsync(server, email);
    using var client = TestAccounts.Client(server);

    var response = await TestAccounts.SignInAsync(client, email);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
  }

  [Fact]
  public async Task AFloodFromOneAddress_CannotLockAKnownAccountOut()
  {
    using var server = TestProxy.AddTo(ServerHost.InMemory().With("RateLimit:Enabled", "true"));
    var email = $"admin-{Guid.NewGuid():N}@example.com";
    await TestAccounts.CreateUserAsync(server, email);

    // The attacker hammers wrong passwords from one address. The rate limiter answers 429 before Identity's lockout
    // counter can reach its threshold, so the attempts that actually count stay below it and the account isn't locked.
    using var attacker = new TestProxy("10.0.0.1").Client(server);
    var sawRateLimit = false;
    for (var i = 0; i < 12; i++)
    {
      var tried = await TestAccounts.SignInAsync(attacker, email, "Wrong-password-1");
      sawRateLimit |= tried.StatusCode == HttpStatusCode.TooManyRequests;
    }

    Assert.True(sawRateLimit, "The flood should have been rate limited.");

    // The real user, from their own address, signs in with the right password: the account was never locked.
    using var owner = new TestProxy("10.0.0.2").Client(server);
    var signedIn = await TestAccounts.SignInAsync(owner, email);

    Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
  }
}
