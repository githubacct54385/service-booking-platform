using System.ComponentModel.DataAnnotations;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Booking.Web.Email;

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string body);
}

public class SmtpOptions
{
    public const string Section = "Smtp";

    [Required]
    public required string Host { get; set; }

    public int Port { get; set; } = 587;

    [Required]
    public required string From { get; set; }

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
        message.From.Add(MailboxAddress.Parse(smtp.From));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var client = new MailKit.Net.Smtp.SmtpClient();
        await client.ConnectAsync(smtp.Host, smtp.Port,
            smtp.AllowUnencrypted ? SecureSocketOptions.None : SecureSocketOptions.StartTls);
        if (!string.IsNullOrEmpty(smtp.Username))
        {
            await client.AuthenticateAsync(smtp.Username, smtp.Password ?? "");
        }

        await client.SendAsync(new MailKit.SendRequest(message));
        await client.DisconnectAsync(true);
    }
}
