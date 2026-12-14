namespace OrderPay.Core.Enums;

public enum PaymentStatus
{
    Success = 0,
    Failed = 1,
    Processing = 2, // Anahtar ayrıldı, sağlayıcıdan cevap bekleniyor
    Refunded = 3,   // Çekilen para iade edildi
    RefundPending = 4 // İade edilmesi gerekiyor ama sağlayıcı henüz onaylamadı; admin tekrar deneyebilir
}
