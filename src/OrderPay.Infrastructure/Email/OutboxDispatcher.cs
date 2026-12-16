using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrderPay.Core.Entities;
using OrderPay.Core.Interfaces;
using OrderPay.Infrastructure.Data;

namespace OrderPay.Infrastructure.Email;

/// <summary>
/// Outbox'taki e-postaları gönderir. Gönderilemeyen e-posta artan aralıklarla tekrar denenir (30 sn, 1 dk, 2 dk ... en fazla 1 saat).
/// "En az bir kez" teslim: SMTP kabul edip biz SentAt yazamadan uygulama kapanırsa e-posta bir kez daha gidebilir.
/// Hiç gitmemesinden iyidir.
/// </summary>
public class OutboxDispatcher : BackgroundService
{
    public const int MaxAttempts = 10;
    private const int BatchSize = 20;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(2);

    private readonly IServiceScopeFactory _scopes;
    private readonly IEmailSender _sender;
    private readonly TimeSpan _interval;
    private readonly ILogger<OutboxDispatcher> _logger;

    public OutboxDispatcher(
        IServiceScopeFactory scopes, IEmailSender sender, IOptions<EmailOptions> options, ILogger<OutboxDispatcher> logger)
    {
        _scopes = scopes;
        _sender = sender;
        _interval = TimeSpan.FromSeconds(Math.Max(1, options.Value.DispatchSeconds));
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await DispatchAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Outbox işlenemedi, bir sonraki turda tekrar denenecek.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Uygulama kapanıyor.
        }
    }

    private async Task DispatchAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var due = await Due(db, DateTime.UtcNow).OrderBy(e => e.Id).Select(e => e.Id).Take(BatchSize).ToListAsync(ct);
        foreach (var id in due)
        {
            // Sahiplen: aynı e-postayı aynı anda başka bir kopya da görmüş olabilir, sadece biri 1 satır günceller.
            var lockUntil = DateTime.UtcNow + LockTime;
            var claimed = await Due(db, DateTime.UtcNow).Where(e => e.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.LockedUntil, lockUntil), ct);
            if (claimed == 0)
                continue;

            var email = await db.OutboxEmails.AsNoTracking().SingleAsync(e => e.Id == id, ct);
            try
            {
                await _sender.SendAsync(new EmailMessage(email.To, email.Subject, email.HtmlBody), ct);
                var sentAt = DateTime.UtcNow;
                await db.OutboxEmails.Where(e => e.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.SentAt, sentAt)
                    .SetProperty(e => e.Attempts, e => e.Attempts + 1)
                    .SetProperty(e => e.LockedUntil, (DateTime?)null), CancellationToken.None);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var attempts = email.Attempts + 1;
                DateTime? next = attempts >= MaxAttempts
                    ? null
                    : DateTime.UtcNow + TimeSpan.FromSeconds(Math.Min(3600, 30 * Math.Pow(2, attempts - 1)));
                var error = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                await db.OutboxEmails.Where(e => e.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.Attempts, attempts)
                    .SetProperty(e => e.LastError, error)
                    .SetProperty(e => e.NextAttemptAt, next)
                    .SetProperty(e => e.LockedUntil, (DateTime?)null), CancellationToken.None);

                if (next is null)
                    _logger.LogError(ex, "E-posta {Id} {Attempts} denemede gönderilemedi, bırakıldı.", id, attempts);
                else
                    _logger.LogWarning("E-posta {Id} gönderilemedi ({Attempts}. deneme): {Error}", id, attempts, error);
            }
        }
    }

    private static IQueryable<OutboxEmail> Due(AppDbContext db, DateTime now) =>
        db.OutboxEmails.Where(e => e.SentAt == null && e.NextAttemptAt != null && e.NextAttemptAt <= now
                                   && (e.LockedUntil == null || e.LockedUntil < now));
}
