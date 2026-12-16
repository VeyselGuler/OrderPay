using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

/// <summary>
/// Kart bilgisini bizim aldığımız ödeme akışı (sahte sağlayıcı):
/// 1. Idempotency: aynı anahtarla daha önce tamamlanmış istek varsa yeniden ödeme çekilmez, ilk sonuç döner.
/// 2. Sipariş ödenebilir durumda mı, stok ve kupon hakkı var mı kontrol edilir (ödeme çekmeden önce).
/// 3. Anahtar REZERVE edilir: "Processing" durumunda bir ödeme kaydı veritabanına yazılır. IdempotencyKey üzerindeki
///    unique index sayesinde aynı anahtarla aynı anda gelen ikinci istek bu adımda düşer ve karta hiç gitmez.
/// 4. Ödeme sağlayıcısından tahsilat yapılır (veritabanı transaction'ı DIŞINDA, çünkü dış servis yavaş olabilir).
/// 5. Başarılıysa siparişi PaymentCompletionService tamamlar (olmazsa parayı iade eder), değilse sipariş "PaymentFailed" olur.
/// Adım 4'ten itibaren istemcinin iptali (CancellationToken) dikkate alınmaz: müşteri sekmeyi kapatsa bile
/// çekilen paranın sonucu mutlaka kaydedilir.
/// </summary>
public class PaymentService
{
    private readonly IOrderRepository _orders;
    private readonly IPaymentTransactionRepository _payments;
    private readonly IPaymentProvider _provider;
    private readonly PaymentCompletionService _completion;
    private readonly IUnitOfWork _uow;

    public PaymentService(
        IOrderRepository orders,
        IPaymentTransactionRepository payments,
        IPaymentProvider provider,
        PaymentCompletionService completion,
        IUnitOfWork uow)
    {
        _orders = orders;
        _payments = payments;
        _provider = provider;
        _completion = completion;
        _uow = uow;
    }

    public async Task<PaymentResultDto> PayAsync(
        int orderId, PayOrderRequest request, string idempotencyKey, CancellationToken ct = default)
    {
        if (_provider is not ICardPaymentProvider cardProvider)
            throw new BusinessRuleException("Kart bilgisi burada alınmıyor; ödeme iyzico'nun sayfasında yapılır (payment-page).");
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

        ValidateCard(request);
        await _completion.EnsurePayableAsync(order, ct);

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
            charge = await cardProvider.ChargeAsync(
                new ChargeRequest(order.OrderNumber, order.TotalAmount, order.CustomerEmail, card), CancellationToken.None);
        }
        catch (Exception)
        {
            // Sağlayıcıya ulaşılamadı. Kayıt "Processing"te kalırsa bu anahtar sonsuza kadar kilitli kalır;
            // başarısız olarak kapatıyoruz ki istemci yeni anahtarla tekrar deneyebilsin.
            await _payments.TryCloseAsync(
                transaction, PaymentStatus.Failed, null, "Ödeme sağlayıcısına ulaşılamadı.", CancellationToken.None);
            throw new BusinessRuleException("Ödeme sağlayıcısına ulaşılamadı, lütfen tekrar deneyin.");
        }

        // 5) Sonucu kaydet
        if (!charge.IsSuccess)
        {
            await _payments.TryCloseAsync(transaction, PaymentStatus.Failed, null, charge.ErrorMessage, CancellationToken.None);
            order.Status = OrderStatus.PaymentFailed;
            await _uow.SaveChangesAsync(CancellationToken.None);
        }
        else if (await _completion.CompleteAsync(order, transaction, charge.ProviderPaymentId!) is { } problem)
        {
            throw new BusinessRuleException(problem);
        }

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
