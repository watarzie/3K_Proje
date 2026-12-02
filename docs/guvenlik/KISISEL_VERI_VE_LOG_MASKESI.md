# Kişisel veri, hata logu maskesi ve Data Protection anahtar halkası

27 Kasım 2026. Konular: başarısız isteğin log satırına giden girdinin nasıl maskelendiği, şoför TC kimlik numarasının
nasıl saklandığı ve iki şifreli verinin (2FA sırları, TC kimlik numaraları) ortak anahtar halkasına bağımlılığı.
İş kuralları: katalog GN-05–GN-11 ([GRID_3K_IS_KURALLARI.md](../is-kurallari/GRID_3K_IS_KURALLARI.md#grid-nakliye));
Grid seferindeki şoför bilgisi GN-14, GN-15 ve GN-19 ([bölüm 7.20](../is-kurallari/GRID_3K_IS_KURALLARI.md#grid-seferleri); 28 Kasım 2026);
irsaliye belgeleri GN-35 ve GN-42 ([bölüm 7.21](../is-kurallari/GRID_3K_IS_KURALLARI.md#grid-sefer-irsaliyesi); 3 Aralık 2026).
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
- **Yeniden aktif etme:** Kimliği silinmiş şoför TC kimlik numarası girilmeden aktif edilemez (400, sabit mesaj;
  `SoforKurali.AktifEtmeKimligiGecerli`).

## Grid seferinde şoför bilgisi (28 Kasım 2026)

- **Kopya:** Sefer açılırken (Faz 5'ten beri Grid Sahası'nda irsaliye oluşturulurken) şoförün yalnız ad soyadı sefere
  kopyalanır (`GridSeferleri.SoforAdSoyad`). Kopya, iptal edilmemiş seferde düzenlemeyle araç ya da şoför değiştirilirse
  yenilenir (yola çıkmış seferde irsaliye revizyonu artar); şoför kartında ad sonradan değişse de seferde eski ad kalır. Sefer silinmez; şoför kaydı da seferden `RESTRICT` ile
  korunur.
- **TC seferde yoktur:** Seferde TC kimlik numarası, maskesi, son iki hanesi ya da şifreli değeri saklanmaz ve
  döndürülmez. Sefer liste ve detayında şoför `soforId` ve ad soyadla, "mevcut irsaliyeye ekle" listesinde
  (`eklenebilir`) ve irsaliye penceresinin `secenekler` yanıtında yalnız ad soyadla (seçeneklerde `id` ile) görünür. Ürün listelerindeki `aktifSevkSeferleri`
  şoför bilgisi taşımaz (sefer no ve plaka).
- **Kimlik denetimi okumadan yapılır:** İrsaliye oluştururken (sefer açarken) ve şoför değiştirirken şoförün kimliğinin kayıtlı olduğu
  `TcKimlikNoSonIki` kolonunun doluluğundan anlaşılır. `secenekler` de bu kolona göre süzer. Şifreli değer okunmaz,
  çözülmez; anahtar halkası kaybolsa da sefer açılır.
- **Kimlik silinince:** Pasif şoförün kimliği silinirse geçmiş seferlerdeki ad soyad kopyası kalır (TC zaten yoktur).
  Kimliksiz şoför `secenekler`de görünmez, yeni sefere atanamaz (400) ve numara girilmeden aktif edilemez.
- **Log:** Sefer listesi araması (`GridSeferleriQuery.Arama`) `[LogdaRakamGizle]` ile işaretli değildir (plaka ve
  sefer no rakamları görünür kalır). Aramaya yazılmış geçerli TC biçimli 11 haneli dizi, değer maskesiyle yine `***`
  olur. Commit sonrası kayıt uzlaştırmasının ve ürün listesi sefer okumasının Error/Warning satırları en çok satır
  ya da kayıt sayısı yazar; satır kimliği ve kişisel veri yazmaz. Hareket geçmişine sefer ve şoför bilgisi yazılmaz.
- Sevk kaydında ve sefer detayında kullanıcı bilgisi olarak sevk eden, açan ve çıkaran kullanıcının ad soyadı
  döner (sefer ekranı izniyle).

## Grid sefer irsaliyesi (Faz 3, 28 Kasım 2026)

- **Tam TC yalnız irsaliye PDF'inde:** `GET api/grid-seferleri/{id}/irsaliye` şoförün TC kimlik numarasını
  `ISoforKimlikKoruyucu` ile çözer ve yalnız PDF'e yazar (`GridSeferRaporService.IrsaliyeAsync`). Uç ayrı izin ister:
  `grid-sefer-irsaliye` R ve `grid-seferleri` R birlikte (Id 5272; betik 42 yalnız Admin'e verir). Numara hiçbir JSON
  yanıtına, log satırına, hata mesajına ya da hareket kaydına girmez. Kimliği silinmiş şoförde "Kayıtlı değil",
  çözülemeyen değerde (anahtar halkası değişmiş) "Okunamadı" yazılır. Numara seferde saklanmaz: belge indirme anındaki
  şoför kartından okunur (ad soyad ise seferdeki kopyadır; kart sonradan değiştiyse eski seferin irsaliyesi kartın
  güncel numarasını yazar).
- **Görünürlük:** İrsaliye izni Grid R görünürlüğünü aşar: belge aracın tamamıdır, kullanıcının Grid R’si olmayan proje
  tiplerinin kalemleri (proje no, müşteri, barkod, ürün) de yazılır. Yanıt `Cache-Control: no-store` taşır.
- **İz:** Her irsaliye hazırlanışı servis loguna numarasız bir Warning yazar (sefer Id, kullanıcı Id). İçerik revizyonunda
  (azalış, geri alma, satır/proje silme) ve araç/şoför düzenlemesinde numarasız bir Information yazılır: sefer Id, kayıt
  sayısı, yeni revizyon, kullanıcı Id (proje silmede silen kullanıcı). Faz 5'te mevcut irsaliyeye ekin izi
  `GridIrsaliyeEkleri` satırıdır (sefer, revizyon, ekleyen kullanıcı Id; kişisel veri yok).
- **Sefer raporu ve dönem raporu TC içermez** (`GET api/grid-seferleri/{id}/rapor`, `GET api/grid-seferleri/rapor/{format}`;
  `grid-seferleri` R). Dönem raporunun süzgeç satırına kullanıcının yazdığı arama metni basılır.
- **Log maskesi:** Faz 3 istekleri (`GridSeferIrsaliyeQuery`, `GridSeferRaporuQuery`, `GridSeferDonemRaporuQuery`) gizli
  alan taşımaz; arama alanları liste aramasıyla aynı kuraldadır (geçerli TC biçimli dizi değer maskesiyle `***`).
  `IstekGirdisi` değişmedi. Faz 3'ün bağlama istekleri Faz 5'te kaldırıldı.
- **Kullanıcı adı:** Sefer detayındaki sevk kayıtları sefere ekleyen ya da bağlayan kullanıcının ad soyadını da döndürür
  (`sefereEkleyen`; sefer ekranı izniyle). Grid Sahası'nın irsaliyesiz sevk listesi (`grid-saha-gorunumu` R) yalnız sevk
  eden kullanıcının ad soyadını döndürür.
- **Ön yüz:** İrsaliye, sefer raporu ve dönem raporu indirme hatalarında sunucu mesajındaki 11 haneli diziler ekrana
  yazılmadan maskelenir (`tcMaskele`).

## Grid Sahası'ndan irsaliye ve irsaliye kalemleri Excel'i (Faz 5, 3 Aralık 2026)

- **Excel'de kişisel veri yok:** `GET api/grid-seferleri/{id}/irsaliye-excel` (`grid-seferleri` R) yalnız sıra no, MAL
  (proje no + ürün adı), miktar, birim kodu ve birim fiyat (0) yazar; TC kimlik numarası, şoför adı ve barkod yoktur.
  Belge özelliklerinde yazar ve son değiştiren "3K", kuruluş boştur (`GridSeferRaporDosyaService.BelgeSahibi`). Gömülü
  şablonda (`3K.Infrastructure/Resources/Irsaliye/IrsaliyeKalemEkleme.xlsx`) kişi adı, kayıt klasörü yolu, son yazdırma
  anı, yazıcı ayarı ve örnek satır yoktur (`GridIrsaliyeSahadanTests.IrsaliyeExcel_SablonKorunur_KalemlerYazilir`). Dosya
  Grid'e iletilir; kullanıcının göremediği proje tipinden kalem varsa üretilmez (409), görünürlük aşılmaz.
- **Log maskesi:** İrsaliye komutları (`GridIrsaliyeOlusturCommand`, `GridIrsaliyeyeEkleCommand`) kişisel veri taşımaz.
  `islemAnahtari` alanı adında "anahtar" geçtiği için hata logunda `***` yazılır (`IstekGirdisi` değişmedi). Grid Sahası
  irsaliyesiz sevk araması (`GetGridSahaIrsaliyesizSevklerQuery.Arama`) `[LogdaRakamGizle]` ile işaretli değildir; geçerli
  TC biçimli dizi değer maskesiyle `***` olur. Uzlaştırmanın kilit beklemesi Warning'i ve Error'u yalnız satır sayısı yazar.
- **Onay yok:** İrsaliye komutları onaya bağlanmaz (202 yok).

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
