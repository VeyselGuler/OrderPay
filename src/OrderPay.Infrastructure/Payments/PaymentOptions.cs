namespace OrderPay.Infrastructure.Payments;

public class PaymentOptions
{
    public const string SectionName = "Payment";

    /// <summary>"Fake" (varsayılan, internet gerektirmez) veya "Iyzico".</summary>
    public string Provider { get; set; } = "Fake";

    /// <summary>Yarım kalan ödemelerin kaç saniyede bir sağlayıcıya sorulacağı.</summary>
    public int ReconcileSeconds { get; set; } = 120;

    public IyzicoOptions Iyzico { get; set; } = new();
}

public class IyzicoOptions
{
    public string BaseUrl { get; set; } = "https://sandbox-api.iyzipay.com";
    public string ApiKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>Müşteri ödemeden sonra buraya döner. İstekten alınmaz; yoksa dönüş başka siteye yönlendirilebilirdi.</summary>
    public string CallbackUrl { get; set; } = string.Empty;
}
