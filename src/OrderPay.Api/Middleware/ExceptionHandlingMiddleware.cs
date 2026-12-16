using Microsoft.AspNetCore.Mvc;
using OrderPay.Core.Exceptions;

namespace OrderPay.Api.Middleware;

/// <summary>
/// Tüm hataları tek yerde yakalar ve standart ProblemDetails (RFC 7807) formatında döner.
/// Böylece controller'larda try/catch tekrarı olmaz ve beklenmeyen hatalarda iç detay sızmaz.
/// </summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            var (status, title) = ex switch
            {
                NotFoundException => (StatusCodes.Status404NotFound, "Bulunamadı"),
                BusinessRuleException => (StatusCodes.Status400BadRequest, "İşlem yapılamadı"),
                ConcurrencyException => (StatusCodes.Status409Conflict, "Çakışma"),
                PaymentProviderException => (StatusCodes.Status503ServiceUnavailable, "Ödeme sağlayıcısına ulaşılamadı"),
                _ => (StatusCodes.Status500InternalServerError, "Beklenmeyen bir hata oluştu")
            };

            if (status == StatusCodes.Status500InternalServerError)
                _logger.LogError(ex, "İşlenmeyen hata: {Path}", context.Request.Path);

            else if (status == StatusCodes.Status503ServiceUnavailable)
                _logger.LogWarning(ex, "Ödeme sağlayıcısı hatası: {Path}", context.Request.Path);

            var problem = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = status == StatusCodes.Status500InternalServerError ? null : ex.Message,
                Instance = context.Request.Path
            };
            problem.Extensions["traceId"] = context.TraceIdentifier;

            context.Response.StatusCode = status;
            await context.Response.WriteAsJsonAsync(problem);
        }
    }
}
