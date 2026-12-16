namespace OrderPay.Core.Entities;

/// <summary>Şifre sıfırlama bağlantısı. Refresh token gibi veritabanında sadece özeti durur; tek kullanımlıktır.</summary>
public class PasswordResetToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}
