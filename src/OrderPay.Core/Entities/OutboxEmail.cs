namespace OrderPay.Core.Entities;

/// <summary>
/// Gönderilecek e-posta (outbox). E-posta, siparişi değiştiren işlemle AYNI SaveChanges'ta kaydedilir:
/// sipariş kaydedildiyse e-postası da kaydedilmiştir, işlem geri alındıysa e-posta da yoktur.
/// Gönderimi arka plandaki iş yapar; SMTP kapalıysa sipariş yine tamamlanır, e-posta sonra gider.
/// </summary>
public class OutboxEmail
{
    public int Id { get; set; }

    /// <summary>Aynı olay için ikinci e-posta eklenmesin diye (ör. "order-12-Paid").</summary>
    public string Key { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string HtmlBody { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>null ise denemeler bitti, artık gönderilmeyecek.</summary>
    public DateTime? NextAttemptAt { get; set; } = DateTime.UtcNow;
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime? SentAt { get; set; }

    /// <summary>Gönderen kopya bu zamana kadar e-postayı sahiplenir; API birden çok kopya çalışsa da aynı e-posta iki kez gitmez.</summary>
    public DateTime? LockedUntil { get; set; }
}
