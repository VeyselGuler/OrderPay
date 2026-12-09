namespace OrderPay.Core.Entities;

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public bool IsActive { get; set; } = true;

    // Aynı ürünün stoğu iki istek tarafından aynı anda güncellenirse
    // EF Core bunu yakalar (optimistic concurrency).
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}
