using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrderPay.Core.Interfaces;

namespace OrderPay.Infrastructure.Email;

/// <summary>
/// SMTP ile gönderir. Yerelde Mailpit (docker compose), canlıda herhangi bir SMTP servisi (SES, Mailgun, Brevo...).
/// </summary>
public class SmtpEmailSender : IEmailSender
{
    private readonly EmailOptions _options;
    public SmtpEmailSender(IOptions<EmailOptions> options) => _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        using var mail = new MailMessage
        {
            From = new MailAddress(_options.FromAddress, _options.FromName, Encoding.UTF8),
            Subject = message.Subject,
            SubjectEncoding = Encoding.UTF8,
            Body = message.HtmlBody,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = true
        };
        mail.To.Add(message.To);

        using var smtp = new SmtpClient(_options.SmtpHost, _options.SmtpPort) { EnableSsl = _options.UseSsl, Timeout = 15000 };
        if (_options.UserName.Length > 0)
            smtp.Credentials = new NetworkCredential(_options.UserName, _options.Password);
        await smtp.SendMailAsync(mail, ct);
    }
}

/// <summary>SMTP ayarı yokken: e-postayı göndermez, konusunu loga yazar.</summary>
public class LogEmailSender : IEmailSender
{
    private readonly ILogger<LogEmailSender> _logger;
    public LogEmailSender(ILogger<LogEmailSender> logger) => _logger = logger;

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        _logger.LogInformation("E-posta (SMTP kapalı, gönderilmedi): {Subject}", message.Subject);
        return Task.CompletedTask;
    }
}
