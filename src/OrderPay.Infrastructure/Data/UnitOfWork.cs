using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Infrastructure.Data;

public class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _db;
    private bool _inTransaction;

    public UnitOfWork(AppDbContext db) => _db = db;

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            // Transaction içindeyken değişiklikler "kaydedildi" sayılmaz; commit başarısız olup iş baştan
            // denenirse (EnableRetryOnFailure) EF aynı değişiklikleri tekrar yazabilsin.
            await _db.SaveChangesAsync(acceptAllChangesOnSuccess: !_inTransaction, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // RowVersion uyuşmadı: kayıt biz okuduktan sonra başka bir istek tarafından değiştirildi.
            throw new ConcurrencyException("Kayıt başka bir işlem tarafından güncellendi, lütfen tekrar deneyin.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // 2601/2627: SQL Server unique index / unique constraint ihlali.
            throw new DuplicateKeyException("Bu kayıt zaten mevcut.");
        }
    }

    public void DiscardChanges()
    {
        foreach (var entry in _db.ChangeTracker.Entries().ToList())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.State = EntityState.Detached;
                    break;
                case EntityState.Modified:
                case EntityState.Deleted:
                    entry.CurrentValues.SetValues(entry.OriginalValues);
                    entry.State = EntityState.Unchanged;
                    break;
            }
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
            _inTransaction = true;
            try
            {
                await work();
                await tx.CommitAsync(ct);
            }
            finally
            {
                _inTransaction = false;
            }
        });
        _db.ChangeTracker.AcceptAllChanges();
    }
}
