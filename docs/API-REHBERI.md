# OrderPay API Rehberi

Swagger: http://localhost:8080/swagger (Docker ile). Rider'dan çalıştırırsan: http://localhost:5080/swagger

## Endpoint'ler

| # | Endpoint | Ne yapar | Yetki |
|---|---|---|---|
| 1 | `GET /api/products` | Satıştaki ürünleri listeler. İlk istekte DB'den okur, sonra Redis cache'ten verir (5 dk). İsteğe bağlı: `search`, `category`, `sort` (`Name`, `PriceAsc`, `PriceDesc`). | Herkes |
| 1b | `GET /api/products/categories` | Satışta ürünü olan kategoriler. | Herkes |
| 2 | `GET /api/products/{id}` | Tek ürünü getirir. Yoksa 404. | Herkes |
| 3 | `POST /api/products` | Yeni ürün ekler (`description`, `category`, `imageUrl` isteğe bağlı; görsel https olmalı), ürün listesi cache'ini temizler. | **Admin** |
| 4 | `POST /api/orders` | Sipariş oluşturur. Fiyatı istemciden almaz, DB'den hesaplar. Stok kontrolü yapar ama stok düşmez (stok ödemede düşer). Durum: `Pending`. Token varsa sipariş üyeye bağlanır. Cevaptaki `accessKey` misafirin anahtarıdır, bir kez döner. | Herkes |
| 5 | `GET /api/orders/{id}` | Tek siparişi kalemleriyle getirir. Yetkisi olmayana 404. | Sahibi, admin veya `X-Order-Key` |
| 5b | `GET /api/orders/mine` | Üyenin kendi siparişleri (sayfalı). | Giriş yapan |
| 6 | `GET /api/orders?page=1&pageSize=20` | Siparişleri sayfalı listeler (pageSize en fazla 100). Filtreler: `status=Paid`, `refundPending=true`. | **Admin** |
| 7 | `POST /api/orders/{id}/payments` | Siparişi öder. `Idempotency-Key` başlığı zorunlu. Başarılıysa stok düşer, sipariş `Paid` olur. | Sahibi, admin veya `X-Order-Key` |
| 7i | `POST /api/orders/{id}/payment-page` | iyzico açıkken 7'nin yerine geçer: ödeme sayfasının adresini döner. Açık sayfa varsa aynısını verir. | Sahibi, admin veya `X-Order-Key` |
| 7j | `POST /api/payments/finish` | `{ "token": "..." }`. Sonucu iyzico'ya sorar: `Paid`, `Failed`, `Refunded` veya `Pending`. | Token'ı bilen |
| 7k | `POST /api/payments/iyzico/webhook` | iyzico'nun bildirimi. İçindeki token'la 7j ile aynı işi yapar. | iyzico |
| 7a | `GET /api/coupons/{code}?subtotal=1000` | Sepet için indirim önizlemesi. Geçersizse nedeniyle 400. Siparişe `couponCode` alanıyla eklenir. | Herkes |
| 7b | `POST /api/orders/{id}/cancel` | İptal eder. Ödendiyse stok geri eklenir ve para iade edilir. Hazırlanmaya başlayan siparişi sadece admin iptal edebilir. | Sahibi, admin veya `X-Order-Key` |
| 7c | `POST /api/orders/{id}/return` | Teslimden sonraki 14 gün içinde iade ister. `reason` zorunlu. | Sahibi, admin veya `X-Order-Key` |
| 7d | `POST /api/admin/orders/{id}/prepare`, `/ship`, `/deliver` | Hazırla, kargoya ver (`carrier`, `trackingNumber`), teslim et. Sırası gelmeyen adım 400. | **Admin** |
| 7e | `POST /api/admin/orders/{id}/return-decision` | `{ "approve": true, "restock": true, "note": null }`. Onayda para iade edilir, redde `note` zorunlu. | **Admin** |
| 7f | `POST /api/admin/orders/{id}/retry-refund` | Sağlayıcı cevap vermediği için bekleyen para iadesini tekrar dener. | **Admin** |
| 7g | `GET/POST /api/admin/coupons`, `PUT /api/admin/coupons/{id}/active` | Kupon listesi, yeni kupon, açma ve kapatma. | **Admin** |
| 7h | `GET /api/admin/commissions` | Satış ortaklarının bekleyen ve kesinleşen komisyonu. | **Admin** |
| 8 | `POST /api/auth/register` | Müşteri hesabı açar ve giriş yapar. | Herkes |
| 9 | `POST /api/auth/login` | Üye ve admin girişi. 15 dakikalık JWT ve 14 günlük refresh token döner. | Herkes |
| 10 | `POST /api/auth/refresh` | Refresh token'ı yenisiyle değiştirir. Her token bir kez kullanılır. | Refresh token |
| 11 | `POST /api/auth/logout` | Oturumun refresh token'larını iptal eder. | Refresh token |
| 12 | `POST /api/auth/forgot-password` | `{ "email": "..." }`. Kayıtlıysa sıfırlama bağlantısı e-postayla gider. Her durumda 204. | Herkes |
| 13 | `POST /api/auth/reset-password` | `{ "token": "...", "newPassword": "..." }`. Bağlantı geçersizse 400. Tüm oturumlar kapanır. | E-postadaki bağlantı |
| 14 | `GET /api/admin/dashboard?days=30` | Ciro, sipariş sayıları, günlük ciro, en çok satanlar, azalan stok, bekleyen işler. | **Admin** |
| 15 | `POST /api/auth/verify-email` | `{ "token": "..." }`. E-postayı doğrular, aynı e-postalı misafir siparişlerini hesaba bağlar: `{ "linkedOrders": 1 }`. Geçersizse 400. | E-postadaki bağlantı |
| 16 | `POST /api/auth/resend-verification` | Doğrulama e-postasını tekrar gönderir, eski bağlantı geçersiz olur. 204. | Giriş yapmış üye |
| 17 | `GET /health/live`, `GET /health/ready` | Süreç ayakta mı; veritabanı, cache ve e-posta kuyruğu hazır mı (JSON, her kontrolün süresiyle). | Herkes |

Sipariş durumları: `Pending` (ödeme bekliyor) → `Paid` (ödendi) veya `PaymentFailed` (reddedildi, yeni key ile tekrar denenebilir).

## Test verileri

**Hazır ürünler (seed):**

| id | Ürün | Fiyat | Stok |
|---|---|---|---|
| 1 | Mekanik Klavye | 1899,90 | 25 |
| 2 | Kablosuz Mouse | 649,50 | 40 |
| 3 | 27" Monitör | 7499,00 | 8 |
| 4 | USB-C Hub | 899,00 | 3 ← stok testleri için az bıraktık |

**Admin:** e-posta `admin@orderpay.local`, şifre `Admin123!`

**Test kartları** (ay `12`, yıl `2030`, cvc `123`, ad herhangi bir şey):

| Kart | Sonuç |
|---|---|
| `5528790000000008` | Başarılı (aslında listede olmayan her geçerli uzunluktaki kart başarılı) |
| `4111111111111129` | Yetersiz bakiye → 402 |
| `4129111111111111` | Kart bloke → 402 |
| `1234` | Geçersiz kart → 400, sağlayıcıya hiç gidilmez |

Ödeme gövdesi:

```json
{ "cardHolderName": "Veysel Test", "cardNumber": "5528790000000008", "expireMonth": "12", "expireYear": "2030", "cvc": "123" }
```

## Senaryolar (Swagger'da sırayla dene)

### 1. Mutlu yol
1. `GET /api/products` → 4 ürün gelir.
2. `POST /api/orders` → `{ "customerEmail": "veysel@test.com", "items": [{ "productId": 1, "quantity": 2 }, { "productId": 2, "quantity": 1 }], "shippingAddress": { "fullName": "Ayşe Yılmaz", "phone": "0532 123 45 67", "city": "İstanbul", "district": "Kadıköy", "addressLine": "Moda Cad. No: 1" } }`
   → 201, `totalAmount: 4449.30`, `status: "Pending"`. Dönen `id` ve `accessKey` değerlerini not al.
3. `POST /api/orders/{id}/payments`, Idempotency-Key: `odeme-1`, X-Order-Key: not aldığın `accessKey`, başarılı kart → 200, `orderStatus: "Paid"`.
4. `GET /api/products` → Klavye stoğu 25'ten 23'e, Mouse 40'tan 39'a düştü.

### 2. Çift tahsilat koruması (idempotency) ⭐
Aynı isteği **aynı key** (`odeme-1`) ile bir daha gönder → 200 ama `isReplay: true` ve aynı `providerPaymentId`. Para ikinci kez çekilmedi, stok tekrar düşmedi.
Mülakat cümlesi: "Kullanıcı butona iki kez basarsa ya da ağ koparsa ve istemci isteği tekrar gönderirse müşteriden iki kez para çekilmesin diye."

**Aynı anda gelen istekler:** Sadece "bu key daha önce kullanılmış mı?" diye bakmak yetmez; iki istek aynı milisaniyede bakarsa ikisi de "hayır" görür ve ikisi de karttan para çeker. Bu yüzden API, karta gitmeden ÖNCE key'i `Processing` durumunda bir ödeme kaydıyla rezerve eder. `IdempotencyKey` üzerindeki unique index aynı key'le ikinci kaydı engeller, yani yarışı veritabanı çözer. Geç kalan istek karta hiç gitmez, `409 "şu anda işleniyor"` alır. İlk istek bitince aynı key'le gelen istek normal şekilde `isReplay: true` döner.

Denemek için (terminalde, aynı key'le 5 istek aynı anda):
```bash
for i in 1 2 3 4 5; do curl -s -o /dev/null -w "%{http_code}\n" -X POST http://localhost:5080/api/orders/1/payments \
  -H 'Content-Type: application/json' -H 'Idempotency-Key: yaris-1' -H 'X-Order-Key: SIPARISIN_ACCESS_KEY_DEGERI' \
  -d '{"cardHolderName":"X","cardNumber":"5528790000000008","expireMonth":"12","expireYear":"2030","cvc":"123"}' & done; wait
```
Beklenen: bir tane `200`, dört tane `409`. Stok sadece bir kez düşer.

### 3. Başarısız ödeme ve tekrar deneme
1. Yeni sipariş oluştur.
2. Yetersiz bakiye kartıyla öde (key: `odeme-2a`) → 402, `orderStatus: "PaymentFailed"`.
3. Başarılı kartla **yeni key** (`odeme-2b`) ile öde → 200, `Paid`.

### Aynı ürünü aynı anda alan müşteriler
Stok "oku, hesapla, yaz" ile değil tek komutla düşer: `UPDATE Products SET Stock = Stock - 1 WHERE Id = 1 AND Stock >= 1`. Komut 0 satır etkilerse stok bitmiştir, ödeme iade edilir.
Denendi: 20 stok ve 20 eşzamanlı alıcı → 20 satış. 3 stok ve 10 alıcı → 3 satış, 7 iade, stok 0.
Mülakat cümlesi: "Optimistic concurrency form düzenlemek için doğru, ama sayaç gibi çok çakışan bir alanda gereksiz çakışma üretir; orada atomik güncelleme kullandım."

### Ürün yönetimi (Admin token gerekir)
| Endpoint | Ne yapar |
|---|---|
| `GET /api/admin/products` | Satışta olmayanlar dahil tüm ürünler, `isActive` ve `version` ile |
| `GET /api/admin/products/{id}` | Tek ürün |
| `PUT /api/admin/products/{id}` | Günceller. Okurken gelen `version` geri gönderilir; ürün bu arada değiştiyse 409 |
| `POST /api/admin/products/{id}/image` | Görsel yükler (`file` alanı, multipart; PNG/JPEG/WebP, en fazla 2 MB) |

**Lost update senaryosu:** Ürünü `GET` ile oku, sonra o ürünü satın al (stok düşer, `version` değişir), ardından eski `version` ile `PUT` gönder → 409. Stok eski değere dönmedi.
Mülakat cümlesi: "Admin sayfayı açıp beş dakika sonra kaydederse, o arada satılan ürünlerin stoğunu geri yazmasın diye."

### 4. Hata durumları
| Deneme | Beklenen |
|---|---|
| Ödenmiş siparişi yeni key ile tekrar öde | 400 "Bu sipariş ödenemez. Durum: Paid" |
| Bir siparişte kullandığın key'i başka siparişte kullan | 400 "başka bir sipariş için kullanılmış" |
| Idempotency-Key boş | 400 |
| Aynı key'le ilk istek bitmeden ikinci istek | 409 "şu anda işleniyor" |
| USB-C Hub'dan (id 4) 10 adet sipariş | 400 "yeterli stok yok. Mevcut: 3" |
| `productId: 999` | 404 |
| `quantity: 0` | 400 |
| `customerEmail: "abc"` | 400 |
| `GET /api/orders/999` | 404 |

Bütün hatalar aynı formatta (ProblemDetails, RFC 7807) döner: `title`, `status`, `detail`, `traceId`.

### 5. Stok yarışı (anlatmalık)
1. Hub'dan (id 4) 3'er adetlik **iki ayrı** sipariş oluştur. İkisi de oluşur, çünkü sipariş anında stok düşmez.
2. Birincisini öde → başarılı, stok 0.
3. İkincisini öde → 400, para hiç çekilmez (ödemeden önce stok tekrar kontrol ediliyor).

Eğer iki ödeme tam aynı anda gelirse, `RowVersion` (optimistic concurrency) sayesinde birisi çakışma alır ve parası **otomatik iade** edilir. Bunu Swagger'dan elle yakalamak zor, birim testlerinde (`Concurrency_conflict_after_charge_refunds_the_payment`) test ediliyor.

### 6. Admin ve JWT
1. Token olmadan `GET /api/orders` veya `POST /api/products` → 401.
2. `POST /api/auth/login` → `{ "email": "admin@orderpay.local", "password": "Admin123!" }` → `accessToken` kopyala.
3. Swagger sağ üstte **Authorize** → token'ı yapıştır (başına "Bearer" yazma, Swagger kendisi ekliyor).
4. `POST /api/products` → `{ "name": "Webcam", "price": 1200, "stock": 5 }` → 201.
5. `GET /api/products` → Webcam hemen listede (cache temizlendi).
6. Yanlış şifreyle login → 401.

### 7. Üyelik ve refresh token
1. `POST /api/auth/register` ile iki üye aç (A ve B).
2. A'nın token'ıyla sipariş oluştur, `GET /api/orders/{id}` → A'da 200, B'de 404, token'sız 404. Ödemede de aynısı geçerli.
3. A'nın `refreshToken`'ı ile `POST /api/auth/refresh` → yeni çift gelir. **Eski** token'ı tekrar gönder → 401, üstelik yeni token da artık çalışmaz.
4. B ile 5 kez yanlış şifre gir, sonra doğrusunu dene → 15 dakika boyunca yine 401.

Mülakat soruları:
- **Neden iki token?** "JWT'yi sunucu geri alamaz, o yüzden 15 dakikada ölüyor. Uzun oturumu refresh token sağlıyor, o veritabanında durduğu için çıkışta iptal edebiliyorum."
- **Refresh token çalınırsa?** "Her token tek kullanımlık. Hırsız ya da gerçek kullanıcı eskisini tekrar kullandığı anda o oturumun tamamını kapatıyorum, ikisi de yeniden giriş yapmak zorunda kalıyor."
- **Neden 403 değil 404?** "403 'bu sipariş var ama senin değil' demek. Id'leri sırayla deneyen biri kaç sipariş olduğunu öğrenirdi."
- **Şifre ve token neden farklı hash'leniyor?** "Şifre tahmin edilebilir, o yüzden bilerek yavaş olan PBKDF2. Refresh token 256 bit rastgele, tahmin edilemez, hızlı SHA-256 yeterli."
- **Kayıtlı olmayan e-postada neden yine hash hesaplıyorsun?** "Yoksa cevap daha hızlı döner ve süreden hangi e-postaların kayıtlı olduğu anlaşılır."
- **Zayıf yanı ne?** "Biri başkasının e-postasıyla 5 kez yanlış girerek hesabı 15 dakika kilitleyebilir. Süreyi bu yüzden kısa tuttum; sonraki adım CAPTCHA ya da iki aşamalı giriş olur."

### 8. Sipariş süreci, iptal ve iade

```
Pending / PaymentFailed ──ödeme──> Paid ──> Preparing ──> Shipped ──> Delivered ──> ReturnRequested ──> Returned
        │                           │           │                        ▲                │
        └───────── iptal ───────────┴───────────┘                        └── iade reddi ──┘
```

1. Siparişi öde, sonra admin token'ıyla `prepare`, `ship`, `deliver` çağır. `prepare` demeden `ship` dersen 400 alırsın.
2. `GET /api/orders/{id}` cevabındaki `history` her adımın zamanını gösterir. `canCancel` ve `canReturn`, müşterinin o an ne yapabileceğini söyler; kural API'de tek yerdedir.
3. Ödenmiş siparişi iptal et: stok geri gelir, ödeme `Refunded` olur. İkinci iptal 400 alır.

**Neden önce kaydedip sonra iade ediyoruz?** Önce parayı iade etseydik, aynı anda gelen iki iptal parayı iki kez iade edebilirdi. Önce kaydedince `RowVersion` yüzünden sadece biri geçer, diğeri 409 alır ve sağlayıcıya hiç gitmez. Admin aynı anda siparişi hazırlamaya başlarsa da sadece ilk işlem geçerli olur.

**Sağlayıcı cevap vermezse?** Sipariş iptal kalır, ödeme `RefundPending` olur ve admin listesinde görünür. Bilinen sınır: sağlayıcı iadeyi yapıp cevabı yolda kaybolduysa tekrar denemek "zaten iade edilmiş" hatası döner ve kayıt bekliyor görünür; bu durumda sağlayıcı panelinden bakmak gerekir.

### 9. Kupon ve komisyon

1. Admin token'ıyla `POST /api/admin/coupons` → `{ "code": "INDIRIM10", "discountType": "Percent", "value": 10, "maxUses": 1, "partnerName": "Ayşe", "commissionRate": 5 }`.
2. `couponCode: "indirim10"` ile iki sipariş oluştur: ikisinde de indirim görünür, `usedCount` hâlâ 0.
3. İlkini öde → `usedCount` 1 olur. İkincisini öde → 400, karta hiç gidilmez.

**Hak neden siparişte değil ödemede düşüyor?** Siparişte düşseydi, ödemeden vazgeçen müşteriler kuponu tüketirdi. Son hakka aynı anda iki ödeme gelirse `UPDATE ... WHERE UsedCount < MaxUses` sadece birinde satır günceller; diğerinin parası iade edilir.

**Komisyon neden siparişe kopyalanıyor?** Oran sonradan değişse de geçmiş siparişin borcu değişmemeli. Teslimden 14 gün sonra kesinleşir; iptal ve iade edilen sipariş komisyon kazandırmaz. Ortağa yapılan ödemenin takibi henüz yok.

### 10. iyzico ile ödeme

Kurulum README'de. `POST /api/orders/{id}/payment-page` → dönen adresi tarayıcıda aç, test kartıyla öde. Siteye dönmeden sekmeyi kapatsan bile sipariş birkaç dakika içinde `Paid` olur.

**Kart neden iyzico'nun sayfasında?** Kart numarası sunucumuzdan geçerse PCI-DSS yükümlülüğü büyür ve sızarsa sorumlusu biz oluruz. 3D Secure'u da iyzico yürütür.

**Siteye dönen müşterinin "ödedim" demesine neden güvenmiyoruz?** Tarayıcıdan gelen her şey değiştirilebilir. Dönüşten ve webhook'tan sadece token alınır, sonuç iyzico'ya sorulur. Gelen cevabın imzası, tutarı, para birimi ve sipariş numarası kontrol edilir. İmza cevabın iyzico'dan geldiğini, diğerleri bu siparişe ait olduğunu gösterir.

**Aynı ödeme üç yerden aynı anda bildirilirse?** Sipariş tamamlanırken ilk iş `UPDATE PaymentTransactions SET Status = Success WHERE Id = .. AND Status IN (Processing, Failed)`. Sadece biri 1 satır günceller ve devam eder. Bu kontrol olmasaydı ikincisi "sipariş zaten ödenmiş" deyip geçerli ödemeyi iade edebilirdi.

**Müşteri öderken sipariş iptal edilirse ya da stok biterse?** Transaction geri alınır, önce `RefundPending` yazılır, sonra para iade edilir. Aynı gün iptal (`/payment/cancel`), gün geçtiyse iade (`/v2/payment/refund`).

**iyzico cevap vermezse?** "Ödenmedi" sayılmaz. Ödeme `Processing` kalır, 503 döner ve arka plan işi tekrar sorar.

### 11. E-postalar ve şifremi unuttum

`docker compose up sqlserver redis mailpit -d` ile Mailpit'i de aç, sonra http://localhost:8025 adresine bak.

1. Bir sipariş ver ve öde: "Siparişini aldık" e-postası gelir. İçindeki bağlantıyı gizli pencerede aç; misafir siparişi açılır.
2. Admin olarak hazırla ve kargoya ver: "Siparişin kargoda" gelir. "Hazırlanıyor" için e-posta gitmez, müşteriye yeni bir şey söylemiyor.
3. `forgot-password` çağır, e-postadaki bağlantıdaki `token` ile `reset-password` çağır. Aynı token ikinci kez 400 alır.
4. Mailpit'i durdur (`docker stop orderpay-mailpit-1`) ve bir sipariş öde: ödeme yine başarılı. Mailpit'i başlatınca e-posta birkaç dakika içinde gelir.

**Neden e-postayı hemen göndermiyoruz?** Siparişi kaydedip sonra göndersek, uygulama arada kapanırsa e-posta hiç gitmez. Önce gönderip sonra kaydetsek, kayıt başarısız olursa müşteriye olmayan bir sipariş için e-posta gitmiş olur. Outbox'ta e-posta siparişle aynı transaction'da yazılır: ikisi birlikte ya vardır ya yoktur. Gönderim "en az bir kez" çalışır; çok nadir bir e-posta iki kez gidebilir, hiç gitmemesinden iyidir.

**Birden fazla API kopyası aynı e-postayı iki kez göndermez mi?** Gönderici e-postayı önce `UPDATE ... SET LockedUntil = .. WHERE Id = .. AND (LockedUntil IS NULL OR LockedUntil < şimdi)` ile sahiplenir; sadece bir kopya 1 satır günceller.

**Şifre sıfırlamada neye dikkat ettik?** Kayıtlı olmayan e-postaya da aynı cevap (üye listesi sızmasın), token'ın sadece SHA-256 özeti saklanır, 30 dakika geçerli ve tek kullanımlık, yeni bağlantı istenince eskisi geçersiz olur, sayfa `Referrer-Policy: no-referrer` ile açılır, şifre değişince tüm refresh token'lar iptal edilir ve kullanıcıya "şifren değişti" e-postası gider.

### 12. E-posta doğrulama ve takip numarası

1. Üye ol: Mailpit'e "E-postanı doğrula" gelir. Cevaptaki `user.emailVerified` false.
2. Kayıttan önce aynı e-postayla misafir sipariş vermiştin: `GET /api/orders/mine` boş. Bağlantıdaki `token` ile `verify-email` çağır: `linkedOrders: 1`, sipariş artık listede.
3. Aynı token'ı tekrar gönder: 400. Şifre sıfırlama bağlantısı doğrulama yerine kullanılamaz, tersi de.
4. Herhangi bir isteğe `X-Correlation-ID: deneme-12345` başlığı ekle: cevapta aynı başlık döner, API konsolundaki satırda `CorrelationId:deneme-12345` görünür.

**Neden kayıt olunca eski siparişleri hemen bağlamıyoruz?** E-posta adresini yazmak sahibi olduğunu kanıtlamaz. Başkasının adresiyle kayıt olan biri onun adresini, telefonunu ve siparişlerini görürdü. Bağlantıya tıklayabilen kişi adresin sahibidir.

**Neden mağazada bağlantı açılınca hemen doğrulamıyoruz?** Bazı e-posta servisleri gelen bağlantıları güvenlik için kendisi açar. GET'te doğrulasaydık tek kullanımlık bağlantı kullanıcı tıklamadan harcanırdı. Sayfa önce bir buton gösterir, doğrulama POST ile yapılır.

### 13. Cache'i gözünle gör (isteğe bağlı)
```bash
docker exec -it orderpay-redis-1 redis-cli keys '*'
```
`orderpay:products:active:v2` anahtarını görürsün. Ödeme ya da ürün ekleme sonrası silinir, bir sonraki `GET /api/products` ile tekrar oluşur.

## Temiz başlangıç
Veritabanını sıfırlayıp seed verisine dönmek için:
```bash
docker compose down -v
docker compose up --build
```
