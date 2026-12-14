using OrderPay.Core.Entities;

namespace OrderPay.Core.Dtos;

/// <summary>Sepette gösterilecek indirim. Kesin tutar sipariş oluşturulurken yeniden hesaplanır.</summary>
public record CouponQuoteDto(string Code, decimal Discount);

public record CreateCouponRequest(
    string Code,
    DiscountType DiscountType,
    decimal Value,
    decimal MinOrderTotal = 0,
    int? MaxUses = null,
    DateTime? ExpiresAt = null,
    string? PartnerName = null,
    decimal CommissionRate = 0);

public record SetCouponActiveRequest(bool IsActive);

public record AdminCouponDto(
    int Id, string Code, DiscountType DiscountType, decimal Value, decimal MinOrderTotal, int? MaxUses, int UsedCount,
    DateTime? ExpiresAt, bool IsActive, string? PartnerName, decimal CommissionRate);

/// <summary>
/// Pending: iade süresi dolmadığı için henüz kesinleşmeyen komisyon. Earned: kesinleşen.
/// İptal ve iade edilen siparişler hiçbirine girmez.
/// </summary>
public record PartnerCommissionDto(string PartnerName, int OrderCount, decimal Sales, decimal Pending, decimal Earned);
