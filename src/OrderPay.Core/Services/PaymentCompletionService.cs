using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

/// <summary>
/// Ödemenin iki yolunda da (kart formu, iyzico sayfası) ortak olan kısım: ödeme öncesi kontrol ve para çekildikten
/// sonra siparişi tamamlama. Çekilen para ya siparişe dönüşür ya iade edilir; arada kalmaz.
/// </summary>
public class PaymentCompletionService
{
    private readonly IProductRepository _products;
    private readonly ICouponRepository _coupons;
    private readonly IPaymentTransactionRepository _payments;
    private readonly IPaymentProvider _provider;
    private readonly IUnitOfWork _uow;
    private readonly ICacheService _cache;
    private readonly Notifier _notifier;

    public PaymentCompletionService(
        IProductRepository products, ICouponRepository coupons, IPaymentTransactionRepository payments,
        IPaymentProvider provider, IUnitOfWork uow, ICacheService cache, Notifier notifier)
    {
        _notifier = notifier;
        _products = products;
        _coupons = coupons;
        _payments = payments;
        _provider = provider;
        _uow = uow;
        _cache = cache;
    }

    /// <summary>Para çekilmeden önce: sipariş ödenebilir mi, stok ve kupon hakkı var mı?</summary>
    public async Task EnsurePayableAsync(Order order, CancellationToken ct)
    {
        if (!order.CanBePaid)
            throw new BusinessRuleException($"Bu sipariş ödenemez. Durum: {order.Status}");

        var products = await _products.GetByIdsAsync(order.Items.Select(i => i.ProductId), ct);
        foreach (var item in order.Items)
        {
            var product = products.FirstOrDefault(p => p.Id == item.ProductId)
                          ?? throw new BusinessRuleException($"Ürün artık mevcut değil: {item.ProductName}");
            if (product.Stock < item.Quantity)
                throw new BusinessRuleException($"'{item.ProductName}' için yeterli stok kalmadı.");
        }

        if (order.CouponId is { } couponId && await _coupons.GetByIdAsync(couponId, ct) is { } coupon)
            CouponRules.EnsureHasUsesLeft(coupon);
    }

    /// <summary>
    /// Çekilen parayı siparişe işler: ödeme kaydı, stok, kupon hakkı ve sipariş durumu tek transaction'da değişir.
    /// Sipariş tamamlanamazsa para iade edilir ve nedeni döner; sorun yoksa null döner.
    /// Müşteri sayfayı kapatsa da sonuç kaydedilmeli, bu yüzden CancellationToken alınmıyor.
    /// </summary>
    public async Task<string?> CompleteAsync(Order order, PaymentTransaction transaction, string providerPaymentId)
    {
        var payable = order.CanBePaid;
        var claimed = true;
        try
        {
            await _uow.ExecuteInTransactionAsync(async () =>
            {
                // Önce ödeme kaydı sahiplenilir. Aynı ödemenin ikinci bildirimi burada bekler ve sonra eli boş döner;
                // böylece stok iki kez düşmez, daha kötüsü ödenmiş sipariş "çakışma" sanılıp iade edilmez.
                claimed = await _payments.TryCloseAsync(
                    transaction, PaymentStatus.Success, providerPaymentId, null, CancellationToken.None);
                if (!claimed)
                    return;

                if (!payable)
                    throw new BusinessRuleException("Sipariş artık ödeme beklemiyor.");

                // Hep aynı sırada (id'ye göre) kilitliyoruz: A+B alan ile B+A alan birbirini
                // sonsuza kadar beklemesin (deadlock).
                foreach (var item in order.Items.OrderBy(i => i.ProductId))
                {
                    if (!await _products.TryDecreaseStockAsync(item.ProductId, item.Quantity, CancellationToken.None))
                        throw new BusinessRuleException($"'{item.ProductName}' için yeterli stok kalmadı.");
                }

                if (order.CouponId is { } couponId && !await _coupons.TryUseAsync(couponId, CancellationToken.None))
                    throw new BusinessRuleException("Kuponun kullanım hakkı bu sırada doldu.");

                var from = order.Status;
                order.Status = OrderStatus.Paid;
                order.PaidAt = DateTime.UtcNow;
                _notifier.OrderChanged(order, from);

                // Sipariş bu sırada başka bir istekle değiştiyse Order.RowVersion uyuşmaz → ConcurrencyException.
                await _uow.SaveChangesAsync(CancellationToken.None);
            }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is BusinessRuleException or ConcurrencyException)
        {
            _uow.DiscardChanges(); // Transaction geri alındı ama bellekteki sipariş değişiklikleri duruyor.
            return await RefundAsync(transaction, providerPaymentId, ex is ConcurrencyException
                ? "Sipariş bu sırada başka bir işlemle güncellendi."
                : ex.Message);
        }

        // Stok değişti → ürün listesi cache'i bayat. Commit'ten SONRA temizlenir ki geri alınan işlem cache'i boşuna silmesin.
        if (claimed)
            await _cache.RemoveAsync(ProductService.ActiveProductsCacheKey, CancellationToken.None);
        return null;
    }

    private async Task<string?> RefundAsync(PaymentTransaction transaction, string providerPaymentId, string reason)
    {
        // Borç önce kaydedilir: uygulama iade sırasında kapansa bile RefundPending olarak görünür kalır,
        // aynı anda gelen ikinci bildirim de ikinci kez iade edemez.
        if (!await _payments.TryCloseAsync(
                transaction, PaymentStatus.RefundPending, providerPaymentId, $"İade bekliyor: {reason}", CancellationToken.None))
            return null;

        var refunded = await _provider.TryRefundAsync(providerPaymentId, transaction.Amount);
        if (refunded)
        {
            transaction.Status = PaymentStatus.Refunded;
            transaction.ErrorMessage = $"İade edildi: {reason}";
            await _uow.SaveChangesAsync(CancellationToken.None);
        }
        return $"{(refunded ? "Ödeme iade edildi" : "Ödemen iade edilecek")}: {reason}";
    }
}
