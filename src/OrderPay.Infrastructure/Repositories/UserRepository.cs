using Microsoft.EntityFrameworkCore;
using OrderPay.Core.Entities;
using OrderPay.Core.Interfaces;
using OrderPay.Infrastructure.Data;

namespace OrderPay.Infrastructure.Repositories;

public class UserRepository : IUserRepository
{
    private readonly AppDbContext _db;
    public UserRepository(AppDbContext db) => _db = db;

    public Task<User?> GetByEmailAsync(string email, CancellationToken ct = default) =>
        _db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);

    public Task<bool> AnyAdminAsync(CancellationToken ct = default) =>
        _db.Users.AnyAsync(u => u.Role == Roles.Admin, ct);

    public async Task AddAsync(User user, CancellationToken ct = default) => await _db.Users.AddAsync(user, ct);

    public Task RegisterFailedLoginAsync(int userId, int limit, DateTime lockUntil, CancellationToken ct = default) =>
        _db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.LockedUntil, u => u.FailedLoginCount + 1 >= limit ? lockUntil : u.LockedUntil)
            .SetProperty(u => u.FailedLoginCount, u => u.FailedLoginCount + 1 >= limit ? 0 : u.FailedLoginCount + 1), ct);

    public Task<RefreshToken?> GetRefreshTokenAsync(string tokenHash, CancellationToken ct = default) =>
        _db.RefreshTokens.AsNoTracking().Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

    public async Task AddRefreshTokenAsync(RefreshToken token, CancellationToken ct = default) =>
        await _db.RefreshTokens.AddAsync(token, ct);

    public async Task<bool> TryRevokeAsync(int refreshTokenId, CancellationToken ct = default) =>
        await _db.RefreshTokens.Where(t => t.Id == refreshTokenId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), ct) == 1;

    public Task RevokeAllAsync(int userId, CancellationToken ct = default) =>
        _db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), ct);

    public async Task AddResetTokenAsync(PasswordResetToken token, CancellationToken ct = default) =>
        await _db.PasswordResetTokens.AddAsync(token, ct);

    public Task InvalidateResetTokensAsync(int userId, CancellationToken ct = default) =>
        _db.PasswordResetTokens.Where(t => t.UserId == userId && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, DateTime.UtcNow), ct);

    public Task<PasswordResetToken?> GetValidResetTokenAsync(string tokenHash, DateTime now, CancellationToken ct = default) =>
        _db.PasswordResetTokens.Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash && t.UsedAt == null && t.ExpiresAt > now, ct);

    public async Task<bool> TryUseResetTokenAsync(int tokenId, CancellationToken ct = default) =>
        await _db.PasswordResetTokens.Where(t => t.Id == tokenId && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, DateTime.UtcNow), ct) == 1;

    public Task RevokeFamilyAsync(Guid familyId, CancellationToken ct = default) =>
        _db.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), ct);
}
