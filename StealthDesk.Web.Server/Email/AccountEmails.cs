using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using StealthDesk.Branding;

namespace StealthDesk.Web.Server.Email;

/// <summary>
/// The account messages. Identity's endpoints call it to resend a confirmation, confirm an email change and reset a
/// password; registration calls it to confirm a new account. A singleton: Identity resolves it once at startup.
/// </summary>
public sealed class AccountEmails(IEmailTransport transport, IHttpContextAccessor http, IOptions<EmailOptions> options) : IEmailSender<UserRecord>
{
  // Identity sends an email change through here too, with the new address in the link.
  public Task SendConfirmationLinkAsync(UserRecord user, string email, string confirmationLink) =>
    confirmationLink.Contains("changedEmail=", StringComparison.Ordinal)
      ? Send(email, $"Confirm your new {Brand.Name} email address",
        $"<p>Confirm this address to use it for your {Brand.Name} account. Until then, the current one stays.</p>"
        + $"{Button(confirmationLink, "Confirm new email")}<p>If you didn't ask for this, you can ignore this message.</p>")
      : Send(email, $"Confirm your {Brand.Name} account",
        $"<p>Confirm your email address to finish setting up your {Brand.Name} account:</p>{Button(confirmationLink, "Confirm email")}");

  public Task SendPasswordResetLinkAsync(UserRecord user, string email, string resetLink) =>
    Send(email, $"Reset your {Brand.Name} password",
      $"<p>Someone asked to reset the password of this account. If it was you:</p>{Button(resetLink, "Choose a new password")}"
      + "<p>If it wasn't, you can ignore this message: the password stays as it is.</p>");

  // Identity's forgot-password endpoint hands over a code; the message turns it into a link to the reset page.
  public Task SendPasswordResetCodeAsync(UserRecord user, string email, string resetCode) =>
    SendPasswordResetLinkAsync(user, email, PageLink("account/reset-password", ("email", email), ("code", resetCode)));

  /// <summary>Sends the confirmation of a newly registered account, given the token Identity generated for it.</summary>
  public Task SendRegistrationConfirmationAsync(UserRecord user, string confirmationToken)
  {
    var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(confirmationToken));
    var link = PageLink(Routes.Auth.TrimStart('/') + "/confirmEmail", ("userId", user.Id.ToString()), ("code", code));
    return SendConfirmationLinkAsync(user, user.Email!, link);
  }

  /// <summary>Sends an invitation into a tenant, with the link that lets the person choose their password.</summary>
  public Task SendInviteAsync(string email, string inviteLink) =>
    Send(email, $"You're invited to {Brand.Name}",
      $"<p>You've been invited to {Brand.Name}. Open the invitation, enter this email address and choose a password:</p>"
      + $"{Button(HtmlEncoder.Default.Encode(inviteLink), "Accept the invitation")}"
      + "<p>If you weren't expecting this, you can ignore this message.</p>");

  private Task Send(string to, string subject, string body) =>
    transport.SendAsync(new EmailMessage(to, subject, Layout(body)));

  // HTML-encoded, like the links Identity's endpoints pass in, so every link reaches Button the same way.
  private string PageLink(string path, params (string Name, string Value)[] query)
  {
    var request = http.HttpContext?.Request
      ?? throw new InvalidOperationException("Account emails are only sent while handling a request.");
    var url = $"{PublicBaseUrl.For(options.Value, request)}/{path}";
    return HtmlEncoder.Default.Encode(QueryHelpers.AddQueryString(url, query.ToDictionary(x => x.Name, x => (string?)x.Value)));
  }

  // Mail apps don't read the web client's tokens: the light theme's colors are written out here.

  /// <param name="href">Already HTML-encoded.</param>
  private static string Button(string href, string text)
  {
    return $"<p><a href=\"{href}\" style=\"display:inline-block;padding:12px 24px;border-radius:999px;"
      + $"background:#0D0D0D;color:#FFFFFF;text-decoration:none;font-weight:600\">{text}</a></p>"
      + $"<p style=\"color:#6B675F;font-size:13px\">Or open this address: {href}</p>";
  }

  private static string Layout(string body) =>
    "<div style=\"font-family:'Segoe UI',Arial,sans-serif;font-size:15px;color:#0D0D0D;max-width:520px\">"
    + $"<p style=\"font-size:18px;font-weight:700\">{Brand.Name}</p>{body}</div>";
}
