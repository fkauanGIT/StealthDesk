using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using StealthDesk.Server.Tests.Infrastructure;

namespace StealthDesk.Server.Tests;

/// <summary>
/// A value someone types can't add a line of its own to the server's log: the entry the server writes keeps the value,
/// without its line breaks.
/// </summary>
public class LogForgingTests
{
  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  [Fact]
  public async Task ClosedRegistration_WithALineBreakInTheEmail_LogsOneLine()
  {
    var logs = new CapturedLogs();
    using var server = ServerHost.InMemory().WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
    await TestAccounts.CreateUserAsync(server, "owner@example.com");
    using var client = TestAccounts.Client(server);

    var response = await client.PostAsJsonAsync(
      $"{Routes.Auth}/register",
      new { email = "intruder@example.com\r\nFORGED: the server did this", password = TestAccounts.Password },
      Cancel);

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    var entry = Assert.Single(logs.Warnings, x => x.Contains("Registration refused"));
    Assert.Contains("intruder@example.com", entry);
    Assert.DoesNotContain('\n', entry);
    Assert.DoesNotContain('\r', entry);
  }
}
