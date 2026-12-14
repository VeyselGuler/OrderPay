using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

internal static class RefundExtensions
{
    /// <summary>Ağ hatasını da "iade edilemedi" sayar; çağıran ödemeyi RefundPending bırakır.</summary>
    public static async Task<bool> TryRefundAsync(this IPaymentProvider provider, string providerPaymentId, decimal amount)
    {
        try
        {
            return await provider.RefundAsync(providerPaymentId, amount, CancellationToken.None);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
