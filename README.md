# OrderPay – Sipariş ve Ödeme API'si

[![CI](https://github.com/VeyselGuler/OrderPay/actions/workflows/ci.yml/badge.svg)](https://github.com/VeyselGuler/OrderPay/actions/workflows/ci.yml)

ASP.NET Core 8 ile yazılmış bir e-ticaret sipariş ve ödeme servisi. Asıl odak, gerçek ödeme sistemlerinde
karşılaşılan sorunlar: **çift tahsilatın önlenmesi (idempotency)**, **stok tutarlılığı**, **eşzamanlı istekler**
ve **ödeme alınıp sipariş tamamlanamazsa otomatik iade**.

Bu API'yi kullanan mağaza arayüzü: [OrderPay.Web](https://github.com/VeyselGuler/OrderPay.Web)

[![Mağaza vitrini](https://raw.githubusercontent.com/VeyselGuler/OrderPay.Web/main/docs/images/vitrin.png)](https://github.com/VeyselGuler/OrderPay.Web)

> An ASP.NET Core 8 order & payment API focused on real-world payment problems: idempotent charges,
> stock consistency under concurrency, automatic refunds, iyzico integration, Redis caching and Docker.

## Kısaca

- Aynı ödeme isteği iki kez gelse de **kart bir kez çekilir** (idempotency key + unique index).
- Son ürüne aynı anda gelen siparişlerde **stok eksiye düşmez** (koşullu `UPDATE`, kilit beklemesi yok).
- Para alınıp sipariş tamamlanamazsa **otomatik iade**; iade sağlayıcıda takılırsa kaybolmaz, tekrar denenir.
- **iyzico** entegrasyonu SDK'sız, imza doğrulamalı; müşteri siteye dönmese de ödeme arka planda eşleşir.
- Sipariş e-postaları **outbox** ile: e-posta sunucusu çökse de sipariş durmaz, e-posta sonra gider.
- 127 birim testi ve gerçek SQL Server'la (Testcontainers) çalışan entegrasyon testleri; her push'ta CI.

| Yönetim özeti | Ödeme |
|---|---|
| ![Yönetim özeti](https://raw.githubusercontent.com/VeyselGuler/OrderPay.Web/main/docs/images/yonetim-ozeti.png) | ![Ödeme](https://raw.githubusercontent.com/VeyselGuler/OrderPay.Web/main/docs/images/odeme.png) |
| **Sipariş e-postası** | **Sipariş takibi** |
| ![Sipariş e-postası](https://raw.githubusercontent.com/VeyselGuler/OrderPay.Web/main/docs/images/eposta.png) | ![Sipariş takibi](https://raw.githubusercontent.com/VeyselGuler/OrderPay.Web/main/docs/images/siparis-takip.png) |

## Mimari

```mermaid
flowchart LR
    Web[OrderPay.Web<br/>MVC mağaza] -->|HTTP + JWT| Api
    subgraph API[OrderPay API]
        Api[Api<br/>Controller, middleware] --> Core[Core<br/>iş kuralları, servisler]
        Infra[Infrastructure<br/>EF Core, Redis, iyzico, SMTP] -. arayüzleri uygular .-> Core
    end
    Infra --> SQL[(SQL Server)]
    Infra --> Redis[(Redis)]
    Infra --> Iyzico[iyzico]
    Infra --> Smtp[SMTP / Mailpit]
```

`Core` hiçbir dış pakete bağlı değil; veritabanı, cache ve ödeme sağlayıcısı arayüz arkasında. Testler bu yüzden veritabanı açmadan, sahte sınıflarla çalışıyor.

## Özellikler

### Ödeme

- **Idempotent ödeme:** `Idempotency-Key` başlığı ile aynı istek tekrar gelirse ikinci kez para çekilmez, ilk sonuç döner. Key, karta gitmeden önce `Processing` kaydıyla rezerve edilir ve unique index sayesinde aynı anda gelen ikinci istek karta hiç ulaşmadan 409 alır.
- **Ödeme sağlayıcı soyutlaması:** `Fake` (internet gerektirmez, kart formu bizde) ve **iyzico Ödeme Formu** (SDK'sız, istek ve cevap imzası HMAC-SHA256). iyzico'da kart ve 3D Secure iyzico'nun sayfasındadır, kart bilgisi sunucumuza uğramaz.
- **Mutabakat:** Müşteri öder ama siteye dönmezse sipariş yine tamamlanır. Müşterinin dönüşü, webhook ve arka plan kontrolü aynı ödemeyi bildirebilir; siparişi sadece ilki değiştirir. Bildirimin içeriğine değil, iyzico'ya sorulan sonuca güvenilir.
- **Fiyat güvenliği:** Sipariş tutarı istemciden alınmaz, her zaman veritabanındaki fiyattan hesaplanır.
- **Stok tutarlılığı:** Stok tek bir koşullu `UPDATE` ile düşer (`... SET Stock = Stock - 1 WHERE Stock >= 1`); aynı ürünü aynı anda alan müşteriler birbirini engellemez, stok eksiye inmez. Ödeme alındıktan sonra stok tükenirse ödeme **otomatik iade** edilir.
- **İptal ve iade:** Önce karar, stok ve "iade borcu" tek transaction'da kaydedilir, sonra ödeme sağlayıcısı çağrılır. Böylece aynı anda gelen iki iptal parayı iki kez iade edemez; sağlayıcı cevap vermezse borç `RefundPending` olarak görünür kalır ve tekrar denenebilir.
- **Kupon ve komisyon:** Yüzde veya sabit indirim, alt sepet tutarı, son tarih, kullanım limiti. Son kullanım hakkına aynı anda gelen ödemelerden sadece biri geçer (stokla aynı koşullu `UPDATE`). Satış ortağının komisyonu sipariş anında hesaplanıp siparişe yazılır, iade süresi dolunca kesinleşir.

### Sipariş ve mağaza

- **Sipariş süreci:** Teslimat adresi siparişe kopyalanır. Durumlar (hazırlanıyor, kargoda, teslim edildi, iade) tek bir geçiş tablosundan geçer, adım atlanamaz ve her adım sipariş geçmişine yazılır.
- **E-posta bildirimleri (outbox):** Sipariş ödendi, kargoda, teslim edildi, iptal ve iade e-postaları siparişi değiştiren işlemle aynı transaction'da `OutboxEmails` tablosuna yazılır; arka plandaki iş gönderir. SMTP kapalıysa sipariş yine tamamlanır, e-posta artan aralıklarla tekrar denenir. Misafir, e-postadaki bağlantıyla siparişini başka cihazdan da açabilir.
- **Yönetim özeti:** Son 7/30/90 günün cirosu, ortalama sepet, iptal ve iadeler, günlük ciro, en çok satanlar, stoğu azalanlar ve bekleyen işler. Hesap veritabanında `GROUP BY` ile yapılır.
- **Ürün kataloğu:** Kategori, açıklama, görsel; Türkçe karakterden bağımsız arama ("monitor" → "Monitör"), kategori filtresi ve fiyata göre sıralama.
- **Ürün yönetimi:** Düzenleme, stok, satıştan kaldırma. Admin formu açıkken ürün satılırsa eski stok yeni stoğu ezmez: istemci okuduğu `version`'ı geri gönderir, değiştiyse 409 döner.
- **Güvenli görsel yükleme:** Dosya türü adından değil ilk baytlarından anlaşılır (SVG/HTML reddedilir), dosya adını sunucu üretir, boyut 2 MB ile sınırlı. `IImageStorage` ile S3/Azure Blob'a geçiş tek sınıf.

### Güvenlik

- **Üyelik ve oturum:** Şifreler PBKDF2 ile hash'lenir (ASP.NET Core Identity'nin `PasswordHasher`'ı). 15 dakikalık JWT ve 14 günlük, tek kullanımlık refresh token; kullanılmış token tekrar gelirse o oturumun tüm token'ları iptal edilir. Veritabanında token'ın kendisi değil SHA-256 özeti durur.
- **E-posta doğrulama:** Kayıtta 24 saat geçerli, tek kullanımlık bağlantı gider. Doğrulanınca aynı e-postayla daha önce üye olmadan verilmiş siparişler hesaba bağlanır; doğrulanmadan bağlanmaz, yoksa başkasının adresiyle kayıt olan onun siparişlerini görürdü. Bağlantı mağazada onay butonuyla kullanılır: e-posta servislerinin güvenlik taraması bağlantıyı açsa da harcanmaz.
- **Şifremi unuttum:** 30 dakika geçerli, tek kullanımlık bağlantı; veritabanında sadece özeti durur. Kayıtlı olmayan e-postaya da aynı cevap döner. Şifre değişince tüm oturumlar kapanır.
- **Sipariş gizliliği:** Siparişi sadece sahibi, admin ya da erişim anahtarını (`X-Order-Key`) taşıyan misafir görebilir ve ödeyebilir. Diğer herkese 404 döner.
- **Deneme saldırılarına karşı:** 5 hatalı girişte hesap 15 dakika kilitlenir; giriş, kayıt ve ödemede IP başına istek sınırı vardır (429).

### Altyapı ve kalite

- **Katmanlı mimari (N-Tier):** `Core` (iş kuralları, dış bağımlılık yok) → `Infrastructure` (EF Core, Redis, ödeme sağlayıcıları) → `Api`
- **Redis cache (Cache-Aside):** Ürün listesi Redis'te tutulur, ürün eklenince geçersiz kılınır. Redis yoksa bellek içi cache'e düşer; cache hatası uygulamayı durdurmaz.
- **EF Core migration'ları:** Şema veri kaybetmeden büyür. `EnsureCreated` ile oluşmuş eski veritabanları ilk açılışta baseline alınarak yükseltilir.
- **Merkezi hata yönetimi:** Tüm hatalar RFC 7807 `ProblemDetails` formatında döner (404 / 400 / 409 / 500).
- **Docker Compose:** API, SQL Server, Redis ve Mailpit tek komutla ayağa kalkar.
- **Birim testleri (xUnit):** Ödeme akışının kritik senaryoları test edildi (127 test).
- **Entegrasyon testleri:** API, Docker'da açılan gerçek bir SQL Server'a bağlı çalıştırılır (`WebApplicationFactory` + Testcontainers). Aynı ödemeyi 8 kez aynı anda göndermek, son ürüne 6 müşterinin aynı anda saldırması, çalınan refresh token, e-posta doğrulamayla sipariş bağlama burada gerçek veritabanında denenir.
- **Sağlık kontrolü:** `/health/live` süreç ayakta mı, `/health/ready` veritabanı, cache ve e-posta kuyruğu. Veritabanı yoksa 503 (trafik kesilir); cache ya da e-posta sorunluysa "Degraded" ama 200, çünkü sipariş alınmaya devam eder.
- **Takip numarası (correlation id):** Her isteğin numarası `X-Correlation-ID` başlığında ve hata cevabındaki `traceId`'de döner, o isteğin her log satırına eklenir. Mağaza kendi numarasını API'ye iletir; bir hata iki uygulamanın logunda aynı numarayla bulunur. Canlıda loglar JSON.
- **CI (GitHub Actions):** Her push'ta testler, eksik migration kontrolü ve gerçek SQL Server + Redis ile kayıttan ödemeye uçtan uca deneme (`tests/smoke.sh`).

## Ödeme akışı

```
POST /api/orders/{id}/payments   (Idempotency-Key: abc-123)
        │
        ├─ Bu anahtar daha önce kullanıldı mı? ── evet ──► ilk sonucu dön (IsReplay = true)
        │
        ├─ Sipariş ödenebilir mi? (Pending / PaymentFailed)
        ├─ Kart bilgisi geçerli mi?
        ├─ Stok yeterli mi?            ── hayır ──► 400, para çekilmez
        │
        ├─ Ödeme sağlayıcısından tahsilat  (DB transaction DIŞINDA)
        │
        └─ Tek transaction içinde:
             başarılı  → stok düş, sipariş = Paid
             başarısız → sipariş = PaymentFailed (yeni anahtarla tekrar denenebilir)
             ödeme alındı ama stok bitti / sipariş zaten ödendi → ödeme İADE edilir
```

iyzico açıkken akış:

```
POST /api/orders/{id}/payment-page ──► müşteri iyzico'nun sayfasına gider (kart + 3D Secure)
        │
        ├─ müşteri mağazaya döner  ──► POST /api/payments/finish          ┐
        ├─ iyzico bildirim gönderir ─► POST /api/payments/iyzico/webhook   ├─► sonuç iyzico'ya sorulur
        └─ ikisi de olmazsa ─────────► arka plan kontrolü (2 dakikada bir) ┘   (imza, tutar, sipariş no kontrolü)
                                                                                   │
                                       ödeme kaydını sahiplenen İLK istek siparişi tamamlar ya da parayı iade eder
```

## Çalıştırma

### Docker ile (önerilen)

```bash
docker compose up --build
```

Swagger: http://localhost:8080/swagger · Giden e-postalar: http://localhost:8025 (Mailpit, kimseye gerçekten gitmez)

### Rider / Visual Studio ile

1. SQL Server, Redis ve Mailpit'i başlat: `docker compose up sqlserver redis mailpit -d`
2. `src/OrderPay.Api` projesini çalıştır → http://localhost:5080/swagger
3. Örnek istekler: `src/OrderPay.Api/OrderPay.Api.http`

Veritabanı ilk açılışta migration'larla otomatik oluşturulur ve örnek ürünler eklenir.

### Sunucuda (HTTPS ile)

`OrderPay` ve `OrderPay.Web` yan yana klonlanmış olmalı. SQL Server yüzünden en az 2 GB bellekli, x64 bir sunucu gerekir.

```bash
cp .env.example .env   # alan adını ve şifreleri doldur
docker compose -f docker-compose.prod.yml up -d --build
```

Dışarıya sadece Caddy açılır; HTTPS sertifikasını kendisi alır. API'den yalnızca ürün görselleri ve iyzico bildirimi internetten görünür. `.env`'de eksik değer varsa hiçbir şey başlamaz, böylece demo şifreleriyle canlıya çıkılamaz.

### Testler

```bash
dotnet test
```

Entegrasyon testleri SQL Server konteynerini kendisi açıp kapatır; Docker'ın çalışıyor olması yeterli. Sadece birim testleri: `dotnet test tests/OrderPay.Tests`.

Çalışan API'ye karşı uçtan uca deneme (`jq` gerekir):

```bash
tests/smoke.sh http://localhost:5080
```

## Hızlı deneme

Tüm endpoint'ler, test verileri ve adım adım senaryolar: [docs/API-REHBERI.md](docs/API-REHBERI.md)

| Adım | İstek |
|---|---|
| Ürünler | `GET /api/products` |
| Sipariş | `POST /api/orders` → `{ "customerEmail": "a@b.com", "items": [{ "productId": 1, "quantity": 2 }], "shippingAddress": { "fullName": "Ayşe Yılmaz", "phone": "0532 123 45 67", "city": "İstanbul", "district": "Kadıköy", "addressLine": "Moda Cad. No: 1" } }` |
| Ödeme | `POST /api/orders/1/payments` + `Idempotency-Key` ve siparişte dönen `accessKey` ile `X-Order-Key` başlığı |
| İptal / iade isteği | `POST /api/orders/1/cancel` veya `/return` → `{ "reason": "Vazgeçtim" }` + `X-Order-Key` |
| Kupon | Sipariş gövdesine `"couponCode": "INDIRIM10"`; önizleme: `GET /api/coupons/INDIRIM10?subtotal=1000` |
| Kupon yönetimi (Admin) | `GET/POST /api/admin/coupons`, `PUT /api/admin/coupons/1/active`, `GET /api/admin/commissions` |
| Mağaza adımları (Admin) | `POST /api/admin/orders/1/prepare`, `/ship`, `/deliver`, `/return-decision`, `/retry-refund` |
| Üye ol | `POST /api/auth/register` → `{ "fullName": "Ada", "email": "ada@test.com", "password": "en-az-8-karakter" }` |
| Admin girişi | `POST /api/auth/login` → `admin@orderpay.local` / `Admin123!` |

**Test kartları (Fake sağlayıcı):**

| Kart | Sonuç |
|---|---|
| 5528790000000008 | Başarılı |
| 4111111111111129 | Yetersiz bakiye |
| 4129111111111111 | Kart bloke |

### iyzico sandbox ile denemek

1. [sandbox-merchant.iyzipay.com](https://sandbox-merchant.iyzipay.com) üzerinde ücretsiz test hesabı aç. Anahtarlar Ayarlar → Firma Ayarları sayfasında.
2. Anahtarları repodaki dosyalara değil user-secrets'a yaz. Rider'da `OrderPay.Api` projesine sağ tık → Tools → .NET User Secrets:

```json
{
  "Payment": {
    "Provider": "Iyzico",
    "Iyzico": { "ApiKey": "...", "SecretKey": "..." }
  }
}
```

3. API'yi yeniden başlat. Mağazada kart formu yerine iyzico sayfası açılır. Test kartı: `5528790000000008`.

Geri dönmek için `Provider` değerini `Fake` yap. Webhook, iyzico'nun ulaşabileceği bir HTTPS adres ister; yerelde yerini arka plan kontrolü doldurur. Canlıda `Payment:Iyzico:CallbackUrl` mağazanın `/odeme/donus` adresi olmalı.

## Teknolojiler

C# · .NET 8 · ASP.NET Core Web API · Entity Framework Core · SQL Server · Redis · JWT · Swagger · xUnit · Docker

## Notlar

- Admin hesabı ilk açılışta `appsettings.json` içindeki demo bilgilerle oluşturulur. Canlıda `Admin__Email`, `Admin__Password` ve `Jwt__Key` ortam değişkeninden verilmeli.
- Canlıda `Email:SmtpHost`, `UserName`, `Password` gerçek bir SMTP servisinden verilmeli (user-secrets veya ortam değişkeni). `Store:BaseUrl` e-postalardaki bağlantıların adresidir.
- Migration'lar uygulama açılışında çalışır. Birden fazla sunucuya çıkıldığında bu adım deploy sürecine taşınmalı.
- Yeni migration: `dotnet ef migrations add <Ad> -p src/OrderPay.Infrastructure -s src/OrderPay.Api -o Data/Migrations`
- Sıradaki adımlar: [docs/YOL-HARITASI.md](docs/YOL-HARITASI.md)
- Kart bilgisi veritabanına kaydedilmez, sadece son 4 hane tutulur.
