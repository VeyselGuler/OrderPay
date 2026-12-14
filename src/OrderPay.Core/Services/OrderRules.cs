using System.Security.Cryptography;
using System.Text;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;

namespace OrderPay.Core.Services;

/// <summary>Siparişin hangi durumdan hangisine geçebileceği ve kimin erişebileceği tek yerde.</summary>
internal static class OrderRules
{
    /// <summary>Cayma hakkı süresi.</summary>
    public const int ReturnDays = 14;

    // Ödeme geçişleri (Paid, PaymentFailed) burada yok; onları sadece PaymentService yapar.
    private static readonly Dictionary<OrderStatus, OrderStatus[]> Moves = new()
    {
        [OrderStatus.Pending] = new[] { OrderStatus.Cancelled },
        [OrderStatus.PaymentFailed] = new[] { OrderStatus.Cancelled },
        [OrderStatus.Paid] = new[] { OrderStatus.Preparing, OrderStatus.Cancelled },
        [OrderStatus.Preparing] = new[] { OrderStatus.Shipped, OrderStatus.Cancelled },
        [OrderStatus.Shipped] = new[] { OrderStatus.Delivered },
        [OrderStatus.Delivered] = new[] { OrderStatus.ReturnRequested },
        [OrderStatus.ReturnRequested] = new[] { OrderStatus.Returned, OrderStatus.Delivered }
    };

    public static bool CanMove(OrderStatus from, OrderStatus to) =>
        Moves.TryGetValue(from, out var targets) && targets.Contains(to);

    /// <summary>Hazırlanmaya başlanan siparişi müşteri değil sadece mağaza iptal edebilir.</summary>
    public static bool CanCancel(Order order, bool isAdmin) =>
        CanMove(order.Status, OrderStatus.Cancelled) && (isAdmin || order.Status != OrderStatus.Preparing);

    public static bool CanReturn(Order order, DateTime now) =>
        CanMove(order.Status, OrderStatus.ReturnRequested) && order.DeliveredAt?.AddDays(ReturnDays) > now;

    public static void EnsureAccess(Order? order, int id, OrderAccess access)
    {
        // Yetkisi olmayana da 404: 403 dönseydik id'leri deneyen biri hangi siparişlerin var olduğunu öğrenirdi.
        if (order is null || !CanAccess(order, access))
            throw new NotFoundException($"Sipariş bulunamadı: {id}");
    }

    private static bool CanAccess(Order order, OrderAccess access) =>
        access.IsAdmin
        || (order.UserId is not null && order.UserId == access.UserId)
        || (order.AccessKey.Length > 0 && access.AccessKey is not null
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(order.AccessKey), Encoding.UTF8.GetBytes(access.AccessKey)));
}
