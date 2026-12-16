using OrderPay.Core.Entities;

namespace OrderPay.Core.Interfaces;

/// <summary>E-postayı göndermez, sadece kaydeder; çağıranın SaveChanges'ı ile birlikte veritabanına yazılır.</summary>
public interface IEmailOutbox
{
    void Add(OutboxEmail email);
}

public record EmailMessage(string To, string Subject, string HtmlBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>E-postalardaki bağlantılar için mağazanın adı ve adresi.</summary>
public class StoreSettings
{
    public const string SectionName = "Store";
    public string Name { get; set; } = "OrderPay";
    public string BaseUrl { get; set; } = "http://localhost:5090";
}
