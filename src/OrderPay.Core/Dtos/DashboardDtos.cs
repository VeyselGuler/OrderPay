namespace OrderPay.Core.Dtos;

/// <summary>
/// Yönetim paneli özeti. Ciro: bu dönemde ödenen, iptal veya iade edilmemiş siparişler (indirim düşülmüş).
/// Tarihler Türkiye saatine göre gün gün.
/// </summary>
public record DashboardDto(
    int Days,
    decimal Revenue,
    int PaidOrders,
    decimal AverageBasket,
    decimal RefundedAmount,
    int RefundedOrders,
    int ToPrepare,
    int ReturnRequests,
    int RefundPending,
    int UnsentEmails,
    List<DailySalesDto> Daily,
    List<TopProductDto> TopProducts,
    List<LowStockDto> LowStock);

public record DailySalesDto(DateOnly Date, decimal Revenue, int Orders);

public record TopProductDto(int ProductId, string Name, int Quantity, decimal Sales);

public record LowStockDto(int ProductId, string Name, int Stock);

/// <summary>Veritabanından gelen ham rakamlar; boş günler servis tarafında eklenir.</summary>
public record DashboardData(
    decimal Revenue, int PaidOrders, decimal RefundedAmount, int RefundedOrders,
    int ToPrepare, int ReturnRequests, int RefundPending, int UnsentEmails,
    List<DailySalesDto> Daily, List<TopProductDto> TopProducts, List<LowStockDto> LowStock);
