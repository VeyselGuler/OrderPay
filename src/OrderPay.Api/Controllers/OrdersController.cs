using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderPay.Core.Dtos;
using OrderPay.Core.Services;

namespace OrderPay.Api.Controllers;

[ApiController]
[Route("api/orders")]
public class OrdersController : ControllerBase
{
    private readonly OrderService _orders;
    private readonly PaymentService _payments;

    public OrdersController(OrderService orders, PaymentService payments)
    {
        _orders = orders;
        _payments = payments;
    }

    /// <summary>Sipariş oluşturur. Fiyatlar istemciden değil veritabanından alınır.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<OrderDto>> Create(CreateOrderRequest request, CancellationToken ct)
    {
        var order = await _orders.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = order.Id }, order);
    }

    [HttpGet("{id:int}")]
    public Task<OrderDto> GetById(int id, CancellationToken ct) => _orders.GetByIdAsync(id, ct);

    /// <summary>Siparişleri sayfalı listeler (sadece Admin).</summary>
    [HttpGet]
    [Authorize(Roles = "Admin")]
    public Task<List<OrderDto>> GetPaged([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        _orders.GetPagedAsync(page, pageSize, ct);

    /// <summary>
    /// Siparişi öder. "Idempotency-Key" başlığı zorunludur; aynı anahtarla tekrar gelen istek
    /// (ör. ağ kopması sonrası yeniden deneme) ikinci kez para çekmez, ilk sonucu döner.
    /// </summary>
    [HttpPost("{id:int}/payments")]
    [ProducesResponseType(typeof(PaymentResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(PaymentResultDto), StatusCodes.Status402PaymentRequired)]
    public async Task<ActionResult<PaymentResultDto>> Pay(
        int id,
        PayOrderRequest request,
        [FromHeader(Name = "Idempotency-Key")] string idempotencyKey,
        CancellationToken ct)
    {
        var result = await _payments.PayAsync(id, request, idempotencyKey, ct);
        return result.IsSuccess ? Ok(result) : StatusCode(StatusCodes.Status402PaymentRequired, result);
    }
}
