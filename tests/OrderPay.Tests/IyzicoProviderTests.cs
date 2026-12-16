using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;
using OrderPay.Infrastructure.Payments;
using Xunit;

namespace OrderPay.Tests;

/// <summary>iyzico cevabına ne zaman güvenip ne zaman güvenmediğimiz. Ağ yok; cevaplar elle veriliyor.</summary>
public class IyzicoProviderTests
{
    private const string Secret = "test-secret";
    private readonly StubHandler _handler = new();
    private readonly IyzicoPaymentProvider _provider;

    public IyzicoProviderTests()
    {
        var options = Options.Create(new PaymentOptions
        {
            Iyzico = new IyzicoOptions { ApiKey = "test-key", SecretKey = Secret, BaseUrl = "https://iyzico.test", CallbackUrl = "https://magaza.test/odeme/donus" }
        });
        _provider = new IyzicoPaymentProvider(new HttpClient(_handler), options, NullLogger<IyzicoPaymentProvider>.Instance);
    }

    private static string Sign(string data) => Convert.ToHexString(
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes(data))).ToLowerInvariant();

    private static string Paid(string paidPrice = "150.50", string basket = "ORD-1", int fraud = 1, string? signature = null)
    {
        var trimmed = paidPrice.TrimEnd('0').TrimEnd('.');
        signature ??= Sign($"SUCCESS:99:TRY:{basket}:ref:{trimmed}:{trimmed}:tok");
        return $$"""{"status":"success","paymentStatus":"SUCCESS","paymentId":"99","currency":"TRY","basketId":"{{basket}}","conversationId":"ref","price":{{paidPrice}},"paidPrice":{{paidPrice}},"token":"tok","fraudStatus":{{fraud}},"signature":"{{signature}}"}""";
    }

    private Task<HostedPaymentResult> Result() => _provider.GetResultAsync("tok", "ORD-1", "ref", 150.5m);

    [Fact]
    public async Task Signed_and_matching_answer_is_paid()
    {
        _handler.Answers.Enqueue(Paid());

        var result = await Result();

        Assert.Equal(HostedPaymentState.Paid, result.State);
        Assert.Equal("99", result.ProviderPaymentId);
    }

    [Fact]
    public async Task Forged_signature_is_rejected()
    {
        _handler.Answers.Enqueue(Paid(signature: "sahte"));
        await Assert.ThrowsAsync<PaymentProviderException>(Result);
    }

    [Theory]
    [InlineData("1.00", "ORD-1")]    // eksik tutar
    [InlineData("150.50", "ORD-2")]  // başka siparişin ödemesi
    public async Task Correctly_signed_answer_for_something_else_is_rejected(string paidPrice, string basket)
    {
        _handler.Answers.Enqueue(Paid(paidPrice, basket));
        await Assert.ThrowsAsync<PaymentProviderException>(Result);
    }

    [Theory]
    [InlineData(0, HostedPaymentState.InReview)]
    [InlineData(-1, HostedPaymentState.Failed)]
    public async Task Fraud_status_decides_whether_money_can_be_trusted(int fraud, HostedPaymentState expected)
    {
        _handler.Answers.Enqueue(Paid(fraud: fraud));
        Assert.Equal(expected, (await Result()).State);
    }

    [Fact]
    public async Task Wrong_api_key_is_not_mistaken_for_an_unpaid_order()
    {
        _handler.Answers.Enqueue("""{"status":"failure","errorCode":"1001","errorMessage":"api bilgileri bulunamadı"}""");
        await Assert.ThrowsAsync<PaymentProviderException>(Result);
    }

    [Fact]
    public async Task Refund_is_used_when_same_day_cancel_is_refused()
    {
        _handler.Answers.Enqueue("""{"status":"failure","errorMessage":"gün geçti"}""");
        _handler.Answers.Enqueue("""{"status":"success"}""");

        Assert.True(await _provider.RefundAsync("99", 150.5m));
        Assert.Equal(new[] { "/payment/cancel", "/v2/payment/refund" }, _handler.Paths);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public Queue<string> Answers { get; } = new();
        public List<string> Paths { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answers.Dequeue()) });
        }
    }
}
