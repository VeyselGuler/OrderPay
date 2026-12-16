using OrderPay.Core.Enums;

namespace OrderPay.Core.Entities;

public class PaymentTransaction
{
    public int Id { get; set; }
    public int OrderId { get; set; }

    // İstemcinin gönderdiği benzersiz anahtar. Aynı anahtarla gelen ikinci istek
    // tekrar ödeme çekmez, ilk sonucu döner (çift tahsilatı engeller).
    public string IdempotencyKey { get; set; } = string.Empty;

    // Ödeme sağlayıcının sayfasında yapılıyorsa dolu; kartı bizim gönderdiğimiz akışta null.
    public string? ProviderToken { get; set; }
    public string? PaymentPageUrl { get; set; }
    public DateTime? ExpiresAt { get; set; }

    public string Provider { get; set; } = string.Empty;
    public string? ProviderPaymentId { get; set; }
    public decimal Amount { get; set; }
    public PaymentStatus Status { get; set; }
    public string? ErrorMessage { get; set; }
    public string CardLastFour { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
