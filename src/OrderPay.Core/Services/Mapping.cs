using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;

namespace OrderPay.Core.Services;

internal static class Mapping
{
    public static ProductDto ToDto(this Product p) => 
        new(p.Id, p.Name, p.Price, p.Stock, p.Description, p.Category, p.ImageUrl);

    public static AdminProductDto ToAdminDto(this Product p) =>
        new(p.Id, p.Name, p.Price, p.Stock, p.Description, p.Category, p.ImageUrl, p.IsActive, p.RowVersion);

    public static OrderDto ToDto(this Order o) => new(
        o.Id, o.OrderNumber, o.CustomerEmail, o.Status, o.TotalAmount, o.CreatedAt, o.PaidAt,
        o.Items.Select(i => new OrderItemDto(i.ProductId, i.ProductName, i.UnitPrice, i.Quantity, i.LineTotal)).ToList());
}
