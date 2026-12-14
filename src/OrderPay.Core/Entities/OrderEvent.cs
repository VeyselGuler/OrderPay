using OrderPay.Core.Enums;

namespace OrderPay.Core.Entities;

/// <summary>Siparişin geçmişi: hangi duruma ne zaman geçti. Kayıtlar eklenir, değiştirilmez.</summary>
public class OrderEvent
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public OrderStatus Status { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
