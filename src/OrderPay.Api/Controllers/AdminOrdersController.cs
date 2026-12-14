using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Services;

namespace OrderPay.Api.Controllers;

/// <summary>
/// Siparişin mağaza tarafındaki adımları. Genel bir "durumu değiştir" ucu yok: her adımın kendi kuralı ve verisi var
/// (kargoda takip no, iadede karar). Sırası gelmeyen adım 400, aynı anda değişen sipariş 409 döner.
/// </summary>
[ApiController]
[Route("api/admin/orders/{id:int}")]
[Authorize(Roles = Roles.Admin)]
public class AdminOrdersController : ControllerBase
{
    private readonly OrderProcessService _process;
    public AdminOrdersController(OrderProcessService process) => _process = process;

    /// <summary>Ödenen siparişi hazırlamaya başlar. Bundan sonra müşteri kendisi iptal edemez.</summary>
    [HttpPost("prepare")]
    public Task<OrderDto> Prepare(int id, CancellationToken ct) => _process.PrepareAsync(id, ct);

    /// <summary>Kargoya verir.</summary>
    [HttpPost("ship")]
    public Task<OrderDto> Ship(int id, ShipOrderRequest request, CancellationToken ct) => _process.ShipAsync(id, request, ct);

    /// <summary>Teslim edildi olarak işaretler; 14 günlük iade süresi başlar.</summary>
    [HttpPost("deliver")]
    public Task<OrderDto> Deliver(int id, CancellationToken ct) => _process.DeliverAsync(id, ct);

    /// <summary>İade isteğini onaylar (para iade edilir) veya gerekçesiyle reddeder.</summary>
    [HttpPost("return-decision")]
    public Task<OrderDto> DecideReturn(int id, ReturnDecisionRequest request, CancellationToken ct) =>
        _process.DecideReturnAsync(id, request, ct);

    /// <summary>Sağlayıcı cevap vermediği için bekleyen para iadesini tekrar dener.</summary>
    [HttpPost("retry-refund")]
    public Task<OrderDto> RetryRefund(int id, CancellationToken ct) => _process.RetryRefundAsync(id, ct);
}
