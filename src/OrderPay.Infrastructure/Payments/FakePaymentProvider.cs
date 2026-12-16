using OrderPay.Core.Interfaces;

namespace OrderPay.Infrastructure.Payments;

/// <summary>
/// Geliştirme ve test için sahte ödeme sağlayıcısı. Gerçek para çekmez.
/// Davranışı kart numarasına göre belirlenir (iyzico sandbox test kartlarına benzer):
///   4111111111111129 → yetersiz bakiye
///   4129111111111111 → kart bloke
///   diğer tüm kartlar → başarılı
/// </summary>
public class FakePaymentProvider : ICardPaymentProvider
{
    private static readonly Dictionary<string, string> FailingCards = new()
    {
        ["4111111111111129"] = "Yetersiz bakiye.",
        ["4129111111111111"] = "Kart bloke, bankanızla görüşün."
    };

    public string Name => "Fake";

    public async Task<ChargeResult> ChargeAsync(ChargeRequest request, CancellationToken ct = default)
    {
        await Task.Delay(150, ct); // Dış servis gecikmesini taklit et

        var number = new string(request.Card.Number.Where(char.IsDigit).ToArray());
        if (FailingCards.TryGetValue(number, out var error))
            return new ChargeResult(false, null, error);

        return new ChargeResult(true, $"FAKE-{Guid.NewGuid():N}"[..21], null);
    }

    public Task<bool> RefundAsync(string providerPaymentId, decimal amount, CancellationToken ct = default) =>
        Task.FromResult(true);
}
