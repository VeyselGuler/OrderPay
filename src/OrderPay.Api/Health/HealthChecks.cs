using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OrderPay.Infrastructure.Data;

namespace OrderPay.Api.Health;

/// <summary>Veritabanı yoksa API sipariş alamaz: Unhealthy (503). Yük dengeleyici bu kopyaya trafik göndermemeli.</summary>
public class DatabaseHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("SQL Server'a bağlanılamıyor.");
}

/// <summary>
/// Cache düşerse API yavaşlar ama çalışır (ürünler veritabanından okunur): Degraded (200).
/// Alarm kurulur ama kopya trafikten çıkarılmaz.
/// </summary>
public class CacheHealthCheck(IDistributedCache cache) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await cache.GetAsync("health-check", timeout.Token);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Degraded("Cache'e ulaşılamıyor, ürünler veritabanından okunuyor.", ex);
        }
    }
}

/// <summary>Uzun süredir gönderilemeyen e-posta varsa SMTP sorunu vardır: Degraded. Siparişler etkilenmez.</summary>
public class EmailOutboxHealthCheck(AppDbContext db) : IHealthCheck
{
    public static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(15);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var limit = DateTime.UtcNow - MaxDelay;
        var stuck = await db.OutboxEmails.CountAsync(e => e.SentAt == null && e.CreatedAt < limit, ct);
        return stuck == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded($"{stuck} e-posta {MaxDelay.TotalMinutes:0} dakikadan uzun süredir gönderilemedi.",
                data: new Dictionary<string, object> { ["stuckEmails"] = stuck });
    }
}

public static class HealthResponse
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Her kontrolün durumunu ve süresini yazar. Hata ayrıntısı (exception) dışarı verilmez.</summary>
    public static Task WriteAsync(HttpContext http, HealthReport report)
    {
        http.Response.ContentType = "application/json";
        return http.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            totalMs = (int)report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.ToDictionary(e => e.Key, e => new
            {
                status = e.Value.Status.ToString(),
                description = e.Value.Description,
                ms = (int)e.Value.Duration.TotalMilliseconds
            })
        }, Json));
    }
}
