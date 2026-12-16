using OrderPay.Core.Enums;

namespace OrderPay.Core.Dtos;

public record ProductDto(
    int Id, string Name, decimal Price, int Stock, string Description, string Category, string? ImageUrl);

/// <summary>Ürün listesi filtresi. Boş bırakılan alanlar uygulanmaz.</summary>
public record ProductQuery(string? Search = null, string? Category = null, ProductSort Sort = ProductSort.Name);

public enum ProductSort { Name, PriceAsc, PriceDesc }

public record CreateProductRequest(
    string Name, decimal Price, int Stock, string? Description = null, string? Category = null, string? ImageUrl = null);

/// <summary>Admin panelinin gördüğü ürün. Version, düzenlerken geri gönderilir (bkz. UpdateProductRequest).</summary>
public record AdminProductDto(
    int Id, string Name, decimal Price, int Stock, string Description, string Category, string? ImageUrl,
    bool IsActive, byte[] Version);

/// <summary>
/// Version, ürünün okunduğu andaki sürümüdür (SQL Server rowversion). Ürün bu arada değiştiyse güncelleme
/// 409 ile reddedilir; böylece admin, satışla düşen stoğu eski değerle ezmez.
/// </summary>
public record UpdateProductRequest(
    string Name, decimal Price, int Stock, string? Description, string? Category, string? ImageUrl,
    bool IsActive, byte[] Version);

public record OrderItemRequest(int ProductId, int Quantity);

public record ShippingAddressDto(string FullName, string Phone, string City, string District, string AddressLine);

public record CreateOrderRequest(string CustomerEmail, List<OrderItemRequest> Items, ShippingAddressDto ShippingAddress, string? CouponCode = null);

public record OrderItemDto(int ProductId, string ProductName, decimal UnitPrice, int Quantity, decimal LineTotal);

public record OrderDto(
    int Id,
    string OrderNumber,
    string CustomerEmail,
    OrderStatus Status,
    string? CouponCode,
    decimal DiscountAmount,
    decimal TotalAmount, // Ödenecek tutar, indirim düşülmüş
    DateTime CreatedAt,
    DateTime? PaidAt,
    List<OrderItemDto> Items,
    ShippingAddressDto? ShippingAddress,
    string? Carrier,
    string? TrackingNumber,
    DateTime? DeliveredAt,
    bool IsRefundPending,
    bool CanCancel, // Müşteri şu an iptal edebilir mi?
    bool CanReturn, // Müşteri şu an iade isteyebilir mi?
    List<OrderEventDto> History, // Listelerde boş, tek sipariş okunurken dolu
    string? AccessKey = null); // Sadece sipariş oluşturulurken bir kez döner

public record OrderEventDto(OrderStatus Status, string? Note, DateTime CreatedAt);

public record OrderListQuery(int Page = 1, int PageSize = 20, OrderStatus? Status = null, bool RefundPending = false);

public record ReasonRequest(string? Reason);

public record ShipOrderRequest(string Carrier, string TrackingNumber);

/// <summary>Restock: ürün tekrar satılabilir durumdaysa stoğa eklenir.</summary>
public record ReturnDecisionRequest(bool Approve, bool Restock, string? Note);

/// <summary>Siparişe kim erişmek istiyor: üye, admin ya da elinde erişim anahtarı olan misafir.</summary>
public record OrderAccess(int? UserId, bool IsAdmin, string? AccessKey);

public record PayOrderRequest(
    string CardHolderName,
    string CardNumber,
    string ExpireMonth,
    string ExpireYear,
    string Cvc);

public record PaymentResultDto(
    bool IsSuccess,
    string OrderNumber,
    OrderStatus OrderStatus,
    decimal Amount,
    string? ProviderPaymentId,
    string? ErrorMessage,
    bool IsReplay);

/// <summary>HostedPage true ise müşteri sağlayıcının sayfasına yönlendirilir, kart formu gösterilmez.</summary>
public record PaymentOptionsDto(bool HostedPage);

public record PaymentPageDto(string Url);

public record FinishPaymentRequest(string Token);

public enum HostedPaymentOutcome { Pending, Failed, Paid, Refunded }

public record HostedPaymentDto(int OrderId, HostedPaymentOutcome Outcome, string? Message);
