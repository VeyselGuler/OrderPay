namespace OrderPay.Core.Enums;

public enum PaymentStatus
{
    Success = 0,
    Failed = 1,
    Processing = 2, // Anahtar ayrıldı, sağlayıcıdan cevap bekleniyor
    Refunded = 3    // Para çekildi ama sipariş tamamlanamadığı için iade edildi
}
