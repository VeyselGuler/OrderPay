namespace OrderPay.Api.Auth;

public class JwtOptions
{
    public const string SectionName = "Jwt";
    public string Issuer { get; set; } = "OrderPay";
    public string Audience { get; set; } = "OrderPay";
    public string Key { get; set; } = string.Empty;
    public int ExpiresMinutes { get; set; } = 60;
}

/// <summary>Demo amaçlı tek admin kullanıcısı. Gerçek projede ASP.NET Identity ve hash'li şifre kullanılır.</summary>
public class AdminOptions
{
    public const string SectionName = "Admin";
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}
