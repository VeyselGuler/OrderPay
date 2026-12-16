using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;
using OrderPay.Core.Services;

namespace OrderPay.Infrastructure.Payments;

/// <summary>
/// Mutabakat: müşteri öder ama mağazaya dönmeden sayfayı kapatırsa ve webhook da ulaşmazsa para çekilmiş,
/// sipariş ödenmemiş kalırdı. Bu iş yarım kalan ödemeleri düzenli olarak sağlayıcıya sorar.
/// API birden fazla kopya çalışsa da sorun olmaz; ödemeyi sadece biri sonuçlandırabilir (bkz. TryCloseAsync).
/// </summary>
public class PaymentReconciler : BackgroundService
{
    private const int BatchSize = 50;
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeSpan _interval;
    private readonly ILogger<PaymentReconciler> _logger;

    public PaymentReconciler(IServiceScopeFactory scopes, IOptions<PaymentOptions> options, ILogger<PaymentReconciler> logger)
    {
        _scopes = scopes;
        _interval = TimeSpan.FromSeconds(options.Value.ReconcileSeconds);
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await ReconcileAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Uygulama kapanıyor.
        }
    }

    private async Task ReconcileAsync(CancellationToken ct)
    {
        try
        {
            List<string> tokens;
            using (var scope = _scopes.CreateScope())
            {
                // Yeni açılan sayfalara dokunma; müşteri büyük ihtimalle hâlâ kartını yazıyor.
                tokens = await scope.ServiceProvider.GetRequiredService<IPaymentTransactionRepository>()
                    .GetOpenTokensAsync(DateTime.UtcNow - _interval, BatchSize, ct);
            }

            foreach (var token in tokens)
                await FinishAsync(token, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Tek bir hata (ör. veritabanı kısa süre kapalı) işi kalıcı olarak durdurmasın.
            _logger.LogError(ex, "Ödeme mutabakatı çalışamadı, bir sonraki turda tekrar denenecek.");
        }
    }

    private async Task FinishAsync(string token, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope(); // Her ödeme kendi DbContext'iyle; biri diğerini etkilemesin.
        try
        {
            var payment = await scope.ServiceProvider.GetRequiredService<HostedPaymentService>().FinishAsync(token, ct);
            _logger.LogInformation("Mutabakat: sipariş {OrderId} ödemesi {Outcome}.", payment.OrderId, payment.Outcome);
        }
        catch (PaymentProviderException ex)
        {
            _logger.LogWarning(ex, "Mutabakat: ödeme sonucu öğrenilemedi.");
        }
    }
}
