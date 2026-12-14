using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;

namespace OrderPay.Core.Services;

internal static class Mapping
{
    public static ProductDto ToDto(this Product p) => 
        new(p.Id, p.Name, p.Price, p.Stock, p.Description, p.Category, p.ImageUrl);

    public static AdminProductDto ToAdminDto(this Product p) =>
        new(p.Id, p.Name, p.Price, p.Stock, p.Description, p.Category, p.ImageUrl, p.IsActive, p.RowVersion);

    public static AdminCouponDto ToAdminDto(this Coupon c) => new(
        c.Id, c.Code, c.DiscountType, c.Value, c.MinOrderTotal, c.MaxUses, c.UsedCount,
        c.ExpiresAt, c.IsActive, c.PartnerName, c.CommissionRate);

    public static OrderDto ToDto(this Order o) => new(
        o.Id, o.OrderNumber, o.CustomerEmail, o.Status, o.CouponCode, o.DiscountAmount, o.TotalAmount, o.CreatedAt, o.PaidAt,
        o.Items.Select(i => new OrderItemDto(i.ProductId, i.ProductName, i.UnitPrice, i.Quantity, i.LineTotal)).ToList(),
        o.ShippingAddress is { } a ? new ShippingAddressDto(a.FullName, a.Phone, a.City, a.District, a.AddressLine) : null,
        o.Carrier, o.TrackingNumber, o.DeliveredAt,
        o.Payments.Any(p => p.Status == PaymentStatus.RefundPending),
        OrderRules.CanCancel(o, isAdmin: false),
        OrderRules.CanReturn(o, DateTime.UtcNow),
        o.Events.OrderBy(e => e.Id).Select(e => new OrderEventDto(e.Status, e.Note, e.CreatedAt)).ToList());
}
