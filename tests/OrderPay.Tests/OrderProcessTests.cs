using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Services;
using Xunit;

namespace OrderPay.Tests;

public class OrderProcessTests
{
    private static readonly OrderAccess Customer = new(7, false, null);
    private static readonly OrderAccess Admin = new(1, true, null);

    private readonly FakeStore _store = new();
    private readonly StubPaymentProvider _provider = new();
    private readonly OrderService _orders;
    private readonly PaymentService _payments;
    private readonly OrderProcessService _process;

    public OrderProcessTests()
    {
        _store.Products.Add(new Product { Id = 1, Name = "Klavye", Price = 100m, Stock = 5 });
        var orders = new FakeOrderRepository(_store);
        var products = new FakeProductRepository(_store);
        var uow = new FakeUnitOfWork(_store);
        var cache = new FakeCache();
        _orders = new OrderService(orders, products, new FakeCouponRepository(_store), uow);
        _payments = new PaymentService(orders, products, new FakeCouponRepository(_store), new FakePaymentRepository(_store), _provider, uow, cache);
        _process = new OrderProcessService(orders, products, new FakeCouponRepository(_store), _provider, uow, cache);
    }

    private int Stock => _store.Products.Single().Stock;

    private async Task<int> PaidOrder()
    {
        var order = await _orders.CreateAsync(new CreateOrderRequest("a@test.com", new() { new(1, 2) }, TestData.Address), 7);
        await _payments.PayAsync(order.Id, new PayOrderRequest("A", "5528790000000008", "12", "2099", "123"), $"k{order.Id}");
        // Gerçekte EF, ödeme kaydını siparişe bağlar; sahte depo bağlamıyor.
        _store.Orders.Single(o => o.Id == order.Id).Payments.AddRange(_store.Payments.Where(p => p.OrderId == order.Id));
        return order.Id;
    }

    private async Task<int> DeliveredOrder()
    {
        var id = await PaidOrder();
        await _process.PrepareAsync(id);
        await _process.ShipAsync(id, new ShipOrderRequest("Yurtiçi", "123"));
        await _process.DeliverAsync(id);
        return id;
    }

    [Fact]
    public async Task Order_goes_through_all_steps_and_keeps_its_history()
    {
        var id = await DeliveredOrder();
        var order = await _orders.GetByIdAsync(id, Customer);

        Assert.Equal(new[] { OrderStatus.Preparing, OrderStatus.Shipped, OrderStatus.Delivered }, order.History.Select(h => h.Status));
        Assert.Equal("123", order.TrackingNumber);
        Assert.True(order.CanReturn);
        Assert.Equal("05321234567", order.ShippingAddress!.Phone);
    }

    [Fact]
    public async Task Steps_cannot_be_skipped()
    {
        var id = await PaidOrder();
        await Assert.ThrowsAsync<BusinessRuleException>(() => _process.ShipAsync(id, new ShipOrderRequest("Yurtiçi", "123")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _process.DeliverAsync(id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _process.RequestReturnAsync(id, Customer, "Beğenmedim"));
    }

    [Fact]
    public async Task Cancelling_a_paid_order_refunds_once_and_restores_stock()
    {
        var id = await PaidOrder();
        Assert.Equal(3, Stock);

        var order = await _process.CancelAsync(id, Customer, null);

        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.False(order.IsRefundPending);
        Assert.Single(_provider.Refunded);
        Assert.Equal(5, Stock);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _process.CancelAsync(id, Customer, null));
        Assert.Single(_provider.Refunded);
    }

    [Fact]
    public async Task Cancelling_an_unpaid_order_does_not_touch_stock_or_money()
    {
        var order = await _orders.CreateAsync(new CreateOrderRequest("a@test.com", new() { new(1, 2) }, TestData.Address), 7);
        await _process.CancelAsync(order.Id, Customer, null);

        Assert.Equal(5, Stock);
        Assert.Empty(_provider.Refunded);
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _payments.PayAsync(order.Id, new PayOrderRequest("A", "5528790000000008", "12", "2099", "123"), "k"));
    }

    [Fact]
    public async Task Only_the_store_can_cancel_while_preparing()
    {
        var id = await PaidOrder();
        await _process.PrepareAsync(id);

        await Assert.ThrowsAsync<BusinessRuleException>(() => _process.CancelAsync(id, Customer, null));
        Assert.Equal(OrderStatus.Cancelled, (await _process.CancelAsync(id, Admin, "Ürün hasarlı çıktı")).Status);
    }

    [Fact]
    public async Task Stranger_cannot_cancel_or_return()
    {
        var id = await PaidOrder();
        var stranger = new OrderAccess(8, false, "yanlis");
        await Assert.ThrowsAsync<NotFoundException>(() => _process.CancelAsync(id, stranger, null));
        await Assert.ThrowsAsync<NotFoundException>(() => _process.RequestReturnAsync(id, stranger, "x"));
    }

    [Fact]
    public async Task Money_is_not_refunded_when_someone_else_changed_the_order_first()
    {
        var id = await PaidOrder();
        _store.FailNextSaveWithConcurrency = true;

        await Assert.ThrowsAsync<ConcurrencyException>(() => _process.CancelAsync(id, Customer, null));

        Assert.Empty(_provider.Refunded);
        Assert.Equal(3, Stock);
    }

    [Fact]
    public async Task Refund_that_fails_stays_visible_and_can_be_retried()
    {
        var id = await PaidOrder();
        _provider.ThrowOnRefund = true;
        var order = await _process.CancelAsync(id, Customer, null);
        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.True(order.IsRefundPending);

        _provider.ThrowOnRefund = false;
        Assert.False((await _process.RetryRefundAsync(id)).IsRefundPending);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _process.RetryRefundAsync(id));
        Assert.Single(_provider.Refunded);
    }

    [Theory]
    [InlineData(true, 5)]
    [InlineData(false, 3)]
    public async Task Approved_return_refunds_and_restocks_only_sellable_items(bool restock, int expectedStock)
    {
        var id = await DeliveredOrder();
        await _process.RequestReturnAsync(id, Customer, "Beğenmedim");
        Assert.Empty(_provider.Refunded); // istek tek başına para iade etmez

        var order = await _process.DecideReturnAsync(id, new ReturnDecisionRequest(true, restock, null));

        Assert.Equal(OrderStatus.Returned, order.Status);
        Assert.Single(_provider.Refunded);
        Assert.Equal(expectedStock, Stock);
    }

    [Fact]
    public async Task Rejected_return_needs_a_reason_and_keeps_the_money()
    {
        var id = await DeliveredOrder();
        await _process.RequestReturnAsync(id, Customer, "Beğenmedim");

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _process.DecideReturnAsync(id, new ReturnDecisionRequest(false, false, " ")));
        var order = await _process.DecideReturnAsync(id, new ReturnDecisionRequest(false, false, "Ürün kullanılmış"));

        Assert.Equal(OrderStatus.Delivered, order.Status);
        Assert.Empty(_provider.Refunded);
    }

    [Fact]
    public async Task Return_is_closed_after_14_days()
    {
        var id = await DeliveredOrder();
        _store.Orders.Single().DeliveredAt = DateTime.UtcNow.AddDays(-15);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _process.RequestReturnAsync(id, Customer, "Geç kaldım"));
    }

    [Theory]
    [InlineData("123")]
    [InlineData("")]
    [InlineData("0532 123 45 67 89")]
    public async Task Invalid_phone_is_rejected(string phone)
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => _orders.CreateAsync(
            new CreateOrderRequest("a@test.com", new() { new(1, 1) }, TestData.Address with { Phone = phone })));
    }
}
