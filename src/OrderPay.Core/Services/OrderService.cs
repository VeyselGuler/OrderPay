using System.Security.Cryptography;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

public class OrderService
{
    private readonly IOrderRepository _orders;
    private readonly IProductRepository _products;
    private readonly ICouponRepository _coupons;
    private readonly IUnitOfWork _uow;

    public OrderService(IOrderRepository orders, IProductRepository products, ICouponRepository coupons, IUnitOfWork uow)
    {
        _coupons = coupons;
        _orders = orders;
        _products = products;
        _uow = uow;
    }

    public async Task<OrderDto> CreateAsync(
        CreateOrderRequest request, int? userId = null, CancellationToken ct = default)
    {
        var email = EmailRules.NormalizeAndValidate(request.CustomerEmail);
        var address = ToAddress(request.ShippingAddress);
        if (request.Items is null || request.Items.Count == 0)
            throw new BusinessRuleException("Sipariş en az bir ürün içermeli.");
        if (request.Items.Any(i => i is null || i.Quantity <= 0))
            throw new BusinessRuleException("Ürün adedi sıfırdan büyük olmalı.");

        // Aynı ürün iki satırda gelirse tek satırda birleştir.
        var lines = request.Items
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(x => (long)x.Quantity) }) // long: toplam int'i taşırmasın
            .ToList();

        var products = await _products.GetByIdsAsync(lines.Select(l => l.ProductId), ct);

        var order = new Order
        {
            OrderNumber = GenerateOrderNumber(),
            UserId = userId,
            AccessKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
            CustomerEmail = email,
            ShippingAddress = address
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
                Quantity = (int)line.Quantity // stoktan küçük olduğu yukarıda denetlendi
            });
        }

        order.TotalAmount = order.Items.Sum(i => i.LineTotal);
        if (!string.IsNullOrWhiteSpace(request.CouponCode))
            await ApplyCouponAsync(order, request.CouponCode, ct);

        await _orders.AddAsync(order, ct);
        await _uow.SaveChangesAsync(ct);
        return order.ToDto() with { AccessKey = order.AccessKey };
    }

    /// <summary>
    /// Kullanım hakkı burada değil ödeme alınırken düşer (stok gibi); yoksa yarım bırakılan siparişler kuponu tüketirdi.
    /// </summary>
    private async Task ApplyCouponAsync(Order order, string code, CancellationToken ct)
    {
        var coupon = await _coupons.GetByCodeAsync(CouponRules.NormalizeCode(code), ct);
        order.DiscountAmount = CouponRules.Discount(coupon, order.TotalAmount, DateTime.UtcNow);
        order.TotalAmount -= order.DiscountAmount;
        order.CouponId = coupon!.Id;
        order.CouponCode = coupon.Code;
        order.PartnerName = coupon.PartnerName;
        order.CommissionAmount = CouponRules.Percent(order.TotalAmount, coupon.CommissionRate);
    }

    /// <summary>Siparişi sadece sahibi, admin veya erişim anahtarını bilen misafir görebilir.</summary>
    public async Task<OrderDto> GetByIdAsync(int id, OrderAccess access, CancellationToken ct = default)
    {
        var order = await _orders.GetByIdWithDetailsAsync(id, ct);
        OrderRules.EnsureAccess(order, id, access);
        return order!.ToDto();
    }

    public async Task<List<OrderDto>> GetMineAsync(int userId, int page, int pageSize, CancellationToken ct = default)
    {
        (page, pageSize) = Paging.Clamp(page, pageSize);
        var orders = await _orders.GetByUserAsync(userId, page, pageSize, ct);
        return orders.Select(o => o.ToDto()).ToList();
    }

    public async Task<List<OrderDto>> GetPagedAsync(OrderListQuery query, CancellationToken ct = default)
    {
        var (page, pageSize) = Paging.Clamp(query.Page, query.PageSize);
        var orders = await _orders.GetPagedAsync(query with { Page = page, PageSize = pageSize }, ct);
        return orders.Select(o => o.ToDto()).ToList();
    }

    private static ShippingAddress ToAddress(ShippingAddressDto? dto)
    {
        if (dto is null)
            throw new BusinessRuleException("Teslimat adresi zorunlu.");

        // +90 5xx, 05xx ve 5xx yazımları aynı numara: hepsi 05xxxxxxxxx olarak saklanır.
        var phone = new string((dto.Phone ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (phone.Length == 12 && phone.StartsWith("90")) phone = phone[2..];
        if (phone.Length == 11 && phone[0] == '0') phone = phone[1..];
        if (phone.Length != 10 || phone[0] == '0')
            throw new BusinessRuleException("Telefon numarası geçersiz. Örnek: 0532 123 45 67");

        return new ShippingAddress
        {
            FullName = Required(dto.FullName, "Teslim alacak kişi", 100),
            Phone = "0" + phone,
            City = Required(dto.City, "İl", 50),
            District = Required(dto.District, "İlçe", 50),
            AddressLine = Required(dto.AddressLine, "Açık adres", 300)
        };
    }

    private static string Required(string? value, string field, int maxLength)
    {
        value = value?.Trim() ?? string.Empty;
        if (value.Length == 0 || value.Length > maxLength)
            throw new BusinessRuleException($"{field} zorunlu, en fazla {maxLength} karakter olabilir.");
        return value;
    }

    private static string GenerateOrderNumber() =>
        $"ORD-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
}
