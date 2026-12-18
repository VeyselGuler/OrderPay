using Microsoft.EntityFrameworkCore;
using OrderPay.Core.Dtos;
using OrderPay.Core.Enums;
using OrderPay.Core.Interfaces;
using OrderPay.Infrastructure.Data;

namespace OrderPay.Infrastructure.Repositories;

/// <summary>Özet rakamlar veritabanında hesaplanır (GROUP BY, SUM); siparişler belleğe çekilmez.</summary>
public class DashboardQueries : IDashboardQueries
{
    private readonly AppDbContext _db;
    public DashboardQueries(AppDbContext db) => _db = db;

    public async Task<DashboardData> GetAsync(DateTime fromUtc, int lowStockLimit, int top, CancellationToken ct = default)
    {
        var paid = _db.Orders.AsNoTracking().Where(o => o.PaidAt != null && o.PaidAt >= fromUtc);
        var kept = paid.Where(o => o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Returned);
        var undone = paid.Where(o => o.Status == OrderStatus.Cancelled || o.Status == OrderStatus.Returned);

        var totals = await kept.GroupBy(_ => 1)
            .Select(g => new { Revenue = g.Sum(o => o.TotalAmount), Count = g.Count() }).FirstOrDefaultAsync(ct);
        var refunded = await undone.GroupBy(_ => 1)
            .Select(g => new { Amount = g.Sum(o => o.TotalAmount), Count = g.Count() }).FirstOrDefaultAsync(ct);

        var daily = await kept
            .GroupBy(o => o.PaidAt!.Value.AddHours(3).Date)
            .Select(g => new { Day = g.Key, Revenue = g.Sum(o => o.TotalAmount), Count = g.Count() })
            .ToListAsync(ct);

        var topProducts = await _db.OrderItems.AsNoTracking()
            .Where(i => kept.Any(o => o.Id == i.OrderId))
            .GroupBy(i => i.ProductId)
            .Select(g => new
            {
                ProductId = g.Key,
                Name = g.Max(i => i.ProductName),
                Quantity = g.Sum(i => i.Quantity),
                Sales = g.Sum(i => i.UnitPrice * i.Quantity)
            })
            .OrderByDescending(x => x.Quantity).ThenByDescending(x => x.Sales)
            .Take(top)
            .ToListAsync(ct);

        var lowStock = await _db.Products.AsNoTracking()
            .Where(p => p.IsActive && p.Stock <= lowStockLimit)
            .OrderBy(p => p.Stock).ThenBy(p => p.Name)
            .Select(p => new LowStockDto(p.Id, p.Name, p.Stock))
            .ToListAsync(ct);

        // İş listesi dönemden bağımsız: bugün ne yapılması gerekiyor?
        var toPrepare = await _db.Orders.CountAsync(o => o.Status == OrderStatus.Paid, ct);
        var returns = await _db.Orders.CountAsync(o => o.Status == OrderStatus.ReturnRequested, ct);
        var refundPending = await _db.Orders.CountAsync(o => o.Payments.Any(p => p.Status == PaymentStatus.RefundPending), ct);
        var unsent = await _db.OutboxEmails.CountAsync(e => e.SentAt == null && e.NextAttemptAt == null, ct);

        return new DashboardData(
            totals?.Revenue ?? 0, totals?.Count ?? 0, refunded?.Amount ?? 0, refunded?.Count ?? 0,
            toPrepare, returns, refundPending, unsent,
            daily.Select(d => new DailySalesDto(DateOnly.FromDateTime(d.Day), d.Revenue, d.Count)).ToList(),
            topProducts.Select(p => new TopProductDto(p.ProductId, p.Name ?? "", p.Quantity, p.Sales)).ToList(), lowStock);
    }
}
