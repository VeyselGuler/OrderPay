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

/// <summary>Aynı kayıt eşzamanlı olarak başka bir istek tarafından değiştirildi (HTTP 409).</summary>
public class ConcurrencyException : Exception
{
    public ConcurrencyException(string message) : base(message) { }
}
