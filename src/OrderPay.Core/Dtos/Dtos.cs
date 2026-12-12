using OrderPay.Core.Enums;

namespace OrderPay.Core.Dtos;

public record ProductDto(
    int Id, string Name, decimal Price, int Stock, string Description, string Category, string? ImageUrl);

/// <summary>Ürün listesi filtresi. Boş bırakılan alanlar uygulanmaz.</summary>
public record ProductQuery(string? Search = null, string? Category = null, ProductSort Sort = ProductSort.Name);

public enum ProductSort { Name, PriceAsc, PriceDesc }

public record CreateProductRequest(
    string Name, decimal Price, int Stock, string? Description = null, string? Category = null, string? ImageUrl = null);

public record OrderItemRequest(int ProductId, int Quantity);

public record CreateOrderRequest(string CustomerEmail, List<OrderItemRequest> Items);

public record OrderItemDto(int ProductId, string ProductName, decimal UnitPrice, int Quantity, decimal LineTotal);

public record OrderDto(
    int Id,
    string OrderNumber,
    string CustomerEmail,
    OrderStatus Status,
    decimal TotalAmount,
    DateTime CreatedAt,
    DateTime? PaidAt,
    List<OrderItemDto> Items);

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
