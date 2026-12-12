using System.Globalization;
using System.Text;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

public class ProductService
{
    // ProductDto'nun şekli değişince sürüm artırılır; yoksa yeni kod, Redis'te kalan eski JSON'u
    // eksik alanlarla okur (ör. Category = null).
    public const string ActiveProductsCacheKey = "products:active:v2";
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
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

    /// <summary>Filtre, cache'teki listeye uygulanır; her arama için veritabanına gidilmez.</summary>
    public async Task<List<ProductDto>> SearchAsync(ProductQuery query, CancellationToken ct = default)
    {
        IEnumerable<ProductDto> products = await GetActiveAsync(ct);

        if (!string.IsNullOrWhiteSpace(query.Category))
            {
            var category = Fold(query.Category.Trim());
            products = products.Where(p => Fold(p.Category) == category);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = Fold(query.Search.Trim());
            products = products.Where(p => Fold($"{p.Name}\n{p.Category}\n{p.Description}").Contains(term));
        }

        return (query.Sort switch
        {
            ProductSort.PriceAsc => products.OrderBy(p => p.Price),
            ProductSort.PriceDesc => products.OrderByDescending(p => p.Price),
            _ => products
        }).ToList();
    }

    public async Task<List<string>> GetCategoriesAsync(CancellationToken ct = default) =>
        (await GetActiveAsync(ct)).Select(p => p.Category).Distinct()
            .OrderBy(c => c, StringComparer.Create(Turkish, ignoreCase: true)).ToList();

    /// <summary>
    /// Metni arama için sadeleştirir: "MONİTÖR", "monitör" ve "monitor" aynı sonucu versin.
    /// Türkçe kuralla küçültür (İ → i, I → ı), aksanları atar (ö → o), ı'yı i'ye çevirir.
    /// </summary>
    private static string Fold(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var c in text.ToLower(Turkish).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                folded.Append(c == 'ı' ? 'i' : c);
        }
        return folded.ToString();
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

        // Sınırlar veritabanı kolonlarıyla aynı; aşılırsa 500 yerine anlaşılır bir 400 dönsün.
        if (request.Name.Trim().Length > 200)
            throw new BusinessRuleException("Ürün adı en fazla 200 karakter olabilir.");
        if (request.Description?.Trim().Length > 2000)
            throw new BusinessRuleException("Açıklama en fazla 2000 karakter olabilir.");
        if (request.Category?.Trim().Length > 60)
            throw new BusinessRuleException("Kategori en fazla 60 karakter olabilir.");

        var imageUrl = string.IsNullOrWhiteSpace(request.ImageUrl) ? null : request.ImageUrl.Trim();
        if (imageUrl is not null && (imageUrl.Length > 500
            || !Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
            throw new BusinessRuleException("Görsel adresi https:// ile başlayan geçerli bir adres olmalı.");

        var product = new Product
        {
            Name = request.Name.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            Category = string.IsNullOrWhiteSpace(request.Category) ? Product.DefaultCategory : request.Category.Trim(),
            ImageUrl = imageUrl,
            Price = request.Price,
            Stock = request.Stock
        };
        await _products.AddAsync(product, ct);
        await _uow.SaveChangesAsync(ct);

        // Liste değişti, eski cache'i geçersiz kıl.
        await _cache.RemoveAsync(ActiveProductsCacheKey, ct);
        return product.ToDto();
    }
}
