using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;
using OrderPay.Core.Services;
using Xunit;

namespace OrderPay.Tests;

public class AuthTests
{
    private readonly FakeStore _store = new();
    private readonly FakeUserRepository _users;
    private readonly AuthService _auth;
    private readonly OrderService _orders;

    public AuthTests()
    {
        _users = new FakeUserRepository(_store);
        var uow = new FakeUnitOfWork(_store);
        _auth = new AuthService(_users, new FakeHasher(), new FakeIssuer(), uow, TestData.Notifier(_store));
        _store.Products.Add(new Product { Id = 1, Name = "Klavye", Price = 100m, Stock = 5 });
        _orders = new OrderService(new FakeOrderRepository(_store), new FakeProductRepository(_store), new FakeCouponRepository(_store), uow);
    }

    private Task<AuthResponse> Register() => _auth.RegisterAsync(new RegisterRequest("Ayşe Yılmaz", "Ayse@Test.com", "gizli-sifre"));
    private Task<AuthResponse?> Login(string password) => _auth.LoginAsync(new LoginRequest("ayse@test.com", password));

    [Fact]
    public async Task Registered_user_is_always_a_customer_and_can_log_in()
    {
        var session = await Register();

        Assert.Equal(Roles.Customer, session.User.Role);
        Assert.NotEqual("gizli-sifre", _users.Users.Single().PasswordHash);
        Assert.NotNull(await Login("gizli-sifre"));
        Assert.Null(await Login("yanlis-sifre"));
    }

    [Fact]
    public async Task Same_email_with_different_casing_cannot_register_twice()
    {
        await Register();
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _auth.RegisterAsync(new RegisterRequest("Başka", " AYSE@test.com ", "baska-sifre")));
    }

    [Fact]
    public async Task Account_is_locked_after_repeated_failures_even_for_the_right_password()
    {
        await Register();
        for (var i = 0; i < AuthService.MaxFailedLogins; i++)
            Assert.Null(await Login("yanlis"));

        Assert.Null(await Login("gizli-sifre"));

        _users.Users.Single().LockedUntil = DateTime.UtcNow.AddSeconds(-1); // süre doldu
        Assert.NotNull(await Login("gizli-sifre"));
    }

    [Fact]
    public async Task Reusing_an_old_refresh_token_kills_the_whole_session()
    {
        var first = await Register();
        var second = await _auth.RefreshAsync(first.RefreshToken);
        Assert.NotNull(second);

        Assert.Null(await _auth.RefreshAsync(first.RefreshToken));   // çalınmış/eski token
        Assert.Null(await _auth.RefreshAsync(second!.RefreshToken)); // yenisi de artık geçersiz
    }

    [Fact]
    public async Task Logout_invalidates_the_refresh_token()
    {
        var session = await Register();
        await _auth.LogoutAsync(session.RefreshToken);
        Assert.Null(await _auth.RefreshAsync(session.RefreshToken));
    }

    [Fact]
    public async Task Order_is_visible_only_to_owner_admin_or_holder_of_the_key()
    {
        var order = await _orders.CreateAsync(new CreateOrderRequest("a@b.com", new() { new(1, 1) }, TestData.Address), userId: 7);

        Assert.Equal(order.Id, (await _orders.GetByIdAsync(order.Id, new OrderAccess(7, false, null))).Id);
        Assert.Equal(order.Id, (await _orders.GetByIdAsync(order.Id, new OrderAccess(1, true, null))).Id);
        Assert.Null((await _orders.GetByIdAsync(order.Id, new OrderAccess(null, false, order.AccessKey))).AccessKey);

        foreach (var stranger in new[] { new OrderAccess(8, false, null), new OrderAccess(null, false, "yanlis"), new OrderAccess(null, false, null) })
            await Assert.ThrowsAsync<NotFoundException>(() => _orders.GetByIdAsync(order.Id, stranger));
    }

    [Fact]
    public async Task Old_guest_order_without_a_key_cannot_be_opened_with_an_empty_key()
    {
        _store.Orders.Add(new Order { Id = 50 });
        await Assert.ThrowsAsync<NotFoundException>(() => _orders.GetByIdAsync(50, new OrderAccess(null, false, "")));
    }

    private string ResetTokenFromEmail()
    {
        var body = _store.Emails.Last(e => e.Subject.Contains("Şifre sıfırlama")).HtmlBody;
        var start = body.IndexOf("token=", StringComparison.Ordinal) + 6;
        return body[start..body.IndexOf('"', start)];
    }

    [Fact]
    public async Task Forgot_password_for_unknown_email_looks_the_same_and_sends_nothing()
    {
        await _auth.RequestPasswordResetAsync("kimse@test.com");
        Assert.Empty(_store.Emails);
    }

    [Fact]
    public async Task Reset_link_sets_new_password_unlocks_account_and_ends_all_sessions()
    {
        var session = await Register();
        for (var i = 0; i < AuthService.MaxFailedLogins; i++)
            await Login("yanlis");

        await _auth.RequestPasswordResetAsync(" AYSE@test.com ");
        var token = ResetTokenFromEmail();
        Assert.DoesNotContain(_users.ResetTokens, t => t.TokenHash == token); // veritabanında sadece özeti var

        await _auth.ResetPasswordAsync(new ResetPasswordRequest(token, "yeni-sifre-1"));

        Assert.NotNull(await Login("yeni-sifre-1"));
        Assert.Null(await Login("gizli-sifre"));
        Assert.Null(await _auth.RefreshAsync(session.RefreshToken));
        Assert.Contains(_store.Emails, e => e.Subject.Contains("Şifren değiştirildi"));
    }

    [Fact]
    public async Task Reset_link_works_once()
    {
        await Register();
        await _auth.RequestPasswordResetAsync("ayse@test.com");
        var token = ResetTokenFromEmail();
        await _auth.ResetPasswordAsync(new ResetPasswordRequest(token, "yeni-sifre-1"));

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _auth.ResetPasswordAsync(new ResetPasswordRequest(token, "baska-sifre-2")));
        Assert.NotNull(await Login("yeni-sifre-1"));
    }

    [Fact]
    public async Task Only_the_latest_reset_link_is_valid_and_links_expire()
    {
        await Register();
        await _auth.RequestPasswordResetAsync("ayse@test.com");
        var old = ResetTokenFromEmail();
        await _auth.RequestPasswordResetAsync("ayse@test.com");
        var latest = ResetTokenFromEmail();

        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.ResetPasswordAsync(new ResetPasswordRequest(old, "yeni-sifre-1")));

        _users.ResetTokens.Last(t => t.Purpose == UserTokenPurpose.PasswordReset).ExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.ResetPasswordAsync(new ResetPasswordRequest(latest, "yeni-sifre-1")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.ResetPasswordAsync(new ResetPasswordRequest("", "yeni-sifre-1")));
    }

    private class FakeHasher : IPasswordHasher
    {
        public string Hash(string password) => "hash:" + password;
        public bool Verify(string hash, string password) => hash == Hash(password);
    }

    private class FakeIssuer : IAccessTokenIssuer
    {
        public (string Token, DateTime ExpiresAt) Issue(User user) => ("jwt", DateTime.UtcNow.AddMinutes(15));
    }

    private string LinkFromEmail(string subject) =>
        System.Text.RegularExpressions.Regex.Match(_store.Emails.Last(e => e.Subject.Contains(subject)).HtmlBody, "token=([0-9A-F]+)").Groups[1].Value;

    [Fact]
    public async Task Registration_sends_a_verification_link_and_the_user_starts_unverified()
    {
        var session = await Register();

        Assert.False(session.User.EmailVerified);
        Assert.Single(_store.Emails, e => e.Subject.Contains("E-postanı doğrula") && e.To == "ayse@test.com");
        Assert.Single(_users.ResetTokens, t => t.Purpose == UserTokenPurpose.EmailVerification && t.UserId == session.User.Id);
    }

    [Fact]
    public async Task Verifying_claims_old_guest_orders_with_the_same_email_but_not_others()
    {
        var mine = await _orders.CreateAsync(new CreateOrderRequest("AYSE@test.com", [new(1, 1)], TestData.Address));
        var someoneElse = await _orders.CreateAsync(new CreateOrderRequest("baska@test.com", [new(1, 1)], TestData.Address));
        var session = await Register();
        Assert.Null(_store.Orders.Single(o => o.Id == mine.Id).UserId); // kayıt tek başına bağlamaz

        var result = await _auth.VerifyEmailAsync(LinkFromEmail("E-postanı doğrula"));

        Assert.Equal(1, result.LinkedOrders);
        Assert.Equal(session.User.Id, _store.Orders.Single(o => o.Id == mine.Id).UserId);
        Assert.Null(_store.Orders.Single(o => o.Id == someoneElse.Id).UserId);
        Assert.NotNull(_users.Users.Single().EmailVerifiedAt);
        Assert.True((await Login("gizli-sifre"))!.User.EmailVerified);
    }

    [Fact]
    public async Task Verification_link_works_once_and_cannot_be_used_as_a_reset_link()
    {
        await Register();
        var token = LinkFromEmail("E-postanı doğrula");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.ResetPasswordAsync(new ResetPasswordRequest(token, "yeni-sifre-1")));
        await _auth.VerifyEmailAsync(token);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.VerifyEmailAsync(token));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.VerifyEmailAsync(null));
    }

    [Fact]
    public async Task Resend_invalidates_the_old_link_and_does_nothing_once_verified()
    {
        var session = await Register();
        var old = LinkFromEmail("E-postanı doğrula");

        await _auth.ResendVerificationAsync(session.User.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.VerifyEmailAsync(old));
        await _auth.VerifyEmailAsync(LinkFromEmail("E-postanı doğrula"));

        var sent = _store.Emails.Count;
        await _auth.ResendVerificationAsync(session.User.Id);
        Assert.Equal(sent, _store.Emails.Count);
    }

    [Fact]
    public async Task Password_reset_also_verifies_the_email()
    {
        await Register();
        await _auth.RequestPasswordResetAsync("ayse@test.com");

        await _auth.ResetPasswordAsync(new ResetPasswordRequest(ResetTokenFromEmail(), "yeni-sifre-1"));

        Assert.NotNull(_users.Users.Single().EmailVerifiedAt);
    }

    private class FakeUserRepository(FakeStore store) : IUserRepository
    {
        public List<User> Users { get; } = new();
        public Task<User?> GetByIdAsync(int id, CancellationToken ct = default) =>
            Task.FromResult(Users.FirstOrDefault(u => u.Id == id));
        private readonly List<RefreshToken> _tokens = new();

        public Task<User?> GetByEmailAsync(string email, CancellationToken ct = default) =>
            Task.FromResult(Users.FirstOrDefault(u => u.Email == email));
        public Task<bool> AnyAdminAsync(CancellationToken ct = default) => Task.FromResult(Users.Any(u => u.Role == Roles.Admin));
        public Task AddAsync(User user, CancellationToken ct = default)
        {
            user.Id = Users.Count + 1;
            Users.Add(user);
            return Task.CompletedTask;
        }
        public Task RegisterFailedLoginAsync(int userId, int limit, DateTime lockUntil, CancellationToken ct = default)
        {
            var u = Users.Single(x => x.Id == userId);
            if (++u.FailedLoginCount >= limit) { u.FailedLoginCount = 0; u.LockedUntil = lockUntil; }
            return Task.CompletedTask;
        }
        public Task<RefreshToken?> GetRefreshTokenAsync(string tokenHash, CancellationToken ct = default) =>
            Task.FromResult(_tokens.FirstOrDefault(t => t.TokenHash == tokenHash));
        public Task AddRefreshTokenAsync(RefreshToken token, CancellationToken ct = default)
        {
            token.Id = _tokens.Count + 1;
            token.User = Users.Single(u => u.Id == token.UserId);
            _tokens.Add(token);
            return Task.CompletedTask;
        }
        public Task<bool> TryRevokeAsync(int id, CancellationToken ct = default)
        {
            var t = _tokens.Single(x => x.Id == id);
            if (t.RevokedAt is not null) return Task.FromResult(false);
            t.RevokedAt = DateTime.UtcNow;
            return Task.FromResult(true);
        }
        public List<UserToken> ResetTokens { get; } = new();
        public Task RevokeAllAsync(int userId, CancellationToken ct = default)
        {
            foreach (var t in _tokens.Where(t => t.UserId == userId)) t.RevokedAt ??= DateTime.UtcNow;
            return Task.CompletedTask;
        }
        public Task AddTokenAsync(UserToken token, CancellationToken ct = default)
        {
            token.Id = ResetTokens.Count + 1;
            token.UserId = token.User.Id;
            ResetTokens.Add(token);
            return Task.CompletedTask;
        }
        public Task InvalidateTokensAsync(int userId, UserTokenPurpose purpose, CancellationToken ct = default)
        {
            foreach (var t in ResetTokens.Where(t => t.UserId == userId && t.Purpose == purpose)) t.UsedAt ??= DateTime.UtcNow;
            return Task.CompletedTask;
        }
        public Task<UserToken?> GetValidTokenAsync(string tokenHash, UserTokenPurpose purpose, DateTime now, CancellationToken ct = default) =>
            Task.FromResult(ResetTokens.FirstOrDefault(t => t.TokenHash == tokenHash && t.Purpose == purpose && t.UsedAt == null && t.ExpiresAt > now));
        public Task<bool> TryUseTokenAsync(int tokenId, CancellationToken ct = default)
        {
            var t = ResetTokens.Single(x => x.Id == tokenId);
            if (t.UsedAt is not null) return Task.FromResult(false);
            t.UsedAt = DateTime.UtcNow;
            return Task.FromResult(true);
        }
        public Task<int> ClaimGuestOrdersAsync(int userId, string email, CancellationToken ct = default)
        {
            var orders = store.Orders.Where(o => o.UserId == null && o.CustomerEmail == email).ToList();
            orders.ForEach(o => o.UserId = userId);
            return Task.FromResult(orders.Count);
        }
        public Task RevokeFamilyAsync(Guid familyId, CancellationToken ct = default)
        {
            foreach (var t in _tokens.Where(t => t.FamilyId == familyId)) t.RevokedAt ??= DateTime.UtcNow;
            return Task.CompletedTask;
        }
    }
}
