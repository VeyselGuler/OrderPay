using System.Diagnostics;
using System.Text.RegularExpressions;

namespace OrderPay.Api.Middleware;

/// <summary>
/// Her isteğe bir takip numarası verir. Mağaza (OrderPay.Web) kendi numarasını <c>X-Correlation-ID</c> başlığıyla
/// gönderirse aynısı kullanılır; böylece müşterinin gördüğü hata ile iki uygulamanın logları aynı numarayla bulunur.
/// Numara cevap başlığına, hata cevabına (traceId) ve bu istekte yazılan her log satırına eklenir.
/// </summary>
public partial class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string Header = "X-Correlation-ID";

    public async Task InvokeAsync(HttpContext context)
    {
        // Dışarıdan gelen değer loglara yazılacağı için sadece kısa ve güvenli karakterlere izin verilir (log injection).
        var incoming = context.Request.Headers[Header].ToString();
        var id = SafeId().IsMatch(incoming) ? incoming : Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        context.TraceIdentifier = id;
        context.Response.Headers[Header] = id;

        using var scope = logger.BeginScope("CorrelationId:{CorrelationId}", id);
        var started = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            if (!context.Request.Path.StartsWithSegments("/health"))
                logger.LogInformation("HTTP {Method} {Path} {StatusCode} {ElapsedMs} ms",
                    context.Request.Method, context.Request.Path.Value, context.Response.StatusCode,
                    (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{8,64}$")]
    private static partial Regex SafeId();
}
