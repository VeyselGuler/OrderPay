using OrderPay.Core.Entities;
using OrderPay.Core.Interfaces;
using OrderPay.Infrastructure.Data;

namespace OrderPay.Infrastructure.Email;

public class EfEmailOutbox : IEmailOutbox
{
    private readonly AppDbContext _db;
    public EfEmailOutbox(AppDbContext db) => _db = db;

    public void Add(OutboxEmail email)
    {
        // Transaction yeniden denendiğinde (retry) aynı iş tekrar çalışır; aynı e-posta ikinci kez eklenmesin.
        if (_db.OutboxEmails.Local.Any(e => e.Key == email.Key))
            return;
        _db.OutboxEmails.Add(email);
    }
}
