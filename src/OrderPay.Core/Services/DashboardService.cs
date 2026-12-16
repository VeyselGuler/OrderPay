using OrderPay.Core.Dtos;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

public class DashboardService
{
    public const int LowStockLimit = 5;
    private static readonly TimeSpan TurkeyOffset = TimeSpan.FromHours(3); // Türkiye'de yaz saati yok

    private readonly IDashboardQueries _queries;
    public DashboardService(IDashboardQueries queries) => _queries = queries;

    public async Task<DashboardDto> GetAsync(int days, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 1, 365);
        var today = DateOnly.FromDateTime(DateTime.UtcNow + TurkeyOffset);
        var first = today.AddDays(1 - days);
        var fromUtc = first.ToDateTime(TimeOnly.MinValue) - TurkeyOffset;

        var d = await _queries.GetAsync(fromUtc, LowStockLimit, top: 5, ct);

        // Satış olmayan günler de grafikte sıfır olarak görünsün.
        var byDay = d.Daily.ToDictionary(x => x.Date);
        var daily = Enumerable.Range(0, days)
            .Select(i => first.AddDays(i))
            .Select(day => byDay.GetValueOrDefault(day) ?? new DailySalesDto(day, 0, 0))
            .ToList();

        return new DashboardDto(
            days, d.Revenue, d.PaidOrders, d.PaidOrders == 0 ? 0 : Math.Round(d.Revenue / d.PaidOrders, 2),
            d.RefundedAmount, d.RefundedOrders, d.ToPrepare, d.ReturnRequests, d.RefundPending, d.UnsentEmails,
            daily, d.TopProducts, d.LowStock);
    }
}
