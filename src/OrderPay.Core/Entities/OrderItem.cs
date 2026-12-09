namespace OrderPay.Core.Entities;

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }

    // Fiyat ve isim sipariş anındaki haliyle saklanır;
    // ürün fiyatı sonradan değişse bile sipariş tutarı değişmez.
    public string ProductName { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }

    public decimal LineTotal => UnitPrice * Quantity;
}
