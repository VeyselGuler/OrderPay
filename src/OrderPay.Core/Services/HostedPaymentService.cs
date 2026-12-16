using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

/// <summary>
/// iyzico'nun ödeme sayfasıyla ödeme. Kart bilgisi bize hiç uğramaz:
/// 1. StartAsync: iyzico'da ödeme sayfası açılır, müşteri oraya yönlendirilir.
/// 2. Müşteri kartını ve 3D Secure şifresini orada girer, mağazaya bir token ile döner.
/// 3. FinishAsync: sonucu tarayıcıdan gelen bilgiye göre değil, token'la iyzico'ya sorarak öğreniriz.
/// Müşteri dönüşte sayfayı kapatabilir. Bu yüzden aynı FinishAsync'i iyzico'nun webhook'u ve PaymentReconciler da
/// çağırır; hangisi önce gelirse siparişi o tamamlar, diğerleri bir şey değiştirmez.
/// </summary>
public class HostedPaymentService
{
    private readonly IOrderRepository _orders;
    private readonly IPaymentTransactionRepository _payments;
    private readonly IPaymentProvider _provider;
    private readonly PaymentCompletionService _completion;
    private readonly IUnitOfWork _uow;

    public HostedPaymentService(
        IOrderRepository orders, IPaymentTransactionRepository payments, IPaymentProvider provider,
        PaymentCompletionService completion, IUnitOfWork uow)
    {
        _orders = orders;
        _payments = payments;
        _provider = provider;
        _completion = completion;
        _uow = uow;
    }

    public bool IsAvailable => _provider is IHostedPaymentProvider;

    public async Task<PaymentPageDto> StartAsync(int orderId, OrderAccess access, CancellationToken ct = default)
    {
        var provider = HostedProvider;
        var order = await _orders.GetByIdWithDetailsAsync(orderId, ct);
        OrderRules.EnsureAccess(order, orderId, access);
        await _completion.EnsurePayableAsync(order!, ct);
        if (order!.ShippingAddress is null)
            throw new BusinessRuleException("Bu siparişin adresi yok, ödenemez. Lütfen yeni bir sipariş ver.");

        // Geri dönüp tekrar "öde"ye basan müşteriye aynı sayfa verilir; iki sekmede iki ayrı ödeme açılmasın.
        var open = order.Payments.LastOrDefault(p =>
            p.Status == PaymentStatus.Processing && p.PaymentPageUrl is not null && p.ExpiresAt > DateTime.UtcNow.AddMinutes(5));
        if (open is not null)
            return new PaymentPageDto(open.PaymentPageUrl!);

        var reference = Guid.NewGuid().ToString("N");
        var page = await provider.StartAsync(order, reference, ct);
        await _payments.AddAsync(new PaymentTransaction
        {
            OrderId = order.Id,
            IdempotencyKey = reference,
            Provider = provider.Name,
            Amount = order.TotalAmount,
            Status = PaymentStatus.Processing,
            ProviderToken = page.Token,
            PaymentPageUrl = page.Url,
            ExpiresAt = page.ExpiresAt
        }, ct);
        await _uow.SaveChangesAsync(ct);
        return new PaymentPageDto(page.Url);
    }

    /// <summary>Ödemenin sonucunu iyzico'ya sorup siparişe işler. Aynı token'la istenildiği kadar çağrılabilir.</summary>
    public async Task<HostedPaymentDto> FinishAsync(string token, CancellationToken ct = default)
    {
        var provider = HostedProvider;
        var found = string.IsNullOrWhiteSpace(token) ? null : await _payments.GetByTokenAsync(token, ct);
        if (found is null)
            throw new NotFoundException("Ödeme bulunamadı.");

        // Failed da yeniden sorulur: müşteri aynı sayfada ikinci kartla ödemiş olabilir.
        if (found.Status is not (PaymentStatus.Processing or PaymentStatus.Failed))
            return ToDto(found);

        var order = (await _orders.GetByIdWithDetailsAsync(found.OrderId, ct))!;
        var transaction = order.Payments.Single(p => p.Id == found.Id);
        var result = await provider.GetResultAsync(
            token, order.OrderNumber, transaction.IdempotencyKey, transaction.Amount, ct);

        switch (result.State)
        {
            case HostedPaymentState.Paid:
                await _completion.CompleteAsync(order, transaction, result.ProviderPaymentId!);
                break;
            case HostedPaymentState.Failed:
                await FailAsync(order, transaction, result.ErrorMessage ?? "Ödeme reddedildi.");
                break;
            case HostedPaymentState.NotCompleted when transaction.ExpiresAt < DateTime.UtcNow.AddMinutes(-5):
                await _payments.TryCloseAsync(
                    transaction, PaymentStatus.Failed, null, "Müşteri ödemeyi tamamlamadı.", CancellationToken.None);
                break;
        }

        // Sonucu aynı anda başka bir istek de işlemiş olabilir; bellektekini değil veritabanındakini dönüyoruz.
        return ToDto((await _payments.GetByTokenAsync(token, CancellationToken.None))!);
    }

    private async Task FailAsync(Order order, PaymentTransaction transaction, string error)
    {
        if (!await _payments.TryCloseAsync(transaction, PaymentStatus.Failed, null, error, CancellationToken.None)
            || order.Status != OrderStatus.Pending)
            return;

        order.Status = OrderStatus.PaymentFailed;
        try
        {
            await _uow.SaveChangesAsync(CancellationToken.None);
        }
        catch (ConcurrencyException)
        {
            // Sipariş bu sırada ödendi ya da iptal edildi; o sonuç geçerli kalsın.
            _uow.DiscardChanges();
        }
    }

    private static HostedPaymentDto ToDto(PaymentTransaction t) => new(
        t.OrderId,
        t.Status switch
        {
            PaymentStatus.Success => HostedPaymentOutcome.Paid,
            PaymentStatus.Failed => HostedPaymentOutcome.Failed,
            PaymentStatus.Refunded or PaymentStatus.RefundPending => HostedPaymentOutcome.Refunded,
            _ => HostedPaymentOutcome.Pending
        },
        t.ErrorMessage);

    private IHostedPaymentProvider HostedProvider => _provider as IHostedPaymentProvider
        ?? throw new BusinessRuleException("Ödeme sayfası kapalı; sahte ödeme sağlayıcısı kullanılıyor.");
}
