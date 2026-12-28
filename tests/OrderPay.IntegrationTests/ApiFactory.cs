using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OrderPay.Infrastructure.Data;
using Testcontainers.MsSql;
using Xunit;

namespace OrderPay.IntegrationTests;

/// <summary>
/// API'yi bellekte, gerçek bir SQL Server'a (Docker'da, Testcontainers) bağlı çalıştırır.
/// Birim testlerindeki sahte sınıfların gösteremediğini burada görürüz: migration'lar gerçekten uygulanıyor mu,
/// koşullu UPDATE'ler ve unique index'ler aynı anda gelen isteklerde gerçekten koruyor mu.
/// Tüm testler tek konteyneri paylaşır; her test kendi rastgele e-postası ve ürünüyle çalışır.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public async Task InitializeAsync()
    {
        await _sql.StartAsync();
        _ = Services; // API'yi başlat: migration'lar ve admin hesabı burada oluşur.
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _sql.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", _sql.GetConnectionString().Replace("Database=master", "Database=OrderPayTests"));
        builder.UseSetting("ConnectionStrings:Redis", "");      // bellek içi cache
        builder.UseSetting("Email:SmtpHost", "");               // e-postalar loga; içerik outbox tablosundan okunur
        builder.UseSetting("Payment:Provider", "Fake");
        builder.UseSetting("RateLimit:SensitivePerMinute", "100000");
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}

public static class Api
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string NewEmail() => $"it{Guid.NewGuid():N}"[..14] + "@test.local";

    public static object Address => new
    {
        fullName = "Ayşe Yılmaz",
        phone = "05321234567",
        city = "İstanbul",
        district = "Kadıköy",
        addressLine = "Moda Cad. No: 1"
    };

    public static object Card => new
    {
        cardHolderName = "Ayse Yilmaz",
        cardNumber = "5528790000000008",
        expireMonth = "12",
        expireYear = "2099",
        cvc = "123"
    };

    public static async Task<JsonElement> ReadAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Json);

    public static async Task<HttpClient> SignedInAsync(this ApiFactory factory, string email, string password = "gizli-sifre-1")
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("api/auth/register", new { fullName = "Test Kullanıcı", email, password });
        response.EnsureSuccessStatusCode();
        var token = (await response.ReadAsync()).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static async Task<HttpResponseMessage> CreateOrderAsync(this HttpClient client, string email, int productId, int quantity = 1) =>
        await client.PostAsJsonAsync("api/orders", new
        {
            customerEmail = email,
            items = new[] { new { productId, quantity } },
            shippingAddress = Address
        });

    public static async Task<HttpResponseMessage> PayAsync(this HttpClient client, int orderId, string idempotencyKey, string? orderKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/orders/{orderId}/payments")
        {
            Content = JsonContent.Create(Card)
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (orderKey is not null)
            request.Headers.Add("X-Order-Key", orderKey);
        return await client.SendAsync(request);
    }
}
