using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OrderPay.Core.Interfaces;
using OrderPay.Core.Services;
using OrderPay.Infrastructure.Caching;
using OrderPay.Infrastructure.Data;
using OrderPay.Infrastructure.Email;
using OrderPay.Infrastructure.Payments;
using OrderPay.Infrastructure.Repositories;
using OrderPay.Infrastructure.Security;
using OrderPay.Infrastructure.Storage;

namespace OrderPay.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<AppDbContext>(opt =>
            opt.UseSqlServer(config.GetConnectionString("Default"),
                sql => sql.EnableRetryOnFailure(maxRetryCount: 5)));

        // Redis bağlantısı verilmişse Redis, verilmemişse bellek içi distributed cache.
        var redis = config.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redis))
            services.AddStackExchangeRedisCache(o => { o.Configuration = redis; o.InstanceName = "orderpay:"; });
        else
            services.AddDistributedMemoryCache();

        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<ICouponRepository, CouponRepository>();
        services.AddScoped<IPaymentTransactionRepository, PaymentTransactionRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddSingleton<ICacheService, DistributedCacheService>();

        services.AddSingleton<LocalImageStorage>();
        services.AddSingleton<IImageStorage>(sp => sp.GetRequiredService<LocalImageStorage>());

        AddPayments(services, config.GetSection(PaymentOptions.SectionName));

        // --- E-posta: outbox + arka planda gönderim ---
        services.AddSingleton(config.GetSection(StoreSettings.SectionName).Get<StoreSettings>() ?? new StoreSettings());
        services.Configure<EmailOptions>(config.GetSection(EmailOptions.SectionName));
        if (string.IsNullOrWhiteSpace(config[$"{EmailOptions.SectionName}:SmtpHost"]))
            services.AddSingleton<IEmailSender, LogEmailSender>();
        else
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddScoped<IEmailOutbox, EfEmailOutbox>();
        services.AddScoped<Notifier>();
        services.AddHostedService<OutboxDispatcher>();
        services.AddScoped<IDashboardQueries, DashboardQueries>();
        services.AddScoped<DashboardService>();

        services.AddScoped<ProductService>();
        services.AddScoped<OrderService>();
        services.AddScoped<CouponService>();
        services.AddScoped<PaymentCompletionService>();
        services.AddScoped<PaymentService>();
        services.AddScoped<HostedPaymentService>();
        services.AddScoped<OrderProcessService>();
        services.AddScoped<AuthService>();

        return services;
    }

    private static void AddPayments(IServiceCollection services, IConfigurationSection section)
    {
        services.Configure<PaymentOptions>(section);
        var options = section.Get<PaymentOptions>() ?? new PaymentOptions();

        if (options.Provider.Equals("Fake", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IPaymentProvider, FakePaymentProvider>();
            return;
        }

        // Yanlış yazılmış bir ayarla canlıda sessizce sahte ödemeye düşmektense hiç açılmamak daha iyi.
        if (!options.Provider.Equals("Iyzico", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Payment:Provider geçersiz: '{options.Provider}'. 'Fake' veya 'Iyzico' olmalı.");
        if (options.Iyzico.ApiKey.Length == 0 || options.Iyzico.SecretKey.Length == 0 || options.Iyzico.CallbackUrl.Length == 0)
            throw new InvalidOperationException(
                "iyzico için Payment:Iyzico:ApiKey, SecretKey ve CallbackUrl gerekli. Anahtarları koda değil user-secrets'a yaz.");

        services.AddHttpClient<IPaymentProvider, IyzicoPaymentProvider>(c => c.Timeout = TimeSpan.FromSeconds(12));
        services.AddHostedService<PaymentReconciler>();
    }
}
