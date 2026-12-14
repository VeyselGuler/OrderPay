namespace OrderPay.Core.Entities;

public enum DiscountType
{
    Percent = 0, // Value: yüzde
    Amount = 1   // Value: TL
}

/// <summary>
/// İndirim kuponu. Dağıtılan kodun anlamı değişmesin diye oluşturulduktan sonra sadece açılıp kapatılır;
/// farklı bir indirim için yeni kupon açılır.
/// </summary>
public class Coupon
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public DiscountType DiscountType { get; set; }
    public decimal Value { get; set; }

    /// <summary>Kupon bu sepet tutarından itibaren geçerli; 0 ise alt sınır yok.</summary>
    public decimal MinOrderTotal { get; set; }

    /// <summary>Toplam kullanım hakkı; null ise sınırsız.</summary>
    public int? MaxUses { get; set; }

    /// <summary>Ödenen sipariş sayısı. Sadece koşullu UPDATE ile değişir (bkz. ICouponRepository).</summary>
    public int UsedCount { get; set; }

    public DateTime? ExpiresAt { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Kuponu tanıtan satış ortağı; normal kampanyada null.</summary>
    public string? PartnerName { get; set; }

    /// <summary>Ortağın, indirim sonrası tutardan aldığı yüzde.</summary>
    public decimal CommissionRate { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
