using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

/// <summary>
/// Ödemeden sonraki süreç: hazırlama, kargo, teslim, iptal ve iade.
/// İki kişi aynı anda işlem yaparsa (müşteri iptal ederken admin kargoya verirse) Order.RowVersion sayesinde
/// sadece ilki geçerli olur, ikincisi 409 alır.
/// </summary>
public class OrderProcessService
{
    private const int MaxNoteLength = 300;
    private readonly IOrderRepository _orders;
    private readonly IProductRepository _products;
    private readonly ICouponRepository _coupons;
    private readonly IPaymentProvider _provider;
    private readonly IUnitOfWork _uow;
    private readonly ICacheService _cache;
    private readonly Notifier _notifier;

    public OrderProcessService(
        IOrderRepository orders, IProductRepository products, ICouponRepository coupons, IPaymentProvider provider,
        IUnitOfWork uow, ICacheService cache, Notifier notifier)
    {
        _notifier = notifier;
        _coupons = coupons;
        _orders = orders;
        _products = products;
        _provider = provider;
        _uow = uow;
        _cache = cache;
    }

    public async Task<OrderDto> CancelAsync(int id, OrderAccess access, string? reason, CancellationToken ct = default)
    {
        var order = await LoadAsync(id, access, ct);
        if (!OrderRules.CanCancel(order, access.IsAdmin))
            throw new BusinessRuleException(order.Status == OrderStatus.Preparing
                ? "Siparişin hazırlanıyor, artık buradan iptal edilemez. Teslim aldıktan sonra iade isteyebilirsin."
                : "Bu sipariş artık iptal edilemez.");

        // Stok ve kupon hakkı sadece ödeme alınırken düşer; ödenmemiş siparişin iptalinde geri eklenecek bir şey yoktur.
        var wasPaid = order.Status is OrderStatus.Paid or OrderStatus.Preparing;
        Move(order, OrderStatus.Cancelled, reason);
        return await CloseAndRefundAsync(order, restock: wasPaid, releaseCoupon: wasPaid, ct);
    }

    public async Task<OrderDto> RequestReturnAsync(int id, OrderAccess access, string? reason, CancellationToken ct = default)
    {
        var order = await LoadAsync(id, access, ct);
        if (!OrderRules.CanReturn(order, DateTime.UtcNow))
            throw new BusinessRuleException(
                $"İade, sipariş teslim edildikten sonraki {OrderRules.ReturnDays} gün içinde istenebilir.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessRuleException("İade nedenini yaz.");

        Move(order, OrderStatus.ReturnRequested, reason);
        return await SaveAsync(order, ct);
    }

    // --- Yönetim ---

    public async Task<OrderDto> PrepareAsync(int id, CancellationToken ct = default)
    {
        var order = await LoadForAdminAsync(id, ct);
        Move(order, OrderStatus.Preparing);
        return await SaveAsync(order, ct);
    }

    public async Task<OrderDto> ShipAsync(int id, ShipOrderRequest request, CancellationToken ct = default)
    {
        var carrier = request.Carrier?.Trim() ?? string.Empty;
        var tracking = request.TrackingNumber?.Trim() ?? string.Empty;
        if (carrier.Length is 0 or > 50 || tracking.Length is 0 or > 50)
            throw new BusinessRuleException("Kargo firması ve takip numarası zorunlu, en fazla 50 karakter olabilir.");

        var order = await LoadForAdminAsync(id, ct);
        order.Carrier = carrier; // e-posta Move içinde yazıldığı için önce
        order.TrackingNumber = tracking;
        Move(order, OrderStatus.Shipped, $"{carrier}, takip no: {tracking}");
        return await SaveAsync(order, ct);
    }

    public async Task<OrderDto> DeliverAsync(int id, CancellationToken ct = default)
    {
        var order = await LoadForAdminAsync(id, ct);
        if (order.Status != OrderStatus.Shipped) // ReturnRequested → Delivered sadece iade reddinde olur
            throw InvalidMove();

        Move(order, OrderStatus.Delivered);
        order.DeliveredAt = DateTime.UtcNow;
        return await SaveAsync(order, ct);
    }

    public async Task<OrderDto> DecideReturnAsync(int id, ReturnDecisionRequest request, CancellationToken ct = default)
    {
        var order = await LoadForAdminAsync(id, ct);
        if (order.Status != OrderStatus.ReturnRequested)
            throw new BusinessRuleException("Bu siparişte bekleyen bir iade isteği yok.");

        if (!request.Approve)
        {
            if (string.IsNullOrWhiteSpace(request.Note))
                throw new BusinessRuleException("İadeyi neden reddettiğini yaz; müşteri bu notu görecek.");
            Move(order, OrderStatus.Delivered, $"İade reddedildi: {request.Note.Trim()}", request.Note.Trim());
            return await SaveAsync(order, ct);
        }

        Move(order, OrderStatus.Returned, request.Note);
        return await CloseAndRefundAsync(order, request.Restock, releaseCoupon: false, ct);
    }

    /// <summary>Sağlayıcıya ulaşılamadığı için bekleyen iadeyi tekrar dener.</summary>
    public async Task<OrderDto> RetryRefundAsync(int id, CancellationToken ct = default)
    {
        var order = await LoadForAdminAsync(id, ct);
        if (order.Payments.All(p => p.Status != PaymentStatus.RefundPending))
            throw new BusinessRuleException("Bu siparişte bekleyen para iadesi yok.");

        await RefundPendingPaymentsAsync(order);
        return order.ToDto();
    }

    /// <summary>
    /// Önce karar kaydedilir (durum, stok ve "iade borcu" tek transaction'da), SONRA sağlayıcı çağrılır.
    /// Tersi olsaydı: iki iptal isteği aynı anda parayı iki kez iade edebilir ya da para iade edilip
    /// sipariş "ödendi" kalabilirdi. Bu sırada uygulama kapansa bile borç RefundPending olarak görünür kalır.
    /// </summary>
    private async Task<OrderDto> CloseAndRefundAsync(Order order, bool restock, bool releaseCoupon, CancellationToken ct)
    {
        foreach (var payment in order.Payments.Where(p => p.Status == PaymentStatus.Success))
            payment.Status = PaymentStatus.RefundPending;

        await _uow.ExecuteInTransactionAsync(async () =>
        {
            if (restock)
            {
                // Ödemeyle aynı kilit sırası (ürün id'sine göre, sonra kupon, sonra sipariş): deadlock olmaz.
                foreach (var item in order.Items.OrderBy(i => i.ProductId))
                    await _products.IncreaseStockAsync(item.ProductId, item.Quantity, ct);
            }
            if (releaseCoupon && order.CouponId is { } couponId)
                await _coupons.ReleaseAsync(couponId, ct);
            await _uow.SaveChangesAsync(ct);
        }, ct);

        if (restock)
            await _cache.RemoveAsync(ProductService.ActiveProductsCacheKey, CancellationToken.None);

        await RefundPendingPaymentsAsync(order);
        return order.ToDto();
    }

    // Karar kaydedildi; müşteri sayfayı kapatsa da iade tamamlanmalı, bu yüzden CancellationToken alınmıyor.
    private async Task RefundPendingPaymentsAsync(Order order)
    {
        foreach (var payment in order.Payments.Where(p => p.Status == PaymentStatus.RefundPending))
        {
            if (await _provider.TryRefundAsync(payment.ProviderPaymentId!, payment.Amount))
                payment.Status = PaymentStatus.Refunded;
        }
        await _uow.SaveChangesAsync(CancellationToken.None);
    }

    private void Move(Order order, OrderStatus to, string? note = null, string? customerNote = null)
    {
        if (!OrderRules.CanMove(order.Status, to))
            throw InvalidMove();

        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note?.Length > MaxNoteLength)
            throw new BusinessRuleException($"Açıklama en fazla {MaxNoteLength} karakter olabilir.");

        var from = order.Status;
        order.Status = to;
        order.Events.Add(new OrderEvent { OrderId = order.Id, Status = to, Note = note });
        _notifier.OrderChanged(order, from, customerNote); // aynı SaveChanges ile kaydedilir
    }

    private static BusinessRuleException InvalidMove() =>
        new("Sipariş şu anda bu adıma uygun değil. Sayfayı yenileyip güncel duruma bak.");

    private Task<Order> LoadForAdminAsync(int id, CancellationToken ct) =>
        LoadAsync(id, new OrderAccess(null, IsAdmin: true, null), ct);

    private async Task<Order> LoadAsync(int id, OrderAccess access, CancellationToken ct)
    {
        var order = await _orders.GetByIdWithDetailsAsync(id, ct);
        OrderRules.EnsureAccess(order, id, access);
        return order!;
    }

    private async Task<OrderDto> SaveAsync(Order order, CancellationToken ct)
    {
        await _uow.SaveChangesAsync(ct);
        return order.ToDto();
    }
}
