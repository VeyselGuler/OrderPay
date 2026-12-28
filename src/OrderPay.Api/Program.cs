using System.Text.Json.Serialization;
using System.Reflection;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using OrderPay.Api.Auth;
using OrderPay.Api.Health;
using OrderPay.Api.Middleware;
using OrderPay.Core.Services;
using OrderPay.Infrastructure;
using OrderPay.Infrastructure.Data;
using OrderPay.Infrastructure.Storage;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);

// --- Loglar: her satırda isteğin takip numarası (CorrelationId) olsun. Canlıda JSON: log toplayıcı alanlara ayırabilsin. ---
builder.Logging.ClearProviders();
if (builder.Environment.IsDevelopment())
    builder.Logging.AddSimpleConsole(o => { o.IncludeScopes = true; o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
else
    builder.Logging.AddJsonConsole(o => { o.IncludeScopes = true; o.UseUtcTimestamp = true; });

// --- Kimlik doğrulama (JWT) ---
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection(AdminOptions.SectionName));
var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key en az 32 karakter olmalı.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton<OrderPay.Core.Interfaces.IAccessTokenIssuer, JwtIssuer>();

// --- İstek sınırı: giriş, kayıt ve ödeme uçlarına IP başına dakikada en fazla N istek ---
// Mağaza tüm müşteriler adına tek IP'den geldiği için sınır geniş; müşteri başına dar sınır mağazanın kendisinde.
var sensitivePerMinute = builder.Configuration.GetValue("RateLimit:SensitivePerMinute", 100);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(RateLimits.Sensitive, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = sensitivePerMinute, Window = TimeSpan.FromMinutes(1) }));
});

// --- API + Swagger ---
builder.Services.AddControllers()
    // Enum'lar JSON'da sayı (0,1,2) yerine okunur metin olarak döner: "Paid", "PaymentFailed"...
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "OrderPay API",
        Version = "v1",
        Description = "Sipariş ve ödeme API'si: idempotent ödeme, stok tutarlılığı, iyzico entegrasyonu, Redis cache."
    });

    var scheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
    };
    c.AddSecurityDefinition("Bearer", scheme);
    c.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = Array.Empty<string>() });

    var xml = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
    if (File.Exists(xml)) c.IncludeXmlComments(xml);
});

// /health/live: süreç ayakta mı (bağımlılıklara bakmaz). /health/ready: trafik almaya hazır mı.
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
    .AddCheck<CacheHealthCheck>("cache", tags: ["ready"])
    .AddCheck<EmailOutboxHealthCheck>("email", tags: ["ready"]);

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseSwagger();
app.UseSwaggerUI();

// Yüklenen ürün görselleri. Dosya adı her yüklemede değiştiği için tarayıcı kalıcı olarak saklayabilir.
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(app.Services.GetRequiredService<LocalImageStorage>().Folder),
    RequestPath = LocalImageStorage.UrlPrefix.TrimEnd('/'),
    OnPrepareResponse = c =>
    {
        c.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        c.Context.Response.Headers.XContentTypeOptions = "nosniff";
    }
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
var ready = new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready"), ResponseWriter = HealthResponse.WriteAsync };
app.MapHealthChecks("/health/ready", ready);
app.MapHealthChecks("/health", ready);
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

await InitializeDatabaseAsync(app);

app.Run();

// Docker'da SQL Server API'den geç ayağa kalkabilir; birkaç kez deneyip şemayı günceller.
static async Task InitializeDatabaseAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    for (var attempt = 1; attempt <= 10; attempt++)
    {
        try
        {
            await DatabaseInitializer.InitializeAsync(db);
            var admin = scope.ServiceProvider.GetRequiredService<IOptions<AdminOptions>>().Value;
            await scope.ServiceProvider.GetRequiredService<AuthService>().EnsureAdminAsync(admin.Email, admin.Password);
            logger.LogInformation("Veritabanı hazır.");
            return;
        }
        catch (Exception ex) when (attempt < 10)
        {
            logger.LogWarning("Veritabanına bağlanılamadı ({Attempt}/10): {Message}", attempt, ex.Message);
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
    }
}

// Entegrasyon testlerinde WebApplicationFactory<Program> kullanılabilsin diye.
public partial class Program { }
