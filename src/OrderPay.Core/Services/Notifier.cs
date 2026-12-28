using System.Globalization;
using System.Net;
using System.Text;
using OrderPay.Core.Entities;
using OrderPay.Core.Enums;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

/// <summary>
/// Müşteriye giden e-postalar. Hepsi outbox'a yazılır; gönderilmesi ayrı bir iş.
/// Müşterinin yazdığı her metin (ad, adres, not) HTML'e kodlanarak konur, e-postaya kod sokulamaz.
/// </summary>
public class Notifier
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private readonly IEmailOutbox _outbox;
    private readonly StoreSettings _store;

    public Notifier(IEmailOutbox outbox, StoreSettings store)
    {
        _outbox = outbox;
        _store = store;
    }

    /// <summary>Siparişin durumu from'dan şu anki durumuna geçti. Müşteriyi ilgilendirmeyen geçişlerde bir şey yapmaz.</summary>
    public void OrderChanged(Order order, OrderStatus from, string? note = null)
    {
        var (subject, body) = order.Status switch
        {
            OrderStatus.Paid => ("Siparişini aldık", "Ödemen alındı, siparişini hazırlamaya başlıyoruz." + Items(order)),
            OrderStatus.Shipped => ("Siparişin kargoda",
                $"Siparişin {E(order.Carrier)} ile yola çıktı. Takip numarası: <strong>{E(order.TrackingNumber)}</strong>"),
            OrderStatus.Delivered when from == OrderStatus.ReturnRequested => ("İade isteğin hakkında",
                $"İade isteğini kabul edemedik. Açıklama: {E(note)}"),
            OrderStatus.Delivered => ("Siparişin teslim edildi",
                $"Siparişin teslim edildi. Bir sorun olursa {OrderRules.ReturnDays} gün içinde sipariş sayfasından iade isteyebilirsin."),
            // Ödenmemiş siparişin iptalinde müşteriye söylenecek yeni bir şey yok.
            OrderStatus.Cancelled when from is OrderStatus.Paid or OrderStatus.Preparing => ("Siparişin iptal edildi",
                $"Siparişin iptal edildi. {Money(order.TotalAmount)} ödemen kartına iade ediliyor; bankana göre birkaç gün sürebilir."),
            OrderStatus.ReturnRequested => ("İade isteğini aldık", "İade isteğini aldık. İnceleyip sana haber vereceğiz."),
            OrderStatus.Returned => ("İaden onaylandı",
                $"İaden onaylandı. {Money(order.TotalAmount)} kartına iade ediliyor; bankana göre birkaç gün sürebilir."),
            _ => (null, null)
        };
        if (subject is null)
            return;

        var link = $"{_store.BaseUrl.TrimEnd('/')}/siparis/{order.Id}?anahtar={order.AccessKey}";
        Add($"order-{order.Id}-{order.Status}-{order.Events.Count}", order.CustomerEmail,
            $"{subject} ({order.OrderNumber})",
            $"<p>{body}</p><p>Sipariş numaran: <strong>{E(order.OrderNumber)}</strong></p>" + Button(link, "Siparişi görüntüle"));
    }

    public void PasswordReset(User user, string token, TimeSpan validFor)
    {
        var link = $"{_store.BaseUrl.TrimEnd('/')}/Account/ResetPassword?token={token}";
        Add($"reset-{user.Id}-{Guid.NewGuid():N}", user.Email, "Şifre sıfırlama",
            $"<p>Merhaba {E(user.FullName)},</p><p>Şifreni sıfırlamak için aşağıdaki bağlantıya {validFor.TotalMinutes:0} dakika içinde tıkla. " +
            "Bağlantı bir kez kullanılabilir.</p>" + Button(link, "Yeni şifre belirle") +
            "<p>Bu isteği sen yapmadıysan bu e-postayı yok say; şifren değişmez.</p>");
    }

    public void VerifyEmail(User user, string token, TimeSpan validFor)
    {
        var link = $"{_store.BaseUrl.TrimEnd('/')}/Account/VerifyEmail?token={token}";
        Add($"verify-{Guid.NewGuid():N}", user.Email, "E-postanı doğrula",
            $"<p>Merhaba {E(user.FullName)},</p><p>Hesabını tamamlamak için e-posta adresini doğrula. Bağlantı {validFor.TotalHours:0} saat geçerli.</p>" +
            Button(link, "E-postamı doğrula") +
            "<p>Daha önce bu adresle üye olmadan sipariş verdiysen, doğrulayınca o siparişler de hesabında görünür.</p>" +
            "<p>Hesabı sen açmadıysan bu e-postayı yok say.</p>");
    }

    public void PasswordChanged(User user) =>
        Add($"changed-{user.Id}-{Guid.NewGuid():N}", user.Email, "Şifren değiştirildi",
            $"<p>Merhaba {E(user.FullName)},</p><p>Hesabının şifresi az önce değiştirildi ve tüm cihazlarda oturumun kapatıldı.</p>" +
            "<p>Bunu sen yapmadıysan hemen şifremi unuttum ile yeni şifre belirle ve bize yaz.</p>");

    private void Add(string key, string to, string subject, string content) => _outbox.Add(new OutboxEmail
    {
        Key = key,
        To = to,
        Subject = $"{_store.Name}: {subject}",
        HtmlBody = $"""<div style="font-family:Arial,sans-serif;max-width:560px;color:#222"><h2 style="color:#3949ab">{E(_store.Name)}</h2>{content}<p style="color:#888;font-size:12px">Bu e-posta otomatik gönderildi.</p></div>"""
    });

    private static string Items(Order order)
    {
        var sb = new StringBuilder("<table style=\"border-collapse:collapse;margin-top:12px\">");
        foreach (var i in order.Items)
            sb.Append($"<tr><td style=\"padding:4px 12px 4px 0\">{E(i.ProductName)} × {i.Quantity}</td><td style=\"text-align:right\">{Money(i.LineTotal)}</td></tr>");
        if (order.DiscountAmount > 0)
            sb.Append($"<tr><td style=\"padding:4px 12px 4px 0\">İndirim ({E(order.CouponCode)})</td><td style=\"text-align:right\">-{Money(order.DiscountAmount)}</td></tr>");
        sb.Append($"<tr><td style=\"padding:4px 12px 4px 0\"><strong>Toplam</strong></td><td style=\"text-align:right\"><strong>{Money(order.TotalAmount)}</strong></td></tr></table>");
        if (order.ShippingAddress is { } a)
            sb.Append($"<p>Teslimat: {E(a.FullName)}, {E(a.AddressLine)}, {E(a.District)} / {E(a.City)}</p>");
        return sb.ToString();
    }

    private static string Button(string url, string text) =>
        $"""<p><a href="{E(url)}" style="background:#3949ab;color:#fff;padding:10px 18px;border-radius:6px;text-decoration:none;display:inline-block">{text}</a></p>""";

    private static string Money(decimal amount) => amount.ToString("C2", Tr);
    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
}
