using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using OrderPay.Core.Dtos;
using OrderPay.Core.Services;

namespace OrderPay.Api.Controllers;

[ApiController]
[Route("api/payments")]
public class PaymentsController : ControllerBase
{
    private readonly HostedPaymentService _hosted;
    public PaymentsController(HostedPaymentService hosted) => _hosted = hosted;

    /// <summary>Mağaza kart formunu mu gösterecek, müşteriyi ödeme sayfasına mı yönlendirecek?</summary>
    [HttpGet("options")]
    public PaymentOptionsDto Options() => new(_hosted.IsAvailable);

    /// <summary>
    /// Müşteri ödeme sayfasından döndüğünde çağrılır. Giriş istemez: token tahmin edilemez ve sonuç zaten iyzico'ya
    /// sorulur, yani token'ı bilen biri de ödenmemiş siparişi ödenmiş yapamaz.
    /// </summary>
    [HttpPost("finish")]
    public Task<HostedPaymentDto> Finish(FinishPaymentRequest request, CancellationToken ct) =>
        _hosted.FinishAsync(request.Token, ct);

    /// <summary>
    /// iyzico bildirimi (webhook). İçindeki "SUCCESS" bilgisine güvenilmez, sadece token'ı alınıp sonuç iyzico'ya sorulur;
    /// sahte bildirim bu yüzden işe yaramaz. 2xx dönmezsek iyzico tekrar gönderir.
    /// </summary>
    [HttpPost("iyzico/webhook")]
    public async Task<IActionResult> Webhook([FromBody] JsonElement body, CancellationToken ct)
    {
        if (body.ValueKind != JsonValueKind.Object
            || !body.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.String)
            return Ok(); // Bizi ilgilendirmeyen bildirim türü; tekrar gönderilmesin.

        await _hosted.FinishAsync(token.GetString()!, ct);
        return Ok();
    }
}
