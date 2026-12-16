using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Services;

namespace OrderPay.Api.Controllers;

[ApiController]
[Route("api/admin/dashboard")]
[Authorize(Roles = Roles.Admin)]
public class AdminDashboardController : ControllerBase
{
    private readonly DashboardService _dashboard;
    public AdminDashboardController(DashboardService dashboard) => _dashboard = dashboard;

    /// <summary>Son N günün cirosu, en çok satanlar, azalan stok ve bekleyen işler (days: 1-365).</summary>
    [HttpGet]
    public Task<DashboardDto> Get(int days = 30, CancellationToken ct = default) => _dashboard.GetAsync(days, ct);
}
