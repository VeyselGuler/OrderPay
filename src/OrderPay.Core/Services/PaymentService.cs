using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

/// <summary>
/// Sipariş ödeme akışı:
/// 1. Idempotency: aynı anahtarla daha önce tamamlanmış istek varsa yeniden ödeme çekilmez, ilk sonuç döner.
/// 2. Sipariş ödenebilir durumda mı ve stok yeterli mi kontrol edilir (ödeme çekmeden önce).
/// 3. Anahtar REZERVE edilir: "Processing" durumunda bir ödeme kaydı veritabanına yazılır. IdempotencyKey üzerindeki
///    unique index sayesinde aynı anahtarla aynı anda gelen ikinci istek bu adımda düşer ve karta hiç gitmez.
/// 4. Ödeme sağlayıcısından tahsilat yapılır (veritabanı transaction'ı DIŞINDA, çünkü dış servis yavaş olabilir).
/// 5. Sonuç tek bir transaction içinde işlenir: başarılıysa stok ve kupon hakkı düşülür, sipariş "Paid" olur,
///    başarısızsa sipariş "PaymentFailed" olur. Rezerve edilen kayıt sonuçla güncellenir.
/// 6. Ödeme alındıktan sonra stok yetmezse veya sipariş başka bir istekle ödenmişse ödeme iade edilir,
///    böylece müşteri parası ürünsüz kalmaz.
/// Adım 4'ten itibaren istemcinin iptali (CancellationToken) dikkate alınmaz: müşteri sekmeyi kapatsa bile
/// çekilen paranın sonucu mutlaka kaydedilir.
/// </summary>
public class PaymentService
{
    private readonly IOrderRepository _orders;
    private readonly IProductRepository _products;
    private readonly ICouponRepository _coupons;
    private readonly IPaymentTransactionRepository _payments;
    private readonly IPaymentProvider _provider;
    private readonly IUnitOfWork _uow;
    private readonly ICacheService _cache;

    public PaymentService(
        IOrderRepository orders,
        IProductRepository products,
        ICouponRepository coupons,
        IPaymentTransactionRepository payments,
        IPaymentProvider provider,
        IUnitOfWork uow,
        ICacheService cache)
    {
        _orders = orders;
        _products = products;
        _coupons = coupons;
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
        if (idempotencyKey.Length > 100)
            throw new BusinessRuleException("Idempotency-Key en fazla 100 karakter olabilir.");

        // 1) Daha önce aynı anahtarla işlem yapıldıysa sonucu tekrar dön.
        var previous = await _payments.GetByIdempotencyKeyAsync(idempotencyKey, ct);
        if (previous is not null)
            return await ReplayAsync(previous, orderId, ct);

        // 2) Ön kontroller
        var order = await _orders.GetByIdWithDetailsAsync(orderId, ct)
                    ?? throw new NotFoundException($"Sipariş bulunamadı: {orderId}");

        if (!order.CanBePaid)
            throw new BusinessRuleException($"Bu sipariş ödenemez. Durum: {order.Status}");

        ValidateCard(request);

        var products = await _products.GetByIdsAsync(order.Items.Select(i => i.ProductId), ct);
        EnsureStock(order, products);
        if (order.CouponId is { } usedCoupon && await _coupons.GetByIdAsync(usedCoupon, ct) is { } coupon)
            CouponRules.EnsureHasUsesLeft(coupon);

        // 3) Anahtarı rezerve et. Kontrol (1) ile kayıt arasında başka bir istek araya girebilir;
        //    bu yarışı uygulama kodu değil, veritabanındaki unique index çözer.
        var card = new CardInfo(request.CardHolderName, request.CardNumber, request.ExpireMonth, request.ExpireYear, request.Cvc);
        var transaction = new PaymentTransaction
        {
            OrderId = order.Id,
            IdempotencyKey = idempotencyKey,
            Provider = _provider.Name,
            Amount = order.TotalAmount,
            Status = PaymentStatus.Processing,
            CardLastFour = card.LastFour
        };

        try
        {
            await _payments.AddAsync(transaction, ct);
            await _uow.SaveChangesAsync(ct);
        }
        catch (DuplicateKeyException)
        {
            throw new ConcurrencyException("Aynı Idempotency-Key ile gönderilen ödeme şu anda işleniyor.");
        }

        // 4) Tahsilat
        ChargeResult charge;
        try
        {
            charge = await _provider.ChargeAsync(
                new ChargeRequest(order.OrderNumber, order.TotalAmount, order.CustomerEmail, card), CancellationToken.None);
        }
        catch (Exception)
        {
            // Sağlayıcıya ulaşılamadı. Kayıt "Processing"te kalırsa bu anahtar sonsuza kadar kilitli kalır;
            // başarısız olarak kapatıyoruz ki istemci yeni anahtarla tekrar deneyebilsin.
            transaction.Status = PaymentStatus.Failed;
            transaction.ErrorMessage = "Ödeme sağlayıcısına ulaşılamadı.";
            await _uow.SaveChangesAsync(CancellationToken.None);
            throw new BusinessRuleException("Ödeme sağlayıcısına ulaşılamadı, lütfen tekrar deneyin.");
        }

        transaction.ProviderPaymentId = charge.ProviderPaymentId;
        transaction.ErrorMessage = charge.ErrorMessage;
        transaction.Status = charge.IsSuccess ? PaymentStatus.Success : PaymentStatus.Failed;

        // 5) Sonucu tek transaction içinde kaydet
        try
        {
            await _uow.ExecuteInTransactionAsync(async () =>
            {
                if (charge.IsSuccess)
                {
                    // Hep aynı sırada (id'ye göre) kilitliyoruz: A+B alan ile B+A alan birbirini
                    // sonsuza kadar beklemesin (deadlock).
                    foreach (var item in order.Items.OrderBy(i => i.ProductId))
                    {
                        if (!await _products.TryDecreaseStockAsync(item.ProductId, item.Quantity, CancellationToken.None))
                            throw new BusinessRuleException($"'{item.ProductName}' için yeterli stok kalmadı.");
                    }

                    if (order.CouponId is { } couponId && !await _coupons.TryUseAsync(couponId, CancellationToken.None))
                        throw new BusinessRuleException("Kuponun kullanım hakkı bu sırada doldu.");

                    order.Status = OrderStatus.Paid;
                    order.PaidAt = DateTime.UtcNow;
                }
                else
                {
                    order.Status = OrderStatus.PaymentFailed;
                }

                // Aynı sipariş başka bir anahtarla ödendiyse Order.RowVersion değişmiştir → ConcurrencyException.
                await _uow.SaveChangesAsync(CancellationToken.None);
            }, CancellationToken.None);
        }
        catch (Exception ex) when (charge.IsSuccess && ex is BusinessRuleException or ConcurrencyException)
        {
            // 6) Para çekildi ama sipariş tamamlanamadı → iade et.
            //    Transaction geri alındı ama bellekteki sipariş değişiklikleri duruyor; onları atıp
            //    sadece ödeme kaydını "Refunded" olarak kapatıyoruz.
            var refunded = await _provider.TryRefundAsync(charge.ProviderPaymentId!, order.TotalAmount);

            _uow.DiscardChanges();
            transaction.Status = refunded ? PaymentStatus.Refunded : PaymentStatus.RefundPending;
            transaction.ProviderPaymentId = charge.ProviderPaymentId;
            transaction.ErrorMessage = $"{(refunded ? "İade edildi" : "İade bekliyor")}: {ex.Message}";
            await _uow.SaveChangesAsync(CancellationToken.None);

            var prefix = refunded ? "Ödeme iade edildi" : "Ödemen iade edilecek";
            throw new BusinessRuleException(ex is ConcurrencyException
                ? $"{prefix}: sipariş bu sırada başka bir işlemle güncellendi."
                : $"{prefix}: {ex.Message}");
        }

        // 7) Stok değişti → ürün listesi cache'i artık bayat. Commit'ten SONRA temizlenir,
        //    böylece transaction geri alınırsa cache boşuna silinmez.
        if (charge.IsSuccess)
            await _cache.RemoveAsync(ProductService.ActiveProductsCacheKey, CancellationToken.None);

        return ToResult(transaction, order, isReplay: false);
    }

    private async Task<PaymentResultDto> ReplayAsync(PaymentTransaction previous, int orderId, CancellationToken ct)
    {
        if (previous.OrderId != orderId)
            throw new BusinessRuleException("Bu Idempotency-Key başka bir sipariş için kullanılmış.");

        // İlk istek henüz bitmedi (ör. çift tıklamanın ikinci isteği). Sonucu bilmiyoruz; ikinci kez para çekmek
        // yerine 409 dönüyoruz, istemci birazdan siparişin durumuna bakabilir.
        if (previous.Status == PaymentStatus.Processing)
            throw new ConcurrencyException("Aynı Idempotency-Key ile gönderilen ödeme şu anda işleniyor.");

        var order = await _orders.GetByIdWithDetailsAsync(orderId, ct)
                    ?? throw new NotFoundException($"Sipariş bulunamadı: {orderId}");
        return ToResult(previous, order, isReplay: true);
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
        if (!int.TryParse(r.ExpireMonth, out var month) || month is < 1 or > 12
            || r.ExpireYear?.Length != 4 || !int.TryParse(r.ExpireYear, out var year))
            throw new BusinessRuleException("Son kullanma tarihi geçersiz.");

        // Kart, üzerinde yazan ayın son gününe kadar geçerlidir.
        var now = DateTime.UtcNow;
        if (year * 12 + month < now.Year * 12 + now.Month)
            throw new BusinessRuleException("Kartın son kullanma tarihi geçmiş.");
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
