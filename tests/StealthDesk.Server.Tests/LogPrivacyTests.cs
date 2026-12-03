using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using StealthDesk.Contracts.Invites;
using StealthDesk.Server.Tests.Infrastructure;
using StealthDesk.Web.Server.Email;
using StealthDesk.Web.Server.Logging;

namespace StealthDesk.Server.Tests;

/// <summary>The server's log never has anyone's full email address: an account is named by its id, anyone else masked.</summary>
public class LogPrivacyTests
{
  private const string Owner = "owner@example.com";

  private static CancellationToken Cancel => TestContext.Current.CancellationToken;

  [Theory]
  [InlineData("maria@empresa.com", "m***@empresa.com")]
  [InlineData("m@empresa.com", "m***@empresa.com")]
  [InlineData("a@b@empresa.com", "a***@empresa.com")]
  [InlineData("@empresa.com", "***")]
  [InlineData("not-an-address", "***")]
  [InlineData(null, "***")]
  [InlineData("maria@empresa.com\r\nFORGED", "m***@empresa.com  FORGED")]
  public void Email_KeepsOnlyTheFirstCharacterAndTheDomain(string? email, string expected) =>
    Assert.Equal(expected, LogText.Email(email));

  [Fact]
  public async Task Registration_LogsTheAccountsId_AndARefusalTheMaskedAddress()
  {
    var logs = new CapturedLogs(LogLevel.Information);
    using var server = Server(logs);
    using var client = TestAccounts.Client(server);

    await RegisterAsync(client, Owner, HttpStatusCode.OK);
    await RegisterAsync(client, "intruder@example.com", HttpStatusCode.NotFound);

    var id = (await server.WithDbAsync(db => db.Users.IgnoreQueryFilters().SingleAsync(Cancel))).Id;
    Assert.Contains(id.ToString(), Entry(logs, "in a new tenant"));
    Assert.Contains("i***@example.com", Entry(logs, "Registration refused"));
    AssertNoAddress(logs, Owner, "intruder@example.com");
  }

  [Fact]
  public async Task TheBootstrapAdministrator_IsLoggedByItsId()
  {
    var logs = new CapturedLogs(LogLevel.Information);
    using var server = Server(logs)
      .With("Bootstrap:AdminEmail", Owner)
      .With("Bootstrap:AdminPassword", TestAccounts.Password);

    var id = (await server.WithDbAsync(db => db.Users.IgnoreQueryFilters().SingleAsync(Cancel))).Id;

    Assert.Contains(id.ToString(), Entry(logs, "Created the bootstrap administrator"));
    AssertNoAddress(logs, Owner);
  }

  [Fact]
  public async Task AnInvite_ThatCantBeSentAndIsThenAccepted_NeverLogsTheAddress()
  {
    var logs = new CapturedLogs(LogLevel.Information);
    using var server = Server(logs).WithServices(x => x.AddSingleton<IEmailTransport, FailingTransport>());
    using var anonymous = TestAccounts.Client(server);
    await RegisterAsync(anonymous, Owner, HttpStatusCode.OK);
    var signIn = await TestAccounts.SignInAsync(anonymous, Owner);
    using var admin = TestAccounts.Client(server);
    admin.DefaultRequestHeaders.Add("Cookie", TestAccounts.SessionCookie(signIn)!);
    var tenant = (await server.WithDbAsync(db => db.Users.IgnoreQueryFilters().SingleAsync(Cancel))).TenantId;

    var created = await admin.PostAsJsonAsync($"{Routes.Invites}?tenantId={tenant}", new CreateInviteRequest("joao@example.com"), Cancel);
    var invite = (await created.Content.ReadFromJsonAsync<TenantInvite>(Cancel))!;
    var code = invite.InviteUrl[(invite.InviteUrl.LastIndexOf('/') + 1)..];
    var accepted = await anonymous.PostAsJsonAsync(
      Routes.AcceptInvite, new AcceptInviteRequest(code, "joao@example.com", "Brand-new-Passw0rd"), Cancel);

    Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
    var id = (await server.WithDbAsync(db => db.Users.IgnoreQueryFilters().SingleAsync(x => x.Email == "joao@example.com", Cancel))).Id;
    Assert.Contains("j***@example.com", Entry(logs, "Could not email the invite"));
    Assert.Contains(id.ToString(), Entry(logs, "accepted the invite"));
    AssertNoAddress(logs, Owner, "joao@example.com");
  }

  [Theory]
  [InlineData("Production")]
  [InlineData("Development")]
  public async Task AMessageNotSent_IsLoggedWithTheMaskedAddress(string environment)
  {
    var logs = new CapturedLogs(LogLevel.Information);
    // Outside Development the server only starts on PostgreSQL.
    using var server = (environment == "Development" ? ServerHost.InMemory() : await ServerHost.OnPostgresAsync())
      .WithServices(services => services.AddSingleton<ILoggerProvider>(logs))
      .With("Email:DisableSending", "true")
      .InEnvironment(environment);

    await SendAsync(server);

    Assert.Contains("j***@example.com", Entry(logs, "was not sent"));
    // In Development the links stand in for the message.
    Assert.Equal(environment == "Development", Entry(logs, "was not sent").Contains("https://example.com/follow"));
    AssertNoAddress(logs, "joao@example.com");
  }

  [Fact]
  public async Task AFailedMessage_IsLoggedWithTheMaskedAddress()
  {
    var logs = new CapturedLogs(LogLevel.Information);
    // Nothing listens on the port once the listener is gone, so the connection is refused.
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    using var server = Server(logs)
      .With("Email:DisableSending", "false")
      .With("Email:SmtpHost", "127.0.0.1")
      .With("Email:SmtpPort", port.ToString())
      .With("Email:SenderAddress", "stealthdesk@example.org");

    await SendAsync(server);

    Assert.Contains("j***@example.com", Entry(logs, "Failed to send"));
    AssertNoAddress(logs, "joao@example.com");
  }

  // Mail servers often name the address they refused, in whatever case they like.
  [Fact]
  public async Task AnSmtpErrorNamingTheAddress_IsLoggedWithTheAddressMasked()
  {
    var logs = new CapturedLogs(LogLevel.Information);
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var smtp = RefuseTheRecipientAsync(listener, "550 5.1.1 <JOAO@example.com>: Recipient address rejected");
    using var server = Server(logs)
      .With("Email:DisableSending", "false")
      .With("Email:SmtpHost", "127.0.0.1")
      .With("Email:SmtpPort", ((IPEndPoint)listener.LocalEndpoint).Port.ToString())
      .With("Email:SenderAddress", "stealthdesk@example.org");

    await SendAsync(server);

    var entry = Entry(logs, "Failed to send");
    // The error and where it happened are still there to diagnose.
    Assert.Contains("SmtpCommandException", entry);
    Assert.Contains("<j***@example.com>: Recipient address rejected", entry);
    Assert.Contains(nameof(EmailTransport), entry);
    AssertNoAddress(logs, "joao@example.com");
    await smtp;
  }

  [Fact]
  public async Task ADeliveredMessage_IsLoggedWithTheMaskedAddress()
  {
    var (host, port) = await Mailpit.SmtpAsync();
    var logs = new CapturedLogs(LogLevel.Information);
    using var server = Server(logs)
      .With("Email:DisableSending", "false")
      .With("Email:SmtpHost", host)
      .With("Email:SmtpPort", port.ToString())
      .With("Email:SenderAddress", "stealthdesk@example.org");

    await SendAsync(server);

    Assert.Contains("j***@example.com", Entry(logs, "Sent \""));
    AssertNoAddress(logs, "joao@example.com");
  }

  // Just enough SMTP to refuse the recipient.
  private static async Task RefuseTheRecipientAsync(TcpListener listener, string refusal)
  {
    using var connection = await listener.AcceptTcpClientAsync(Cancel);
    using var reader = new StreamReader(connection.GetStream());
    await using var writer = new StreamWriter(connection.GetStream()) { NewLine = "\r\n", AutoFlush = true };
    await writer.WriteLineAsync("220 test");
    while (await reader.ReadLineAsync(Cancel) is { } line)
    {
      await writer.WriteLineAsync(line.StartsWith("RCPT", StringComparison.OrdinalIgnoreCase) ? refusal : "250 ok");
    }
  }

  private static ServerHost Server(CapturedLogs logs) =>
    ServerHost.InMemory().WithServices(services => services.AddSingleton<ILoggerProvider>(logs));

  private static Task SendAsync(ServerHost server) =>
    server.Services.GetRequiredService<IEmailTransport>().SendAsync(
      new EmailMessage("joao@example.com", "Hello", "<a href=\"https://example.com/follow\">Follow</a>"), Cancel);

  private static async Task RegisterAsync(HttpClient client, string email, HttpStatusCode expected)
  {
    var response = await client.PostAsJsonAsync($"{Routes.Auth}/register", new { email, password = TestAccounts.Password }, Cancel);
    Assert.Equal(expected, response.StatusCode);
  }

  private static string Entry(CapturedLogs logs, string text) =>
    Assert.Single(logs.All, x => x.StartsWith("StealthDesk", StringComparison.Ordinal) && x.Contains(text));

  // Only what the server itself writes: libraries decide their own entries.
  private static void AssertNoAddress(CapturedLogs logs, params string[] addresses) =>
    Assert.All(
      logs.All.Where(x => x.StartsWith("StealthDesk", StringComparison.Ordinal)),
      entry => Assert.All(addresses, address => Assert.DoesNotContain(address, entry, StringComparison.OrdinalIgnoreCase)));

  private sealed class FailingTransport : IEmailTransport
  {
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
      throw new InvalidOperationException("The mail server is down.");
  }
}
