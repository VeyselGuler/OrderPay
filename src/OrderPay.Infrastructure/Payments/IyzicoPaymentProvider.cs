using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrderPay.Core.Interfaces;

namespace OrderPay.Infrastructure.Payments;

/// <summary>
/// iyzico entegrasyonu (3D Secure'suz doğrudan ödeme, sandbox).
/// Resmi SDK yerine HttpClient ile yazıldı; böylece imzalama (IYZWSv2 / HMAC-SHA256) mantığı görünür.
/// Anahtarlar: https://sandbox-merchant.iyzipay.com → Ayarlar → Firma Ayarları.
/// </summary>
public class IyzicoPaymentProvider : IPaymentProvider
{
    private const string PaymentPath = "/payment/auth";
    private const string CancelPath = "/payment/cancel";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;
    private readonly IyzicoOptions _options;
    private readonly ILogger<IyzicoPaymentProvider> _logger;

    public IyzicoPaymentProvider(HttpClient http, IOptions<PaymentOptions> options, ILogger<IyzicoPaymentProvider> logger)
    {
        _http = http;
        _options = options.Value.Iyzico;
        _logger = logger;
        _http.BaseAddress ??= new Uri(_options.BaseUrl);
    }

    public string Name => "Iyzico";

    public async Task<ChargeResult> ChargeAsync(ChargeRequest request, CancellationToken ct = default)
    {
        var price = Format(request.Amount);
        var body = new
        {
            locale = "tr",
            conversationId = request.OrderNumber,
            price,
            paidPrice = price,
            currency = "TRY",
            installment = 1,
            basketId = request.OrderNumber,
            paymentChannel = "WEB",
            paymentGroup = "PRODUCT",
            paymentCard = new
            {
                cardHolderName = request.Card.HolderName,
                cardNumber = request.Card.Number,
                expireMonth = request.Card.ExpireMonth,
                expireYear = request.Card.ExpireYear,
                cvc = request.Card.Cvc,
                registerCard = 0
            },
            // Sandbox için demo alıcı bilgileri. Gerçek projede müşteri profilinden doldurulur.
            buyer = new
            {
                id = request.CustomerEmail,
                name = "Demo",
                surname = "Musteri",
                email = request.CustomerEmail,
                identityNumber = "11111111111",
                registrationAddress = "Kartal, Istanbul",
                ip = "85.34.78.112",
                city = "Istanbul",
                country = "Turkey"
            },
            shippingAddress = new { contactName = "Demo Musteri", city = "Istanbul", country = "Turkey", address = "Kartal, Istanbul" },
            billingAddress = new { contactName = "Demo Musteri", city = "Istanbul", country = "Turkey", address = "Kartal, Istanbul" },
            basketItems = new[]
            {
                new { id = request.OrderNumber, name = "Siparis " + request.OrderNumber, category1 = "Genel", itemType = "PHYSICAL", price }
            }
        };

        try
        {
            var result = await PostAsync<IyzicoResponse>(PaymentPath, body, ct);
            return result.Status == "success"
                ? new ChargeResult(true, result.PaymentId, null)
                : new ChargeResult(false, null, result.ErrorMessage ?? "Ödeme reddedildi.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogError(ex, "iyzico ödeme isteği başarısız. Sipariş: {OrderNumber}", request.OrderNumber);
            return new ChargeResult(false, null, "Ödeme servisine ulaşılamadı, lütfen tekrar deneyin.");
        }
    }

    /// <summary>Aynı gün içindeki ödemeyi tamamen iptal eder (tutarın tamamı iade edilir).</summary>
    public async Task<bool> RefundAsync(string providerPaymentId, decimal amount, CancellationToken ct = default)
    {
        try
        {
            var result = await PostAsync<IyzicoResponse>(CancelPath,
                new { locale = "tr", conversationId = providerPaymentId, paymentId = providerPaymentId, ip = "85.34.78.112" }, ct);
            if (result.Status != "success")
                _logger.LogError("iyzico iptal başarısız. PaymentId: {Id}, Hata: {Err}", providerPaymentId, result.ErrorMessage);
            return result.Status == "success";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "iyzico iptal isteği atılamadı. PaymentId: {Id}", providerPaymentId);
            return false;
        }
    }

    private async Task<T> PostAsync<T>(string path, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, Json);
        using var msg = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

        var randomKey = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{Random.Shared.Next(100000, 999999)}";
        msg.Headers.TryAddWithoutValidation("Authorization", BuildAuthorization(path, json, randomKey));
        msg.Headers.TryAddWithoutValidation("x-iyzi-rnd", randomKey);

        using var response = await _http.SendAsync(msg, ct);
        var result = await response.Content.ReadFromJsonAsync<T>(Json, ct);
        return result ?? throw new JsonException("iyzico boş yanıt döndü.");
    }

    /// <summary>IYZWSv2: HMAC-SHA256(secretKey, randomKey + uriPath + body) → hex; ardından Base64 başlık.</summary>
    private string BuildAuthorization(string path, string body, string randomKey)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_options.SecretKey));
        var signature = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(randomKey + path + body))).ToLowerInvariant();
        var raw = $"apiKey:{_options.ApiKey}&randomKey:{randomKey}&signature:{signature}";
        return "IYZWSv2 " + Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
    }

    private static string Format(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private sealed class IyzicoResponse
    {
        public string? Status { get; set; }
        public string? PaymentId { get; set; }
        public string? ErrorCode { get; set; }
        public string? ErrorMessage { get; set; }
    }
}
