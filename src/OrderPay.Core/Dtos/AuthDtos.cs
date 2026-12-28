namespace OrderPay.Core.Dtos;

public record RegisterRequest(string FullName, string Email, string Password);

public record LoginRequest(string Email, string Password);

public record RefreshRequest(string RefreshToken);

public record ForgotPasswordRequest(string Email);

public record ResetPasswordRequest(string Token, string NewPassword);

public record UserDto(int Id, string FullName, string Email, string Role, bool EmailVerified);

public record VerifyEmailRequest(string Token);

/// <summary>LinkedOrders: doğrulamayla hesaba bağlanan eski misafir siparişi sayısı.</summary>
public record VerifyEmailResponse(int LinkedOrders);

public record AuthResponse(
    string AccessToken, DateTime ExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt, UserDto User);
