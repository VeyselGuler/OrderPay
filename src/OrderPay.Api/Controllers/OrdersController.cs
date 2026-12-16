using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OrderPay.Api.Auth;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Services;

namespace OrderPay.Api.Controllers;

[ApiController]
[Route("api/orders")]
public class OrdersController : ControllerBase
{
    private readonly OrderService _orders;
    private readonly PaymentService _payments;
    private readonly OrderProcessService _process;
    private readonly HostedPaymentService _hosted;

    public OrdersController(OrderService orders, PaymentService payments, OrderProcessService process,
        HostedPaymentService hosted)
    {
        _hosted = hosted;
        _process = process;
        _orders = orders;
        _payments = payments;
    }

    /// <summary>
    /// Sipariş oluşturur. Fiyatlar istemciden değil veritabanından alınır. Giriş yapılmışsa sipariş üyeye bağlanır.
    /// Cevaptaki "accessKey" misafirin siparişe erişim anahtarıdır, "X-Order-Key" başlığıyla gönderilir.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<OrderDto>> Create(CreateOrderRequest request, CancellationToken ct)
    {
        var order = await _orders.CreateAsync(request, UserId, ct);
        return CreatedAtAction(nameof(GetById), new { id = order.Id }, order);
    }

    /// <summary>Sipariş detayı: sahibi, admin veya "X-Order-Key" başlığıyla misafir. Diğer herkese 404.</summary>
    [HttpGet("{id:int}")]
    public Task<OrderDto> GetById(
        int id, [FromHeader(Name = "X-Order-Key")] string? orderKey, CancellationToken ct) =>
        _orders.GetByIdAsync(id, Access(orderKey), ct);

    /// <summary>Giriş yapan üyenin kendi siparişleri.</summary>
    [HttpGet("mine")]
    [Authorize]
    public Task<List<OrderDto>> GetMine([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        _orders.GetMineAsync(UserId!.Value, page, pageSize, ct);

    /// <summary>Müşteri iptali: ödenmemiş ya da henüz hazırlanmaya başlamamış sipariş. Ödendiyse para iade edilir.</summary>
    [HttpPost("{id:int}/cancel")]
    public Task<OrderDto> Cancel(
        int id, ReasonRequest request, [FromHeader(Name = "X-Order-Key")] string? orderKey, CancellationToken ct) =>
        _process.CancelAsync(id, Access(orderKey), request.Reason, ct);

    /// <summary>Teslimden sonraki 14 gün içinde iade isteği açar. Para, mağaza onaylayınca iade edilir.</summary>
    [HttpPost("{id:int}/return")]
    public Task<OrderDto> RequestReturn(
        int id, ReasonRequest request, [FromHeader(Name = "X-Order-Key")] string? orderKey, CancellationToken ct) =>
        _process.RequestReturnAsync(id, Access(orderKey), request.Reason, ct);

    /// <summary>Siparişleri sayfalı listeler (sadece Admin). İsteğe bağlı: status, refundPending.</summary>
    [HttpGet]
    [Authorize(Roles = Roles.Admin)]
    public Task<List<OrderDto>> GetPaged([FromQuery] OrderListQuery query, CancellationToken ct) =>
        _orders.GetPagedAsync(query, ct);

    /// <summary>
    /// iyzico'nun ödeme sayfasını açar ve adresini döner; müşteri oraya yönlendirilir. Açık bir sayfa varsa aynısı döner.
    /// </summary>
    [HttpPost("{id:int}/payment-page")]
    [EnableRateLimiting(RateLimits.Sensitive)]
    public Task<PaymentPageDto> OpenPaymentPage(
        int id, [FromHeader(Name = "X-Order-Key")] string? orderKey, CancellationToken ct) =>
        _hosted.StartAsync(id, Access(orderKey), ct);

    /// <summary>
    /// Siparişi kart bilgisiyle öder (sadece sahte sağlayıcı açıkken). "Idempotency-Key" başlığı zorunludur; aynı anahtarla tekrar gelen istek
    /// (ör. ağ kopması sonrası yeniden deneme) ikinci kez para çekmez, ilk sonucu döner.
    /// </summary>
    [HttpPost("{id:int}/payments")]
    [EnableRateLimiting(RateLimits.Sensitive)]
    [ProducesResponseType(typeof(PaymentResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(PaymentResultDto), StatusCodes.Status402PaymentRequired)]
    public async Task<ActionResult<PaymentResultDto>> Pay(
        int id,
        PayOrderRequest request,
        [FromHeader(Name = "Idempotency-Key")] string idempotencyKey,
        [FromHeader(Name = "X-Order-Key")] string? orderKey,
        CancellationToken ct)
    {
        await _orders.GetByIdAsync(id, Access(orderKey), ct); // Yetkisi yoksa 404 fırlatır.
        var result = await _payments.PayAsync(id, request, idempotencyKey, ct);
        return result.IsSuccess ? Ok(result) : StatusCode(StatusCodes.Status402PaymentRequired, result);
    }

    private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private OrderAccess Access(string? orderKey) => new(UserId, User.IsInRole(Roles.Admin), orderKey);
}
