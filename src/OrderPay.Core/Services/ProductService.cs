using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

public class ProductService
{
    public const string ActiveProductsCacheKey = "products:active";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    private readonly IProductRepository _products;
    private readonly IUnitOfWork _uow;
    private readonly ICacheService _cache;

    public ProductService(IProductRepository products, IUnitOfWork uow, ICacheService cache)
    {
        _products = products;
        _uow = uow;
        _cache = cache;
    }

    /// <summary>
    /// Cache-Aside: önce cache'e bakılır, yoksa veritabanından okunup cache'e yazılır.
    /// Ürün listesi sık okunur, seyrek değişir; bu yüzden veritabanı yükünü ciddi azaltır.
    /// </summary>
    public async Task<List<ProductDto>> GetActiveAsync(CancellationToken ct = default)
    {
        var cached = await _cache.GetAsync<List<ProductDto>>(ActiveProductsCacheKey, ct);
        if (cached is not null)
            return cached;

        var products = (await _products.GetActiveAsync(ct)).Select(p => p.ToDto()).ToList();
        await _cache.SetAsync(ActiveProductsCacheKey, products, CacheTtl, ct);
        return products;
    }

    public async Task<ProductDto> GetByIdAsync(int id, CancellationToken ct = default)
    {
        var product = await _products.GetByIdAsync(id, ct)
                      ?? throw new NotFoundException($"Ürün bulunamadı: {id}");
        return product.ToDto();
    }

    public async Task<ProductDto> CreateAsync(CreateProductRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new BusinessRuleException("Ürün adı boş olamaz.");
        if (request.Price <= 0)
            throw new BusinessRuleException("Fiyat sıfırdan büyük olmalı.");
        if (request.Stock < 0)
            throw new BusinessRuleException("Stok negatif olamaz.");

        var product = new Product { Name = request.Name.Trim(), Price = request.Price, Stock = request.Stock };
        await _products.AddAsync(product, ct);
        await _uow.SaveChangesAsync(ct);

        // Liste değişti, eski cache'i geçersiz kıl.
        await _cache.RemoveAsync(ActiveProductsCacheKey, ct);
        return product.ToDto();
    }
}
