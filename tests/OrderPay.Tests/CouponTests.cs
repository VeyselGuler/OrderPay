using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Services;
using Xunit;

namespace OrderPay.Tests;

public class CouponTests
{
    private static readonly PayOrderRequest Card = new("A", "5528790000000008", "12", "2099", "123");
    private static readonly OrderAccess Admin = new(1, true, null);

    private readonly FakeStore _store = new();
    private readonly StubPaymentProvider _provider = new();
    private readonly OrderService _orders;
    private readonly PaymentService _payments;
    private readonly OrderProcessService _process;
    private readonly CouponService _coupons;

    public CouponTests()
    {
        _store.Products.Add(new Product { Id = 1, Name = "Klavye", Price = 99.99m, Stock = 50 });
        var orders = new FakeOrderRepository(_store);
        var products = new FakeProductRepository(_store);
        var coupons = new FakeCouponRepository(_store);
        var uow = new FakeUnitOfWork(_store);
        var cache = new FakeCache();
        _orders = new OrderService(orders, products, coupons, uow);
        _payments = new PaymentService(orders, products, coupons, new FakePaymentRepository(_store), _provider, uow, cache);
        _process = new OrderProcessService(orders, products, coupons, _provider, uow, cache);
        _coupons = new CouponService(coupons, orders, uow);
    }

    private static CreateCouponRequest Percent(decimal value = 10, int? maxUses = null) =>
        new("INDIRIM10", DiscountType.Percent, value, MaxUses: maxUses);

    private Task<OrderDto> Order(string? code = "INDIRIM10", int quantity = 1) =>
        _orders.CreateAsync(new CreateOrderRequest("a@test.com", new() { new(1, quantity) }, TestData.Address, code));

    private Coupon Stored => _store.Coupons.Single();

    [Fact]
    public async Task Discount_is_rounded_and_only_the_discounted_amount_is_charged()
    {
        await _coupons.CreateAsync(Percent());
        var order = await Order();

        Assert.Equal(10.00m, order.DiscountAmount); // 9,999 → 10,00
        Assert.Equal(89.99m, order.TotalAmount);
        Assert.Equal(89.99m, (await _payments.PayAsync(order.Id, Card, "k")).Amount);
    }

    [Theory]
    [InlineData("indirim10")]
    [InlineData(" İNDİRİM10 ")]
    [InlineData("ındırım10")]
    public async Task Code_is_matched_regardless_of_case_and_turkish_keyboard(string typed)
    {
        await _coupons.CreateAsync(Percent());
        Assert.Equal("INDIRIM10", (await Order(typed)).CouponCode);
    }

    [Fact]
    public async Task Use_is_counted_on_payment_not_on_order()
    {
        await _coupons.CreateAsync(Percent(maxUses: 1));
        var first = await Order();
        var second = await Order();
        Assert.Equal(0, Stored.UsedCount);

        await _payments.PayAsync(first.Id, Card, "k1");
        Assert.Equal(1, Stored.UsedCount);

        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(second.Id, Card, "k2"));
        Assert.Equal(1, _provider.ChargeCount); // hakkı dolan kuponla karta hiç gidilmez
        await Assert.ThrowsAsync<BusinessRuleException>(() => Order());
    }

    [Fact]
    public async Task Last_use_taken_during_the_charge_refunds_the_money_and_restores_stock()
    {
        await _coupons.CreateAsync(Percent(maxUses: 1));
        var order = await Order();
        _provider.OnCharge = () => { Stored.UsedCount = 1; return Task.CompletedTask; };

        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(order.Id, Card, "k"));

        Assert.Single(_provider.Refunded);
        Assert.Equal(50, _store.Products.Single().Stock);
        Assert.Equal(1, Stored.UsedCount);
    }

    [Fact]
    public async Task Cancelling_gives_the_use_back_only_if_it_was_paid()
    {
        await _coupons.CreateAsync(Percent());
        var paid = await Order();
        var unpaid = await Order();
        await _payments.PayAsync(paid.Id, Card, "k");

        await _process.CancelAsync(unpaid.Id, Admin, null);
        Assert.Equal(1, Stored.UsedCount);
        await _process.CancelAsync(paid.Id, Admin, null);
        Assert.Equal(0, Stored.UsedCount);
    }

    [Fact]
    public async Task Commission_is_calculated_from_the_discounted_total_and_frozen_on_the_order()
    {
        await _coupons.CreateAsync(Percent() with { PartnerName = " Ayşe ", CommissionRate = 5 });
        var order = await Order();
        Stored.CommissionRate = 50;

        var saved = _store.Orders.Single(o => o.Id == order.Id);
        Assert.Equal("Ayşe", saved.PartnerName);
        Assert.Equal(4.50m, saved.CommissionAmount); // 89,99 × %5
    }

    [Fact]
    public async Task Invalid_coupons_are_rejected_with_a_reason()
    {
        await _coupons.CreateAsync(Percent() with { MinOrderTotal = 150 });
        await Assert.ThrowsAsync<BusinessRuleException>(() => Order(quantity: 1));
        Assert.Equal(20m, (await Order(quantity: 2)).DiscountAmount);

        await Assert.ThrowsAsync<BusinessRuleException>(() => Order("YOK"));
        Stored.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _coupons.QuoteAsync("INDIRIM10", 1000));
        Stored.ExpiresAt = null;
        await _coupons.SetActiveAsync(Stored.Id, false);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _coupons.QuoteAsync("INDIRIM10", 1000));
    }

    [Fact]
    public async Task Order_without_a_coupon_is_unchanged()
    {
        var order = await Order(code: " ");
        Assert.Null(order.CouponCode);
        Assert.Equal(99.99m, order.TotalAmount);
    }

    public static IEnumerable<object[]> BadCoupons() => new CreateCouponRequest[]
    {
        new("AB", DiscountType.Percent, 10),
        new("ÇOK GÜZEL", DiscountType.Percent, 10),
        new("KOD", DiscountType.Percent, 0),
        new("KOD", DiscountType.Percent, 91),
        new("KOD", DiscountType.Percent, 10.555m),
        new("KOD", DiscountType.Amount, 100, MinOrderTotal: 100), // sepet 0 TL'ye düşerdi
        new("KOD", DiscountType.Percent, 10, MaxUses: 0),
        new("KOD", DiscountType.Percent, 10, ExpiresAt: new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
        new("KOD", DiscountType.Percent, 10, PartnerName: "Ayşe"),
        new("KOD", DiscountType.Percent, 10, CommissionRate: 5),
        new("KOD", (DiscountType)9, 10)
    }.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(BadCoupons))]
    public async Task Invalid_definitions_are_rejected(CreateCouponRequest request) =>
        await Assert.ThrowsAsync<BusinessRuleException>(() => _coupons.CreateAsync(request));

    [Fact]
    public async Task Code_must_be_unique()
    {
        await _coupons.CreateAsync(Percent());
        await Assert.ThrowsAsync<BusinessRuleException>(() => _coupons.CreateAsync(Percent()));
    }
}
