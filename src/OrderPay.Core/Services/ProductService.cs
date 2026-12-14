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
    private readonly IImageStorage _images;

    public const decimal MaxPrice = 1_000_000m;
    public const int MaxImageBytes = 2 * 1024 * 1024;

    public ProductService(IProductRepository products, IUnitOfWork uow, ICacheService cache, IImageStorage images)
    {
        _products = products;
        _uow = uow;
        _cache = cache;
        _images = images;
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

    /// <summary>Satıştan kaldırılan ürün müşteri için yok sayılır (404).</summary>
    public async Task<ProductDto> GetByIdAsync(int id, CancellationToken ct = default)
    {
        var product = await _products.GetByIdAsync(id, ct);
        if (product is null || !product.IsActive)
            throw ProductNotFound(id);
        return product.ToDto();
    }

    public async Task<ProductDto> CreateAsync(CreateProductRequest request, CancellationToken ct = default)
    {
        var product = new Product();
        Apply(product, request.Name, request.Price, request.Stock, request.Description, request.Category, request.ImageUrl);

        await _products.AddAsync(product, ct);
        await SaveAndInvalidateAsync(ct);
        return product.ToDto();
    }

    // --- Yönetim ---

    /// <summary>Cache kullanılmaz: admin her zaman güncel stok ve sürümü görmeli.</summary>
    public async Task<List<AdminProductDto>> GetAllForAdminAsync(CancellationToken ct = default) =>
        (await _products.GetAllAsync(ct)).Select(p => p.ToAdminDto()).ToList();

    public async Task<AdminProductDto> GetForAdminAsync(int id, CancellationToken ct = default) =>
        (await _products.GetByIdAsync(id, ct) ?? throw ProductNotFound(id)).ToAdminDto();

    public async Task<AdminProductDto> UpdateAsync(int id, UpdateProductRequest request, CancellationToken ct = default)
    {
        var product = await _products.GetByIdAsync(id, ct) ?? throw ProductNotFound(id);
        var oldImage = product.ImageUrl;

        // Adminin gördüğü sürümle kaydediyoruz. Arada satış olduysa veya başka bir admin kaydettiyse
        // veritabanı güncellemeyi reddeder (optimistic concurrency).
        _products.ExpectVersion(product, request.Version);
        Apply(product, request.Name, request.Price, request.Stock, request.Description, request.Category, request.ImageUrl);
        product.IsActive = request.IsActive;

        await SaveAndInvalidateAsync(ct);

        if (oldImage != product.ImageUrl)
            await _images.DeleteAsync(oldImage);
        return product.ToAdminDto();
    }

    public async Task<AdminProductDto> SetImageAsync(int id, byte[] content, CancellationToken ct = default)
    {
        if (content.Length > MaxImageBytes)
            throw new BusinessRuleException("Görsel en fazla 2 MB olabilir.");
        var extension = ImageFormat.DetectExtension(content)
                        ?? throw new BusinessRuleException("Görsel PNG, JPEG veya WebP olmalı.");

        var product = await _products.GetByIdAsync(id, ct) ?? throw ProductNotFound(id);
        var oldImage = product.ImageUrl;
        var newImage = await _images.SaveAsync(content, extension, ct);

        try
        {
            product.ImageUrl = newImage;
            await SaveAndInvalidateAsync(ct);
        }
        catch
        {
            await _images.DeleteAsync(newImage); // Kayıt başarısızsa diskte sahipsiz dosya kalmasın.
            throw;
        }

        await _images.DeleteAsync(oldImage);
        return product.ToAdminDto();
    }

    private async Task SaveAndInvalidateAsync(CancellationToken ct)
    {
        await _uow.SaveChangesAsync(ct);
        // Liste değişti, eski cache'i geçersiz kıl.
        await _cache.RemoveAsync(ActiveProductsCacheKey, ct);
    }

    /// <summary>Kuralları denetler ve ürüne uygular. Ekleme ve düzenleme aynı kurallardan geçer.</summary>
    private static void Apply(
        Product product, string name, decimal price, int stock, string? description, string? category, string? imageUrl)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new BusinessRuleException("Ürün adı boş olamaz.");
        if (price <= 0)
            throw new BusinessRuleException("Fiyat sıfırdan büyük olmalı.");
        if (price > MaxPrice)
            throw new BusinessRuleException($"Fiyat en fazla {MaxPrice:0} olabilir.");
        if (decimal.Round(price, 2) != price) // Yoksa veritabanı 0,001'i sessizce 0,00'a yuvarlar.
            throw new BusinessRuleException("Fiyatta en fazla iki ondalık basamak olabilir.");
        if (stock < 0)
            throw new BusinessRuleException("Stok negatif olamaz.");

        // Sınırlar veritabanı kolonlarıyla aynı; aşılırsa 500 yerine anlaşılır bir 400 dönsün.
        if (name.Trim().Length > 200)
            throw new BusinessRuleException("Ürün adı en fazla 200 karakter olabilir.");
        if (description?.Trim().Length > 2000)
            throw new BusinessRuleException("Açıklama en fazla 2000 karakter olabilir.");
        if (category?.Trim().Length > 60)
            throw new BusinessRuleException("Kategori en fazla 60 karakter olabilir.");

        // Değişmeyen görsel (ör. yüklenmiş /images/...) tekrar denetlenmez; yeni adres https olmak zorunda.
        imageUrl = string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl.Trim();
        if (imageUrl is not null && imageUrl != product.ImageUrl && (imageUrl.Length > 500
            || !Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
            throw new BusinessRuleException("Görsel adresi https:// ile başlayan geçerli bir adres olmalı.");

        product.Name = name.Trim();
        product.Price = price;
        product.Stock = stock;
        product.Description = description?.Trim() ?? string.Empty;
        product.Category = string.IsNullOrWhiteSpace(category) ? Product.DefaultCategory : category.Trim();
        product.ImageUrl = imageUrl;
    }

    private static NotFoundException ProductNotFound(int id) => new($"Ürün bulunamadı: {id}");
}
