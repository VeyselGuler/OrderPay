namespace OrderPay.Infrastructure.Email;

public class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>Boşsa e-postalar gönderilmez, sadece loga yazılır.</summary>
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromAddress { get; set; } = "siparis@orderpay.local";
    public string FromName { get; set; } = "OrderPay";

    /// <summary>Outbox kaç saniyede bir kontrol edilir.</summary>
    public int DispatchSeconds { get; set; } = 5;
}
