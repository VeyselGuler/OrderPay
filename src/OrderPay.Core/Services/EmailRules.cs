using System.Net.Mail;
using OrderPay.Core.Exceptions;

namespace OrderPay.Core.Services;

/// <summary>Sipariş ve üyelik aynı e-posta kuralını kullanır.</summary>
internal static class EmailRules
{
    private const int MaxLength = 256; // veritabanı kolonuyla aynı

    public static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    public static string NormalizeAndValidate(string? email)
    {
        var value = Normalize(email);
        // TryCreate "Ali <ali@x.com>" yazımını da kabul eder; biz sadece düz adres istiyoruz.
        if (value.Length > MaxLength || !MailAddress.TryCreate(value, out var parsed) || parsed.Address != value)
            throw new BusinessRuleException("Geçerli bir e-posta adresi girin.");
        return value;
    }
}
