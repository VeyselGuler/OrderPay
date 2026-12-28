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

    public Task<User?> GetByIdAsync(int id, CancellationToken ct = default) =>
        _db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);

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

    public async Task AddTokenAsync(UserToken token, CancellationToken ct = default) =>
        await _db.UserTokens.AddAsync(token, ct);

    public Task InvalidateTokensAsync(int userId, UserTokenPurpose purpose, CancellationToken ct = default) =>
        _db.UserTokens.Where(t => t.UserId == userId && t.Purpose == purpose && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, DateTime.UtcNow), ct);

    public Task<UserToken?> GetValidTokenAsync(string tokenHash, UserTokenPurpose purpose, DateTime now,
        CancellationToken ct = default) =>
        _db.UserTokens.Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash && t.Purpose == purpose && t.UsedAt == null && t.ExpiresAt > now, ct);

    public async Task<bool> TryUseTokenAsync(int tokenId, CancellationToken ct = default) =>
        await _db.UserTokens.Where(t => t.Id == tokenId && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, DateTime.UtcNow), ct) == 1;

    public Task<int> ClaimGuestOrdersAsync(int userId, string email, CancellationToken ct = default) =>
        _db.Orders.Where(o => o.UserId == null && o.CustomerEmail == email)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.UserId, userId), ct);

    public Task RevokeFamilyAsync(Guid familyId, CancellationToken ct = default) =>
        _db.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), ct);
}
