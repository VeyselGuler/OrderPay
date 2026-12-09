using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

/// <summary>
/// Sipariş ödeme akışı:
/// 1. Idempotency: aynı anahtarla gelen tekrar istek yeniden ödeme çekmez, ilk sonucu döner.
/// 2. Sipariş ödenebilir durumda mı ve stok yeterli mi kontrol edilir (ödeme çekmeden önce).
/// 3. Ödeme sağlayıcısından tahsilat yapılır (veritabanı transaction'ı DIŞINDA, çünkü dış servis yavaş olabilir).
/// 4. Sonuç tek bir transaction içinde işlenir: başarılıysa stok düşülür ve sipariş "Paid" olur,
///    başarısızsa sipariş "PaymentFailed" olur. Her iki durumda da ödeme kaydı tutulur.
/// 5. Ödeme alındıktan sonra stok yetmezse veya eşzamanlı güncelleme olursa ödeme iade edilir,
///    böylece müşteri parası ürünsüz kalmaz.
/// </summary>
public class PaymentService
{
    private readonly IOrderRepository _orders;
    private readonly IProductRepository _products;
    private readonly IPaymentTransactionRepository _payments;
    private readonly IPaymentProvider _provider;
    private readonly IUnitOfWork _uow;
    private readonly ICacheService _cache;

    public PaymentService(
        IOrderRepository orders,
        IProductRepository products,
        IPaymentTransactionRepository payments,
        IPaymentProvider provider,
        IUnitOfWork uow,
        ICacheService cache)
    {
        _orders = orders;
        _products = products;
        _payments = payments;
        _provider = provider;
        _uow = uow;
        _cache = cache;
    }

    public async Task<PaymentResultDto> PayAsync(
        int orderId, PayOrderRequest request, string idempotencyKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new BusinessRuleException("Idempotency-Key başlığı zorunludur.");

        // 1) Daha önce aynı anahtarla işlem yapıldıysa sonucu tekrar dön.
        var previous = await _payments.GetByIdempotencyKeyAsync(idempotencyKey, ct);
        if (previous is not null)
        {
            if (previous.OrderId != orderId)
                throw new BusinessRuleException("Bu Idempotency-Key başka bir sipariş için kullanılmış.");

            var prevOrder = await _orders.GetByIdWithDetailsAsync(orderId, ct)
                            ?? throw new NotFoundException($"Sipariş bulunamadı: {orderId}");
            return ToResult(previous, prevOrder, isReplay: true);
        }

        // 2) Ön kontroller
        var order = await _orders.GetByIdWithDetailsAsync(orderId, ct)
                    ?? throw new NotFoundException($"Sipariş bulunamadı: {orderId}");

        if (!order.CanBePaid)
            throw new BusinessRuleException($"Bu sipariş ödenemez. Durum: {order.Status}");

        ValidateCard(request);

        var products = await _products.GetByIdsAsync(order.Items.Select(i => i.ProductId), ct);
        EnsureStock(order, products);

        // 3) Tahsilat
        var card = new CardInfo(request.CardHolderName, request.CardNumber, request.ExpireMonth, request.ExpireYear, request.Cvc);
        var charge = await _provider.ChargeAsync(
            new ChargeRequest(order.OrderNumber, order.TotalAmount, order.CustomerEmail, card), ct);

        var transaction = new PaymentTransaction
        {
            OrderId = order.Id,
            IdempotencyKey = idempotencyKey,
            Provider = _provider.Name,
            ProviderPaymentId = charge.ProviderPaymentId,
            Amount = order.TotalAmount,
            Status = charge.IsSuccess ? PaymentStatus.Success : PaymentStatus.Failed,
            ErrorMessage = charge.ErrorMessage,
            CardLastFour = card.LastFour
        };

        // 4) Sonucu tek transaction içinde kaydet
        try
        {
            await _uow.ExecuteInTransactionAsync(async () =>
            {
                if (charge.IsSuccess)
                {
                    // Stok tekrar kontrol edilir. Ödeme sırasında başka bir istek aynı ürünün stoğunu
                    // değiştirdiyse, Product.RowVersion sayesinde SaveChanges ConcurrencyException fırlatır.
                    var freshProducts = await _products.GetByIdsAsync(order.Items.Select(i => i.ProductId), ct);
                    EnsureStock(order, freshProducts);

                    foreach (var item in order.Items)
                        freshProducts.First(p => p.Id == item.ProductId).Stock -= item.Quantity;

                    order.Status = OrderStatus.Paid;
                    order.PaidAt = DateTime.UtcNow;
                }
                else
                {
                    order.Status = OrderStatus.PaymentFailed;
                }

                await _payments.AddAsync(transaction, ct);
                await _uow.SaveChangesAsync(ct);
            }, ct);
        }
        catch (Exception ex) when (charge.IsSuccess && ex is BusinessRuleException or ConcurrencyException)
        {
            // 5) Para çekildi ama sipariş tamamlanamadı → iade et.
            await _provider.RefundAsync(charge.ProviderPaymentId!, order.TotalAmount, ct);
            throw new BusinessRuleException(
                $"Ödeme alındı ancak stok tükendiği için iade edildi. Detay: {ex.Message}");
        }

        // 6) Stok değişti → ürün listesi cache'i artık bayat. Commit'ten SONRA temizlenir,
        //    böylece transaction geri alınırsa cache boşuna silinmez.
        if (charge.IsSuccess)
            await _cache.RemoveAsync(ProductService.ActiveProductsCacheKey, ct);

        return ToResult(transaction, order, isReplay: false);
    }

    private static void EnsureStock(Order order, List<Product> products)
    {
        foreach (var item in order.Items)
        {
            var product = products.FirstOrDefault(p => p.Id == item.ProductId)
                          ?? throw new BusinessRuleException($"Ürün artık mevcut değil: {item.ProductName}");
            if (product.Stock < item.Quantity)
                throw new BusinessRuleException($"'{item.ProductName}' için yeterli stok kalmadı.");
        }
    }

    private static void ValidateCard(PayOrderRequest r)
    {
        var digits = new string((r.CardNumber ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.Length is < 15 or > 16)
            throw new BusinessRuleException("Kart numarası geçersiz.");
        if (string.IsNullOrWhiteSpace(r.CardHolderName))
            throw new BusinessRuleException("Kart sahibinin adı zorunlu.");
        if (string.IsNullOrWhiteSpace(r.Cvc) || r.Cvc.Length is < 3 or > 4)
            throw new BusinessRuleException("CVC geçersiz.");
    }

    private static PaymentResultDto ToResult(PaymentTransaction t, Order o, bool isReplay) => new(
        t.Status == PaymentStatus.Success,
        o.OrderNumber,
        o.Status,
        t.Amount,
        t.ProviderPaymentId,
        t.ErrorMessage,
        isReplay);
}
