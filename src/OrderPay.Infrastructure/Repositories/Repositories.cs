using Microsoft.EntityFrameworkCore;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Interfaces;
using OrderPay.Infrastructure.Data;

namespace OrderPay.Infrastructure.Repositories;

public class ProductRepository : IProductRepository
{
    private readonly AppDbContext _db;
    public ProductRepository(AppDbContext db) => _db = db;

    public Task<List<Product>> GetActiveAsync(CancellationToken ct = default) =>
        _db.Products.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Name).ToListAsync(ct);

    public Task<List<Product>> GetAllAsync(CancellationToken ct = default) =>
        _db.Products.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct);

    public Task<Product?> GetByIdAsync(int id, CancellationToken ct = default) =>
        _db.Products.FirstOrDefaultAsync(p => p.Id == id, ct);

    public Task<List<Product>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default)
    {
        var idList = ids.Distinct().ToList();
        return _db.Products.Where(p => idList.Contains(p.Id)).ToListAsync(ct);
    }

    public async Task AddAsync(Product product, CancellationToken ct = default) =>
        await _db.Products.AddAsync(product, ct);

    // UPDATE Products SET Stock = Stock - @q WHERE Id = @id AND Stock >= @q
    // Kontrol ve düşüm aynı komutta: satırı veritabanı kilitler, ikinci satış ilkinin bitmesini bekler
    // ve güncel stok üzerinden çalışır. RowVersion da değiştiği için admin panelinin sürüm kontrolü bozulmaz.
    public async Task<bool> TryDecreaseStockAsync(int productId, int quantity, CancellationToken ct = default) =>
        await _db.Products
            .Where(p => p.Id == productId && p.Stock >= quantity)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock - quantity), ct) == 1;

    public Task IncreaseStockAsync(int productId, int quantity, CancellationToken ct = default) =>
        _db.Products.Where(p => p.Id == productId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock + quantity), ct);

    // EF, UPDATE'in WHERE koşuluna OriginalValue'yu yazar: "... WHERE Id = @id AND RowVersion = @version".
    public void ExpectVersion(Product product, byte[] version) =>
        _db.Entry(product).Property(p => p.RowVersion).OriginalValue = version;
}

public class OrderRepository : IOrderRepository
{
    private readonly AppDbContext _db;
    public OrderRepository(AppDbContext db) => _db = db;

    public Task<Order?> GetByIdWithDetailsAsync(int id, CancellationToken ct = default) =>
        _db.Orders.Include(o => o.Items).Include(o => o.Payments).Include(o => o.Events).AsSplitQuery()
            .FirstOrDefaultAsync(o => o.Id == id, ct);

    public Task<List<Order>> GetPagedAsync(OrderListQuery query, CancellationToken ct = default)
    {
        var orders = _db.Orders.AsNoTracking().Include(o => o.Items).Include(o => o.Payments).AsSplitQuery();
        if (query.Status is { } status)
            orders = orders.Where(o => o.Status == status);
        if (query.RefundPending)
            orders = orders.Where(o => o.Payments.Any(p => p.Status == PaymentStatus.RefundPending));

        return orders.OrderByDescending(o => o.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(ct);
    }

    public Task<List<Order>> GetByUserAsync(int userId, int page, int pageSize, CancellationToken ct = default) =>
        _db.Orders.AsNoTracking()
            .Include(o => o.Items).Include(o => o.Payments).AsSplitQuery()
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

    public Task<List<PartnerCommissionDto>> GetCommissionsAsync(DateTime deliveredBefore, CancellationToken ct = default) =>
        _db.Orders
            .Where(o => o.PartnerName != null && o.PaidAt != null
                        && o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Returned)
            .GroupBy(o => o.PartnerName!)
            .OrderBy(g => g.Key)
            .Select(g => new PartnerCommissionDto(
                g.Key,
                g.Count(),
                g.Sum(o => o.TotalAmount),
                g.Sum(o => o.Status == OrderStatus.Delivered && o.DeliveredAt < deliveredBefore ? 0 : o.CommissionAmount),
                g.Sum(o => o.Status == OrderStatus.Delivered && o.DeliveredAt < deliveredBefore ? o.CommissionAmount : 0)))
            .ToListAsync(ct);

    public async Task AddAsync(Order order, CancellationToken ct = default) =>
        await _db.Orders.AddAsync(order, ct);
}

public class CouponRepository : ICouponRepository
{
    private readonly AppDbContext _db;
    public CouponRepository(AppDbContext db) => _db = db;

    public Task<Coupon?> GetByCodeAsync(string code, CancellationToken ct = default) =>
        _db.Coupons.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code, ct);

    public Task<Coupon?> GetByIdAsync(int id, CancellationToken ct = default) =>
        _db.Coupons.FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<List<Coupon>> GetAllAsync(CancellationToken ct = default) =>
        _db.Coupons.AsNoTracking().OrderByDescending(c => c.Id).ToListAsync(ct);

    public async Task AddAsync(Coupon coupon, CancellationToken ct = default) =>
        await _db.Coupons.AddAsync(coupon, ct);

    public async Task<bool> TryUseAsync(int couponId, CancellationToken ct = default) =>
        await _db.Coupons
            .Where(c => c.Id == couponId && (c.MaxUses == null || c.UsedCount < c.MaxUses))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedCount, c => c.UsedCount + 1), ct) == 1;

    public Task ReleaseAsync(int couponId, CancellationToken ct = default) =>
        _db.Coupons.Where(c => c.Id == couponId && c.UsedCount > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedCount, c => c.UsedCount - 1), ct);
}

public class PaymentTransactionRepository : IPaymentTransactionRepository
{
    private readonly AppDbContext _db;
    public PaymentTransactionRepository(AppDbContext db) => _db = db;

    public Task<PaymentTransaction?> GetByIdempotencyKeyAsync(string key, CancellationToken ct = default) =>
        _db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(p => p.IdempotencyKey == key, ct);

    public Task<PaymentTransaction?> GetByTokenAsync(string token, CancellationToken ct = default) =>
        _db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(p => p.ProviderToken == token, ct);

    public Task<List<string>> GetOpenTokensAsync(DateTime createdBefore, int take, CancellationToken ct = default) =>
        _db.PaymentTransactions
            .Where(p => p.Status == PaymentStatus.Processing && p.ProviderToken != null && p.CreatedAt < createdBefore)
            .OrderByDescending(p => p.Id)
            .Take(take)
            .Select(p => p.ProviderToken!)
            .ToListAsync(ct);

    public async Task<bool> TryCloseAsync(
        PaymentTransaction transaction, PaymentStatus status, string? providerPaymentId, string? errorMessage,
        CancellationToken ct = default)
    {
        // Başarısız sayılmış deneme sonradan ödenebilir (aynı sayfada ikinci kart) ama ödenmiş olan başarısız yapılamaz.
        var updated = await _db.PaymentTransactions
            .Where(p => p.Id == transaction.Id
                        && (p.Status == PaymentStatus.Processing
                            || (p.Status == PaymentStatus.Failed && status != PaymentStatus.Failed)))
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, status)
                .SetProperty(p => p.ProviderPaymentId, providerPaymentId)
                .SetProperty(p => p.ErrorMessage, errorMessage), ct);

        await _db.Entry(transaction).ReloadAsync(ct); // ExecuteUpdate bellekteki nesneyi güncellemez
        return updated == 1;
    }

    public async Task AddAsync(PaymentTransaction transaction, CancellationToken ct = default) =>
        await _db.PaymentTransactions.AddAsync(transaction, ct);
}
