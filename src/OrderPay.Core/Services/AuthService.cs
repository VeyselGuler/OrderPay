using System.Security.Cryptography;
using System.Text;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

/// <summary>
/// Üyelik ve oturum. Kısa ömürlü access token (JWT) her istekte gider; uzun ömürlü refresh token sadece
/// yenisini almak için kullanılır. JWT geri alınamaz ama çabuk ölür, refresh token ise veritabanından iptal edilebilir.
/// </summary>
public class AuthService
{
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(14);
    public static readonly TimeSpan ResetLinkLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan VerifyLinkLifetime = TimeSpan.FromHours(24);

    private readonly IUserRepository _users;
    private readonly IPasswordHasher _hasher;
    private readonly IAccessTokenIssuer _accessTokens;
    private readonly IUnitOfWork _uow;
    private readonly Notifier _notifier;

    public AuthService(
        IUserRepository users, IPasswordHasher hasher, IAccessTokenIssuer accessTokens, IUnitOfWork uow, Notifier notifier)
    {
        _notifier = notifier;
        _users = users;
        _hasher = hasher;
        _accessTokens = accessTokens;
        _uow = uow;
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        var user = CreateUser(request.FullName, request.Email, request.Password, Roles.Customer);
        if (await _users.GetByEmailAsync(user.Email, ct) is not null)
            throw EmailTaken();

        // Aynı e-postayla verilmiş misafir siparişleri burada bağlanmaz: başkasının adresiyle kayıt olan biri
        // onun siparişlerini görebilirdi. Bağlama, e-postadaki doğrulama bağlantısına tıklanınca yapılır.
        await _users.AddAsync(user, ct);
        await AddLinkAsync(user, UserTokenPurpose.EmailVerification, VerifyLinkLifetime, ct); // kullanıcıyla aynı SaveChanges'ta yazılır
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DuplicateKeyException)
        {
            throw EmailTaken(); // Aynı anda iki kayıt: unique index ikincisini durdurdu.
        }

        return await StartSessionAsync(user, Guid.NewGuid(), ct);
    }

    /// <summary>E-posta veya şifre yanlışsa, ya da hesap kilitliyse null döner; hangisi olduğu söylenmez.</summary>
    public async Task<AuthResponse?> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var user = await _users.GetByEmailAsync(EmailRules.Normalize(request.Email), ct);
        if (user is null)
        {
            // Hash hesabı yavaştır. Kullanıcı yokken atlanırsa cevap süresi "bu e-posta kayıtlı değil" bilgisini verir.
            _hasher.Hash(request.Password ?? string.Empty);
            return null;
        }

        var passwordOk = _hasher.Verify(user.PasswordHash, request.Password ?? string.Empty);
        if (user.LockedUntil > DateTime.UtcNow)
            return null;

        if (!passwordOk)
        {
            await _users.RegisterFailedLoginAsync(user.Id, MaxFailedLogins, DateTime.UtcNow + LockDuration, ct);
            return null;
        }

        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        return await StartSessionAsync(user, Guid.NewGuid(), ct);
    }

    /// <summary>
    /// Refresh token tek kullanımlıktır (rotation): her yenilemede eskisi iptal edilir, yenisi verilir.
    /// İptal edilmiş bir token tekrar gelirse ya çalınmıştır ya da çalan kişi bizden önce davranmıştır;
    /// hangisi olduğunu bilemeyiz, o girişten türeyen tüm token'ları iptal ederiz.
    /// </summary>
    public async Task<AuthResponse?> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        var stored = await _users.GetRefreshTokenAsync(HashToken(refreshToken), ct);
        if (stored is null)
            return null;

        // Süresi dolmuş token saldırı işareti değildir, sadece reddedilir.
        if (stored.RevokedAt is null && stored.ExpiresAt <= DateTime.UtcNow)
            return null;

        if (!await _users.TryRevokeAsync(stored.Id, ct))
        {
            await _users.RevokeFamilyAsync(stored.FamilyId, ct);
            return null;
        }

        return await StartSessionAsync(stored.User, stored.FamilyId, ct);
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken ct = default)
    {
        var stored = await _users.GetRefreshTokenAsync(HashToken(refreshToken), ct);
        if (stored is not null)
            await _users.RevokeFamilyAsync(stored.FamilyId, ct);
    }

    /// <summary>
    /// Şifremi unuttum. Kayıtlı olsun olmasın aynı cevap döner; yoksa bu uç "hangi e-postalar üye" sorusuna cevap verirdi.
    /// Bağlantı e-postayla gider, cevapta dönmez.
    /// </summary>
    public async Task RequestPasswordResetAsync(string email, CancellationToken ct = default)
    {
        var user = await _users.GetByEmailAsync(EmailRules.Normalize(email ?? string.Empty), ct);
        if (user is null)
            return;

        await AddLinkAsync(user, UserTokenPurpose.PasswordReset, ResetLinkLifetime, ct);
        await _uow.SaveChangesAsync(ct);
    }

    /// <summary>Yeni şifreyi kaydeder, hesap kilidini açar ve tüm oturumları kapatır.</summary>
    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        if (request.NewPassword is null || request.NewPassword.Length is < 8 or > 128)
            throw new BusinessRuleException("Şifre 8 ile 128 karakter arasında olmalı.");

        var user = await UseLinkAsync(request.Token, UserTokenPurpose.PasswordReset,
            "Bağlantı geçersiz ya da süresi dolmuş. Şifremi unuttum ile yeni bir bağlantı iste.", ct);
        user.PasswordHash = _hasher.Hash(request.NewPassword);
        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        var wasUnverified = user.EmailVerifiedAt is null;
        user.EmailVerifiedAt ??= DateTime.UtcNow; // bağlantı e-postaya geldiyse adres de doğrulanmış olur
        _notifier.PasswordChanged(user);
        await _uow.SaveChangesAsync(ct);

        // Şifreyi çalan biri açık oturumla devam edemesin.
        await _users.RevokeAllAsync(user.Id, ct);
        if (wasUnverified)
            await _users.ClaimGuestOrdersAsync(user.Id, user.Email, ct);
    }

    /// <summary>
    /// E-postadaki doğrulama bağlantısı. Adres kanıtlandığı için aynı e-postayla verilmiş eski misafir
    /// siparişleri hesaba bağlanır.
    /// </summary>
    public async Task<VerifyEmailResponse> VerifyEmailAsync(string? token, CancellationToken ct = default)
    {
        var user = await UseLinkAsync(token, UserTokenPurpose.EmailVerification,
            "Doğrulama bağlantısı geçersiz ya da süresi dolmuş. Hesabından yeni bağlantı isteyebilirsin.", ct);
        user.EmailVerifiedAt ??= DateTime.UtcNow;
        await _uow.SaveChangesAsync(ct);
        return new VerifyEmailResponse(await _users.ClaimGuestOrdersAsync(user.Id, user.Email, ct));
    }

    /// <summary>Doğrulama e-postasını yeniden gönderir; eski bağlantı geçersiz olur. Doğrulanmışsa bir şey yapmaz.</summary>
    public async Task ResendVerificationAsync(int userId, CancellationToken ct = default)
    {
        var user = await _users.GetByIdAsync(userId, ct);
        if (user is null || user.EmailVerifiedAt is not null)
            return;

        await AddLinkAsync(user, UserTokenPurpose.EmailVerification, VerifyLinkLifetime, ct);
        await _uow.SaveChangesAsync(ct);
    }

    /// <summary>İlk kurulumda ayarlardaki bilgilerle admin hesabı açar. Admin varsa hiçbir şey yapmaz.</summary>
    public async Task EnsureAdminAsync(string email, string password, CancellationToken ct = default)
    {
        if (await _users.AnyAdminAsync(ct))
            return;
        var admin = CreateUser("Mağaza yöneticisi", email, password, Roles.Admin);
        admin.EmailVerifiedAt = DateTime.UtcNow;
        await _users.AddAsync(admin, ct);
        await _uow.SaveChangesAsync(ct);
    }

    private User CreateUser(string fullName, string email, string password, string role)
    {
        fullName = fullName?.Trim() ?? string.Empty;
        if (fullName.Length is 0 or > 100)
            throw new BusinessRuleException("Ad soyad zorunlu, en fazla 100 karakter olabilir.");
        email = EmailRules.NormalizeAndValidate(email);
        if (password is null || password.Length is < 8 or > 128)
            throw new BusinessRuleException("Şifre 8 ile 128 karakter arasında olmalı.");

        return new User { FullName = fullName, Email = email, PasswordHash = _hasher.Hash(password), Role = role };
    }

    private async Task<AuthResponse> StartSessionAsync(User user, Guid familyId, CancellationToken ct)
    {
        var refreshToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var expires = DateTime.UtcNow + RefreshTokenLifetime;
        await _users.AddRefreshTokenAsync(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = HashToken(refreshToken),
            FamilyId = familyId,
            ExpiresAt = expires
        }, ct);
        await _uow.SaveChangesAsync(ct);

        var (accessToken, accessExpires) = _accessTokens.Issue(user);
        return new AuthResponse(accessToken, accessExpires, refreshToken, expires,
            new UserDto(user.Id, user.FullName, user.Email, user.Role, user.EmailVerifiedAt is not null));
    }

    /// <summary>Yeni tek kullanımlık bağlantı üretir ve e-postasını outbox'a yazar. Aynı amaçlı eski bağlantılar geçersiz olur.</summary>
    private async Task AddLinkAsync(User user, UserTokenPurpose purpose, TimeSpan validFor, CancellationToken ct)
    {
        if (user.Id != 0)
            await _users.InvalidateTokensAsync(user.Id, purpose, ct); // aynı anda sadece son gönderilen bağlantı geçerli

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await _users.AddTokenAsync(new UserToken
        {
            User = user,
            UserId = user.Id,
            Purpose = purpose,
            TokenHash = HashToken(token),
            ExpiresAt = DateTime.UtcNow + validFor
        }, ct);

        if (purpose == UserTokenPurpose.PasswordReset)
            _notifier.PasswordReset(user, token, validFor);
        else
            _notifier.VerifyEmail(user, token, validFor);
    }

    /// <summary>Bağlantıyı doğrular ve kullanıldı yapar. Geçersizse, süresi dolmuşsa ya da başka istek önce kullandıysa hata.</summary>
    private async Task<User> UseLinkAsync(string? token, UserTokenPurpose purpose, string error, CancellationToken ct)
    {
        var stored = string.IsNullOrWhiteSpace(token)
            ? null
            : await _users.GetValidTokenAsync(HashToken(token), purpose, DateTime.UtcNow, ct);
        if (stored is null || !await _users.TryUseTokenAsync(stored.Id, ct))
            throw new BusinessRuleException(error);
        return stored.User;
    }

    // Token 256 bit rastgele olduğu için hızlı hash yeterli; yavaş hash tahmin edilebilen şifreler içindir.
    private static string HashToken(string? token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token ?? string.Empty)));

    private static BusinessRuleException EmailTaken() => new("Bu e-posta ile kayıtlı bir hesap var. Giriş yapmayı dene.");
}
