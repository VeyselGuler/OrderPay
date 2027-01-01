# Demoyu internete açma (Azure, ücretsiz)

Hedef: işveren linke tıklayıp mağazayı denesin. Ödeme iyzico **test ortamında** kalır, kimseden para çekilmez.

## Neden bu kurulum

Azure for Students'ın süresiz ücretsiz kısmıyla kurulur, 100 dolarlık krediye dokunmaz:

| Parça | Azure hizmeti | Ücret |
|---|---|---|
| API | App Service, F1 (Linux, .NET 8) | Ücretsiz |
| Mağaza | App Service, F1 (Linux, .NET 8) | Ücretsiz |
| Veritabanı | Azure SQL Database, ücretsiz teklif (serverless, ayda 100.000 vCore saniye, 32 GB) | Ücretsiz |
| Redis | Yok: API Redis'i bulamazsa bellek içi cache'e düşer | - |
| E-posta | Yok: SMTP boşsa e-postalar gönderilmez, loga yazılır | - |

`docker-compose.prod.yml` tek sunucuda her şeyi çalıştırır ama SQL Server en az 2 GB RAM ister; ücretsiz sanal makineler 1 GB. 2 GB'lık makine ayda ~15 dolar tutar, kredi 12 ay yetmez.

**Bilinen sınır:** F1 uygulaması 20 dakika kimse girmezse uyur, veritabanı da bir süre sonra durur. Uzun aradan sonra ilk açılış 30-60 saniye sürebilir. Sonraki istekler normal hızdadır. Arka plan işleri (outbox, mutabakat) sadece uygulama uyanıkken çalışır.

## Adımlar

1. **Veritabanı:** Azure portalı > SQL databases > Create. "Apply offer" ile ücretsiz teklifi seç. "Behavior when free limit reached" = **Auto-pause the database until next month** (limit dolarsa ücret çıkmaz, ay başına kadar durur). Sunucuda "Allow Azure services to access this server" açık olsun. Bağlantı dizesini (ADO.NET, SQL authentication) kopyala.
2. **API:** App Services > Create > Web App. Runtime **.NET 8 (LTS)**, Linux, plan **Free F1**. Ad: ör. `orderpay-api-veysel`.
3. **Mağaza:** Aynısı, ad: ör. `orderpay-veysel`.
4. **Ayarlar:** Her uygulamada Settings > Environment variables'a aşağıdaki değerleri gir. Şifre ve anahtarlar sadece burada durur, repoya girmez.
5. **Yükleme:** Her iki repoda Settings > Secrets and variables > Actions:
   - Variable: `AZURE_API_APP` (API reposunda), `AZURE_WEB_APP` (mağaza reposunda): App Service adı
   - Secret: `AZURE_API_PUBLISH_PROFILE` / `AZURE_WEB_PUBLISH_PROFILE`: App Service > Overview > "Download publish profile" dosyasının içeriği (önce Configuration > General settings'te "SCM Basic Auth Publishing" açık olmalı)

   Sonra Actions > "Azure'a yükle" > Run workflow. Önce API'yi yükle.
6. **Kontrol:** `https://<api-adı>.azurewebsites.net/health` 200 dönmeli, mağaza açılmalı, test kartıyla ödeme geçmeli.

## Ortam değişkenleri

**API** (`<api-adı>.azurewebsites.net`)

| Ad | Değer |
|---|---|
| `ConnectionStrings__Default` | Azure SQL bağlantı dizesi |
| `Jwt__Key` | `openssl rand -hex 32` çıktısı |
| `Admin__Email` / `Admin__Password` | Yönetici hesabı |
| `Payment__Provider` | `Iyzico` (ya da `Fake`) |
| `Payment__Iyzico__ApiKey` / `Payment__Iyzico__SecretKey` | iyzico sandbox anahtarları |
| `Payment__Iyzico__CallbackUrl` | `https://<mağaza-adı>.azurewebsites.net/odeme/donus` |
| `Store__BaseUrl` | `https://<mağaza-adı>.azurewebsites.net` |
| `Storage__ImagePath` | `/home/uploads/images` (Linux App Service'te kalıcı klasör) |

**Mağaza** (`<mağaza-adı>.azurewebsites.net`)

| Ad | Değer |
|---|---|
| `OrderPayApi__BaseUrl` | `https://<api-adı>.azurewebsites.net` |
| `OrderPayApi__PublicBaseUrl` | `https://<api-adı>.azurewebsites.net` |

## Maliyet güvenliği

- Her şey ücretsiz katmanda. Kaynak oluştururken fiyat ekranında **0** görmüyorsan durdur.
- Cost Management > Budgets'ta 5 dolarlık bütçe ve e-posta uyarısı kur.
- Öğrenci kredisi bitince ya da süre dolunca Azure kendiliğinden ücret çekmez; kart tanımlı değil.

## Şu anki kurulum: MonsterASP.NET (ücretsiz, kartsız)

Azure öğrenci hesabı açılana kadar demo [MonsterASP.NET](https://www.monsterasp.net/ASP.NET-Freehosting/) ücretsiz planında durur: 5 site, 5 veritabanı, site başına 256 MB bellek. Azure'daki gibi, kimse girmezse uygulama uyur; ilk açılış yavaş olabilir.

| Parça | Adres |
|---|---|
| Mağaza | `https://orderpay.tryasp.net` |
| API | `https://orderpay-api.flyasp.net` |
| Veritabanı | MonsterASP MSSQL (ücretsiz, 1 GB) |

### Yükleme

1. Panelde her site için Deploy > "Visual Studio access" kartında **WebDeploy = Enabled** yap.
2. GitHub'da her repoda Settings > Secrets and variables > Actions:
   - Variable `MONSTERASP_SITE`: karttaki Site (API reposunda API sitesininki, mağaza reposunda mağazanınki)
   - Secret `MONSTERASP_PASSWORD`: karttaki Password
3. Actions > "MonsterASP'e yükle" > Run workflow. Önce API'yi yükle.

### Ortam değişkenleri (panelde, her site için)

**API**

| Ad | Değer |
|---|---|
| `ConnectionStrings__Default` | Panelde MSSQL veritabanının bağlantı dizesi |
| `Jwt__Key` | `openssl rand -hex 32` çıktısı |
| `Admin__Email` / `Admin__Password` | Yönetici hesabı |
| `Payment__Provider` | `Iyzico` (ya da `Fake`) |
| `Payment__Iyzico__ApiKey` / `Payment__Iyzico__SecretKey` | iyzico sandbox anahtarları |
| `Payment__Iyzico__CallbackUrl` | `https://orderpay.tryasp.net/odeme/donus` |
| `Store__BaseUrl` | `https://orderpay.tryasp.net` |

**Mağaza**

| Ad | Değer |
|---|---|
| `OrderPayApi__BaseUrl` | `https://orderpay-api.flyasp.net` |
| `OrderPayApi__PublicBaseUrl` | `https://orderpay-api.flyasp.net` |

Mağaza API'yi sunucu tarafından çağırır; tarayıcı API'ye sadece ürün görselleri için gider. Bu yüzden iki farklı alan adında CORS ayarı gerekmez.
