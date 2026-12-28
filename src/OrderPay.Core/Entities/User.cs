namespace OrderPay.Core.Entities;

public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = string.Empty; // her zaman küçük harf
    public string FullName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = Roles.Customer;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>E-postadaki bağlantıya tıklandığı an. Null ise adresin bu kişiye ait olduğu kanıtlanmadı.</summary>
    public DateTime? EmailVerifiedAt { get; set; }

    // Şifre deneme saldırısına karşı: art arda hatalı girişte hesap kısa süre kilitlenir.
    public int FailedLoginCount { get; set; }
    public DateTime? LockedUntil { get; set; }
}

public static class Roles
{
    public const string Admin = "Admin";
    public const string Customer = "Customer";
}
