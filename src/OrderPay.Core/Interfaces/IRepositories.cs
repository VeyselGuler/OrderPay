using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;

namespace OrderPay.Core.Interfaces;

public interface IProductRepository
{
    Task<List<Product>> GetActiveAsync(CancellationToken ct = default);
    /// <summary>Satışta olmayanlar dahil tüm ürünler (admin paneli).</summary>
    Task<List<Product>> GetAllAsync(CancellationToken ct = default);
    Task<Product?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<List<Product>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default);
    Task AddAsync(Product product, CancellationToken ct = default);

    /// <summary>
    /// Stoğu tek bir UPDATE ile düşer; yeterli stok yoksa hiçbir şey yapmadan false döner.
    /// "Oku, hesapla, yaz" yapılmadığı için aynı anda gelen satışlar birbirini geçersiz kılmaz.
    /// </summary>
    Task<bool> TryDecreaseStockAsync(int productId, int quantity, CancellationToken ct = default);

    /// <summary>İptal ve iadede stoğu geri ekler. Ürün silinmişse bir şey yapmaz.</summary>
    Task IncreaseStockAsync(int productId, int quantity, CancellationToken ct = default);

    /// <summary>
    /// Kaydederken ürünün hâlâ bu sürümde olması beklenir; değilse ConcurrencyException oluşur.
    /// </summary>
    void ExpectVersion(Product product, byte[] version);
}

public interface IOrderRepository
{
    Task<Order?> GetByIdWithDetailsAsync(int id, CancellationToken ct = default);
    Task<List<Order>> GetPagedAsync(OrderListQuery query, CancellationToken ct = default);
    Task<List<Order>> GetByUserAsync(int userId, int page, int pageSize, CancellationToken ct = default);
    /// <summary>Satış ortağı başına komisyon. deliveredBefore'dan önce teslim edilenler kesinleşmiş sayılır.</summary>
    Task<List<PartnerCommissionDto>> GetCommissionsAsync(DateTime deliveredBefore, CancellationToken ct = default);
    Task AddAsync(Order order, CancellationToken ct = default);
}

public interface ICouponRepository
{
    Task<Coupon?> GetByCodeAsync(string code, CancellationToken ct = default);
    Task<Coupon?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<List<Coupon>> GetAllAsync(CancellationToken ct = default);
    Task AddAsync(Coupon coupon, CancellationToken ct = default);

    /// <summary>Bir kullanım hakkını tek UPDATE ile düşer; hak kalmadıysa false döner (stokla aynı yöntem).</summary>
    Task<bool> TryUseAsync(int couponId, CancellationToken ct = default);

    /// <summary>İptal edilen siparişin kullanım hakkını geri verir.</summary>
    Task ReleaseAsync(int couponId, CancellationToken ct = default);
}

public interface IPaymentTransactionRepository
{
    Task<PaymentTransaction?> GetByIdempotencyKeyAsync(string key, CancellationToken ct = default);
    Task AddAsync(PaymentTransaction transaction, CancellationToken ct = default);
}

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Verilen işi tek bir veritabanı transaction'ı içinde çalıştırır; hata olursa hepsi geri alınır.</summary>
    Task ExecuteInTransactionAsync(Func<Task> work, CancellationToken ct = default);

    /// <summary>
    /// Kaydedilmemiş tüm değişiklikleri geri alır. Transaction rollback olduktan sonra
    /// bellekteki nesneler hâlâ "değişti" görünür; sonraki SaveChanges onları yanlışlıkla yazmasın diye kullanılır.
    /// </summary>
    void DiscardChanges();
}
