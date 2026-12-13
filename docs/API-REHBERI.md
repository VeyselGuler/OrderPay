# OrderPay API Rehberi

Swagger: http://localhost:8080/swagger (Docker ile). Rider'dan çalıştırırsan: http://localhost:5080/swagger

Toplam 8 endpoint var: 3'ü ürün, 4'ü sipariş/ödeme, 1'i giriş.

## Endpoint'ler

| # | Endpoint | Ne yapar | Yetki |
|---|---|---|---|
| 1 | `GET /api/products` | Satıştaki ürünleri listeler. İlk istekte DB'den okur, sonra Redis cache'ten verir (5 dk). İsteğe bağlı: `search`, `category`, `sort` (`Name`, `PriceAsc`, `PriceDesc`). | Herkes |
| 1b | `GET /api/products/categories` | Satışta ürünü olan kategoriler. | Herkes |
| 2 | `GET /api/products/{id}` | Tek ürünü getirir. Yoksa 404. | Herkes |
| 3 | `POST /api/products` | Yeni ürün ekler (`description`, `category`, `imageUrl` isteğe bağlı; görsel https olmalı), ürün listesi cache'ini temizler. | **Admin** |
| 4 | `POST /api/orders` | Sipariş oluşturur. Fiyatı istemciden almaz, DB'den hesaplar. Stok kontrolü yapar ama stok düşmez (stok ödemede düşer). Durum: `Pending`. | Herkes |
| 5 | `GET /api/orders/{id}` | Tek siparişi kalemleriyle getirir. | Herkes |
| 6 | `GET /api/orders?page=1&pageSize=20` | Siparişleri sayfalı listeler (pageSize en fazla 100). | **Admin** |
| 7 | `POST /api/orders/{id}/payments` | Siparişi öder. `Idempotency-Key` başlığı zorunlu. Başarılıysa stok düşer, sipariş `Paid` olur. | Herkes |
| 8 | `POST /api/auth/login` | Admin girişi, 60 dk geçerli JWT döner. | Herkes |

Sipariş durumları: `Pending` (ödeme bekliyor) → `Paid` (ödendi) veya `PaymentFailed` (reddedildi, yeni key ile tekrar denenebilir).

## Test verileri

**Hazır ürünler (seed):**

| id | Ürün | Fiyat | Stok |
|---|---|---|---|
| 1 | Mekanik Klavye | 1899,90 | 25 |
| 2 | Kablosuz Mouse | 649,50 | 40 |
| 3 | 27" Monitör | 7499,00 | 8 |
| 4 | USB-C Hub | 899,00 | 3 ← stok testleri için az bıraktık |

**Admin:** kullanıcı `admin`, şifre `Admin123!`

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
2. `POST /api/orders` → `{ "customerEmail": "veysel@test.com", "items": [{ "productId": 1, "quantity": 2 }, { "productId": 2, "quantity": 1 }] }`
   → 201, `totalAmount: 4449.30`, `status: "Pending"`. Dönen `id`'yi not al.
3. `POST /api/orders/{id}/payments`, Idempotency-Key: `odeme-1`, başarılı kart → 200, `orderStatus: "Paid"`.
4. `GET /api/products` → Klavye stoğu 25'ten 23'e, Mouse 40'tan 39'a düştü.

### 2. Çift tahsilat koruması (idempotency) ⭐
Aynı isteği **aynı key** (`odeme-1`) ile bir daha gönder → 200 ama `isReplay: true` ve aynı `providerPaymentId`. Para ikinci kez çekilmedi, stok tekrar düşmedi.
Mülakat cümlesi: "Kullanıcı butona iki kez basarsa ya da ağ koparsa ve istemci isteği tekrar gönderirse müşteriden iki kez para çekilmesin diye."

**Aynı anda gelen istekler:** Sadece "bu key daha önce kullanılmış mı?" diye bakmak yetmez; iki istek aynı milisaniyede bakarsa ikisi de "hayır" görür ve ikisi de karttan para çeker. Bu yüzden API, karta gitmeden ÖNCE key'i `Processing` durumunda bir ödeme kaydıyla rezerve eder. `IdempotencyKey` üzerindeki unique index aynı key'le ikinci kaydı engeller, yani yarışı veritabanı çözer. Geç kalan istek karta hiç gitmez, `409 "şu anda işleniyor"` alır. İlk istek bitince aynı key'le gelen istek normal şekilde `isReplay: true` döner.

Denemek için (terminalde, aynı key'le 5 istek aynı anda):
```bash
for i in 1 2 3 4 5; do curl -s -o /dev/null -w "%{http_code}\n" -X POST http://localhost:5080/api/orders/1/payments \
  -H 'Content-Type: application/json' -H 'Idempotency-Key: yaris-1' \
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
2. `POST /api/auth/login` → `{ "username": "admin", "password": "Admin123!" }` → `accessToken` kopyala.
3. Swagger sağ üstte **Authorize** → token'ı yapıştır (başına "Bearer" yazma, Swagger kendisi ekliyor).
4. `POST /api/products` → `{ "name": "Webcam", "price": 1200, "stock": 5 }` → 201.
5. `GET /api/products` → Webcam hemen listede (cache temizlendi).
6. Yanlış şifreyle login → 401.

### 7. Cache'i gözünle gör (isteğe bağlı)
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
