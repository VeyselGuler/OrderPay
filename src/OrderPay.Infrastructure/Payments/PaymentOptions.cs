namespace OrderPay.Infrastructure.Payments;

public class PaymentOptions
{
    public const string SectionName = "Payment";

    /// <summary>"Fake" (varsayılan, internet gerektirmez) veya "Iyzico".</summary>
    public string Provider { get; set; } = "Fake";

    public IyzicoOptions Iyzico { get; set; } = new();
}

public class IyzicoOptions
{
    public string BaseUrl { get; set; } = "https://sandbox-api.iyzipay.com";
    public string ApiKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
}
