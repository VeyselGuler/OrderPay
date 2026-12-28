namespace OrderPay.Core.Entities;

/// <summary>
/// E-postayla gönderilen tek kullanımlık bağlantı (şifre sıfırlama, e-posta doğrulama).
/// Refresh token gibi veritabanında sadece özeti durur.
/// </summary>
public class UserToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public UserTokenPurpose Purpose { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

public enum UserTokenPurpose
{
    PasswordReset = 1,
    EmailVerification = 2
}
