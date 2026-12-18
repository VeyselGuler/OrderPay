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
            new Product
            {
                Name = "Mekanik Klavye",
                Category = "Klavye",
                Price = 1899.90m,
                Stock = 25,
                Description = "Mekanik tuşlu, tam boy masaüstü klavye. Uzun yazım seansları için net ve dengeli tuş hissi."
            },
            new Product
            {
                Name = "Kablosuz Mouse",
                Category = "Mouse",
                Price = 649.50m,
                Stock = 40,
                Description = "Kablosuz bağlantılı, günlük kullanım ve ofis için hafif mouse."
            },
            new Product
            {
                Name = "27\" Monitör",
                Category = "Monitör",
                Price = 7499.00m,
                Stock = 8,
                Description = "27 inç ekranlı masaüstü monitör. Kod, tablo ve tarayıcıyı yan yana açmak için geniş çalışma alanı."
            },
            new Product
            {
                Name = "USB-C Hub",
                Category = "Aksesuar",
                Price = 899.00m,
                Stock = 3,
                Description = "Tek USB-C girişinden birden fazla cihaz bağlamak için çoklayıcı."
            });

        await db.SaveChangesAsync();
    }
}
