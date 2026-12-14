using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Services;
using Xunit;

namespace OrderPay.Tests;

public class ServiceTests
{
    private readonly FakeStore _store = new();
    private readonly StubPaymentProvider _provider = new();
    private readonly FakeCache _cache = new();
    private readonly FakeImageStorage _images = new();

    private readonly OrderService _orders;
    private readonly PaymentService _payments;
    private readonly ProductService _productService;

    private static readonly PayOrderRequest ValidCard =
        new("Demo Musteri", "5528790000000008", "12", "2030", "123");

    public ServiceTests()
    {
        _store.Products.Add(new Product { Id = 1, Name = "Klavye", Price = 100m, Stock = 5 });
        _store.Products.Add(new Product { Id = 2, Name = "Mouse", Price = 50m, Stock = 1 });

        var productRepo = new FakeProductRepository(_store);
        var orderRepo = new FakeOrderRepository(_store);
        var uow = new FakeUnitOfWork(_store);

        _orders = new OrderService(orderRepo, productRepo, new FakeCouponRepository(_store), uow);
        _payments = new PaymentService(orderRepo, productRepo, new FakeCouponRepository(_store), new FakePaymentRepository(_store), _provider, uow, _cache);
        _productService = new ProductService(productRepo, uow, _cache, _images);
    }

    private Task<OrderDto> CreateOrder(params (int productId, int qty)[] items) =>
        _orders.CreateAsync(new CreateOrderRequest("Test@Example.com",
            items.Select(i => new OrderItemRequest(i.productId, i.qty)).ToList(), TestData.Address));

    [Fact]
    public async Task CreateOrder_calculates_total_from_database_prices_and_merges_duplicate_lines()
    {
        var order = await CreateOrder((1, 2), (2, 1), (1, 1));

        Assert.Equal(2, order.Items.Count);
        Assert.Equal(3, order.Items.Single(i => i.ProductId == 1).Quantity);
        Assert.Equal(350m, order.TotalAmount); // 3*100 + 1*50
        Assert.Equal("test@example.com", order.CustomerEmail);
        Assert.Equal(OrderStatus.Pending, order.Status);
    }

    [Fact]
    public async Task CreateOrder_with_insufficient_stock_throws()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => CreateOrder((2, 2)));
    }

    [Fact]
    public async Task CreateOrder_with_unknown_product_throws_not_found()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => CreateOrder((99, 1)));
    }

    [Fact]
    public async Task Successful_payment_marks_order_paid_and_decreases_stock()
    {
        var order = await CreateOrder((1, 2));

        var result = await _payments.PayAsync(order.Id, ValidCard, "key-1");

        Assert.True(result.IsSuccess);
        Assert.Equal(OrderStatus.Paid, result.OrderStatus);
        Assert.Equal(3, _store.Products.Single(p => p.Id == 1).Stock);
        Assert.Single(_store.Payments);
        Assert.Equal("0008", _store.Payments[0].CardLastFour);
    }

    [Fact]
    public async Task Failed_payment_marks_order_failed_and_keeps_stock()
    {
        var order = await CreateOrder((1, 2));
        _provider.NextChargeSucceeds = false;

        var result = await _payments.PayAsync(order.Id, ValidCard, "key-1");

        Assert.False(result.IsSuccess);
        Assert.Equal(OrderStatus.PaymentFailed, result.OrderStatus);
        Assert.Equal(5, _store.Products.Single(p => p.Id == 1).Stock);
        Assert.Equal("Yetersiz bakiye.", result.ErrorMessage);
    }

    [Fact]
    public async Task Failed_payment_can_be_retried_with_new_key()
    {
        var order = await CreateOrder((1, 1));
        _provider.NextChargeSucceeds = false;
        await _payments.PayAsync(order.Id, ValidCard, "key-1");

        _provider.NextChargeSucceeds = true;
        var retry = await _payments.PayAsync(order.Id, ValidCard, "key-2");

        Assert.True(retry.IsSuccess);
        Assert.Equal(OrderStatus.Paid, retry.OrderStatus);
        Assert.Equal(2, _provider.ChargeCount);
    }

    [Fact]
    public async Task Same_idempotency_key_does_not_charge_twice()
    {
        var order = await CreateOrder((1, 1));

        var first = await _payments.PayAsync(order.Id, ValidCard, "same-key");
        var second = await _payments.PayAsync(order.Id, ValidCard, "same-key");

        Assert.Equal(1, _provider.ChargeCount);
        Assert.False(first.IsReplay);
        Assert.True(second.IsReplay);
        Assert.Equal(first.ProviderPaymentId, second.ProviderPaymentId);
        Assert.Equal(4, _store.Products.Single(p => p.Id == 1).Stock);
    }

    [Fact]
    public async Task Idempotency_key_reused_for_another_order_is_rejected()
    {
        var order1 = await CreateOrder((1, 1));
        var order2 = await CreateOrder((1, 1));
        await _payments.PayAsync(order1.Id, ValidCard, "shared-key");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(order2.Id, ValidCard, "shared-key"));
    }

    [Fact]
    public async Task Paid_order_cannot_be_paid_again()
    {
        var order = await CreateOrder((1, 1));
        await _payments.PayAsync(order.Id, ValidCard, "key-1");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(order.Id, ValidCard, "key-2"));
        Assert.Equal(1, _provider.ChargeCount);
    }

    [Fact]
    public async Task Concurrency_conflict_after_charge_refunds_the_payment()
    {
        var order = await CreateOrder((1, 1));
        // Kart çekilirken aynı sipariş başka bir istekle güncellendi → sonucu kaydederken çakışma.
        _provider.OnCharge = () => { _store.FailNextSaveWithConcurrency = true; return Task.CompletedTask; };

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(order.Id, ValidCard, "key-1"));

        Assert.Contains("iade", ex.Message);
        Assert.Single(_provider.Refunded);
        Assert.Equal(PaymentStatus.Refunded, _store.Payments.Single().Status);
        Assert.Equal(5, _store.Products.Single(p => p.Id == 1).Stock);
    }

    [Fact]
    public async Task Same_key_arriving_while_first_payment_is_processing_is_rejected_without_charging()
    {
        var order = await CreateOrder((1, 1));
        Exception? secondError = null;

        // İlk istek karttan para çekerken (cevap gelmeden) aynı anahtarla ikinci istek geliyor: çift tıklama.
        _provider.OnCharge = async () =>
            secondError = await Record.ExceptionAsync(() => _payments.PayAsync(order.Id, ValidCard, "same-key"));

        var first = await _payments.PayAsync(order.Id, ValidCard, "same-key");

        Assert.True(first.IsSuccess);
        Assert.IsType<ConcurrencyException>(secondError);
        Assert.Equal(1, _provider.ChargeCount);
        Assert.Empty(_provider.Refunded);
        Assert.Equal(4, _store.Products.Single(p => p.Id == 1).Stock);
    }

    [Fact]
    public async Task Same_key_race_is_caught_by_unique_key_before_charging()
    {
        var order = await CreateOrder((1, 1));
        Exception? secondError = null;

        // İkinci istek, kontrol anında ilk isteğin kaydını göremedi (ikisi aynı milisaniyede kontrol etti).
        // Kayıt atarken unique index'e takılmalı ve karta hiç gitmemeli.
        _provider.OnCharge = async () =>
        {
            _store.MissNextIdempotencyLookup = true;
            secondError = await Record.ExceptionAsync(() => _payments.PayAsync(order.Id, ValidCard, "same-key"));
        };

        var first = await _payments.PayAsync(order.Id, ValidCard, "same-key");

        Assert.True(first.IsSuccess);
        Assert.IsType<ConcurrencyException>(secondError);
        Assert.Equal(1, _provider.ChargeCount);
        Assert.Single(_store.Payments);
    }

    [Fact]
    public async Task Provider_outage_closes_the_attempt_so_order_can_be_paid_with_new_key()
    {
        var order = await CreateOrder((1, 1));
        _provider.ThrowOnCharge = true;

        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(order.Id, ValidCard, "key-1"));
        Assert.Equal(PaymentStatus.Failed, _store.Payments.Single().Status);

        _provider.ThrowOnCharge = false;
        var retry = await _payments.PayAsync(order.Id, ValidCard, "key-2");

        Assert.True(retry.IsSuccess);
    }

    [Fact]
    public async Task Stock_sold_out_before_payment_is_not_charged()
    {
        var order = await CreateOrder((2, 1));
        _store.Products.Single(p => p.Id == 2).Stock = 0; // başka biri son ürünü aldı

        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(order.Id, ValidCard, "key-1"));
        Assert.Equal(0, _provider.ChargeCount);
    }

    [Fact]
    public async Task Invalid_card_number_is_rejected_before_charge()
    {
        var order = await CreateOrder((1, 1));
        var badCard = ValidCard with { CardNumber = "1234" };

        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(order.Id, badCard, "key-1"));
        Assert.Equal(0, _provider.ChargeCount);
    }

    [Fact]
    public async Task Product_list_is_served_from_cache_and_invalidated_on_create()
    {
        await _productService.GetActiveAsync();           // DB → cache
        await _productService.GetActiveAsync();           // cache
        Assert.Equal(1, _cache.Hits);

        await _productService.CreateAsync(new CreateProductRequest("Monitör", 1000m, 2));
        var list = await _productService.GetActiveAsync(); // cache temizlendi → DB

        Assert.Equal(3, list.Count);
        Assert.Equal(1, _cache.Hits);
    }

    [Fact]
    public async Task Successful_payment_invalidates_product_cache_so_stock_is_fresh()
    {
        var before = await _productService.GetActiveAsync(); // DB → cache
        Assert.Equal(5, before.Single(p => p.Id == 1).Stock);

        var order = await CreateOrder((1, 2));
        await _payments.PayAsync(order.Id, ValidCard, "key-1");

        var after = await _productService.GetActiveAsync();  // cache temizlenmiş olmalı → DB
        Assert.Equal(3, after.Single(p => p.Id == 1).Stock);
    }

    [Theory]
    [InlineData("monitör")]
    [InlineData("MONİTÖR")]
    [InlineData("monitor")]
    public async Task Search_ignores_case_and_turkish_characters(string term)
    {
        await _productService.CreateAsync(new CreateProductRequest("27\" Monitör", 1000m, 2));

        var found = await _productService.SearchAsync(new ProductQuery(Search: term));

        Assert.Equal("27\" Monitör", Assert.Single(found).Name);
    }

    [Fact]
    public async Task Products_can_be_filtered_by_category_and_sorted_by_price()
    {
        await _productService.CreateAsync(new CreateProductRequest("Pahalı Kulaklık", 900m, 1, Category: "Ses"));
        await _productService.CreateAsync(new CreateProductRequest("Ucuz Kulaklık", 300m, 1, Category: "Ses"));

        var found = await _productService.SearchAsync(new ProductQuery(Category: "ses", Sort: ProductSort.PriceAsc));

        Assert.Equal(new[] { "Ucuz Kulaklık", "Pahalı Kulaklık" }, found.Select(p => p.Name));
        Assert.Contains("Ses", await _productService.GetCategoriesAsync());
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://ornek.com/a.png")]
    [InlineData("resim.png")]
    public async Task Product_image_must_be_an_https_address(string url)
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _productService.CreateAsync(new CreateProductRequest("Ürün", 10m, 1, ImageUrl: url)));
    }

    private static readonly byte[] PngBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };

    private static UpdateProductRequest UpdateOf(AdminProductDto p) =>
        new(p.Name, p.Price, p.Stock, p.Description, p.Category, p.ImageUrl, p.IsActive, p.Version);

    [Fact]
    public async Task Product_taken_off_sale_disappears_from_store_but_stays_in_admin()
    {
        await _productService.GetActiveAsync(); // cache dolu olsun
        var product = await _productService.GetForAdminAsync(1);

        await _productService.UpdateAsync(1, UpdateOf(product) with { IsActive = false });

        Assert.DoesNotContain(await _productService.GetActiveAsync(), p => p.Id == 1);
        await Assert.ThrowsAsync<NotFoundException>(() => _productService.GetByIdAsync(1));
        Assert.Contains(await _productService.GetAllForAdminAsync(), p => p.Id == 1 && !p.IsActive);
    }

    [Fact]
    public async Task Update_with_stale_version_is_rejected_and_stock_is_not_overwritten()
    {
        var seenByAdmin = await _productService.GetForAdminAsync(1);

        // Admin formu doldururken ürün satıldı: stok düştü, sürüm değişti.
        var row = _store.Products.Single(p => p.Id == 1);
        row.Stock = 3;
        row.RowVersion = new byte[] { 2 };

        await Assert.ThrowsAsync<ConcurrencyException>(() =>
            _productService.UpdateAsync(1, UpdateOf(seenByAdmin) with { Price = 120m }));
        Assert.Equal(3, row.Stock);
        Assert.Equal(100m, row.Price);
    }

    [Fact]
    public async Task Replacing_the_image_deletes_the_old_file_and_survives_an_update()
    {
        var first = await _productService.SetImageAsync(1, PngBytes);
        var second = await _productService.SetImageAsync(1, PngBytes);

        Assert.NotEqual(first.ImageUrl, second.ImageUrl);
        Assert.Equal(second.ImageUrl, Assert.Single(_images.Files));

        var updated = await _productService.UpdateAsync(1, UpdateOf(second) with { Name = "Yeni ad" });
        Assert.Equal(second.ImageUrl, updated.ImageUrl);

        await _productService.UpdateAsync(1, UpdateOf(updated) with { ImageUrl = null });
        Assert.Empty(_images.Files);
    }

    [Fact]
    public async Task File_that_is_not_really_an_image_is_rejected()
    {
        var html = System.Text.Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _productService.SetImageAsync(1, html));
        Assert.Empty(_images.Files);
    }

    [Fact]
    public async Task Uploaded_file_is_removed_when_saving_the_product_fails()
    {
        _store.FailNextSaveWithConcurrency = true;

        await Assert.ThrowsAsync<ConcurrencyException>(() => _productService.SetImageAsync(1, PngBytes));
        Assert.Empty(_images.Files);
    }

    [Fact]
    public async Task Two_customers_buying_the_same_product_at_once_both_succeed()
    {
        var order1 = await CreateOrder((1, 1));
        var order2 = await CreateOrder((1, 1));
        PaymentResultDto? second = null;
        _provider.OnCharge = async () => second = await _payments.PayAsync(order2.Id, ValidCard, "key-2");

        var first = await _payments.PayAsync(order1.Id, ValidCard, "key-1");

        Assert.True(first.IsSuccess);
        Assert.True(second!.IsSuccess);
        Assert.Empty(_provider.Refunded);
        Assert.Equal(3, _store.Products.Single(p => p.Id == 1).Stock);
    }

    [Fact]
    public async Task Last_item_sold_during_charge_refunds_only_the_late_customer_and_restores_other_lines()
    {
        var late = await CreateOrder((1, 1), (2, 1));
        var fast = await CreateOrder((2, 1)); // stokta 1 tane var
        _provider.OnCharge = () => _payments.PayAsync(fast.Id, ValidCard, "fast");

        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(late.Id, ValidCard, "late"));

        Assert.Single(_provider.Refunded);
        Assert.Equal(0, _store.Products.Single(p => p.Id == 2).Stock);
        Assert.Equal(5, _store.Products.Single(p => p.Id == 1).Stock); // düşülen ilk satır geri alındı
    }

    [Fact]
    public async Task Customer_leaving_the_page_during_charge_does_not_lose_the_payment()
    {
        var order = await CreateOrder((1, 1));
        using var browser = new CancellationTokenSource();
        _provider.OnCharge = () => { browser.Cancel(); return Task.CompletedTask; };

        await _payments.PayAsync(order.Id, ValidCard, "key-1", browser.Token);

        Assert.Equal(PaymentStatus.Success, _store.Payments.Single().Status);
        Assert.Equal(OrderStatus.Paid, _store.Orders.Single().Status);
    }

    // --- Uç değerler: hepsi 500 yerine anlaşılır bir 400 vermeli ---

    [Theory]
    [InlineData("Ali <ali@test.com>")]
    [InlineData("ali@")]
    [InlineData("")]
    public async Task Order_needs_a_plain_email_address(string email)
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _orders.CreateAsync(new CreateOrderRequest(email, new() { new(1, 1) }, TestData.Address)));
    }

    [Fact]
    public async Task Too_long_email_is_rejected()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _orders.CreateAsync(new CreateOrderRequest(new string('a', 300) + "@test.com", new() { new(1, 1) }, TestData.Address)));
    }

    [Fact]
    public async Task Quantities_that_overflow_when_merged_are_rejected()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => CreateOrder((1, int.MaxValue), (1, int.MaxValue)));
    }

    [Fact]
    public async Task Null_order_line_is_rejected()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _orders.CreateAsync(new CreateOrderRequest("a@test.com", new() { null! }, TestData.Address)));
    }

    [Theory]
    [InlineData("12", "2020")]
    [InlineData("13", "2030")]
    [InlineData("12", "30")]
    [InlineData("", "")]
    public async Task Expired_or_invalid_card_date_is_rejected_before_charge(string month, string year)
    {
        var order = await CreateOrder((1, 1));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _payments.PayAsync(order.Id, ValidCard with { ExpireMonth = month, ExpireYear = year }, "k1"));
        Assert.Equal(0, _provider.ChargeCount);
    }

    [Fact]
    public async Task Card_is_valid_until_the_end_of_its_month()
    {
        var order = await CreateOrder((1, 1));
        var now = DateTime.UtcNow;
        var result = await _payments.PayAsync(order.Id,
            ValidCard with { ExpireMonth = now.Month.ToString("00"), ExpireYear = now.Year.ToString() }, "k1");
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Too_long_idempotency_key_is_rejected_before_charge()
    {
        var order = await CreateOrder((1, 1));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _payments.PayAsync(order.Id, ValidCard, new string('k', 101)));
        Assert.Equal(0, _provider.ChargeCount);
    }

    [Theory]
    [InlineData("0.001")]
    [InlineData("10.005")]
    [InlineData("100000000000000000000")]
    public async Task Price_that_does_not_fit_the_database_is_rejected(string price)
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => _productService.CreateAsync(
            new CreateProductRequest("Kulaklık", decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), 1, null, null, null)));
    }
}
