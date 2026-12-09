using Microsoft.EntityFrameworkCore;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Infrastructure.Data;

public class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _db;

    public UnitOfWork(AppDbContext db) => _db = db;

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // RowVersion uyuşmadı: kayıt biz okuduktan sonra başka bir istek tarafından değiştirildi.
            throw new ConcurrencyException("Kayıt başka bir işlem tarafından güncellendi, lütfen tekrar deneyin.");
        }
    }

    public async Task ExecuteInTransactionAsync(Func<Task> work, CancellationToken ct = default)
    {
        // InMemory gibi transaction desteklemeyen sağlayıcılarda (testler) doğrudan çalıştır.
        if (!_db.Database.IsRelational())
        {
            await work();
            return;
        }

        // SQL Server retry stratejisi açıkken transaction bu şekilde başlatılmalı.
        var strategy = _db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            await work();
            await tx.CommitAsync(ct);
        });
    }
}
