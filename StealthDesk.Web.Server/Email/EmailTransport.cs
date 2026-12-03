using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using StealthDesk.Web.Server.Logging;

namespace StealthDesk.Web.Server.Email;

public sealed record EmailMessage(string To, string Subject, string HtmlBody);

/// <summary>Delivers a message: by SMTP, or to the log when sending is disabled.</summary>
public interface IEmailTransport
{
  /// <summary>Never throws: a message that can't be delivered is logged, and the account action goes on.</summary>
  Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);

  /// <summary>Sends and tells what happened, for whoever needs to know, e.g. a test message.</summary>
  async Task<EmailDelivery> TrySendAsync(EmailMessage message, CancellationToken cancellationToken = default)
  {
    await SendAsync(message, cancellationToken);
    return EmailDelivery.Sent;
  }
}

/// <summary>What became of a message.</summary>
/// <param name="Error">Why it wasn't delivered, when it wasn't.</param>
public sealed record EmailDelivery(EmailDeliveryStatus Status, string? Error = null)
{
  public static EmailDelivery Sent { get; } = new(EmailDeliveryStatus.Sent);
}

public enum EmailDeliveryStatus
{
  Sent,

  /// <summary>Sending is turned off: the message went to the log instead.</summary>
  Disabled,

  Failed,
}

public sealed class EmailTransport(
  IOptionsMonitor<EmailOptions> options,
  IHostEnvironment environment,
  ILogger<EmailTransport> logger) : IEmailTransport
{
  // The user can ask for the message again; failing the registration or reset over it helps nobody.
  public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
    TrySendAsync(message, cancellationToken);

  public async Task<EmailDelivery> TrySendAsync(EmailMessage message, CancellationToken cancellationToken = default)
  {
    try
    {
      return await DeliverAsync(message, cancellationToken);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      // The error's text goes in the message, not as the entry's exception: mail servers often name the address
      // they refused, and the exception would write it in full.
      var error = ex.ToString();
      if (!string.IsNullOrEmpty(message.To))
      {
        error = error.Replace(message.To, LogText.Email(message.To), StringComparison.OrdinalIgnoreCase);
      }

      logger.LogError("Failed to send \"{Subject}\" to {To}.\n{Error}", LogText.Clean(message.Subject), LogText.Email(message.To), error);
      return new EmailDelivery(EmailDeliveryStatus.Failed, ex.Message);
    }
  }

  private async Task<EmailDelivery> DeliverAsync(EmailMessage message, CancellationToken cancellationToken)
  {
    var settings = options.CurrentValue;

    if (settings.DisableSending)
    {
      if (environment.IsDevelopment())
      {
        // The links as a browser would open them: copied from the HTML they would keep "&amp;" and break.
        logger.LogInformation(
          "Email sending is disabled; this message was not sent.\nTo: {To}\nSubject: {Subject}\nLinks:\n{Links}",
          LogText.Email(message.To), LogText.Clean(message.Subject), string.Join("\n", EmailLinks.In(message.HtmlBody).Select(LogText.Clean)));
      }
      else
      {
        logger.LogInformation("Email sending is disabled; \"{Subject}\" to {To} was not sent.", LogText.Clean(message.Subject), LogText.Email(message.To));
      }

      return new EmailDelivery(EmailDeliveryStatus.Disabled);
    }

    if (settings is not { SmtpHost: { Length: > 0 } host, SenderAddress: { Length: > 0 } sender })
    {
      throw new InvalidOperationException(
        $"Email can't be sent: set {EmailOptions.Section}:SmtpHost and {EmailOptions.Section}:SenderAddress, or {EmailOptions.Section}:DisableSending.");
    }

    var mime = new MimeMessage();
    mime.From.Add(new MailboxAddress(settings.SenderName ?? string.Empty, sender));
    mime.To.Add(MailboxAddress.Parse(message.To));
    mime.Subject = message.Subject;
    mime.Body = new BodyBuilder { HtmlBody = message.HtmlBody }.ToMessageBody();

    using var client = new SmtpClient { CheckCertificateRevocation = settings.SmtpCheckCertificateRevocation };
    if (!string.IsNullOrWhiteSpace(settings.SmtpLocalDomain))
    {
      client.LocalDomain = settings.SmtpLocalDomain;
    }

    // Port 465 speaks TLS from the start; others upgrade with STARTTLS when the server offers it.
    var security = settings.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable;
    await client.ConnectAsync(host, settings.SmtpPort, security, cancellationToken);

    if (!string.IsNullOrWhiteSpace(settings.SmtpUserName))
    {
      await client.AuthenticateAsync(settings.SmtpUserName, settings.SmtpPassword ?? string.Empty, cancellationToken);
    }

    await client.SendAsync(mime, cancellationToken);
    await client.DisconnectAsync(quit: true, cancellationToken);
    logger.LogInformation("Sent \"{Subject}\" to {To}.", LogText.Clean(message.Subject), LogText.Email(message.To));
    return EmailDelivery.Sent;
  }
}
