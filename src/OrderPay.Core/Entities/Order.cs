using OrderPay.Core.Enums;

namespace OrderPay.Core.Entities;

public class Order
{
    public int Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;

    /// <summary>Siparişi veren üye; misafir siparişinde null.</summary>
    public int? UserId { get; set; }

    /// <summary>Misafirin kendi siparişine erişmesi için rastgele anahtar. Boşsa anahtarla erişim kapalıdır.</summary>
    public string AccessKey { get; set; } = string.Empty;

    public OrderStatus Status { get; set; } = OrderStatus.Pending;

    /// <summary>Müşterinin ödediği tutar (indirim düşülmüş).</summary>
    public decimal TotalAmount { get; set; }

    // Kupon ve komisyon sipariş anında hesaplanıp kopyalanır; kupon sonradan değişse de bu sipariş değişmez.
    public int? CouponId { get; set; }
    public string? CouponCode { get; set; }
    public decimal DiscountAmount { get; set; }
    public string? PartnerName { get; set; }
    public decimal CommissionAmount { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAt { get; set; }

    /// <summary>Sipariş anındaki adres. Bu özellikten önceki siparişlerde null.</summary>
    public ShippingAddress? ShippingAddress { get; set; }
    public string? Carrier { get; set; }
    public string? TrackingNumber { get; set; }

    /// <summary>14 günlük iade süresi bu tarihten başlar.</summary>
    public DateTime? DeliveredAt { get; set; }

    public List<OrderItem> Items { get; set; } = new();
    public List<PaymentTransaction> Payments { get; set; } = new();

    public List<OrderEvent> Events { get; set; } = new();

    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public bool CanBePaid => Status is OrderStatus.Pending or OrderStatus.PaymentFailed;
}
