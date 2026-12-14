using System.Security.Cryptography;
using System.Text;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

public class OrderService
{
    private readonly IOrderRepository _orders;
    private readonly IProductRepository _products;
    private readonly IUnitOfWork _uow;

    public OrderService(IOrderRepository orders, IProductRepository products, IUnitOfWork uow)
    {
        _orders = orders;
        _products = products;
        _uow = uow;
    }

    public async Task<OrderDto> CreateAsync(
        CreateOrderRequest request, int? userId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.CustomerEmail) || !request.CustomerEmail.Contains('@'))
            throw new BusinessRuleException("Geçerli bir e-posta adresi girin.");
        if (request.Items is null || request.Items.Count == 0)
            throw new BusinessRuleException("Sipariş en az bir ürün içermeli.");
        if (request.Items.Any(i => i.Quantity <= 0))
            throw new BusinessRuleException("Ürün adedi sıfırdan büyük olmalı.");

        // Aynı ürün iki satırda gelirse tek satırda birleştir.
        var lines = request.Items
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToList();

        var products = await _products.GetByIdsAsync(lines.Select(l => l.ProductId), ct);

        var order = new Order
        {
            OrderNumber = GenerateOrderNumber(),
            UserId = userId,
            AccessKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
            CustomerEmail = request.CustomerEmail.Trim().ToLowerInvariant()
        };

        foreach (var line in lines)
        {
            var product = products.FirstOrDefault(p => p.Id == line.ProductId && p.IsActive)
                          ?? throw new NotFoundException($"Ürün bulunamadı veya satışta değil: {line.ProductId}");

            if (product.Stock < line.Quantity)
                throw new BusinessRuleException($"'{product.Name}' için yeterli stok yok. Mevcut: {product.Stock}");

            // Fiyat istemciden ALINMAZ, her zaman veritabanındaki fiyat kullanılır.
            order.Items.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = product.Price,
                Quantity = line.Quantity
            });
        }

        order.TotalAmount = order.Items.Sum(i => i.LineTotal);

        await _orders.AddAsync(order, ct);
        await _uow.SaveChangesAsync(ct);
        return order.ToDto() with { AccessKey = order.AccessKey };
    }

    /// <summary>
    /// Siparişi sadece sahibi, admin veya erişim anahtarını bilen misafir görebilir. Yetkisi olmayana da 404 dönülür;
    /// 403 dönseydik id'leri deneyen biri hangi siparişlerin var olduğunu öğrenirdi.
    /// </summary>
    public async Task<OrderDto> GetByIdAsync(int id, OrderAccess access, CancellationToken ct = default)
    {
        var order = await _orders.GetByIdWithDetailsAsync(id, ct);
        if (order is null || !CanAccess(order, access))
            throw new NotFoundException($"Sipariş bulunamadı: {id}");
        return order.ToDto();
    }

    public async Task<List<OrderDto>> GetMineAsync(int userId, int page, int pageSize, CancellationToken ct = default)
    {
        var orders = await _orders.GetByUserAsync(userId, Math.Max(1, page), Math.Clamp(pageSize, 1, 100), ct);
        return orders.Select(o => o.ToDto()).ToList();
    }

    private static bool CanAccess(Order order, OrderAccess access) =>
        access.IsAdmin
        || (order.UserId is not null && order.UserId == access.UserId)
        || (order.AccessKey.Length > 0 && access.AccessKey is not null
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(order.AccessKey), Encoding.UTF8.GetBytes(access.AccessKey)));

    public async Task<List<OrderDto>> GetPagedAsync(int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var orders = await _orders.GetPagedAsync(page, pageSize, ct);
        return orders.Select(o => o.ToDto()).ToList();
    }

    private static string GenerateOrderNumber() =>
        $"ORD-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
}
