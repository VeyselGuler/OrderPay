# Yol haritası

Hedef: OrderPay'i bir mağazanın gerçekten kullanabileceği bir ürüne dönüştürmek.
Her adım tek başına çalışır durumda biter. Sıra, "bu olmadan satılamaz" mantığıyla belirlendi.

| # | Adım | Neden gerekli | Durum |
|---|---|---|---|
| 1 | **Vitrin:** kategori, açıklama, görsel, arama, sıralama, ürün detayı, yeni tasarım; migration'a geçiş | Müşteri ürünü tanımadan almaz; şema veri kaybetmeden büyüyebilmeli | ✅ |
| 2 | **Ürün yönetimi:** düzenleme, stok güncelleme, satıştan kaldırma, görsel yükleme | Mağaza sahibi yazılımcıya ihtiyaç duymadan ürünlerini yönetmeli | ✅ |
| 2b | **Eşzamanlı satış:** aynı ürünü aynı anda alan iki müşteriden ikincisinin ödemesi, stok yeterli olsa bile iade ediliyor; stok düşümü yeniden denenmeli | Kalabalıkta satış kaybettirir | Sırada |
| 3 | **Üyelik ve erişim güvenliği:** ASP.NET Identity, hash'li şifre, "Siparişlerim"; sipariş bilgisini sadece sahibi ve admin görsün; giriş ve ödemede rate limiting | Sipariş sorgusu şu an herkese açık, admin şifresi ayar dosyasında | |
| 4 | **Sipariş süreci:** teslimat adresi, hazırlanıyor / kargoda / teslim edildi, takip no, iptal ve iade | Ödeme alınan siparişin müşteriye ulaşması gerekiyor | |
| 5 | **Kupon ve komisyon:** indirim kuponu, kullanım limiti, satış ortağı komisyonu | Kampanya yapabilmek | |
| 6 | **Gerçek ödeme:** 3D Secure, sağlayıcının ödeme formu, webhook ile mutabakat, yarım kalan ödemelerin kapatılması | Kart bilgisi bizim sunucudan geçmemeli | |
| 7 | **Bildirim:** sipariş e-postaları, outbox ve arka plan işi | Müşteri siparişinden haberdar olmalı | |
| 8 | **Yönetim paneli özeti:** ciro, en çok satan, azalan stok | Mağaza sahibinin günlük ihtiyacı | |
| 9 | **Yasal sayfalar:** KVKK, mesafeli satış sözleşmesi, iade koşulları | Türkiye'de satış için gerekli, metinleri bir hukukçu onaylamalı | |
| 10 | **Canlıya alma:** CI, web için Docker, entegrasyon testleri, loglama, yedek, gizli anahtar yönetimi, demo adresi | Paylaşılabilir ve izlenebilir bir ürün | |
