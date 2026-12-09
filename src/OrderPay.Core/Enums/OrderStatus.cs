namespace OrderPay.Core.Enums;

public enum OrderStatus
{
    Pending = 0,        // Sipariş oluşturuldu, ödeme bekleniyor
    Paid = 1,           // Ödeme alındı, stok düşüldü
    PaymentFailed = 2,  // Ödeme reddedildi, tekrar denenebilir
    Cancelled = 3       // Sipariş iptal edildi
}
