using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;
using OrderPay.Core.Services;
using Xunit;

namespace OrderPay.Tests;

public class HostedPaymentTests
{
    private static readonly OrderAccess Admin = new(null, true, null);

    private readonly FakeStore _store = new();
    private readonly StubHostedProvider _provider = new();
    private readonly OrderService _orders;
    private readonly HostedPaymentService _payments;

    public HostedPaymentTests()
    {
        _store.Products.Add(new Product { Id = 1, Name = "Klavye", Price = 100m, Stock = 5 });
        var uow = new FakeUnitOfWork(_store);
        var orderRepo = new FakeOrderRepository(_store);
        _orders = new OrderService(orderRepo, new FakeProductRepository(_store), new FakeCouponRepository(_store), uow);
        _payments = new HostedPaymentService(orderRepo, new FakePaymentRepository(_store), _provider,
            TestData.Completion(_store, _provider, uow, new FakeCache()), uow);
    }

    private int Stock => _store.Products.Single().Stock;
    private Order Stored => _store.Orders.Single();

    private async Task<OrderDto> StartedOrder()
    {
        var order = await _orders.CreateAsync(new CreateOrderRequest(
            "a@test.local", new List<OrderItemRequest> { new(1, 2) }, TestData.Address));
        await _payments.StartAsync(order.Id, Admin);
        return order;
    }

    [Fact]
    public async Task Opening_the_page_changes_neither_stock_nor_order()
    {
        await StartedOrder();

        Assert.Equal(5, Stock);
        Assert.Equal(OrderStatus.Pending, Stored.Status);
        Assert.Equal(PaymentStatus.Processing, _store.Payments.Single().Status);
    }

    [Fact]
    public async Task Pressing_pay_again_returns_the_same_open_page()
    {
        var order = await StartedOrder();

        var again = await _payments.StartAsync(order.Id, Admin);

        Assert.Equal("https://pay.test/token-1", again.Url);
        Assert.Equal(1, _provider.StartCount);
    }

    [Fact]
    public async Task Stranger_cannot_open_the_payment_page()
    {
        var order = await StartedOrder();

        await Assert.ThrowsAsync<NotFoundException>(() => _payments.StartAsync(order.Id, new OrderAccess(null, false, "yanlis")));
    }

    [Fact]
    public async Task Paid_result_completes_the_order_only_once()
    {
        await StartedOrder();
        _provider.Result = new HostedPaymentResult(HostedPaymentState.Paid, "PAY-1");

        // Müşterinin dönüşü, webhook ve mutabakat aynı token'la gelir.
        var results = new[]
        {
            await _payments.FinishAsync("token-1"), await _payments.FinishAsync("token-1"), await _payments.FinishAsync("token-1")
        };

        Assert.All(results, r => Assert.Equal(HostedPaymentOutcome.Paid, r.Outcome));
        Assert.Equal(OrderStatus.Paid, Stored.Status);
        Assert.Equal(3, Stock);
        Assert.Empty(_provider.Refunded);
    }

    [Fact]
    public async Task Two_notifications_at_the_same_moment_do_not_refund_a_paid_order()
    {
        await StartedOrder();
        _provider.Result = new HostedPaymentResult(HostedPaymentState.Paid, "PAY-1");
        // İlk istek sonucu sorarken ikincisi siparişi tamamlıyor.
        _provider.OnResult = () => _payments.FinishAsync("token-1");

        var result = await _payments.FinishAsync("token-1");

        Assert.Equal(HostedPaymentOutcome.Paid, result.Outcome);
        Assert.Equal(3, Stock);
        Assert.Empty(_provider.Refunded);
    }

    [Fact]
    public async Task Order_cancelled_while_customer_was_paying_is_refunded()
    {
        await StartedOrder();
        Stored.Status = OrderStatus.Cancelled;
        _provider.Result = new HostedPaymentResult(HostedPaymentState.Paid, "PAY-1");

        var result = await _payments.FinishAsync("token-1");

        Assert.Equal(HostedPaymentOutcome.Refunded, result.Outcome);
        Assert.Equal(OrderStatus.Cancelled, Stored.Status);
        Assert.Equal("PAY-1", Assert.Single(_provider.Refunded));
        Assert.Equal(5, Stock);
    }

    [Fact]
    public async Task Stock_sold_out_while_customer_was_paying_is_refunded()
    {
        await StartedOrder();
        _store.Products.Single().Stock = 1;
        _provider.Result = new HostedPaymentResult(HostedPaymentState.Paid, "PAY-1");

        var result = await _payments.FinishAsync("token-1");

        Assert.Equal(HostedPaymentOutcome.Refunded, result.Outcome);
        Assert.Equal(OrderStatus.Pending, Stored.Status);
        Assert.Equal(1, Stock);
        Assert.Single(_provider.Refunded);
    }

    [Fact]
    public async Task Declined_card_then_second_card_on_the_same_page_completes_the_order()
    {
        await StartedOrder();
        _provider.Result = new HostedPaymentResult(HostedPaymentState.Failed, ErrorMessage: "Yetersiz bakiye.");
        var declined = await _payments.FinishAsync("token-1");

        _provider.Result = new HostedPaymentResult(HostedPaymentState.Paid, "PAY-2");
        var paid = await _payments.FinishAsync("token-1");

        Assert.Equal(HostedPaymentOutcome.Failed, declined.Outcome);
        Assert.Equal("Yetersiz bakiye.", declined.Message);
        Assert.Equal(HostedPaymentOutcome.Paid, paid.Outcome);
        Assert.Equal(OrderStatus.Paid, Stored.Status);
    }

    [Theory]
    [InlineData(HostedPaymentState.InReview)]
    [InlineData(HostedPaymentState.NotCompleted)]
    public async Task Unknown_result_keeps_the_payment_open(HostedPaymentState state)
    {
        await StartedOrder();
        _provider.Result = new HostedPaymentResult(state);

        Assert.Equal(HostedPaymentOutcome.Pending, (await _payments.FinishAsync("token-1")).Outcome);
        Assert.Equal(5, Stock);
    }

    [Fact]
    public async Task Abandoned_page_is_closed_after_it_expires_and_order_stays_payable()
    {
        var order = await StartedOrder();
        _store.Payments.Single().ExpiresAt = DateTime.UtcNow.AddMinutes(-6);

        Assert.Equal(HostedPaymentOutcome.Failed, (await _payments.FinishAsync("token-1")).Outcome);
        Assert.True(Stored.CanBePaid);
        Assert.Equal("https://pay.test/token-2", (await _payments.StartAsync(order.Id, Admin)).Url);
    }

    [Fact]
    public async Task Payment_in_review_is_not_closed_even_after_the_page_expires()
    {
        await StartedOrder();
        _store.Payments.Single().ExpiresAt = DateTime.UtcNow.AddHours(-5);
        _provider.Result = new HostedPaymentResult(HostedPaymentState.InReview);

        Assert.Equal(HostedPaymentOutcome.Pending, (await _payments.FinishAsync("token-1")).Outcome);
    }

    [Fact]
    public async Task Unknown_token_is_not_asked_to_the_provider()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _payments.FinishAsync("uydurma"));
        Assert.Equal(0, _provider.ResultCount);
    }

    private sealed class StubHostedProvider : IHostedPaymentProvider
    {
        public int StartCount { get; private set; }
        public int ResultCount { get; private set; }
        public HostedPaymentResult Result { get; set; } = new(HostedPaymentState.NotCompleted);
        public Func<Task>? OnResult { get; set; }
        public List<string> Refunded { get; } = new();
        public string Name => "Stub";

        public Task<HostedPaymentPage> StartAsync(Order order, string reference, CancellationToken ct = default)
        {
            var token = $"token-{++StartCount}";
            return Task.FromResult(new HostedPaymentPage(token, "https://pay.test/" + token, DateTime.UtcNow.AddMinutes(30)));
        }

        public async Task<HostedPaymentResult> GetResultAsync(
            string token, string orderNumber, string reference, decimal amount, CancellationToken ct = default)
        {
            ResultCount++;
            if (OnResult is { } hook)
            {
                OnResult = null;
                await hook();
            }
            return Result;
        }

        public Task<bool> RefundAsync(string providerPaymentId, decimal amount, CancellationToken ct = default)
        {
            Refunded.Add(providerPaymentId);
            return Task.FromResult(true);
        }
    }
}
