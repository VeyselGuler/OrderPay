namespace OrderPay.Core.Exceptions;

/// <summary>Kayıt bulunamadı (HTTP 404).</summary>
public class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message) { }
}

/// <summary>İş kuralı ihlali, ör. yetersiz stok veya ödenmiş siparişi tekrar ödeme (HTTP 400).</summary>
public class BusinessRuleException : Exception
{
    public BusinessRuleException(string message) : base(message) { }
}

/// <summary>
/// Benzersiz olması gereken bir değer (ör. Idempotency-Key) veritabanında zaten var.
/// Altyapı katmanı, veritabanının unique index hatasını bu istisnaya çevirir.
/// </summary>
public class DuplicateKeyException : Exception
{
    public DuplicateKeyException(string message) : base(message) { }
}

/// <summary>Aynı kayıt eşzamanlı olarak başka bir istek tarafından değiştirildi (HTTP 409).</summary>
public class ConcurrencyException : Exception
{
    public ConcurrencyException(string message) : base(message) { }
}

/// <summary>Ödeme sağlayıcısına ulaşılamadı veya cevabına güvenilemedi; sonuç bilinmiyor, sonra tekrar sorulmalı (HTTP 503).</summary>
public class PaymentProviderException : Exception
{
    public PaymentProviderException(string message, Exception? inner = null) : base(message, inner) { }
}
