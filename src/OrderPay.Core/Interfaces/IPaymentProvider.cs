namespace OrderPay.Core.Interfaces;

public record CardInfo(string HolderName, string Number, string ExpireMonth, string ExpireYear, string Cvc)
{
    public string LastFour => Number.Length >= 4 ? Number[^4..] : Number;
}

public record ChargeRequest(string OrderNumber, decimal Amount, string CustomerEmail, CardInfo Card);

public record ChargeResult(bool IsSuccess, string? ProviderPaymentId, string? ErrorMessage);

/// <summary>
/// Ödeme sağlayıcı soyutlaması. iyzico, PayTR veya banka sanal POS'u
/// bu arayüzü uygulayarak sisteme eklenir; iş mantığı sağlayıcıdan bağımsız kalır.
/// </summary>
public interface IPaymentProvider
{
    string Name { get; }
    Task<ChargeResult> ChargeAsync(ChargeRequest request, CancellationToken ct = default);
    Task<bool> RefundAsync(string providerPaymentId, decimal amount, CancellationToken ct = default);
}
