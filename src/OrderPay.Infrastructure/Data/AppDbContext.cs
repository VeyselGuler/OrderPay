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

    public DbSet<Coupon> Coupons => Set<Coupon>();
    public DbSet<OrderEvent> OrderEvents => Set<OrderEvent>();
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<OutboxEmail> OutboxEmails => Set<OutboxEmail>();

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
            e.Property(o => o.AccessKey).HasMaxLength(64).IsRequired().HasDefaultValue(string.Empty);
            e.HasOne<User>().WithMany().HasForeignKey(o => o.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(o => new { o.UserId, o.CreatedAt });
            e.Ignore(o => o.CanBePaid);
            e.HasMany(o => o.Items).WithOne().HasForeignKey(i => i.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.Property(o => o.CouponCode).HasMaxLength(30);
            e.Property(o => o.DiscountAmount).HasPrecision(18, 2);
            e.Property(o => o.PartnerName).HasMaxLength(100);
            e.Property(o => o.CommissionAmount).HasPrecision(18, 2);
            e.HasOne<Coupon>().WithMany().HasForeignKey(o => o.CouponId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(o => o.PartnerName);
            e.Property(o => o.Carrier).HasMaxLength(50);
            e.Property(o => o.TrackingNumber).HasMaxLength(50);
            e.OwnsOne(o => o.ShippingAddress, a =>
            {
                a.Property(x => x.FullName).HasMaxLength(100).IsRequired();
                a.Property(x => x.Phone).HasMaxLength(20).IsRequired();
                a.Property(x => x.City).HasMaxLength(50).IsRequired();
                a.Property(x => x.District).HasMaxLength(50).IsRequired();
                a.Property(x => x.AddressLine).HasMaxLength(300).IsRequired();
            });
            e.HasMany(o => o.Events).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(o => o.Payments).WithOne().HasForeignKey(p => p.OrderId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Coupon>(e =>
        {
            e.Property(c => c.Code).HasMaxLength(30).IsRequired();
            e.HasIndex(c => c.Code).IsUnique();
            e.Property(c => c.DiscountType).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Value).HasPrecision(18, 2);
            e.Property(c => c.MinOrderTotal).HasPrecision(18, 2);
            e.Property(c => c.CommissionRate).HasPrecision(5, 2);
            e.Property(c => c.PartnerName).HasMaxLength(100);
        });

        b.Entity<OrderEvent>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(400);
        });

        b.Entity<User>(e =>
        {
            e.Property(u => u.Email).HasMaxLength(256).IsRequired();
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.FullName).HasMaxLength(100).IsRequired();
            e.Property(u => u.PasswordHash).HasMaxLength(500).IsRequired();
            e.Property(u => u.Role).HasMaxLength(20).IsRequired();
        });

        b.Entity<RefreshToken>(e =>
        {
            e.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasIndex(t => t.FamilyId);
            e.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PasswordResetToken>(e =>
        {
            e.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasIndex(t => t.UserId);
            e.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<OutboxEmail>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(100).IsRequired();
            e.Property(x => x.To).HasMaxLength(256).IsRequired();
            e.Property(x => x.Subject).HasMaxLength(200).IsRequired();
            e.Property(x => x.LastError).HasMaxLength(500);
            // Gönderici sadece bekleyenlere bakar; gönderilmiş binlerce e-posta taramayı yavaşlatmasın.
            e.HasIndex(x => x.NextAttemptAt).HasFilter("[SentAt] IS NULL");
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
            e.Property(p => p.ProviderToken).HasMaxLength(100);
            e.HasIndex(p => p.ProviderToken).IsUnique(); // null olanlar index'e girmez
            e.Property(p => p.PaymentPageUrl).HasMaxLength(500);
            e.Property(p => p.Provider).HasMaxLength(30).IsRequired();
            e.Property(p => p.ProviderPaymentId).HasMaxLength(100);
            e.Property(p => p.Amount).HasPrecision(18, 2);
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.ErrorMessage).HasMaxLength(500);
            e.Property(p => p.CardLastFour).HasMaxLength(4);
        });
    }
}
