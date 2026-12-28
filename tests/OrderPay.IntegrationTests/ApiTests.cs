using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using Xunit;

namespace OrderPay.IntegrationTests;

[Collection(ApiCollection.Name)]
public class ApiTests(ApiFactory factory)
{
    private async Task<int> NewProductAsync(int stock, decimal price = 100m) =>
        await factory.WithDbAsync(async db =>
        {
            var product = new Product { Name = $"Test ürünü {Guid.NewGuid():N}"[..30], Price = price, Stock = stock };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            return product.Id;
        });

    private Task<int> StockOfAsync(int productId) =>
        factory.WithDbAsync(db => db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.Stock).SingleAsync());

    [Fact]
    public async Task Health_reports_each_dependency_and_echoes_the_correlation_id()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "test-istek-0001");

        var response = await client.GetAsync("health/ready");
        var body = await response.ReadAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", body.GetProperty("checks").GetProperty("database").GetProperty("status").GetString());
        Assert.Equal("test-istek-0001", response.Headers.GetValues("X-Correlation-ID").Single());
    }

    [Fact]
    public async Task Error_response_carries_the_same_trace_id_as_the_header_and_unsafe_ids_are_replaced()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "<script>fake log line</script>");

        var response = await client.PostAsJsonAsync("api/auth/verify-email", new { token = "yanlis" });
        var header = response.Headers.GetValues("X-Correlation-ID").Single();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(header, (await response.ReadAsync()).GetProperty("traceId").GetString());
        Assert.DoesNotContain("fake", header);
    }

    [Fact]
    public async Task Same_payment_sent_in_parallel_charges_once()
    {
        var email = Api.NewEmail();
        var client = await factory.SignedInAsync(email);
        var order = await (await client.CreateOrderAsync(email, await NewProductAsync(stock: 5))).ReadAsync();
        var orderId = order.GetProperty("id").GetInt32();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.PayAsync(orderId, $"key-{orderId}")));

        // İstekler aynı anda: biri ödemeyi yapar, diğerleri ya ilk sonucu tekrar alır ya da "işleniyor" (409) görür.
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        var payments = await factory.WithDbAsync(db => db.PaymentTransactions.CountAsync(p => p.OrderId == orderId && p.Status == PaymentStatus.Success));
        Assert.Equal(1, payments);
    }

    [Fact]
    public async Task Last_item_bought_by_many_at_once_is_sold_once_and_stock_never_goes_negative()
    {
        var productId = await NewProductAsync(stock: 1);
        var buyers = await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
        {
            var client = factory.CreateClient();
            var email = Api.NewEmail();
            var order = await (await client.CreateOrderAsync(email, productId)).ReadAsync();
            return (client, id: order.GetProperty("id").GetInt32(), key: order.GetProperty("accessKey").GetString());
        }));

        var results = await Task.WhenAll(buyers.Select(b => b.client.PayAsync(b.id, $"pay-{b.id}", b.key)));

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(0, await StockOfAsync(productId));
        // Stok tükendiği için ödemesi alınan ama sipariş tamamlanamayan olursa parası iade edilmiş olmalı.
        var orderIds = buyers.Select(b => b.id).ToList();
        var paidOrders = await factory.WithDbAsync(db => db.Orders.CountAsync(o => orderIds.Contains(o.Id) && o.Status == OrderStatus.Paid));
        Assert.Equal(1, paidOrders);
    }

    [Fact]
    public async Task Verifying_email_moves_earlier_guest_orders_into_the_account()
    {
        var email = Api.NewEmail();
        var productId = await NewProductAsync(stock: 5);
        var guestOrder = await (await factory.CreateClient().CreateOrderAsync(email.ToUpperInvariant(), productId)).ReadAsync();
        var client = await factory.SignedInAsync(email);
        Assert.Empty(await client.GetFromJsonAsync<List<object>>("api/orders/mine", Api.Json) ?? []);

        var html = await factory.WithDbAsync(db => db.OutboxEmails.Where(e => e.To == email && e.Subject.Contains("doğrula"))
            .Select(e => e.HtmlBody).SingleAsync());
        var token = Regex.Match(html, "token=([0-9A-F]+)").Groups[1].Value;
        var verified = await factory.CreateClient().PostAsJsonAsync("api/auth/verify-email", new { token });
        var again = await factory.CreateClient().PostAsJsonAsync("api/auth/verify-email", new { token });

        Assert.Equal(1, (await verified.ReadAsync()).GetProperty("linkedOrders").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        var mine = await client.GetFromJsonAsync<List<System.Text.Json.JsonElement>>("api/orders/mine", Api.Json);
        Assert.Equal(guestOrder.GetProperty("id").GetInt32(), Assert.Single(mine!).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Order_is_hidden_from_other_users_and_from_wrong_keys()
    {
        var email = Api.NewEmail();
        var owner = await factory.SignedInAsync(email);
        var order = await (await owner.CreateOrderAsync(email, await NewProductAsync(stock: 5))).ReadAsync();
        var id = order.GetProperty("id").GetInt32();

        var stranger = await factory.SignedInAsync(Api.NewEmail());
        var anonymous = factory.CreateClient();
        anonymous.DefaultRequestHeaders.Add("X-Order-Key", new string('0', 32));

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"api/orders/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"api/orders/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"api/orders/{id}")).StatusCode);
    }

    [Fact]
    public async Task Reusing_a_refresh_token_ends_the_whole_session()
    {
        var client = factory.CreateClient();
        var email = Api.NewEmail();
        var first = await (await client.PostAsJsonAsync("api/auth/register",
            new { fullName = "Test", email, password = "gizli-sifre-1" })).ReadAsync();
        var stolen = first.GetProperty("refreshToken").GetString();

        var rotated = await (await client.PostAsJsonAsync("api/auth/refresh", new { refreshToken = stolen })).ReadAsync();
        var replay = await client.PostAsJsonAsync("api/auth/refresh", new { refreshToken = stolen });
        var afterReplay = await client.PostAsJsonAsync("api/auth/refresh",
            new { refreshToken = rotated.GetProperty("refreshToken").GetString() });

        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReplay.StatusCode); // çalınan token tekrar gelince yenisi de iptal
    }
}
