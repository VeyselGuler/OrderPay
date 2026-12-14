using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Services;

namespace OrderPay.Api.Controllers;

[ApiController]
public class CouponsController : ControllerBase
{
    private readonly CouponService _coupons;
    public CouponsController(CouponService coupons) => _coupons = coupons;

    /// <summary>Sepet için indirim önizlemesi. Geçersizse nedeniyle birlikte 400. Kesin indirim siparişte hesaplanır.</summary>
    [HttpGet("api/coupons/{code}")]
    public Task<CouponQuoteDto> Quote(string code, [FromQuery] decimal subtotal, CancellationToken ct) =>
        _coupons.QuoteAsync(code, subtotal, ct);

    [HttpGet("api/admin/coupons")]
    [Authorize(Roles = Roles.Admin)]
    public Task<List<AdminCouponDto>> GetAll(CancellationToken ct) => _coupons.GetAllAsync(ct);

    [HttpPost("api/admin/coupons")]
    [Authorize(Roles = Roles.Admin)]
    public Task<AdminCouponDto> Create(CreateCouponRequest request, CancellationToken ct) => _coupons.CreateAsync(request, ct);

    /// <summary>Kuponu açar veya kapatır. Önceden verilmiş siparişlerin indirimi değişmez.</summary>
    [HttpPut("api/admin/coupons/{id:int}/active")]
    [Authorize(Roles = Roles.Admin)]
    public Task<AdminCouponDto> SetActive(int id, SetCouponActiveRequest request, CancellationToken ct) =>
        _coupons.SetActiveAsync(id, request.IsActive, ct);

    /// <summary>Satış ortaklarının bekleyen ve kesinleşen komisyonları.</summary>
    [HttpGet("api/admin/commissions")]
    [Authorize(Roles = Roles.Admin)]
    public Task<List<PartnerCommissionDto>> Commissions(CancellationToken ct) => _coupons.GetCommissionsAsync(ct);
}
