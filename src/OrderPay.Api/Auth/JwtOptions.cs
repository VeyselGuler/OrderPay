namespace OrderPay.Api.Auth;

public class JwtOptions
{
    public const string SectionName = "Jwt";
    public string Issuer { get; set; } = "OrderPay";
    public string Audience { get; set; } = "OrderPay";
    public string Key { get; set; } = string.Empty;

    /// <summary>Kısa tutulur: JWT iptal edilemez, çalınırsa en fazla bu süre işe yarar.</summary>
    public int ExpiresMinutes { get; set; } = 15;
}

/// <summary>Sadece ilk kurulumda admin hesabını açmak için. Canlıda ortam değişkeninden verilir.</summary>
public class AdminOptions
{
    public const string SectionName = "Admin";
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}
