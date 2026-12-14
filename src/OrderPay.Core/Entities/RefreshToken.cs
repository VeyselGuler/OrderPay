namespace OrderPay.Core.Entities;

/// <summary>
/// Veritabanında token'ın kendisi değil SHA-256 özeti durur; veritabanı sızsa bile oturumlar ele geçirilemez.
/// </summary>
public class RefreshToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>Aynı girişten türeyen tüm token'lar aynı ailededir; çalınma şüphesinde aile birlikte iptal edilir.</summary>
    public Guid FamilyId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}
