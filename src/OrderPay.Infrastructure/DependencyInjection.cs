using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OrderPay.Core.Interfaces;
using OrderPay.Core.Services;
using OrderPay.Infrastructure.Caching;
using OrderPay.Infrastructure.Data;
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

        services.Configure<PaymentOptions>(config.GetSection(PaymentOptions.SectionName));
        var provider = config.GetSection(PaymentOptions.SectionName)["Provider"] ?? "Fake";
        if (provider.Equals("Iyzico", StringComparison.OrdinalIgnoreCase))
            services.AddHttpClient<IPaymentProvider, IyzicoPaymentProvider>(c => c.Timeout = TimeSpan.FromSeconds(30));
        else
            services.AddSingleton<IPaymentProvider, FakePaymentProvider>();

        services.AddScoped<ProductService>();
        services.AddScoped<OrderService>();
        services.AddScoped<CouponService>();
        services.AddScoped<PaymentService>();
        services.AddScoped<OrderProcessService>();
        services.AddScoped<AuthService>();

        return services;
    }
}
