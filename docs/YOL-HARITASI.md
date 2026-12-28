# Yol haritası

Hedef: OrderPay'i bir mağazanın gerçekten kullanabileceği bir ürüne dönüştürmek.
Her adım tek başına çalışır durumda biter. Sıra, "bu olmadan satılamaz" mantığıyla belirlendi.

| # | Adım | Neden gerekli | Durum |
|---|---|---|---|
| 1 | **Vitrin:** kategori, açıklama, görsel, arama, sıralama, ürün detayı, yeni tasarım; migration'a geçiş | Müşteri ürünü tanımadan almaz; şema veri kaybetmeden büyüyebilmeli | ✅ |
| 2 | **Ürün yönetimi:** düzenleme, stok güncelleme, satıştan kaldırma, görsel yükleme | Mağaza sahibi yazılımcıya ihtiyaç duymadan ürünlerini yönetmeli | ✅ |
| 2b | **Eşzamanlı satış:** stok koşullu tek `UPDATE` ile düşer; aynı ürünü aynı anda alan müşterilerin ödemesi boşuna iade edilmez | Kalabalıkta satış kaybettiriyordu | ✅ |
| 3 | **Üyelik ve erişim güvenliği:** kayıt ve giriş, hash'li şifre, refresh token, "Siparişlerim"; sipariş bilgisini sadece sahibi ve admin görsün; giriş ve ödemede rate limiting | Sipariş sorgusu herkese açıktı, admin şifresi ayar dosyasından kontrol ediliyordu | ✅ |
| 4 | **Sipariş süreci:** teslimat adresi, hazırlanıyor / kargoda / teslim edildi, takip no, iptal ve iade | Ödeme alınan siparişin müşteriye ulaşması gerekiyor | ✅ |
| 5 | **Kupon ve komisyon:** indirim kuponu, kullanım limiti, satış ortağı komisyonu | Kampanya yapabilmek | ✅ |
| 6 | **Gerçek ödeme:** 3D Secure, sağlayıcının ödeme formu, webhook ile mutabakat, yarım kalan ödemelerin kapatılması | Kart bilgisi bizim sunucudan geçmemeli | ✅ (iyzico test ortamında denendi) |
| 7 | **Bildirim:** sipariş e-postaları, e-posta doğrulama, şifremi unuttum, outbox ve arka plan işi | Müşteri siparişinden haberdar olmalı | ✅ |
| 8 | **Yönetim paneli özeti:** ciro, en çok satan, azalan stok | Mağaza sahibinin günlük ihtiyacı | ✅ |
| 9 | **Yasal sayfalar:** KVKK, mesafeli satış sözleşmesi, iade koşulları | Türkiye'de satış için gerekli, metinleri bir hukukçu onaylamalı | |
| 10 | **Canlıya alma:** ~~CI~~ ✅, ~~entegrasyon testleri~~ ✅, ~~sağlık kontrolü ve izlenebilir loglar~~ ✅, ~~web için Docker~~ ✅, ~~gizli anahtar yönetimi~~ ✅, yedek, demo adresi | Paylaşılabilir ve izlenebilir bir ürün | Kısmen |
