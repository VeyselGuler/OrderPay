using System.Globalization;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;

namespace OrderPay.Core.Services;

/// <summary>Kuponun geçerliliği ve indirim hesabı. Sepet önizlemesi de sipariş de aynı kuralı kullanır.</summary>
internal static class CouponRules
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>"indirim10", "İNDİRİM10" ve "INDIRIM10" aynı koddur; Türkçe klavyeyle yazan müşteri hata almasın.</summary>
    public static string NormalizeCode(string? code) =>
        (code ?? string.Empty).Trim().Replace('ı', 'I').Replace('İ', 'I').ToUpperInvariant();

    /// <summary>İndirim tutarını döner; kupon bu sepette geçerli değilse nedenini söyleyen hata fırlatır.</summary>
    public static decimal Discount(Coupon? coupon, decimal subtotal, DateTime now)
    {
        if (coupon is null || !coupon.IsActive)
            throw new BusinessRuleException("Bu kupon kodu geçerli değil.");
        if (coupon.ExpiresAt <= now)
            throw new BusinessRuleException("Bu kuponun süresi dolmuş.");
        EnsureHasUsesLeft(coupon);
        if (subtotal < coupon.MinOrderTotal)
            throw new BusinessRuleException(
                $"Bu kupon {coupon.MinOrderTotal.ToString("N2", Tr)} TL ve üzeri sepetlerde geçerli.");

        var discount = coupon.DiscountType == DiscountType.Percent ? Percent(subtotal, coupon.Value) : coupon.Value;
        if (discount >= subtotal)
            throw new BusinessRuleException("Sepet tutarı bu kupon için çok düşük."); // 0 TL tahsil edilemez
        return discount;
    }

    public static void EnsureHasUsesLeft(Coupon coupon)
    {
        if (coupon.UsedCount >= coupon.MaxUses)
            throw new BusinessRuleException("Bu kuponun kullanım hakkı dolmuş.");
    }

    public static decimal Percent(decimal amount, decimal rate) =>
        Math.Round(amount * rate / 100m, 2, MidpointRounding.AwayFromZero);
}
