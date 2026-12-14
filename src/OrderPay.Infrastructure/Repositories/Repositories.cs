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

    public async Task AddAsync(Order order, CancellationToken ct = default) =>
        await _db.Orders.AddAsync(order, ct);
}

public class PaymentTransactionRepository : IPaymentTransactionRepository
{
    private readonly AppDbContext _db;
    public PaymentTransactionRepository(AppDbContext db) => _db = db;

    public Task<PaymentTransaction?> GetByIdempotencyKeyAsync(string key, CancellationToken ct = default) =>
        _db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(p => p.IdempotencyKey == key, ct);

    public async Task AddAsync(PaymentTransaction transaction, CancellationToken ct = default) =>
        await _db.PaymentTransactions.AddAsync(transaction, ct);
}
