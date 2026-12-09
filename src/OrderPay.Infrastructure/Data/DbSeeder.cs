using Microsoft.EntityFrameworkCore;
using OrderPay.Core.Entities;

namespace OrderPay.Infrastructure.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(AppDbContext db)
    {
        if (await db.Products.AnyAsync())
            return;

        db.Products.AddRange(
            new Product { Name = "Mekanik Klavye", Price = 1899.90m, Stock = 25 },
            new Product { Name = "Kablosuz Mouse", Price = 649.50m, Stock = 40 },
            new Product { Name = "27\" Monitör", Price = 7499.00m, Stock = 8 },
            new Product { Name = "USB-C Hub", Price = 899.00m, Stock = 3 });

        await db.SaveChangesAsync();
    }
}
