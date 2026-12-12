namespace OrderPay.Core.Entities;

public class Product
{
    public const string DefaultCategory = "Genel";

    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = DefaultCategory;
    public string? ImageUrl { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public bool IsActive { get; set; } = true;

    // Aynı ürünün stoğu iki istek tarafından aynı anda güncellenirse
    // EF Core bunu yakalar (optimistic concurrency).
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}
