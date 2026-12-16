using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Infrastructure.Payments;

/// <summary>
/// iyzico Ödeme Formu (Checkout Form): kart ve 3D Secure iyzico'nun sayfasında.
/// Resmi SDK yerine HttpClient ile yazıldı; böylece istek ve cevap imzaları (HMAC-SHA256) görünür.
/// Anahtarlar: https://sandbox-merchant.iyzipay.com → Ayarlar → Firma Ayarları.
/// </summary>
public class IyzicoPaymentProvider : IHostedPaymentProvider
{
    private const string StartPath = "/payment/iyzipos/checkoutform/initialize/auth/ecom";
    private const string ResultPath = "/payment/iyzipos/checkoutform/auth/ecom/detail";
    private const string CancelPath = "/payment/cancel";
    private const string RefundPath = "/v2/payment/refund";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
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

    public async Task<HostedPaymentPage> StartAsync(Order order, string reference, CancellationToken ct = default)
    {
        var address = order.ShippingAddress ?? throw new ArgumentException("Adressiz sipariş ödenemez.", nameof(order));
        var price = order.TotalAmount.ToString("0.00", CultureInfo.InvariantCulture);
        var (name, surname) = SplitName(address.FullName);
        var delivery = new
        {
            contactName = address.FullName,
            city = address.City,
            country = "Turkey",
            address = $"{address.AddressLine}, {address.District}"
        };

        var response = await PostAsync(StartPath, new
        {
            locale = "tr",
            conversationId = reference,
            price,
            paidPrice = price,
            currency = "TRY",
            basketId = order.OrderNumber,
            paymentGroup = "PRODUCT",
            callbackUrl = _options.CallbackUrl,
            enabledInstallments = new[] { 1 }, // Taksitte vade farkı eklenir, tutar siparişten farklı olurdu
            buyer = new
            {
                id = order.UserId?.ToString(CultureInfo.InvariantCulture) ?? order.OrderNumber,
                name,
                surname,
                // iyzico alanı zorunlu tutuyor. Müşteriden T.C. kimlik no toplamıyoruz; herkese bu değer gönderilir.
                identityNumber = "11111111111",
                email = order.CustomerEmail,
                gsmNumber = "+9" + address.Phone,
                registrationAddress = delivery.address,
                city = address.City,
                country = "Turkey"
            },
            shippingAddress = delivery,
            billingAddress = delivery,
            // Kalem fiyatlarının toplamı tutara eşit olmalı; indirimi kalemlere dağıtmamak için sipariş tek kalem gider.
            basketItems = new[]
            {
                new { id = order.OrderNumber, name = "Sipariş " + order.OrderNumber, category1 = "Genel", itemType = "PHYSICAL", price }
            }
        }, ct);

        if (response.Status != "success" || response.Token is null || response.PaymentPageUrl is null)
        {
            _logger.LogError("iyzico ödeme sayfası açılamadı. Sipariş: {Order}, Kod: {Code}, Hata: {Error}",
                order.OrderNumber, response.ErrorCode, response.ErrorMessage);
            throw new PaymentProviderException("Ödeme sayfası açılamadı, lütfen biraz sonra tekrar dene.");
        }
        EnsureSigned(response.Signature, response.ConversationId, response.Token);

        return new HostedPaymentPage(
            response.Token, response.PaymentPageUrl, DateTime.UtcNow.AddSeconds(response.TokenExpireTime ?? 1800));
    }

    public async Task<HostedPaymentResult> GetResultAsync(
        string token, string orderNumber, string reference, decimal amount, CancellationToken ct = default)
    {
        var r = await PostAsync(ResultPath, new { locale = "tr", conversationId = reference, token }, ct);

        if (r.PaymentStatus == "FAILURE")
            return new HostedPaymentResult(HostedPaymentState.Failed, ErrorMessage: r.ErrorMessage ?? "Ödeme reddedildi.");
        // Anahtar hatası ya da iyzico arızası "müşteri ödemedi" demek değildir; ödeme kapatılmasın, sonra yine sorulsun.
        if (r.Status != "success" && (r.ErrorCode is "1" or "2" || r.ErrorCode?.StartsWith("100") == true))
            throw new PaymentProviderException($"iyzico sorguyu kabul etmedi ({r.ErrorCode}: {r.ErrorMessage}).");
        if (r.Status != "success" || r.PaymentStatus != "SUCCESS")
        {
            _logger.LogInformation("iyzico ödemesi tamamlanmamış. Sipariş: {Order}, Durum: {Status}, Kod: {Code}, Hata: {Error}",
                orderNumber, r.PaymentStatus, r.ErrorCode, r.ErrorMessage);
            return new HostedPaymentResult(HostedPaymentState.NotCompleted);
        }

        EnsureSigned(r.Signature, r.PaymentStatus, r.PaymentId, r.Currency, r.BasketId, r.ConversationId,
            Trim(r.PaidPrice), Trim(r.Price), r.Token);

        // İmza cevabın iyzico'dan geldiğini kanıtlar; bu kontrol de cevabın BU siparişe ait olduğunu.
        if (r.Token != token || r.BasketId != orderNumber || r.ConversationId != reference
            || r.Currency != "TRY" || r.PaidPrice != amount || string.IsNullOrEmpty(r.PaymentId))
        {
            _logger.LogCritical("iyzico cevabı siparişle uyuşmuyor. Sipariş: {Order}, Beklenen: {Amount}, Gelen: {Paid} {Currency}, Sepet: {Basket}",
                orderNumber, amount, r.PaidPrice, r.Currency, r.BasketId);
            throw new PaymentProviderException("Ödeme bilgisi siparişle uyuşmuyor, mağaza kontrol edecek.");
        }

        return r.FraudStatus switch
        {
            1 => new HostedPaymentResult(HostedPaymentState.Paid, r.PaymentId),
            -1 => new HostedPaymentResult(HostedPaymentState.Failed, ErrorMessage: "Ödeme güvenlik kontrolünden geçmedi."),
            _ => new HostedPaymentResult(HostedPaymentState.InReview)
        };
    }

    /// <summary>
    /// Aynı gün içinde iptal edilir (ekstreye hiç yansımaz); gün geçtiyse banka iptali kabul etmez, iade yapılır.
    /// </summary>
    public async Task<bool> RefundAsync(string providerPaymentId, decimal amount, CancellationToken ct = default)
    {
        try
        {
            var cancel = await PostAsync(CancelPath,
                new { locale = "tr", conversationId = providerPaymentId, paymentId = providerPaymentId }, ct);
            if (cancel.Status == "success")
                return true;

            var refund = await PostAsync(RefundPath, new
            {
                locale = "tr",
                conversationId = providerPaymentId,
                paymentId = providerPaymentId,
                price = amount.ToString("0.00", CultureInfo.InvariantCulture),
                currency = "TRY"
            }, ct);
            if (refund.Status != "success")
                _logger.LogError("iyzico iadesi başarısız. Ödeme: {Id}, İptal: {CancelError}, İade: {RefundError}",
                    providerPaymentId, cancel.ErrorMessage, refund.ErrorMessage);
            return refund.Status == "success";
        }
        catch (PaymentProviderException ex)
        {
            _logger.LogError(ex, "iyzico iade isteği atılamadı. Ödeme: {Id}", providerPaymentId);
            return false;
        }
    }

    private async Task<IyzicoResponse> PostAsync(string path, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, Json);
        using var message = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        var randomKey = Guid.NewGuid().ToString("N");
        message.Headers.TryAddWithoutValidation("Authorization", BuildAuthorization(path, json, randomKey));
        message.Headers.TryAddWithoutValidation("x-iyzi-rnd", randomKey);

        try
        {
            using var response = await _http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<IyzicoResponse>(body, Json) ?? throw new JsonException("Boş cevap.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new PaymentProviderException("Ödeme sağlayıcısına şu an ulaşılamıyor.", ex);
        }
    }

    /// <summary>IYZWSv2: HMAC-SHA256(secretKey, randomKey + yol + gövde) → hex; ardından Base64 başlık.</summary>
    private string BuildAuthorization(string path, string body, string randomKey)
    {
        var raw = $"apiKey:{_options.ApiKey}&randomKey:{randomKey}&signature:{Hmac(randomKey + path + body)}";
        return "IYZWSv2 " + Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
    }

    /// <summary>iyzico cevabını da aynı gizli anahtarla imzalar: alanlar dokümandaki sırayla ":" ile birleştirilir.</summary>
    private void EnsureSigned(string? signature, params string?[] fields)
    {
        var expected = Hmac(string.Join(':', fields));
        if (signature is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature)))
        {
            _logger.LogCritical("iyzico cevabının imzası geçersiz.");
            throw new PaymentProviderException("Ödeme sağlayıcısının cevabı doğrulanamadı.");
        }
    }

    private string Hmac(string data) => Convert.ToHexString(
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(_options.SecretKey), Encoding.UTF8.GetBytes(data))).ToLowerInvariant();

    /// <summary>İmzada fiyatlar sondaki sıfırlar atılarak kullanılır: 10.50 → 10.5, 50.00 → 50.</summary>
    private static string? Trim(decimal? value) => value?.ToString("0.########", CultureInfo.InvariantCulture);

    private static (string Name, string Surname) SplitName(string fullName)
    {
        var i = fullName.LastIndexOf(' ');
        return i < 0 ? (fullName, fullName) : (fullName[..i], fullName[(i + 1)..]); // soyad zorunlu alan
    }

    private sealed class IyzicoResponse
    {
        public string? Status { get; set; }
        public string? ErrorCode { get; set; }
        public string? ErrorMessage { get; set; }
        public string? ConversationId { get; set; }
        public string? Signature { get; set; }
        public string? Token { get; set; }
        public int? TokenExpireTime { get; set; }
        public string? PaymentPageUrl { get; set; }
        public string? PaymentStatus { get; set; }
        public string? PaymentId { get; set; }
        public int? FraudStatus { get; set; }
        public string? BasketId { get; set; }
        public string? Currency { get; set; }
        public decimal? Price { get; set; }
        public decimal? PaidPrice { get; set; }
    }
}
