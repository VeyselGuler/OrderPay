using OrderPay.Core.Entities;

namespace OrderPay.Core.Interfaces;

/// <summary>
/// Ödeme sağlayıcı soyutlaması; iş mantığı sağlayıcıdan bağımsız kalır. Sağlayıcı iki yoldan birini destekler:
/// kartı bizim gönderdiğimiz <see cref="ICardPaymentProvider"/> (sadece sahte sağlayıcı) ya da kartın bize hiç
/// uğramadığı <see cref="IHostedPaymentProvider"/> (iyzico).
/// </summary>
public interface IPaymentProvider
{
    string Name { get; }
    Task<bool> RefundAsync(string providerPaymentId, decimal amount, CancellationToken ct = default);
}

public record CardInfo(string HolderName, string Number, string ExpireMonth, string ExpireYear, string Cvc)
{
    public string LastFour => Number.Length >= 4 ? Number[^4..] : Number;
}

public record ChargeRequest(string OrderNumber, decimal Amount, string CustomerEmail, CardInfo Card);

public record ChargeResult(bool IsSuccess, string? ProviderPaymentId, string? ErrorMessage);

public interface ICardPaymentProvider : IPaymentProvider
{
    Task<ChargeResult> ChargeAsync(ChargeRequest request, CancellationToken ct = default);
}

/// <param name="Token">Ödemenin sonucu bu değerle sorulur.</param>
public record HostedPaymentPage(string Token, string Url, DateTime ExpiresAt);

public enum HostedPaymentState
{
    NotCompleted, // Müşteri henüz ödemedi (ya da sayfayı kapattı)
    InReview,     // Çekildi ama sağlayıcı dolandırıcılık incelemesinde tutuyor; ürün gönderilmemeli
    Failed,
    Paid
}

public record HostedPaymentResult(
    HostedPaymentState State, string? ProviderPaymentId = null, string? ErrorMessage = null);

/// <summary>Müşteri kartını sağlayıcının kendi sayfasında girer, 3D Secure'u da sağlayıcı yürütür.</summary>
public interface IHostedPaymentProvider : IPaymentProvider
{
    /// <param name="reference">Bu denemeye özel değer; sonuç sorulurken aynısı beklenir.</param>
    Task<HostedPaymentPage> StartAsync(Order order, string reference, CancellationToken ct = default);

    /// <summary>
    /// Sonucu doğrudan sağlayıcıya sorar. Tutar, sipariş veya imza beklenenle uyuşmazsa ya da sağlayıcıya
    /// ulaşılamazsa PaymentProviderException fırlatır.
    /// </summary>
    Task<HostedPaymentResult> GetResultAsync(
        string token, string orderNumber, string reference, decimal amount, CancellationToken ct = default);
}
