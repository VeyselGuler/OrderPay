namespace OrderPay.Core.Enums;

public enum OrderStatus
{
    Pending = 0,         // Sipariş oluşturuldu, ödeme bekleniyor
    Paid = 1,            // Ödeme alındı, stok düşüldü
    PaymentFailed = 2,   // Ödeme reddedildi, tekrar denenebilir
    Cancelled = 3,       // Sipariş iptal edildi
    Preparing = 4,       // Mağaza paketi hazırlıyor; müşteri artık kendisi iptal edemez
    Shipped = 5,         // Kargoya verildi
    Delivered = 6,       // Teslim edildi
    ReturnRequested = 7, // Müşteri iade istedi, mağazanın onayı bekleniyor
    Returned = 8         // İade kabul edildi, para geri ödeniyor/ödendi
}
