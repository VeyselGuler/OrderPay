using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace OrderPay.Infrastructure.Data;

/// <summary>Veritabanını bekleyen migration'larla güncel şemaya getirir ve boşsa örnek ürünleri ekler.</summary>
public static class DatabaseInitializer
{
    public static async Task InitializeAsync(AppDbContext db, CancellationToken ct = default)
    {
        await BaselineLegacyDatabaseAsync(db, ct);
        await db.Database.MigrateAsync(ct);
        await DbSeeder.SeedAsync(db);
    }

    /// <summary>
    /// İlk sürüm tabloları EnsureCreated ile oluşturuyordu; o veritabanlarında migration geçmişi yok.
    /// Doğrudan Migrate çağrılırsa EF tabloları yeniden oluşturmaya çalışıp hata verir. Bu yüzden ilk migration
    /// "zaten uygulanmış" olarak işaretlenir (baseline); mevcut veriler silinmeden sonraki migration'lar çalışır.
    /// </summary>
    private static async Task BaselineLegacyDatabaseAsync(AppDbContext db, CancellationToken ct)
    {
        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(ct) || !await creator.HasTablesAsync(ct))
            return; // Sıfırdan kurulum: tüm migration'lar normal şekilde çalışır.

        var history = db.GetService<IHistoryRepository>();
        if (await history.ExistsAsync(ct))
            return;

        var initial = db.Database.GetMigrations().First();
        var sql = history.GetCreateIfNotExistsScript()
                  + history.GetInsertScript(new HistoryRow(initial, ProductInfo.GetVersion()));
        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }
}
