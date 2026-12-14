using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Tests;

public static class TestData
{
    public static readonly ShippingAddressDto Address =
        new("Ayşe Yılmaz", "+90 532 123 45 67", "İstanbul", "Kadıköy", "Moda Cad. No: 1 D: 2");
}

/// <summary>Veritabanı olmadan servisleri test etmek için basit bellek içi sahte nesneler.</summary>
public class FakeStore
{
    public List<Product> Products { get; } = new();
    public List<Order> Orders { get; } = new();
    public List<PaymentTransaction> Payments { get; } = new();
    public int SaveCount { get; set; }

    /// <summary>true ise bir sonraki SaveChanges eşzamanlılık hatası fırlatır.</summary>
    public bool FailNextSaveWithConcurrency { get; set; }

    /// <summary>
    /// true ise Idempotency-Key araması bir kez "bulunamadı" der. İki isteğin aynı anda kontrol edip
    /// ikisinin de kaydı göremediği yarış durumunu taklit eder.
    /// </summary>
    public bool MissNextIdempotencyLookup { get; set; }
}

public class FakeProductRepository : IProductRepository
{
    private readonly FakeStore _s;
    public FakeProductRepository(FakeStore s) => _s = s;

    public Task<List<Product>> GetActiveAsync(CancellationToken ct = default) =>
        Task.FromResult(_s.Products.Where(p => p.IsActive).ToList());

    public Task<List<Product>> GetAllAsync(CancellationToken ct = default) => Task.FromResult(_s.Products.ToList());

    public Task<bool> TryDecreaseStockAsync(int productId, int quantity, CancellationToken ct = default)
    {
        var product = _s.Products.FirstOrDefault(p => p.Id == productId && p.Stock >= quantity);
        if (product is null) return Task.FromResult(false);
        product.Stock -= quantity;
        return Task.FromResult(true);
    }

    public Task IncreaseStockAsync(int productId, int quantity, CancellationToken ct = default)
    {
        if (_s.Products.FirstOrDefault(p => p.Id == productId) is { } product) product.Stock += quantity;
        return Task.CompletedTask;
    }

    public void ExpectVersion(Product product, byte[] version)
    {
        if (!product.RowVersion.SequenceEqual(version))
            throw new ConcurrencyException("Eşzamanlı güncelleme (test).");
    }

    public Task<Product?> GetByIdAsync(int id, CancellationToken ct = default) =>
        Task.FromResult(_s.Products.FirstOrDefault(p => p.Id == id));

    public Task<List<Product>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default) =>
        Task.FromResult(_s.Products.Where(p => ids.Contains(p.Id)).ToList());

    public Task AddAsync(Product product, CancellationToken ct = default)
    {
        product.Id = _s.Products.Count == 0 ? 1 : _s.Products.Max(p => p.Id) + 1;
        _s.Products.Add(product);
        return Task.CompletedTask;
    }
}

public class FakeOrderRepository : IOrderRepository
{
    private readonly FakeStore _s;
    public FakeOrderRepository(FakeStore s) => _s = s;

    public Task<Order?> GetByIdWithDetailsAsync(int id, CancellationToken ct = default) =>
        Task.FromResult(_s.Orders.FirstOrDefault(o => o.Id == id));

    public Task<List<Order>> GetPagedAsync(OrderListQuery query, CancellationToken ct = default) =>
        Task.FromResult(_s.Orders.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList());

    public Task<List<Order>> GetByUserAsync(int userId, int page, int pageSize, CancellationToken ct = default) =>
        Task.FromResult(_s.Orders.Where(o => o.UserId == userId).Skip((page - 1) * pageSize).Take(pageSize).ToList());

    public Task AddAsync(Order order, CancellationToken ct = default)
    {
        order.Id = _s.Orders.Count + 1;
        _s.Orders.Add(order);
        return Task.CompletedTask;
    }
}

public class FakePaymentRepository : IPaymentTransactionRepository
{
    private readonly FakeStore _s;
    public FakePaymentRepository(FakeStore s) => _s = s;

    public Task<PaymentTransaction?> GetByIdempotencyKeyAsync(string key, CancellationToken ct = default)
    {
        if (_s.MissNextIdempotencyLookup)
        {
            _s.MissNextIdempotencyLookup = false;
            return Task.FromResult<PaymentTransaction?>(null);
        }
        return Task.FromResult(_s.Payments.FirstOrDefault(p => p.IdempotencyKey == key));
    }

    public Task AddAsync(PaymentTransaction transaction, CancellationToken ct = default)
    {
        // Gerçek veritabanındaki unique index'in yerine geçer.
        if (_s.Payments.Any(p => p.IdempotencyKey == transaction.IdempotencyKey))
            throw new DuplicateKeyException("Bu kayıt zaten mevcut.");
        _s.Payments.Add(transaction);
        return Task.CompletedTask;
    }
}

public class FakeUnitOfWork : IUnitOfWork
{
    private readonly FakeStore _s;
    public FakeUnitOfWork(FakeStore s) => _s = s;

    public Task SaveChangesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_s.FailNextSaveWithConcurrency)
        {
            _s.FailNextSaveWithConcurrency = false;
            throw new ConcurrencyException("Eşzamanlı güncelleme (test).");
        }
        _s.SaveCount++;
        return Task.CompletedTask;
    }

    public async Task ExecuteInTransactionAsync(Func<Task> work, CancellationToken ct = default)
    {
        var stocks = _s.Products.ToDictionary(p => p, p => p.Stock);
        try
        {
            await work();
        }
        catch
        {
            foreach (var (product, stock) in stocks) product.Stock = stock; // rollback
            throw;
        }
    }

    public void DiscardChanges() { }
}

public class StubPaymentProvider : IPaymentProvider
{
    public bool NextChargeSucceeds { get; set; } = true;
    public int ChargeCount { get; private set; }
    public List<string> Refunded { get; } = new();

    /// <summary>Tahsilat sırasında çalışır; "ödeme sürerken başka bir şey oldu" senaryoları için.</summary>
    public Func<Task>? OnCharge { get; set; }

    /// <summary>true ise sağlayıcıya ulaşılamıyormuş gibi istisna fırlatır.</summary>
    public bool ThrowOnCharge { get; set; }

    public bool ThrowOnRefund { get; set; }

    public string Name => "Stub";

    public async Task<ChargeResult> ChargeAsync(ChargeRequest request, CancellationToken ct = default)
    {
        ChargeCount++;
        if (ThrowOnCharge)
            throw new HttpRequestException("Sağlayıcı cevap vermedi (test).");

        if (OnCharge is { } hook)
        {
            OnCharge = null; // sadece ilk tahsilatta çalışsın
            await hook();
        }

        return NextChargeSucceeds
            ? new ChargeResult(true, $"PAY-{ChargeCount}", null)
            : new ChargeResult(false, null, "Yetersiz bakiye.");
    }

    public Task<bool> RefundAsync(string providerPaymentId, decimal amount, CancellationToken ct = default)
    {
        if (ThrowOnRefund)
            throw new HttpRequestException("Sağlayıcı cevap vermedi (test).");
        Refunded.Add(providerPaymentId);
        return Task.FromResult(true);
    }
}

public class FakeImageStorage : IImageStorage
{
    public HashSet<string> Files { get; } = new();

    public Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default)
    {
        var url = $"/images/{Guid.NewGuid():N}{extension}";
        Files.Add(url);
        return Task.FromResult(url);
    }

    public Task DeleteAsync(string? url)
    {
        if (url is not null) Files.Remove(url);
        return Task.CompletedTask;
    }
}

public class FakeCache : ICacheService
{
    private readonly Dictionary<string, object?> _data = new();
    public int Hits { get; private set; }

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        if (_data.TryGetValue(key, out var v)) { Hits++; return Task.FromResult((T?)v); }
        return Task.FromResult(default(T));
    }

    public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
    {
        _data[key] = value;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        _data.Remove(key);
        return Task.CompletedTask;
    }
}
