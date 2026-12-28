using OrderPay.Core.Entities;

namespace OrderPay.Core.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByEmailAsync(string email, CancellationToken ct = default);
    Task<User?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<bool> AnyAdminAsync(CancellationToken ct = default);
    Task AddAsync(User user, CancellationToken ct = default);

    /// <summary>Hatalı giriş sayacını tek UPDATE ile artırır; paralel denemeler sayacı atlatamaz.</summary>
    Task RegisterFailedLoginAsync(int userId, int limit, DateTime lockUntil, CancellationToken ct = default);

    Task<RefreshToken?> GetRefreshTokenAsync(string tokenHash, CancellationToken ct = default);
    Task AddRefreshTokenAsync(RefreshToken token, CancellationToken ct = default);

    /// <summary>Token hâlâ geçerliyse iptal eder. Aynı token iki kez kullanılırsa sadece ilki true alır.</summary>
    Task<bool> TryRevokeAsync(int refreshTokenId, CancellationToken ct = default);
    Task RevokeFamilyAsync(Guid familyId, CancellationToken ct = default);

    /// <summary>Kullanıcının tüm cihazlardaki oturumlarını kapatır (şifre değişince).</summary>
    Task RevokeAllAsync(int userId, CancellationToken ct = default);

    Task AddTokenAsync(UserToken token, CancellationToken ct = default);

    /// <summary>Kullanıcının bu amaçla gönderilmiş, kullanılmamış eski bağlantılarını geçersiz yapar.</summary>
    Task InvalidateTokensAsync(int userId, UserTokenPurpose purpose, CancellationToken ct = default);

    /// <summary>Kullanılmamış ve süresi geçmemiş bağlantıyı kullanıcısıyla (takip edilen) getirir.</summary>
    Task<UserToken?> GetValidTokenAsync(string tokenHash, UserTokenPurpose purpose, DateTime now, CancellationToken ct = default);

    /// <summary>Bağlantıyı tek UPDATE ile kullanıldı yapar; aynı bağlantı iki kez gelirse sadece ilki true alır.</summary>
    Task<bool> TryUseTokenAsync(int tokenId, CancellationToken ct = default);

    /// <summary>
    /// Bu e-postayla verilmiş, henüz bir hesaba bağlı olmayan misafir siparişlerini hesaba bağlar.
    /// Sadece e-posta doğrulandıktan sonra çağrılmalı. Bağlanan sipariş sayısını döner.
    /// </summary>
    Task<int> ClaimGuestOrdersAsync(int userId, string email, CancellationToken ct = default);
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
