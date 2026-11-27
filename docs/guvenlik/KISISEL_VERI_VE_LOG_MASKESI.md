# Kişisel veri, hata logu maskesi ve Data Protection anahtar halkası

27 Kasım 2026. Konular: başarısız isteğin log satırına giden girdinin nasıl maskelendiği, şoför TC kimlik numarasının
nasıl saklandığı ve iki şifreli verinin (2FA sırları, TC kimlik numaraları) ortak anahtar halkasına bağımlılığı.
İş kuralları: katalog GN-05–GN-11 ([GRID_3K_IS_KURALLARI.md](../is-kurallari/GRID_3K_IS_KURALLARI.md#grid-nakliye)).
İzinler: [SUNUCU_YETKI_ESLEMESI.md](SUNUCU_YETKI_ESLEMESI.md).

## Başarısız isteğin log girdisi (`IstekGirdisi`)

İki davranış isteğin girdisini `IstekGirdisi.Yaz` (`3K.Application/Behaviors/IstekGirdisi.cs`) ile tek satır JSON olarak yazar:
- `IsHatasiLoglamaBehavior`: 500 dışındaki başarısız sonuç (400, 401, 403, 404, 409, 429…), Warning.
- `UnhandledExceptionBehavior`: beklenmeyen istisna, Error ve 500.

Başarılı istek girdisiyle loglanmaz. Maske kuralları (iç içe nesnelerde ve listelerde de uygulanır):

| Ne | Nasıl yazılır |
|---|---|
| Adında `sifre`, `şifre`, `password`, `parola`, `token`, `secret`, `apikey`, `anahtar`, `kimlik`, `tckn` geçen alan (harf duyarsız) | `***`. `kimlik` ve `tckn` TC kimlik numarasıdır (`TcKimlikNo`, `SoforTcKimlikNo`); `FormKimligi` gibi "…Kimligi" adları eşleşmez |
| Tam adı `kod`, `code`, `kurtarmaKodu`, `recoveryCode`, `otp`, `totp` olan alan | `***` (`Barkod` gibi adlar eşleşmez) |
| Adında `mail` / `eposta` geçen alan | Biçimli adresse kısmen gizlenir (`ay***@alanadi.com`; yerel kısmın en çok ilk iki harfi görünür), biçimsizse `***` |
| Herhangi bir metin değerindeki 11 haneli dizi | `***`. Şartlar: harf ya da rakamla bitişik olmamalı, ilk hanesi 0 olmamalı ve TC kimlik numarası denetim hanelerini sağlamalıdır. Örnekler: açıklamaya ya da araç aramasına yazılan numara. Denetim haneleri tutmayan 11 haneli sayı (sipariş no) görünür kalır |
| `[LogdaRakamGizle]` ile işaretli alan (`3K.Application/Common/LogdaRakamGizleAttribute.cs`) | Metinse bütün rakamlar `*` olur, harfler kalır ("ali 1000000" → "ali *******"); metin değilse `***`. Yarım yazılmış numarayı da gizler. Şu an yalnız `SoforlerQuery.Arama` işaretlidir |
| Dosya akışı / `byte[]` | İçerik okunmaz; yalnız boyut (`<dosya akışı, N bayt>`, `<N bayt>`) |
| `Required…` adlı yetki bildirimi, `PermissionMatch` | Yazılmaz (isteğin girdisi değildir) |
| Uzun değerler | Metin 200 karakterde, liste 20 öğede, satır toplamı 2000 karakterde kısaltılır. TC maskesi kısaltmadan önce uygulanır; kesilen yerde yarım numara kalmaz |

- Girdi yazılamazsa satır `<girdi yazılamadı>` ile yine yazılır; log yazımı isteği bozmaz.
- **Sınır:** `UnhandledExceptionBehavior` satırındaki istisna mesajı (`Detay`) maskelenmez. Kişisel veri taşıyan
  servisler istisna ve kullanıcı mesajına değer koymaz; şoför servisinin mesajları sabit metindir (`TcKimlikNoKurali`,
  `SoforKurali`).
- HTTP istek logu (`UseSerilogRequestLogging`, `3K_API/Extensions/ApiApplicationBuilderExtensions.cs`) şablonda
  `{RequestPath}` yazar; sorgu metnini yazmaz. Ön yüz şoför aramasında rakam göndermez (GN-13).
- Testler: `IsHatasiLoglamaBehaviorTests` (alan adı, değer maskesi, `[LogdaRakamGizle]`, iptal edilen istek),
  `AracSoforTanimlariPostgresTests.Postgres_SoforKomutlari_409VeLogdaNumaraYok` (uçtan uca 409 satırı).

## Şoför TC kimlik numarası

- **Saklama:** Yalnız şifreli saklanır: `Soforler.TcKimlikNoSifreli`. Koruyucu `SoforKimlikKoruyucu`'dur
  (`3K.Infrastructure/Services/GridNakliye`), amaç metni `3K.Sofor.TcKimlikNo.v1`. Maske için son iki hane ayrı kolondadır
  (`TcKimlikNoSonIki`). İki kolon birlikte dolar ve boşalır (`CK_Soforler_Kimlik_Birlikte`). Düz metin numara hiçbir
  kolonda yoktur.
- **Okuma:** Numara yazılır, geri okunmaz. Hiçbir uç tam numarayı döndürmez; yanıtta `tcKimlikNoMaskeli`
  (`*********46`) ve `kimlikVar` vardır. Arama yalnız ad soyaddadır.
- **Mesajlar:** Doğrulama ve çakışma mesajları numarayı taşımaz.
- **Onay kuyruğu:** İstekler onaya bağlanmaz. Onaya bağlanan komutun gövdesi onay kuyruğunda saklandığı için, TC
  taşıyan bir istek onaya bağlanırsa numara kuyrukta düz metin kalırdı.
- **Eşzamanlılık:** Şifreleme belirlenimci olmadığından benzersiz indeks yoktur. Aynı numara denetimi ve yazma,
  numaranın son iki hanesine göre alınan advisory lock altında tek transaction'dır.
- **İz:** Kimliğin değiştirilmesi ve silinmesi servis loguna numarasız Warning yazar (şoför Id, işlem, kullanıcı Id).
- **Silme:** Kimlik bilgisi yalnız pasif şoförde silinir (`POST api/soforler/{id}/kimlik-sil`). Şoför kaydı silinmez.

## Data Protection anahtar halkası (2FA ile ortak)

- `AddTwoFactorDataProtection` (`3K_API/Extensions/ApiServiceCollectionExtensions.cs`) tek bir halka kurar
  (`SetApplicationName("3K.IkiFaktor")`). Yolu `TwoFactor:DataProtectionKeysPath`'tir.
- Bu halkayı iki koruyucu kullanır. 2FA TOTP sırları `3K.IkiFaktor.TotpSecret.v1` amacıyla (`IkiFaktorService`),
  şoför TC kimlik numaraları `3K.Sofor.TcKimlikNo.v1` amacıyla şifrelenir. Amaç metni farklı olduğu için biri ötekinin
  değerini çözemez. Amaç metni değişirse eski değerler çözülemez.
- **Yapılandırma:** Yol yapılandırılmamışsa ve ortam Development değilse açılışta Warning yazılır. Canlıda yol kalıcı ve
  yedekli bir klasörü göstermelidir; değer gizli ayarlarda tutulur ve bu dokümana yazılmaz.
- **Halka kaybolursa ya da değişirse** (sunucu taşıma, klasörün yedeklenmemesi, veritabanının halkası farklı bir ortama
  geri yüklenmesi):
  - 2FA sırları ve saklanan TC kimlik numaraları çözülemez.
  - Şoför kayıtları okunmaya ve düzenlenmeye devam eder; maske son iki hane kolonundan gelir.
  - Aynı numara denetimi çözülemeyen kayıtları atlar. Atlanan kayıt sayısı numarasız Warning olarak loglanır
    ("… kaydın şifreli değeri çözülemedi …").
  - Bu kayıtlarda aynı numara ikinci bir şoföre verilebilir. Numaralar yeniden girilmelidir.
- **Yedek:** Halka klasörü veritabanı yedeğiyle birlikte yedeklenmelidir. Yalnız veritabanını geri yüklemek şifreli
  değerleri çözülebilir kılmaz.

## Yeni kişisel veri alanı eklerken

- İstek alanının adı `kimlik`/`tckn` (ya da gizli parçalardan biri) içermiyorsa ve değer serbest metinse
  `[LogdaRakamGizle]` ya da uygun alan adı kullan; `IsHatasiLoglamaBehaviorTests`'e vaka ekle.
- Kişisel veri taşıyan isteği onaya bağlama; bağlanacaksa önce onay kuyruğunda saklamanın nasıl maskeleneceğini kararlaştır.
- Yanıtta yalnız maske döndür; değeri hata mesajına, istisnaya ve servis loguna koyma.
- Şifreli saklanacaksa yeni bir amaç metniyle aynı halkayı kullan ve halka bağımlılığını bu dosyaya ekle.
