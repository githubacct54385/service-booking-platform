using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Booking.Web.Email;

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string body);
}

public static class EmailSenderExtensions
{
    /// <summary>For messages about a change that has already been saved, where failing the request would mislead.</summary>
    public static async Task<bool> TrySendAsync(
        this IEmailSender sender, ILogger logger, string to, string subject, string body)
    {
        try
        {
            await sender.SendAsync(to, subject, body);
            return true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Could not send the '{Subject}' email", subject);
            return false;
        }
    }
}

public class SmtpOptions
{
    public const string Section = "Smtp";

    /// <summary>Leave empty until there is an email service. The site then runs as a demo.</summary>
    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public string? From { get; set; }

    public bool Enabled => !string.IsNullOrWhiteSpace(Host);

    public string? Username { get; set; }

    /// <summary>Supply through the environment, never in a committed file.</summary>
    public string? Password { get; set; }

    /// <summary>Only for the local test mailbox, which has no TLS.</summary>
    public bool AllowUnencrypted { get; set; }
}

public class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string body)
    {
        var smtp = options.Value;
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(smtp.From!));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var client = new MailKit.Net.Smtp.SmtpClient();
        await client.ConnectAsync(smtp.Host!, smtp.Port,
            smtp.AllowUnencrypted ? SecureSocketOptions.None : SecureSocketOptions.StartTls);
        if (!string.IsNullOrEmpty(smtp.Username))
        {
            await client.AuthenticateAsync(smtp.Username, smtp.Password ?? "");
        }

        await client.SendAsync(new MailKit.SendRequest(message));
        await client.DisconnectAsync(true);
    }
}

/// <summary>What a demo would have emailed during this request, so the page can offer it instead.</summary>
public class DemoOutbox
{
    public string? Link { get; set; }
}

/// <summary>
/// Used while no email service is set up: nothing is sent. The link is kept only in memory for the
/// length of the request, and is never logged.
/// </summary>
public partial class DemoEmailSender(DemoOutbox outbox) : IEmailSender
{
    public Task SendAsync(string to, string subject, string body)
    {
        outbox.Link = Url().Match(body) is { Success: true } url ? url.Value : null;
        return Task.CompletedTask;
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex Url();
}
