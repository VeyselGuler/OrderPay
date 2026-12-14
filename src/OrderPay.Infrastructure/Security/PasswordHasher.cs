using Microsoft.AspNetCore.Identity;
using OrderPay.Core.Entities;

namespace OrderPay.Infrastructure.Security;

/// <summary>
/// ASP.NET Core Identity'nin hazır hash'i (PBKDF2, kullanıcıya özel salt). Kendi şifreleme yöntemimizi yazmıyoruz.
/// </summary>
public class PasswordHasher : Core.Interfaces.IPasswordHasher
{
    private static readonly User Nobody = new(); // Hash hesabında kullanılmıyor, sadece imza gereği.
    private readonly PasswordHasher<User> _inner = new();

    public string Hash(string password) => _inner.HashPassword(Nobody, password);

    public bool Verify(string hash, string password) =>
        _inner.VerifyHashedPassword(Nobody, hash, password) != PasswordVerificationResult.Failed;
}
