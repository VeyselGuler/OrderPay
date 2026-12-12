using Microsoft.EntityFrameworkCore;
using OrderPay.Core.Entities;

namespace OrderPay.Infrastructure.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Product>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(200).IsRequired();
            e.Property(p => p.Description).HasMaxLength(2000).IsRequired();
            e.Property(p => p.Category).HasMaxLength(60).IsRequired().HasDefaultValue(Product.DefaultCategory);
            e.Property(p => p.ImageUrl).HasMaxLength(500);
            e.Property(p => p.Price).HasPrecision(18, 2);
            e.Property(p => p.RowVersion).IsRowVersion();
            e.HasIndex(p => p.IsActive);
        });

        b.Entity<Order>(e =>
        {
            e.Property(o => o.OrderNumber).HasMaxLength(40).IsRequired();
            e.HasIndex(o => o.OrderNumber).IsUnique();
            e.Property(o => o.CustomerEmail).HasMaxLength(256).IsRequired();
            e.Property(o => o.TotalAmount).HasPrecision(18, 2);
            e.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(o => o.RowVersion).IsRowVersion();
            e.Ignore(o => o.CanBePaid);
            e.HasMany(o => o.Items).WithOne().HasForeignKey(i => i.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(o => o.Payments).WithOne().HasForeignKey(p => p.OrderId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<OrderItem>(e =>
        {
            e.Property(i => i.ProductName).HasMaxLength(200).IsRequired();
            e.Property(i => i.UnitPrice).HasPrecision(18, 2);
            e.Ignore(i => i.LineTotal);
        });

        b.Entity<PaymentTransaction>(e =>
        {
            // Veritabanı seviyesinde de garanti: aynı anahtarla ikinci kayıt atılamaz.
            e.HasIndex(p => p.IdempotencyKey).IsUnique();
            e.Property(p => p.IdempotencyKey).HasMaxLength(100).IsRequired();
            e.Property(p => p.Provider).HasMaxLength(30).IsRequired();
            e.Property(p => p.ProviderPaymentId).HasMaxLength(100);
            e.Property(p => p.Amount).HasPrecision(18, 2);
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.ErrorMessage).HasMaxLength(500);
            e.Property(p => p.CardLastFour).HasMaxLength(4);
        });
    }
}
