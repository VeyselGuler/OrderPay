using OrderPay.Core.Entities;

namespace OrderPay.Core.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByEmailAsync(string email, CancellationToken ct = default);
    Task<bool> AnyAdminAsync(CancellationToken ct = default);
    Task AddAsync(User user, CancellationToken ct = default);

    /// <summary>Hatalı giriş sayacını tek UPDATE ile artırır; paralel denemeler sayacı atlatamaz.</summary>
    Task RegisterFailedLoginAsync(int userId, int limit, DateTime lockUntil, CancellationToken ct = default);

    Task<RefreshToken?> GetRefreshTokenAsync(string tokenHash, CancellationToken ct = default);
    Task AddRefreshTokenAsync(RefreshToken token, CancellationToken ct = default);

    /// <summary>Token hâlâ geçerliyse iptal eder. Aynı token iki kez kullanılırsa sadece ilki true alır.</summary>
    Task<bool> TryRevokeAsync(int refreshTokenId, CancellationToken ct = default);
    Task RevokeFamilyAsync(Guid familyId, CancellationToken ct = default);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string hash, string password);
}

public interface IAccessTokenIssuer
{
    (string Token, DateTime ExpiresAt) Issue(User user);
}
