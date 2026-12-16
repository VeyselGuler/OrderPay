using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Services;
using Xunit;

namespace OrderPay.Tests;

/// <summary>E-postalar siparişi değiştiren işlemle birlikte kaydedilir; işlem geri alınırsa e-posta da yoktur.</summary>
public class NotificationTests
{
    private static readonly OrderAccess Customer = new(7, false, null);
    private static readonly PayOrderRequest Card = new("A", "5528790000000008", "12", "2099", "123");

    private readonly FakeStore _store = new();
    private readonly StubPaymentProvider _provider = new();
    private readonly OrderService _orders;
    private readonly PaymentService _payments;
    private readonly OrderProcessService _process;

    public NotificationTests()
    {
        _store.Products.Add(new Product { Id = 1, Name = "Klavye <b>", Price = 100m, Stock = 5 });
        var uow = new FakeUnitOfWork(_store);
        var cache = new FakeCache();
        _orders = new OrderService(new FakeOrderRepository(_store), new FakeProductRepository(_store), new FakeCouponRepository(_store), uow);
        _payments = TestData.Payments(_store, _provider, uow, cache);
        _process = TestData.Process(_store, _provider, uow, cache);
    }

    private async Task<OrderDto> Order() =>
        await _orders.CreateAsync(new CreateOrderRequest("musteri@test.com", new() { new(1, 1) }, TestData.Address), 7);

    private IEnumerable<string> Subjects => _store.Emails.Select(e => e.Subject);

    [Fact]
    public async Task Paid_order_gets_a_confirmation_with_a_link_that_opens_the_order()
    {
        var order = await Order();
        Assert.Empty(_store.Emails); // ödenmemiş sipariş için e-posta yok

        await _payments.PayAsync(order.Id, Card, "k1");

        var mail = Assert.Single(_store.Emails);
        Assert.Equal("musteri@test.com", mail.To);
        Assert.Contains("Siparişini aldık", mail.Subject);
        var key = _store.Orders.Single().AccessKey;
        Assert.Contains($"https://magaza.test/siparis/{order.Id}?anahtar={key}", mail.HtmlBody);
    }

    [Fact]
    public async Task Text_written_by_people_is_html_encoded()
    {
        var order = await Order();
        await _payments.PayAsync(order.Id, Card, "k1");

        Assert.Contains("Klavye &lt;b&gt;", _store.Emails.Single().HtmlBody);
        Assert.DoesNotContain("Klavye <b>", _store.Emails.Single().HtmlBody);
    }

    [Fact]
    public async Task Declined_card_sends_nothing()
    {
        var order = await Order();
        _provider.NextChargeSucceeds = false;
        await _payments.PayAsync(order.Id, Card, "k1");

        Assert.Empty(_store.Emails);
    }

    [Fact]
    public async Task Payment_refunded_because_stock_ran_out_does_not_send_order_confirmation()
    {
        var order = await Order();
        _provider.OnCharge = () => { _store.Products.Single().Stock = 0; return Task.CompletedTask; };

        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(order.Id, Card, "k1"));

        Assert.Empty(_store.Emails);
    }

    [Fact]
    public async Task Each_customer_facing_step_sends_one_email()
    {
        var order = await Order();
        await _payments.PayAsync(order.Id, Card, "k1");
        await _process.PrepareAsync(order.Id); // müşteriye yeni bir şey söylemiyor
        await _process.ShipAsync(order.Id, new ShipOrderRequest("Yurtiçi", "YK-1"));
        await _process.DeliverAsync(order.Id);
        await _process.RequestReturnAsync(order.Id, Customer, "Bozuk");
        await _process.DecideReturnAsync(order.Id, new ReturnDecisionRequest(false, false, "Kullanılmış"));

        Assert.Equal(5, _store.Emails.Count);
        Assert.Contains("YK-1", _store.Emails[1].HtmlBody);
        Assert.Contains("Kullanılmış", _store.Emails[4].HtmlBody);
        Assert.Contains("İade isteğin hakkında", _store.Emails[4].Subject);
    }

    [Fact]
    public async Task Cancelling_unpaid_order_sends_nothing_but_paid_one_mentions_the_refund()
    {
        var unpaid = await Order();
        await _process.CancelAsync(unpaid.Id, Customer, null);
        Assert.Empty(_store.Emails);

        var paid = await Order();
        await _payments.PayAsync(paid.Id, Card, "k2");
        await _process.CancelAsync(paid.Id, Customer, null);

        Assert.Contains(Subjects, s => s.Contains("iptal edildi"));
        Assert.Contains("iade ediliyor", _store.Emails.Last().HtmlBody);
    }
}
