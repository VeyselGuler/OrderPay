using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OrderPay.Api.Auth;
using OrderPay.Core.Dtos;
using OrderPay.Core.Services;

namespace OrderPay.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AuthService _auth;
    public AuthController(AuthService auth) => _auth = auth;

    /// <summary>Müşteri hesabı açar ve oturum başlatır.</summary>
    [HttpPost("register")]
    [EnableRateLimiting(RateLimits.Sensitive)]
    public Task<AuthResponse> Register(RegisterRequest request, CancellationToken ct) => _auth.RegisterAsync(request, ct);

    /// <summary>Müşteri ve admin girişi. 5 hatalı denemede hesap 15 dakika kilitlenir.</summary>
    [HttpPost("login")]
    [EnableRateLimiting(RateLimits.Sensitive)]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct) =>
        await _auth.LoginAsync(request, ct) is { } session ? session : Unauthorized();

    /// <summary>Refresh token ile yeni token çifti verir. Her refresh token bir kez kullanılır.</summary>
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request, CancellationToken ct) =>
        await _auth.RefreshAsync(request.RefreshToken, ct) is { } session ? session : Unauthorized();

    /// <summary>Şifre sıfırlama bağlantısını e-postayla gönderir. E-posta kayıtlı olmasa da 204 döner.</summary>
    [HttpPost("forgot-password")]
    [EnableRateLimiting(RateLimits.Sensitive)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct)
    {
        await _auth.RequestPasswordResetAsync(request.Email, ct);
        return NoContent();
    }

    /// <summary>E-postadaki bağlantıyla yeni şifre belirler. Tüm oturumlar kapanır.</summary>
    [HttpPost("reset-password")]
    [EnableRateLimiting(RateLimits.Sensitive)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        await _auth.ResetPasswordAsync(request, ct);
        return NoContent();
    }

    /// <summary>Oturumu sunucuda da kapatır: refresh token artık kullanılamaz.</summary>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        await _auth.LogoutAsync(request.RefreshToken, ct);
        return NoContent();
    }
}
