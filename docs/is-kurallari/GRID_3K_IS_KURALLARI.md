# Grid ve 3K İş Kuralları Kataloğu

**Sürüm:** 1.0 — 12 Eylül 2026  
**Kapsam:** Grid ve 3K; bu modülleri doğrudan etkileyen çeki, tahsis, stok/proje/tedarikçi, saha/yedek, sandık, sevkiyat, onay ve yetki bağlantıları.

## İçindekiler

- [Okuma kılavuzu ve kapsam sınırı](#kapsam)
- [1. Temel kavramlar ve değişmez ayrımlar](#kavramlar)
- [2. Miktar ve genel durum hesapları](#hesaplar)
- [3. Yetki ve dinamik onay](#yetki-onay)
- [4. Ortak kilit, kalite ve süreç kuralları](#kilit-kalite)
- [5. Normal proje–saha–yedek ilişkisi ve tamamlanma](#saha)
- [6. Sandık kapatma, nihai sevkiyat, silme ve raporlar](#sandik)
- [7. Grid kuralları](#grid)
  - [7.19. Grid Nakliye: araç ve şoför tanımları](#grid-nakliye)
  - [7.20. Grid Nakliye: Grid seferleri ve sevk kayıtları](#grid-seferleri)
  - [7.21. Grid Nakliye: irsaliye, Grid Sahası'ndan irsaliye oluşturma, sonradan ek ve raporlar](#grid-sefer-irsaliyesi)
- [8. 3K karşılama kuralları](#uck)
- [9. Kaynak, tahsis, taşıma ve çeki güncelleme kuralları](#kaynak-tahsis)
- [10. Kullanıcı senaryoları: sonuç nasıl okunmalı?](#ornekler)
- [11. Farklı işlem yolları ve dikkat edilmesi gereken sınırlar](#farklar)
- [12. Kaynak ve doğrulama envanteri](#kaynaklar)

<a id="kapsam"></a>

## Okuma kılavuzu ve kapsam sınırı

Bu doküman, mevcut backend ve önyüzün **uyguladığı davranışların** yazılı dökümüdür; yeni bir iş kuralı önerisi değildir. Ana inceleme backend çalışma ağacı ve `C:/Users/Watarzie/Desktop/3k_onyuz` önyüzü üzerinden yapılmıştır. Henüz commit edilmemiş son Grid/3K düzeltmeleri de kapsamdadır. Canlıda aynı sürümün ve aynı veritabanı ayarlarının bulunduğu varsayılmamıştır.

- **Ortak kurallar:** miktarların anlamı, durum hesabı, yetki/onay, kilit ve saha ilişkisi.
- **G-…:** Grid kuralları.
- **U-…:** 3K kuralları.
- **K-…:** kaynak, tahsis ve revizyon kuralları.
- **YK-…:** araç yükleme (saha) kuralları (bölüm 6.4).
- **GN-…:** Grid Nakliye: araç ve şoför tanımları (bölüm 7.19, GN-01–GN-13), Grid seferleri ve sevk kayıtları (bölüm 7.20, GN-14–GN-28), irsaliye, Grid Sahası'ndan irsaliye oluşturma, sonradan ek ve raporlar (bölüm 7.21, GN-29–GN-42; Faz 5, 03.12.2026: sefer = irsaliye). Bunlar kendi başına Grid/3K kuralı değildir ve Grid/3K sayaçlarını değiştirmez. Grid sevkine bağlı oldukları için aşağıdaki kapsam dışı notuna rağmen bu katalogda tutulur.
- **“Mevcut uygulama farkı”** olarak belirtilen yerler, farklı işlem yollarının aynı kontrolü uygulamadığını gösterir. Bunlar tek bir ideal kurala dönüştürülerek gizlenmemiştir.
- Kod referansları belge hazırlanırken incelenen sürüme aittir; ileride satır numaraları değişebilir.
- Yerel veritabanı yapılandırmaları ayrıca tarihli bir anlık görüntü olarak verilmiştir. Kalıcı ürün politikası değildir.
- Bu çalışma kod/veri değiştirmeden hazırlanmış bir kural envanteridir; her canlı senaryonun çalıştırıldığı bir kabul testi veya hatasızlık garantisi değildir.
- Ambalaj üretim hesabı, finans tarifeleri ve sistemin Grid/3K dışındaki bağımsız modülleri bu dokümanın kapsamı dışındadır.

<a id="kavramlar"></a>

## 1. Temel kavramlar ve değişmez ayrımlar

| Kavram | Sistemdeki karşılığı | Anlamı |
|---|---|---|
| Güncel çeki ihtiyacı | `CekiSatiri.IstenenAdet` | Operasyonun güncel hedef miktarıdır. |
| İlk miktar referansı | `OrijinalIstenenAdet` | İlk gerçek miktar değişikliğinde önceki miktar saklanır; güncel hesabın girdisi değildir. |
| Sandığa tahsis | `SandikIcerik.TahsisMiktari` | Güncel ihtiyacın ilgili sandığa ayrılan kısmıdır. Fiziksel teslim değildir. |
| Sandığa konulan | `SandikIcerik.KonulanAdet` | İlgili sandıkta fiziksel karşılanan/konulan miktardır. |
| Grid gelen | `GridGelenAdet` | Grid tarafında bulunan/gelen miktardır; 3K teslimi değildir. |
| Aktif Grid sevki | `GridSevkMiktari` | Aktif sevk kaydının miktarıdır; geçmiş sevklerin toplamı değildir. |
| Aktif sevkten karşılanan | `AktifGridSevkKarsilananMiktari` | Aktif sevkin 3K tarafından işlenen miktarını geçmiş teslimlerden ayırır. Ana satırda ve sandık içeriğinde tutulur. |
| Kümülatif Grid teslimi | `GelenMiktar` | 3K tarafına fiziksel ulaşan Grid miktarıdır; kaynak karşılamaları ayrıca tutulur. |
| Diğer karşılamalar | `StokKarsilanan / ProjeKarsilanan / TedarikciKarsilanan` | Kaynak bazlı miktarlardır; birbiri yerine kullanılmaz. |
| Başka projeye verilen | `ProjeGonderilen` | Kaynak satırın net fiziksel karşılamasını azaltır; kalanını artırabilir. |
| Trafo sevk | `TrafoSevkAdet` | İhtiyacı normal 3K tesliminden ayrı kapatan miktardır. |
| Yeniden sevk borcu | `YenidenSevkGerekliAdet` | Sonuçlandırılmış eksik/gelmedi/iade gibi akışlardan kalan yeniden sevk ihtiyacıdır. |
| Grid durumu | `GridDurumuId` | Grid'deki tedarik/iş durumu. |
| Grid sevk durumu | `GridSevkDurumuId` | Grid → 3K sevk süreci. |
| 3K durumu | `UcKDurumuId` | 3K karşılama/teslim sonucu. |
| Genel ürün durumu | `DurumId` | Durumlar ve kalan hesabından türetilen operasyon sonucu. |
| Sandık/proje sevki | `Sandik.DurumId / Proje.DurumId` | Fiziksel son sevkiyat aşaması; Grid → 3K sevkiyle aynı değildir. |

**O-01.** Kimliklendirme yalnız barkodla yapılmaz. Aynı barkod aynı projede birden fazla çeki satırında bulunabilir. İşlem anahtarı ilgili `CekiSatiriId`, gerekiyorsa `SandikIcerikId`, proje ve sandık bağlamıdır.

**O-02.** Miktarlar ondalıklıdır. Temel miktar alanları `decimal`, veritabanı hassasiyeti ilgili alanlarda `numeric(18,4)` olarak tanımlanmıştır. Ana güncel miktar modeli ondalıklıdır; ekranda tam sayı görünmesi verinin tamsayı olduğu anlamına gelmez. Eski stok ucundaki fiili integer dönüşümü K-057'de ayrıca belirtilmiştir.

**O-03.** “Grid'e tam geldi”, “sevk adeti tam geldi”, “ihtiyaç tamamlandı”, “sandık kapandı” ve “proje sevk edildi” farklı sonuçlardır. Birinin gerçekleşmesi diğerlerini kendiliğinden garanti etmez.

**O-04.** Örnek: ihtiyaç 35, Grid gelen 35, 3K'ya sevk 32, 3K teslim 32 ise **sevk tam teslim alınmış olabilir; ürünün 3 adet ihtiyacı sürer**. “Tam geldi” etiketi tek başına 35 adedin tamamlandığını göstermez.

**O-05.** İptal/Grid kapandı ile kalan sıfırlanabilir; bu sıfırlama fiziksel teslim, stok girişi veya sevkiyat kaydı üretildiği anlamına gelmez.

**O-06.** Orijinal miktar ilk değişiklik referansıdır; tam revizyon geçmişi değildir. Örneğin 1→3→4 değişikliğinde güncel 4, referans 1 kalır. Ayrıntılı değişiklikler hareket/revizyon kayıtlarından izlenir.

Kaynak: [CekiSatiri.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs), [SandikIcerik.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/SandikIcerik.cs), [AppDbContext.cs:310](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Data/AppDbContext.cs:310).

<a id="hesaplar"></a>

## 2. Miktar ve genel durum hesapları

### 2.1 Hesap sözlüğü

Aşağıdaki formüllerde **I** güncel istenen, **G** 3K Grid teslimi, **S** stok, **P** projeden, **T** tedarikçi, **V** başka projeye verilen, **TR** trafo sevk miktarıdır.

| Hesap | Mevcut formül / davranış |
|---|---|
| Net kümülatif karşılanan | `G + S + P + T - V` |
| Aritmetik ihtiyaç | `I - G - S - P - T + V - TR` |
| Operasyonel kalan | Grid İptal veya Grid Kapandı ise 0; aksi halde aritmetik ihtiyacın en az 0 olan değeri. Hatalı miktar/uyumsuzluk varken sonuç ≤0 ise açık iş işareti olarak 1. |
| Grid eksik | İptal/Grid Kapandı ise 0; aksi halde `I - GridGelenAdet - TR`. Entity özelliğinde ayrıca sıfıra kırpma yoktur. |
| Entity `EksikMiktar` | Grid Kapandı ise 0; aksi halde `max(I - net kümülatif, 0)`. Bu ham özellik trafoyu düşmez ve İptal için ayrı sıfır kuralı taşımaz. |
| Saha etkili kalan | Normal kaynak satırda `max(operasyonel kalan - ilgili saha haritasındaki karşılık, 0)`; saha kopyasında kendi kalanıdır. Haritanın “aktarım”, “iş tamamlama” veya “sevk edilmiş gerçekleşen” olması çağrılan ekrana göre önemlidir. |

**H-01.** Grid sevk miktarı kalan formülünden doğrudan düşülmez; malın 3K'ya gerçekten ulaşması/karşılanması gerekir.

**H-02.** `KarsilananMiktar` alternatif kaynakların toplam yardımcı alanıdır ve bazı güncel üst sınır doğrulamalarında da kullanılır. Kaynak bazlı alanlarla birlikte yeniden toplanırsa çift sayım oluşur. Güncel kalan hesabı ayrıntılı kaynak alanlarını kullanır.

**H-03.** Hatalı üründe kalan 1 gösterimi her zaman “tam 1 fiziksel adet eksik” anlamına gelmez; miktar dolsa da işin tamamlanmadığını koruyan işaret olabilir. Kapasite ve fiziksel ihtiyaç kontrolleri bu gösterimle karıştırılmamalıdır.

**H-04.** Sandık satırının tahsisi ile çeki ana toplamı farklıysa, dağıtılmış ürünlerde bu fark geçerli olabilir. Miktar revizyonunda tek tahsisli satırın güncellenmesi ve çok tahsisli satırın korunması K bölümünde açıklanmıştır.

**H-05.** Ekrandaki “Eksik”, “Kalan”, rapordaki eksik ve entity `EksikMiktar` aynı isim altında tek formül değildir. Gerçek ekran/rapor eşlemesi aşağıdaki modül bölümlerindedir.

Kaynak: [CekiSatiri.cs:164](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:164), [CekiSatiriKalanHelper.cs:8](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Helpers/CekiSatiriKalanHelper.cs:8), [GridUcKSevkPartisiKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs).

### 2.2 Genel durum belirleme sırası

`DurumHesaplaService.HesaplaGenelDurum` şu önceliklerle çalışır:

| Öncelik / Grid durumu | 3K durumu | İlk genel sonuç |
|---|---|---|
| En önce | Paketlendi | Tamamlandı |
| En önce | İade Edildi | Geri Gönderildi |
| İptal | Diğer | İptal/Pasif |
| Siparişte | Diğer | Siparişte |
| Gelmedi | Diğer | Gelmedi |
| Trafo Sevk | Tam / Kontrol | Tamamlandı |
| Trafo Sevk | Eksik | Eksik |
| Trafo Sevk | Diğer | Trafo Sevk |
| Tam Geldi | Tam / Kontrol | Tamamlandı |
| Tam Geldi | Eksik | Eksik |
| Tam Geldi | Gelmedi | Kayıp |
| Tam Geldi | Diğer | Grid'de Hazır |
| Eksik Geldi | Tam / Kontrol | Kısmi Tamamlandı |
| Eksik Geldi | Eksik | Eksik |
| Eksik Geldi | Gelmedi | Kayıp |
| Eksik Geldi | Diğer | Grid'de Eksik |
| Yukarıdakilere girmeyen | Tam / Kontrol / Projeden / Stoktan / Tedarikçiden | Tamamlandı |
| Yukarıdakilere girmeyen | Eksik / Geri / Hatalı | Sırasıyla Eksik / Geri Gönderildi / Hatalı |
| Yukarıdakilere girmeyen | Eski Başka Projeye Verildi | Başka Projeye Verildi |
| Diğer | Diğer | Bekliyor |

**H-06.** Bu tablo yalnız ilk aşamadır. Ardından `HesaplaKalanVeDurum` çağrılan yollarda kalan ≤0 ise genel durum Tamamlandı yapılır. Kalan >0 ve ilk sonuç Tamamlandı ise net karşılanan+trafo >0 olduğunda Kısmi Tamamlandı, yoksa Eksik yapılır. Diğer ilk sonuçlar aynen kalabilir.

**H-07.** Dolayısıyla genel durum tek başına Grid veya 3K durumunun kopyası değildir. Her endpoint aynı ikinci aşamayı çağırıyor varsayılmamalıdır.

Kaynak: [DurumHesaplaService.cs:13](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/DurumHesaplaService.cs:13), [DurumHesaplaService.cs:113](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/DurumHesaplaService.cs:113).

<a id="yetki-onay"></a>

## 3. Yetki ve dinamik onay

### 3.1 Erişim kuralları

**Y-01.** Güvenli isteklerde oturum ve kullanıcı kimliği zorunludur. Menü yetkisi bulunmadan API'ye doğrudan istek atmak yetki kontrolünü kaldırmaz.

**Y-02.** Korunan işlemin menü/işlem izni sunucudaki açık sözleşme veya `RequestMenuPermissionResolver` kataloğundan gelir. `X-Menu-Kod` yetki sağlamaz. Tanımlanmamış korumalı işlem reddedilir. Proje, sandık ve satır bağlamı gerektiren işlemlerde gerçek proje tipi/ilişkisi veritabanından doğrulanır.

**Y-03.** Okuma için R, değiştiren işlem için W gerekir; rapor indirme komutları okuma olarak açık tanımlıdır. W, R gereksinimini de karşılar. Menü ağacında üst N alt erişimi kapatır; üst R alt W işlemlerini engeller ve alt okuma iznini en fazla R ile sınırlar. Üst W, ayrı alt izni kendiliğinden vermez. Yalnız W anlamı taşıyan işlem düğümünün üst R altında etkin değeri N'dir. Çoklu izinlerde varsayılan `All` (AND); aynı endpoint'i kullanan izinli ekranlar `Any` (OR) grubuyla belirtilir. Ayrı gruplar ve toplu seçimde ayrı gerçek projelerin gereksinimleri birlikte sağlanır. Ekran sekmeleri ağaçta ayrı düğüm olabilir. Finans'ta 13.10.2026'dan beri yetki yalnız sekme ve alt sekme düğümlerindedir (`finans-sekme-*`, modül kökü `finans-yonetimi` tavandır): sekmenin (alt sekmeye bağlı uçta alt sekmenin) R'si sorguları ve bütün alanları (tutar, birim fiyat, gelir, gider, kârlılık, ölçü, m³) açar, W'si işlemleri (kalıcı silme dahil) açar. Üç sekmenin uçları alt sekmeye bağlıdır (`20261013_03_Finans_Alt_Sekme_Yetkileri.sql`): İş Takibi → Aylık görünüm (aylık iş listesi, sandık kırılımı, aylık değer, tek seferlik iş; aylık ve sipariş durum rapor dosyaları Raporlar ile `Any`), Tüm dönemlerde ara (yalnız ekranı açar; genel arama kayıt sekmeleri kümesiyle çalışır) ve Bekleyen işler (yaşlandırma; Panel ve Raporlar ile `Any`); Tanımlar → Düzenli İşler, Ürün ve Tarifeler (ürün/tarife, yeniden fiyatlama, tarife düzeltme ve önizlemesi) ve Para Birimi ve Vade (para birimi ve vade parametresi kaydı; parametre okuması Faturalar ile `Any`); PO/Fatura → PO'lar (PO düzeltme/iptal ve PO açma kümesi) ve Faturalar (fatura listesi, giriş, düzeltme, iptal, ödeme); PO listesi PO'lar veya Faturalar ile açılır. Sekme düğümü alt sekmenin tavanıdır: sekmenin W'si alt sekme iznini kendiliğinden vermez (alt sekme kaydı yoksa N), sekme R altında alt sekme W etkin R'dir, sekme izni olmadan alt sekme izni bir şey açmaz. İş kaydı düzenleme (fiyatlandırma, hacim, finans tarihi, iptal/geri alma; İş Takibi veya Münferit İşler) ile iş kaydı/PO/fatura detayı sekme düzeyinde kalır. Finans'ta alt işlem/alan kodu ve yanıtta alan maskesi yoktur; rapor ve belge dosyaları ayrıca alan izni istemez. Birden çok sekmenin kullandığı ortak uçlar kümedeki herhangi bir sekmenin iznini (`Any`) ister; kayda bağlı işlemler (belge yükleme, kalıcı silme ve önizlemesi) hedef kaydın sekmesinin W'sini ister (PO → PO'lar, fatura → Faturalar alt sekmesi). İş Takibi üstündeki vade uyarısı ayrı `finans-vade-uyarisi` R iznidir: sekme izinleri onu açmaz, o da sekme açmaz. Ambalaj alan maskesi bu kuralın dışındadır. [Sunucu işlem/yetki kataloğu](../guvenlik/SUNUCU_YETKI_ESLEMESI.md).

**Y-04.** Rol, kullanıcı/rol ilişkisi ve `RolYetkileri` kayıtlarıyla doğrulanır. Normal menü yetki kontrolünde genel bir “Admin her menüyü atlar” istisnası yoktur.

**Y-05.** Menü görüntüleme/yazma izni ile **başkasının işlemini onaylama yetkisi** farklıdır. Onay merkezine giriş izni, listedeki her işlemi onaylayabilme anlamına gelmez.

**Y-06.** Mevcut kodda onay yetkisi için özel bir Admin istisnası vardır: rol ID=1 **veya** rol adı Admin olan kullanıcı tüm onay işlemlerine erişebilir ve kendi talebini onaylayabilir. Diğer roller için `OnayIslemYetkileri` kullanılır; kendi taleplerini onaylayamazlar. Bu gerçek uygulama istisnasıdır; “yetkilerin tamamı yalnız DB kural satırıdır” denemez.

Kaynak: [AuthorizationBehavior.cs:25](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Behaviors/AuthorizationBehavior.cs:25), [RolService.cs:71](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/RolService.cs:71), [OnayYetkiService.cs:18](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/OnayYetkiService.cs:18).

### 3.2 Hangi durumda onaya düşer?

**Y-07.** Proje/sandık sevkiyat kilidini açma komutları her zaman onay ister. Kilit açma modu, hedef ve açıklama talebin parçasıdır. Sevkiyat kaydı korunarak açmada açıklama zorunludur ve ayrı düzeltme izni aranır (L-12).

**Y-08.** Çeki revizyonu uygulama ve sandık lokasyon atama gibi yapılandırılabilir işlemler `OnayOperasyonKurallari` tablosunu okur. Bu tür bir işlem için kayıt yoksa varsayılan **onay gerekli**dir.

**Y-09.** Tekil `UcKDurumGuncelleCommand`, seçilen 3K durumuna ait `IslemOnayKurallari` kaydını kullanır. Bu türde kayıt yoksa varsayılan **onay gerekmiyor**dur. Kuralların bu iki varsayılanı birbirinden farklıdır.

**Y-10.** 3K durumuna bağlı kurallar 24 saatlik uygulama belleği önbelleği kullanır. Yönetim komutu ilgili önbelleği temizler; DB'ye elle müdahalenin tüm çalışan uygulamalarda anında etkili olduğu varsayılmamalıdır.

**Y-11.** Onay gereken komut hemen işlenmez: işlem kodu, komut verisi, talep eden, proje/referans ve bekleyen durum kaydedilir. Kullanıcıya kuyruğa alındığı bildirilir. Talebin açılması fiziksel sevk/teslim değildir.

**Y-12.** Onaylayan kişinin işlem kodu yetkisi kontrol edilir; bekleyen talep bir kez karar alınabilecek şekilde sahiplenilir. Onaylı komut tekrar aynı iş kurallarından geçirilir; arada değişen stok, tahsis, kilit veya miktar nedeniyle çalıştırma başarısız olabilir.

**Y-13.** “Onaylandı fakat çalıştırılamadı” mümkündür: onay kararı ile işin başarıyla uygulanması farklı alanlardır. Başarısızlıkta veriyi elle değiştirmek veya aynı talebi başarı varsayarak sürdürmek doğru değildir; yürütme sonucu kontrol edilir.

**Y-14.** Eski “Başka Projeye Verildi” onay tanımı/verisi bulunması, yeni ekranda bağımsız bir işlem olduğu anlamına gelmez. Güncel projeden karşılama hedef işlem üzerinden yürür.

**Y-15 — Mevcut uygulama farkı.** Tekil 3K komutunun onay arayüzünü taşımayan toplu/alternatif komutlara bu kontrol kendiliğinden yayılmaz. Tekil tedarikçi veya projeden onay ayarından hareketle her API yolunun aynı onaya tabi olduğu söylenemez; U/K bölümlerindeki yol ayrımlarına bakılmalıdır.

**Y-16.** Sandık kapatmada `ForceClose` kullanıcının eksik/hatalı ürün uyarısını kabul etmesidir; ayrı dinamik onay merkezi talebiyle aynı mekanizma değildir.

Kaynak: [ApprovalBehavior.cs:39](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Behaviors/ApprovalBehavior.cs:39), [IslemOnaylaCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/OnayIslemleri/Commands/IslemOnaylaCommandHandler.cs), [UpdateOnayKuraliCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/OnayIslemleri/Commands/UpdateOnayKuraliCommand.cs), [UcKDurumGuncelleCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommand.cs).

**Y-17 — PO öncesi iş onayı (17.10.2026).** Finans'ta üretimden gelen proje kalemleri (Ana ambalaj, Sarf kereste, İlave, İç sandık, Saha, Yedek, Diğer üretim) PO'ya bağlanmadan önce onaylanır; özel iş ve düzenli iş onay istemez. Onay kalem (iş kaydı) üzerinde tutulur; kullanıcı kalemleri "Onaya gönder" ile PO seçicisindeki grup (proje × iş türü × para birimi) başına tek talep olarak sunar (PO açma sekmelerinin W izni). Talep, kalemlerin o anki değişmez görüntüsünü (sandık, ölçü, adet, m³, birim fiyat, net tutar) saklar ve `FINANS_PO_IS_ONAYI` koduyla Onay Merkezi'ne düşer (`IConfigurableApproval`; kural kaydı yoksa onay gerekli). Onaycı yetkisi Y-05/Y-06 ile aynıdır (`OnayIslemYetkileri`; Admin dışında kendi talebini onaylayamaz); onaycı detayı Finans sekme izni olmadan görür. Onay uygulanırken kalem görüntüden farklıysa (net tutar, para birimi, iş türü, iptal, başka talebe geçme) hiçbir kalem onaylanmaz ("onaylandı fakat uygulanamadı", Y-13). Onaydan sonra kalemin net tutarı veya para birimi değişirse onay düşer ve kalem yeniden onaya gönderilir; finans tarihi/açıklama değişikliği onayı düşürmez. Ret nedeni kalemde görünür; onayı geri alma yoktur. Kural açıkken onayı geçerli olmayan kapsamdaki kalem yeni PO'ya, mevcut PO'ya (kalem ve grup yolu) ve PO tutar artışına bağlanamaz (409); PO tutarını azaltmak serbesttir. Kural kapalıyken PO onay aramaz, "Onaya gönder" kalemi hemen onaylar. Geçiş betiği (`20261017_01`) iptal edilmemiş PO'ya bağlı proje kayıtlarını o anki net tutarla onaylı sayar.

Kaynak: [FinansPoOnayKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/FinansPoOnayKurali.cs), [FinansPoOnayService.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Finans/FinansPoOnayService.cs), [FinansPoOnayOkuyucu.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Finans/FinansPoOnayOkuyucu.cs), [FinansPoOnayCommands.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/FinansIslemleri/Commands/FinansPoOnayCommands.cs).

### 3.3 Yerel veritabanı ayarları — 12.09.2026 anlık görüntü

**Kaynak:** localhost / 3K_Db, yalnız okunarak incelendi. Canlı ayarlarla eşitliği doğrulanmadı. Bu tabloda bir lookup tanımının bulunması, Hatalı Ürün/Başka Projeye Verildi gibi eski tiplerin güncel 3K işlem ekranında kullanılabildiği anlamına gelmez.

| 3K işlemi | Yerelde onay |
|---|---|
| Sevk Adeti Tam Geldi | Hayır |
| Sevk Adeti Eksik Geldi | Hayır |
| Gelmedi | Hayır |
| Projeden Karşılandı | Evet |
| Stoktan Karşılandı | Hayır |
| Tedarikçiden Geldi | Hayır |
| Başka Projeye Verildi (eski tanım) | Evet |
| Geri Gönderildi | Hayır |
| Hatalı Ürün | Hayır |
| Fazla Geldi | Hayır |
| Çeki Revizyonu Uygula (operasyon kuralı) | Evet |
| Sandık Lokasyon Güncelle (operasyon kuralı) | Hayır |
| Proje/Sandık Kilidi Aç | Komut gereği her zaman |

Yerelde ilgili Grid/3K işlem kodlarına atanmış onay rolleri **Admin** ve **Sevkiyat Sorumlu Mühendis**tir. Sandık lokasyon güncelleme kodunda atanmış rol Admin'dir. “Sistem Yönetici” rolünün onay merkezine W erişimi bulunması, bu tabloda otomatik olarak aynı işlem onaylarını aldığı anlamına gelmez.

| Menü kodu | W rolleri (okuma+yazma) | Yalnız R rolleri |
|---|---|---|
| grid-is-listesi | Admin, PersonelGrid, Sevkiyat Sorumlu Mühendis, Sistem Yönetici | Görüntüleyici Yükleyici |
| grid-modulu | Admin, PersonelGrid, Sevkiyat Sorumlu Mühendis, Görüntüleyici Yükleyici, Sistem Yönetici | 3K Ustabaşı, Görüntüleyici, Açık Kalem Yetkilisi, Salt Okunur Kullanıcı |
| 3k-is-listesi | Admin, Personel3K, Sistem Yönetici | Görüntüleyici Yükleyici, Salt Okunur Kullanıcı |
| 3k-modulu | Admin, Personel3K, Sevkiyat Sorumlu Mühendis, Sistem Yönetici | 3K Ustabaşı, Görüntüleyici, Görüntüleyici Yükleyici, Salt Okunur Kullanıcı |
| saha-grid-modulu | Admin, PersonelGrid, Sevkiyat Sorumlu Mühendis, Görüntüleyici Yükleyici, Sistem Yönetici | 3K Ustabaşı, Görüntüleyici, GeVernova, Açık Kalem Yetkilisi, Sipariş Operasyon Yetkilisi |
| saha-3k-modulu | Admin, Personel3K, Sistem Yönetici, Sipariş Operasyon Yetkilisi | Sevkiyat Sorumlu Mühendis, 3K Ustabaşı, Görüntüleyici, GeVernova, Görüntüleyici Yükleyici |
| yedek-grid-modulu | Admin, GeVernova, Sistem Yönetici | Görüntüleyici, Görüntüleyici Yükleyici, Sipariş Operasyon Yetkilisi |
| yedek-3k-modulu | Admin, Personel3K, Sistem Yönetici, Sipariş Operasyon Yetkilisi | Görüntüleyici, GeVernova, Görüntüleyici Yükleyici |
| islem-onay-merkezi | Admin, Sevkiyat Sorumlu Mühendis, Sistem Yönetici | — |
| onay-kurallari-yonet | Admin, Sistem Yönetici | — |

<a id="kilit-kalite"></a>

## 4. Ortak kilit, kalite ve süreç kuralları

**L-01.** Fiziksel olarak sevk edilmiş sandık, `SevkiyatDuzeltmeAcikMi=false` ise kilitlidir. Sadece Grid'den 3K'ya sevk etmek fiziksel sandık sevki değildir.

**L-02.** Ürünün kilidi ilgili sandık içerik bağlarından bulunur. Tekil kontrolde gerektiğinde fiili/orijinal sandık numarası da değerlendirilir. Çok sandıklı satırda yalnız ekrandaki numaraya bakarak diğer sandığın kilidi yok sayılamaz.

**L-03.** Tam sevk edilmiş projeye bağlı kayıtlar veri kaydetme aşamasında da korunur. Onaylı sandık düzeltmesi yalnız ilgili kapsamı açar (L-14); bütün projeyi sınırsız düzenlemeye açmaz. Hareket geçmişi ve onay kayıtlarının yazılması bu kilitten ayrı tutulur.

**L-04.** Kilit açmada iki mod farklıdır:

| Mod | Korunan/değişen veri |
|---|---|
| Sevkiyat kaydı korunsun | Sandık sevk edilmiş kalır; düzeltme bayrağı açılır. Sevkiyat ilişkileri/tarihleri otomatik silinmez. 23.10.2026'dan beri gerekçe ve ayrı `sevk-sonrasi-duzeltme` W izni ister (L-12); açılıştaki içerik düzeltme kaydına yazılır (L-13). |
| Sevkiyat geri alınsın | İlgili sevkiyat-sandık ilişkileri kaldırılır; sandık sevk öncesi durumuna, bilgi yoksa Kapandı durumuna döner. Düzeltme bayrağı ve sevk öncesi durum bilgisi temizlenir. |

**L-05.** Son etkin sevkiyat da geri alınmışsa projenin gerçekleşen sevk tarihi temizlenebilir. Başka normal/saha sevki sürüyorsa tarih ve proje durumu buna göre korunur/yeniden hesaplanır.

**L-06.** Kaydı korunarak açılan sandığa yeniden “Sevk Et” yapılmaz; “Düzeltmeyi Tamamla” kullanılır. Bu işlem düzeltme bayrağını kapatır ve sandığı yeniden kilitler, ikinci sevkiyat üretmez. Açık düzeltme kaydı varsa "önce → sonra" farkı kayda ve tamamlama hareketine yazılır (L-13). Projede düzeltmeye açık bütün sandıklar tek işlemde de tamamlanabilir (`SandikSevkiyatDuzeltmeTopluTamamlaCommand`, `POST api/sandik/sevkiyat-duzeltme-toplu-tamamla`, proje sandık yazma izni): her sandığın kaydı ve hareketi ayrı yazılır, proje durumu bir kez hesaplanır, açık düzeltme yoksa 409 döner. Ön yüz: 3K sandık listesinde "Düzeltmeyi Tamamla (N sandık)".

**L-07.** Normal proje yalnız saha üzerinden sevk edilmişse ve açılacak fiziksel normal sandık sevki yoksa, normal proje kilit açma işlemiyle saha sevki iptal edilmez. İlgili saha sevki/aktarımı kendi akışından ele alınır.

**L-08.** Onaylı sevkiyat düzeltmesi kalite, aktif saha, stok, transfer veya miktar kurallarını iptal etmez.

**L-09.** Kalite ve süreç iki ayrı alan ve işlemdir. Kalite/süreç güncellemede geçerli lookup, seçili ürün ve proje ilişkisi aranır. Aktif saha kaynağı veya sevk kilitli sandık varsa işlem engellenir; eski/yeni değer loglanır.

**L-10.** Kalite “Tadilatta”, ilgili Grid/3K operasyonlarında engel olabilir. Tamamlanmış süreç de ilgili işlem/güncelleme yollarında engeldir. Tamamlanmış süreci tekrar süreç seçimiyle değiştirme kontrolü vardır. Tekil/toplu ve devam sevki istisnaları G/U bölümlerinde açıklanır.

**L-11.** Yerel kalite seçenekleri Onaylandı/Tadilatta; süreç seçenekleri Ambar, İmalat, Tedarik, Tedarik 3K Teslim, Siparişte, Tamamlandı'dır. Görünen metinler lookup kaynaklıdır; süreç alanı yalnız serbest açıklama değildir.

Kaynak: [SandikSevkKilidiHelper.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SandikSevkKilidiHelper.cs), [ProjectLockInterceptor.cs:34](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Data/Interceptors/ProjectLockInterceptor.cs:34), [ProjeKilidiAcCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Commands/ProjeKilidiAcCommand.cs), [SandikKilidiAcCommand.cs:87](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikKilidiAcCommand.cs:87), [SandikSevkiyatDuzeltmeTamamlaCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikSevkiyatDuzeltmeTamamlaCommand.cs), Grid kalite/süreç komutları.

### 4.1 Sevk sonrası düzeltme (23.10.2026)

Sevk edilmiş sandık "Sevkiyat kaydı korunsun" moduyla (L-04) açıldığında sevk sonrası düzeltmeye girer: gerçekte gitmiş ama kaydedilmemiş ürün eklenir, yanlış kaydedilen ürün silinir ya da düzeltmedeki sandıklar arasında taşınır. Düzeltme sandık eklemeyi ve silmeyi açmaz (L-16). Sevkiyat kaydı, sevk durumu ve proje sevk tarihi korunur; "Düzeltmeyi Tamamla" (L-06) sandığı yeniden kilitler. "Sevkiyat geri alınsın" modu bu bölümün kapsamında değildir ve değişmedi. Şema ve izin `scripts/database/uygulandi/2026-10/20261023_02_Sevk_Sonrasi_Duzeltme.sql` ile kurulur (README sıra 24).

**L-12 — Korunarak açma gerekçe ve ayrı düzeltme izni ister.** Sandık (`SandikKilidiAcCommand`) ve proje (`ProjeKilidiAcCommand`) kilidini sevkiyat kaydı korunarak açma isteğinde açıklama zorunludur: boş ya da yalnız boşluk 400, en fazla 1000 karakter (`SevkSonrasiDuzeltmeValidators`). Açıklama düzeltme kaydının gerekçesidir (L-13).
- **İzin:** Bu istek proje tipinin mevcut izniyle (sandık için sandık yazma, proje için kilit açma izni) **birlikte** ayrı `sevk-sonrasi-duzeltme` W iznini ister (`RequestMenuPermissionResolver`, AND grubu). Biri eksikse 403 döner. Düğüm Sandık Yönetimi altındaki işlem iznidir (Id 5259, ekran değildir); betik yalnız Admin'e W verir, başka rollere rol yönetiminden verilir.
- **Değişmeyenler:** Sevkiyat geri alınarak açma gerekçe de düzeltme izni de istemez. Kilit açma her iki modda onaya düşer (Y-07). Düzeltmedeki işlemler (ürün ekleme, silme, taşıma, tamamlama) mevcut sandık izinleriyle yapılır; düzeltme izni bunlar için ayrıca aranmaz. Sandık ekleme (`SandikEkleCommand`) düzeltme iznini istemez.

**L-13 — Düzeltme kaydı: açılış görüntüsü ve "önce → sonra" farkı.** Korunarak açılan her sevkli sandık için `SandikDuzeltmeKayitlari`'na bir kayıt yazılır. Kayıtta gerekçe, açan kullanıcı ve tarih ile açılış görüntüsü bulunur (`SandikDuzeltmeGoruntusu`, JSON): sandık adı, tipi, ölçüleri, net/brüt kg; her içerik için barkod, ürün, sandık miktarı, konulan, Grid/3K durumu ve ürün bilgisi.
- **Tek açık kayıt:** Sandıkta aynı anda tek açık kayıt olur (kısmi benzersiz indeks). Düzeltmesi zaten açık sandık için tekrar açma isteği yeni kayıt açmaz ve gereksiz güncelleme üretmez. Proje kilidi açmada yalnız yeni açılan sandıklar için kayıt yazılır.
- **Tamamlama:** "Düzeltmeyi Tamamla" kilidi kapatmadan önceki son içerikle farkı çıkarır (`SandikDuzeltmeFarkKurali`). Fark kayda yazılır (tamamlayan, tarih, `FarkOzeti`) ve hareket geçmişindeki tamamlama satırına "Değişiklikler: …" olarak eklenir. Fark satırları: sandık adı/cinsi/ölçü/kg değişimi; "Eklendi"; "Çıkarıldı" (başka sandığa taşınan ürün de bu sandıkta çıkarılmış görünür); ürün bazında konulan, sandık miktarı, Grid/3K durumu, ürün bilgisi ve açıklama/barkod değişimi. Hiç değişiklik yoksa tek satır "Değişiklik yok." yazılır.
- **Eşleme ve eski kayıtlar:** Ürün çeki satırıyla, satırı yoksa sandık içeriğiyle eşlenir. Aynı satırın sandıktaki bölünmüş içerikleri tek ürün olarak toplanır. Bu özellikten önce açılmış düzeltmenin kaydı yoktur; tamamlanınca fark yazılmaz.
- **Okuma:** `GET api/sandik/{sandikId}/sevk-sonrasi-duzeltme` (`GetSandikDuzeltmeDurumuQuery`, sandık okuma izni) açık düzeltmenin gerekçesini, açanı, açılıştan bu yana değişiklikleri ve tamamlanmış düzeltmelerin geçmişini döner. Veri değiştirmez.
- **Kalıcılık:** Sevkiyat raporu güncel veriden üretilir; düzeltmenin neyi değiştirdiği yalnız bu kayıttan okunur. Sandık sonradan (sevkiyatı geri alınıp) silinirse bağ boşalır, sandık numarası kopyası ile kayıt kalır. Proje silinirse kayıt da silinir.

**L-14 — Proje kilidinin düzeltmede açtığı kapsam.** Sevk edilmiş projede proje kilidi (`ProjectLockInterceptor`, L-03) yalnız düzeltmeye açık sevkli sandıklara bağlı şu yazımlara ek olarak izin verir:
- **Unutulan ürün:** Yeni kök çeki satırı (kaynak satır bağı yok) ve aynı kayıtta düzeltmedeki sandığa tahsisi. Satırın çekisi sandıkla aynı projede olmalıdır. Satır ve tahsis tek `SaveChanges` ile yazılır (`ManuelUrunEkleCommandHandler`); tahsissiz ya da yarım kalan satır kabul edilmez.
- **Ürün silme:** Kök satır silinebilir; satırın bütün tahsisleri düzeltmedeki sandıklarda olmalıdır.
- **Taşıma:** İçerik düzeltmedeki iki sandık arasında taşınabilir; kaynak ve hedef sandığın ikisi de düzeltmede ve aynı projede olmalıdır.
- **Tek proje:** Yazımın dokunduğu sandıklar ve bağlandığı çeki satırları aynı projeye ait olmalıdır. Düzeltmedeki sandığa başka projenin mevcut satırı da tahsis edilemez.
- **Kapalı kalanlar:** Yeni ve silinen sandık düzeltmede de açılmaz (L-16). Proje ve çeki ana verisi, düzeltmeye açık olmayan (kilitli) sevkli sandık, başka projenin sandığı, çekisi ya da satırı ve aktif saha kaynağı (satır ya da sandık) bu kapsamla açılmaz. Düzeltme kapalıyken aynı doğrudan yazım `ProjectLockedException` ile reddedilir ve veri değişmez.

**L-15 — Düzeltmedeki sevkli sandık işlemlerle "Sevk Edildi" durumundan çıkmaz.** Sevkiyat kaydı korunduğu için sandığın durumu düzeltme boyunca Sevk Edildi kalır:
- **Taşıma:** Tekil ve toplu taşıma düzeltmeye açık sevkli kaynak ya da hedefi kabul eder (K-034). Boşalan sevkli kaynak Boş'a çekilmez, durumu taşımayla yeniden hesaplanmaz.
- **Ürün güncelleme:** `UrunGuncelleCommandHandler` sevkli sandığın durumunu ve depo lokasyonunu ürün değişikliğiyle yeniden hesaplamaz.
- **Depo lokasyonu:** Sevkli sandığın lokasyonu ürün ve işlemlerle otomatik değişmez. Belirsiz lokasyondaki sevkli sandığa unutulan ürün eklenince de Belirsiz kalır (`SandikLokasyonHelper`). 3K durum güncellemesi (`UcKDurumGuncelleCommandHandler`) ve toplu Grid durum güncellemesi (`GridTopluDurumGuncelleCommandHandler`) sevkli sandığı 3K ya da Grid lokasyonuna çekmez.
- **Çeki satırı silme:** `CekiSatirlariSilCommand` boşalan sevkli sandığı silmez ve durumunu değiştirmez (D-06'nın istisnası).
- **Grid Trafo Sevk:** `GridDurumGuncelleCommandHandler` sevkli sandığı Kapandı'ya çekmez (G-030'un istisnası).
- **Grid manuel ürün:** Grid manuel ürün ekleme sevkli sandığa yapılmaz: kilitli sandık eskisi gibi reddedilir, düzeltmeye açık sevkli sandık 409 alır (G-070). Unutulan ürün Sandık Yönetimi'nden manuel ürün olarak eklenir: projenin son çekisine Grid ve 3K Tam Geldi, konulan = istenen olarak (L-14).

**L-16 — Sevk sonrası düzeltme sandık eklemeyi ve silmeyi açmaz (kullanıcı kararı, 23.10.2026).** Düzeltme yalnız düzeltmedeki sandıkların içeriğini açar (L-14). Bu yetenek önce tasarlanmış, sonra kaldırılmıştır.
- **Proje kilidi:** Kilitli projede yeni sandık eklemek ya da sandık silmek, düzeltme açık olsa da `ProjectLockedException` ile reddedilir. Yeni sandığın sevkli, düzeltmeye açık doğması ve bir sevkiyata bağlanması da bunu değiştirmez.
- **Sandık ekleme:** Tamamen sevk edilmiş projeye sandık ekleme eskisi gibi 409 döner ("Önce sevkiyatı geri alın."). Sonradan sandık gerekiyorsa projeye normal yolla eklenir.
- **Sandık silme:** Sevkli sandık düzeltmede de silinmez (`SandikSilCommandHandler`, sevk kilidi mesajı).

**L-17 — Sahaya aktarılmış ürün düzeltmede de ana projeden değiştirilemez.** Aktif saha aktarımı (geri alınmamış, iptal edilmemiş `SahaAktarimKalemi`) olan ürün ana projede sevk sonrası düzeltmede de taşınamaz, silinemez ve değiştirilemez (L-08, S-13). Aynı miktar iki projede sayılmaz.
- **Gösterim:** Sandık içeriği (`GetSandikIcerikQuery`) bu ürün için hedef saha projelerini `AktifSahaProjeleri` (proje kimliği ve numarası) olarak döner. Ekran düzeltmeyi bu saha projelerine yönlendirir.
- **Kapsam:** Alan salt okumadır, yeni yetki istemez.

Kaynak: [SevkSonrasiDuzeltmeValidators.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Validators/SevkSonrasiDuzeltmeValidators.cs), [RequestMenuPermissionResolver.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/RequestMenuPermissionResolver.cs), [SandikDuzeltmeKayitIslemi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Services/SandikDuzeltmeKayitIslemi.cs), [SandikDuzeltmeGoruntusu.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/SandikDuzeltmeGoruntusu.cs), [SandikDuzeltmeKaydi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/SandikDuzeltmeKaydi.cs), [GetSandikDuzeltmeDurumuQuery.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Queries/GetSandikDuzeltmeDurumuQuery.cs), [ProjectLockInterceptor.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Data/Interceptors/ProjectLockInterceptor.cs), [SandikEkleCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikEkleCommandHandler.cs), [SandikSilCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikSilCommandHandler.cs), [SandikUrunTasimaIslemi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Services/SandikUrunTasimaIslemi.cs), [UrunGuncelleCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UrunGuncelleCommandHandler.cs), [SandikLokasyonHelper.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SandikLokasyonHelper.cs), [UcKDurumGuncelleCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs), [GridTopluDurumGuncelleCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs), [CekiSatirlariSilCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatirlariSilCommand.cs), [GridDurumGuncelleCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs), [GridManuelUrunEkleCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridManuelUrunEkleCommandHandler.cs), [GetSandikIcerikQueryHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Queries/GetSandikIcerikQueryHandler.cs), [20261023_02_Sevk_Sonrasi_Duzeltme.sql](C:/Users/Watarzie/source/repos/3K_Proje/scripts/database/uygulandi/2026-10/20261023_02_Sevk_Sonrasi_Duzeltme.sql). Ön yüz: `sandik-detay` (düzeltme paneli, saha bağlantısı), `uck-sandiklar` ve `proje-listesi` kilit açma pencereleri (korunarak seçeneği izne bağlı).

<a id="saha"></a>

## 5. Normal proje–saha–yedek ilişkisi ve tamamlanma

**S-01.** Aktif saha aktarımına bağlanmış normal kaynak satırında Grid/3K ve ilgili sandık işlemleri kaynak proje üzerinden yürütülmez; iş saha projesinde sürdürülür. Böylece aynı ihtiyacın hem normalde hem sahada iki kez karşılanması önlenir.

**S-02.** Saha bağlantısı sadece proje adına eklenen bir metin değildir. Kaynak satır, hedef satır, aktarım kalemi ve sandık ilişkileri birlikte kullanılır; eski verilerdeki kaynak satır bağlantıları da bazı sorgularda desteklenir.

**S-03.** Aktarım planı, gerçekten karşılanan miktar, işin tamamlanması ve fiziksel sevk edilmiş gerçekleşen miktar farklı haritalardır. “Sahaya ayırdım” ile “sahada teslim aldım” veya “sahadan sevk ettim” aynı toplamı ifade etmez.

**S-04.** Normal projede ürün tamamlanması, saha iş tamamlama etkisi dikkate alınan etkin kalana göre hesaplanır. Saha/yedek projede bağlı ürünler kendi satırının iş tamamlanma kuralını kullanır.

**S-05.** Saha/yedekte bağlı ürün için Grid İptal veya Grid Kapandı işi tamamlanmış saydırır. Aksi halde hatalı/uyumsuzluk olmamalı ve aritmetik kalan ≤0 olmalıdır. Bağsız manuel içerikte miktar >0 ve konulan ≥miktar aranır.

**S-06.** Bu nedenle bütün diğer işleri bitmiş bir saha projesindeki son açık ürün iptal edilince iş tamamlanma yüzdesine yansır; teslim miktarını sahte şekilde artırmaya gerek yoktur. Normal kaynak projeye etkisi saha iş tamamlama bağlantısı üzerinden hesaplanır.

**S-07.** Yüzde ürün/satır tamamlanma oranıdır; “toplam gelen adet / toplam adet” oranıyla aynı değildir. Normalde çeki satırları, saha/yedekte sandık içerikleri esas alınabilir. Çok sandığa bölünme satır sayısını etkileyebilir.

**S-08.** İş tamamlanma yüzdesi ile Sevk Edildi/Kısmi Sevk durumu ayrı ölçüttür. İptal ile iş tamamlanması, sevkiyat kaydının tamamlanması değildir. Eksikle kapatılmış/sevk edilmiş sandık %100 ürün tamamlanması gerektirmez.

**S-09.** Normal proje sevk durumu fiziksel normal sandıklar ve doğrulanmış saha sevkleriyle hesaplanır. Bazı normal sandıklar sevk edilmiş ama hepsi değilse Kısmi Sevk; bütün sandıklar saha üzerinden etkin sevk edilmiş özel durumda tam sevk; diğer durumlarda sevk kapsamındaki ürün tamamlanması belirleyicidir.

**S-10.** Normalde henüz sevk yoksa sandıkların hazır/kapalı olması tamamlanma durumunu etkiler. Saha/yedekte tüm sandıklar sevk edilmişse veya korunmuş mevcut tam-sevk durumu varsa sevk durumu gösterilebilir; mevcut kısmi durum da kendi kuralıyla korunur.

**S-11 — Liste görünürlüğü.** Sevk edilenler sorgusu kayıtlı Sevk Edildi/Kısmi Sevk durumlarını veya fiziksel sevkli sandığı olan projeleri getirir. Aktif proje sorgusu yalnız kayıtlı tam Sevk Edildi durumunu dışlar; Kısmi Sevk aktif listede de bulunabilir. Saha ve Yedek modül listeleri de aktif sorguyu kullanır: tamamen sevk edilen saha/yedek projesi normal proje gibi yalnız Sevk Edilen Projeler listesinde görünür. Sevkiyat kilidi “kayıt korunarak” açılan (düzeltmesi açık sevkli sandığı olan) saha/yedek projesi, durumu Sevk Edildi kalsa da kendi modül listesine döner; “sevkiyat geri alınarak” açılan proje durumu yeniden hesaplandığı için zaten döner. Bunun Grid/3K iş listesindeki ürün filtresiyle aynı olduğu varsayılmamalıdır.

**S-12 — Eski veri farkı.** Veritabanındaki kayıtlı proje durumu önce filtrelenir, bazı görüntü durumları sonra yeniden hesaplanır. Eski ve uyumsuz kayıtlı durum, yüzdeden bağımsız görünürlük farkına yol açabilir. Bir projenin aktarımını silip yeniden kurmak genel iş kuralı değildir; veri tamiri ayrıca doğrulanan kayıtlarla yapılmalıdır.

**S-13.** Aktif saha bağlantısı bulunan kaynak/hedef satırların veya sandıkların bağımsız silinmesi korumalıdır. Resmi aktarımı geri alma akışı, teslim/sevk/transfer bağımlılıkları incelenerek kullanılmalıdır. Bir aktarımın tamamını tek işlemle geri alma S-20'dedir.

**S-14.** Depoda görünme ile tamamlanma farklıdır. Sevk edilmiş sandık depo görünümünden çıkar; Grid Kapandı veya gerçek gelen/kaynak karşılama izi depo uygunluğunda kullanılır. Sadece iptal veya %100 görünüm fiziksel stok oluşturmaz.

**S-15.** Belirsiz olmayan açıkça atanmış depo lokasyonu otomatik hesapla gelişigüzel ezilmez. Sevkli sandığa normal lokasyon atama ayrıca engellenir.

**S-27 — Sahada iptal edilen ya da Grid Kapandı yapılan ürün ana projenin sevkini açık bırakmaz (12.11.2026; Grid Kapandı 17.11.2026).** Sahaya aktarılan ürün sahada Grid İptal ya da Grid Kapandı yapılırsa sahadan gönderilmeyecektir.
- **Kural:** Normal projenin sevk durumu hesabında (Sevk Edildi / Eksik Sevk Edildi) bu ürünün aktarılan miktarı, ana projede iptal edilen ya da Grid Kapandı ürün gibi (kalan 0) kapanmış sayılır. Gerçekleşen saha sevkine ek olarak kapanan kısım = aktarılan − gerçekleşen; iki kez düşülmez (`SahaIptalSevkKapanisKurali`).
- **Kapsam:** Aktif (Geri Alındı/İptal olmayan) aktarım kalemi; saha satırı hangi sahada olursa olsun (sahadan sahaya taşınmış da). Defter öncesi saha satırlarında da geçerlidir. Saha sandığının sevk edilmesi aranmaz. Sahada Grid İptal ve Grid Kapandı sayılır (Grid Kapandı kullanıcı kararıyla 17.11.2026'da eklendi).
- **Sınırlar (S-08'in istisnası, yalnız bu kadar):** Kapanan miktar fiziksel teslim değildir. Gerçekleşen saha sevki haritası, raporlar ve "saha sevki var mı" kararı değişmez; normal sandık sevki ya da gerçek saha sevki olmayan proje bu kuralla sevk edilmiş sayılmaz. Normal sandıklarından biri eldeyse proje yine Eksik Sevk Edildi kalır.
- **Etki:** Bütün normal sandıkları sevkli ve tek açık işi sahada iptal edilen ya da Grid Kapandı yapılan ürün olan proje Sevk Edildi olur, kilitlenir ve Sandık Yönetimi aktif listesinden çıkar (S-11). Kayıtlı durum, sahadaki Grid işlemi kaynak senkronunu tetiklediğinde yazılır; liste, gösterge paneli ve sevk/kilit işlemleri aynı kuralı kullanır.
- **Geri alma:** Sahadaki iptal ya da Grid Kapandı kaldırılırsa senkron projeyi yeniden Eksik Sevk Edildi yapar; proje kilidi açma da durumu yeniden hesaplar. Yeni izin kodu yoktur.
- **Vaka:** PA675-01 (ürün PA675-03-SAHA'ya taşınmış, ilk saha silinmiş) ve PA677-03 (11.11.2026, sahada İptal; `scripts/database/uygulandi/2026-11/20261112_01_Saha_Iptal_Proje_Sevk_Durumu.sql` canlıda 11.11.2026'da çalıştı). PA600-12, PA600-47 ve PA613-01 (17.11.2026, sahada Grid Kapandı) ile bütün sandıkları sevkli ama eski sürümün yazdığı Eksik Sevk Edildi durumunda kalan PA600-47-SAHA `scripts/database/bekleyen/20261117_01_Saha_Kapanis_Proje_Sevk_Durumu.sql` ile onarılır. Saha projesinin durumu S-11 gereği zaten Sevk Edildi olmalıydı; bugünkü kod (`ProjeSevkDurumHelper`) bütün sandıkları sevkli saha/yedek projesini Sevk Edildi yazar, ama liste süzgeci kayıtlı değere baktığı için eski değer projeyi Saha Yönetimi'nde tutuyordu (S-12).

Kaynak: [SahaAktarimBlokajHelper.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SahaAktarimBlokajHelper.cs), [SahaTamamlamaService.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/SahaTamamlamaService.cs), [SahaYedekUrunTamamlanmaHelper.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Helpers/SahaYedekUrunTamamlanmaHelper.cs), [NormalProjeSevkDurumHelper.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Helpers/NormalProjeSevkDurumHelper.cs), [ProjeListeleQueryHandler.cs:27](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Queries/ProjeListeleQueryHandler.cs:27), [ProjeRepository.cs:56](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Repositories/ProjeRepository.cs:56), [SandikDepoKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SandikDepoKurali.cs), [SahaIptalSevkKapanisKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/SahaIptalSevkKapanisKurali.cs), [NormalProjeSevkDurumHesaplayici.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/NormalProjeSevkDurumHesaplayici.cs).

### 5.1 Saha aktarımı: otomatik aktarım, 1 numaralı sandık ve aktarımın tamamını geri alma (22.10.2026)

Elle ürün bazlı ("Eksiklerden oluştur", `EksiklerdenSahaProjesiOlusturCommand`), elle sandık bazlı ("Sandıkları sahaya aktar", `SandiklardanSahaProjesiOlusturCommand`) ve otomatik aktarım aynı yazma motorunu (`SahaAktarimIslemi`) kullanır. Motor, `EksiklerdenSahaProjesiOlusturCommandHandler` gövdesinin davranış değiştirmeden taşınmış halidir; aşağıdaki maddeler dışında elle yolların kuralı değişmedi. Elle yollara da yansıyan yeni maddeler: yeniden kullanılan Bos ya da Kapandı hedef sandığın açılması (S-17, S-24), sandık numarası çakışmasının normal biçimle aranması (S-26) ve sandık bazlı kalemdeki ürünün bildirilen kaynak sandıkta bulunma şartı (S-19).

**S-16 — Otomatik sahaya aktarım planı.** Yalnız sevk görmüş normal projede çalışır: en az bir sandığı Sevk Edildi ya da proje durumu Sevk Edildi/Eksik Sevk Edildi olmalıdır. Normal olmayan proje 400, hiç sevk görmemiş proje 409 alır. Önizleme (`GET api/proje/{id}/otomatik-saha-aktarim/onizle`, sahaya-aktar R) veri değiştirmez. Uygulama (`POST api/proje/{id}/otomatik-saha-aktarim`) sahaya-aktar W ister ve elle yol gibi onay merkezine düşmez. Plan saf kuraldır (`OtomatikSahaAktarimPlanlayici`) ve elle yolların kurallarını kullanır:
- **Sevk edilmemiş sandık:** 1 numaralıysa sandık da ürünleri de ana projede kalır (S-19). Zaten aktif sandık bazlı aktarıma bağlıysa, aktarılacak etkin içeriği yoksa ya da sevkiyat düzeltmesi açıksa atlanır; bu sandıklardaki ürünler plana girmez. Elle sandık aktarımının güvenlik kuralından (`SandikBazliSahaAktarimGuvenlikKural`; Grid/3K işlemi başlamış, konulmuş, bölünmüş ya da aktif saha planı olan ürün) geçerse sandığın kendisi aynı numarayla sandık bazlı aktarılır; miktar etkin tahsistir. Geçmezse (elle "Sandıkları sahaya aktar" da kabul etmez) sandık ana projede kalır ve **eksik ürünleri** aşağıdaki maddeyle eksikler sandığına gider (23.10.2026; önce bu ürünler de plana girmiyordu, PA703-01 vakası). Önizlemede sandık için kısa neden ("sandık ana projede kalır; eksik N ürünü sahaya eksik olarak aktarılır") ve ürün ürün ret gerekçeleri ayrı açılır listede gösterilir.
- **Eksik ürünler:** "Eksiklerden oluştur" listesiyle aynı planlanabilir kalan (`KalanMiktar − sahaya daha önce planlanmış miktar`, F-05) saha projesinin 1 numaralı eksikler sandığına ürün bazlı aktarılır (S-17): sevk edilmiş sandıklardaki ve sandık olarak gidemeyen sevk edilmemiş sandıklardaki ürünler. Bölünmüş satırın planlanabilir kalanı bütün olarak gider. Sevk edilmiş 1 numaralı sandığın eksikleri öteki sevkli sandıklar gibi aktarılır. Hiçbir sandıkta etkin içeriği olmayan (tahsissiz) satırın planlanabilir kalanı da kaynak sandık bilgisi olmadan eksikler sandığına gider. Elle "Eksiklerden oluştur"dan tek fark: sevk edilmemiş 1 numaralı sandığın ürünleri otomatik plana girmez.
- **Plana girmeyenler:** Hatalı/uyumsuz ürün (H-03'teki "açık iş" kalanı 1) otomatik aktarılmaz; önizlemede gerekçesiyle listelenir ve iade süreci elle yürütülür. Grid İptal ve Grid Kapandı satırlarının kalanı 0 olduğu için bu satırlar plana girmez. Atlanan kalemler için elle aktarım yolları açık kalır.

**S-17 — Otomatik aktarımın hedef saha projesi ve sandık numaraları.** Hedef adayları sevk edilmemiş (Sevk Edildi/Eksik Sevk Edildi olmayan) saha projeleridir: ana projeye aktarım defteriyle (kalem ya da başlık) bağlı olanlar ya da `<ProjeNo>-SAHA` / `<ProjeNo>-SAHA-n` adını taşıyanlar.
- **Hedef seçimi:** Tek aday varsa o kullanılır. Birden çok aday varsa kullanıcı seçer; seçim yapılmadan uygulama 400 alır. Aday yoksa yeni `<ProjeNo>-SAHA` açılır; numara kullanılıyorsa -2, -3… eklenir. Kullanıcı açıkça yeni proje ya da belirli bir saha projesi seçebilir. Seçilen proje yoksa 404 döner; saha projesi değilse ya da sevk edilmişse 400 döner.
- **Eksikler sandığı:** Eksikler hedefteki sevk edilmemiş, düzeltmesi açık olmayan "1" sandığına eklenir; sandık Kapandı olsa da eklenir ve yeniden açılır (S-24). Böyle sandık yoksa "Sevk sonrası eksikler" adlı "1" açılır; numara hedefte kullanılıyorsa sıradaki numara (en büyük + 1) verilir (S-26).
- **Sevk edilmemiş sandıklar:** Hedefte aynı numaralı (normal biçimle; "05" = "5"), içeriği olmayan ve sevk edilmemiş sandık varsa (ör. geri alınmış aktarımın bıraktığı Bos sandık) ona eklenir. Yoksa aynı numarayla yeni sandık açılır; numara doluysa sıradaki numara verilir (S-26).
- **Durum:** Motor, yeniden kullanılan Bos ya da Kapandı hedef sandığı Hazırlanıyor yapar; Kapandı'dan dönen sandık için "Sandık Geri Açıldı" hareketi yazılır (S-24). Bu kural elle yollarda da geçerlidir.

**S-18 — Otomatik aktarımın uygulanması, tekrar ve plan değişikliği.** Uygulama tek bir Serializable transaction içinde (`ExecuteAtomicAsync`) çalışır ve planı sunucudaki güncel veriden yeniden kurar; istemciden kalem listesi alınmaz.
- **Plan özeti:** Önizlemede verilen özet (`PlanOzeti`, 64 haneli SHA-256) iki parçadan kurulur. Plan parçasına yalnız aktarılacak sandıklar, satırlar ve miktarlar girer; sıra özeti değiştirmez. Hedef parçasına hedef saha projesi (mevcut kimlik, yeni proje ya da seçim bekliyor) ile eksikler sandığının ve her sandığın eşleştiği hedef (mevcut sandık kimliği ya da açılacak numara) girer. Bu yüzden önizlemeden sonra başka hedef seçilmesi ya da hedefteki eşleşmenin değişmesi (ör. eşleşen "1" sandığının sevk edilmesi) de özeti değiştirir.
- **409 durumları:** Yeniden kurulan planın özeti önizlemedekiyle aynı değilse ya da plan boşsa 409 döner (`issues.kod = PLAN_DEGISTI`; ön yüz önizlemeyi yeniler). Bu durumda hiçbir kayıt yazılmaz.
- **Tekrar istek:** İkinci basış ya da ağ tekrarı yeni kayıt üretmez, çünkü ilk uygulama kalanları planlamıştır ve plan boşalmıştır.
- **Hedef seçimi:** Birden çok hedef adayı varken seçim yapılmamışsa uygulama 400 döner.
- **Başarılı uygulama:** Sandık bazlı ve ürün bazlı kalemler tek aktarım başlığı (`SahaAktarim`, açıklama "Otomatik sahaya aktarım: …") altında yazılır. Ana projeye "Otomatik Sahaya Aktarım" hareketi düşer.
- **Ambalaj ve Finans:** Yeni kural yoktur. Yeni saha sandıkları elle aktarımdaki gibi mevcut senkronla akar.

**S-19 — Ana projenin 1 numaralı sandığı sahaya sandık olarak aktarılmaz.** Normal projenin 1 numaralı sandığı veride transformatör sandığıdır. Numara `KoliNoKurali.Normalize` ile karşılaştırılır; "01" ve " 1 " de 1 numara sayılır. Bu sandık hiçbir yoldan sandık olarak saha projesine aktarılamaz; kural sunucuda zorlanır (`SahaAktarimSandikKurali`):
- Otomatik plan, sevk edilmemiş 1 numaralı sandığı ürünleriyle birlikte ana projede bırakır.
- Elle "Sandıkları sahaya aktar" 1 numaralı sandık seçiminde 409 döner.
- Ortak motor, sandık bazlı ürünün kaynak sandığı 1 numaralıysa 409 döner ve hiçbir kayıt yazmaz.
- Kural, ürünü başka sandığın kimliğiyle göndererek aşılamaz: sandık bazlı kalemde kaynak sandık belirtilmemişse motor 400, ürün bildirilen kaynak sandıkta tahsisli değilse 409 döner ve hiçbir kayıt yazmaz.

Sevk edilmiş 1 numaralı sandığın eksikleri ürün bazlı aktarılır (S-16). Elle ürün bazlı aktarım ("Eksiklerden oluştur") sandık aktarımı sayılmaz; bu kural ürünü ürün olarak aktarmayı engellemez. Saha projesinde aynı numara sevk sonrası eksikler sandığıdır (S-17). Ön yüz 3K Sandıklar ekranında 1 numaralı sandığı seçimden çıkarır ve kullanıcıyı uyarır.

**S-20 — Bir saha aktarımının tamamını geri alma.** `POST api/proje/saha-aktarimi-geri-al` (`SahaAktarimiGeriAlCommand`, saha-aktarim-geri-al W) otomatik ya da elle yapılmış bir aktarım başlığının bütün aktif satırlarını hepsi-ya-hiçbiri geri alır.
- **Engeller:** Satır geri almayla aynı politika uygulanır (`SahaAktarimGeriAlmaPolicy`). Satırlardan biri Grid/3K/karşılama işlemi görmüşse, sandıklardan biri sevk edilmiş ya da sevkiyat düzeltmesindeyse veya bir kalem sevkiyat kapsamındaysa 409 ve engel maddeleri (`issues`) döner; hiçbir kayıt değişmez.
- **Diğer retler:** Aktarım defteri saha satırlarıyla eşleşmiyorsa 409 döner. Aktarım yoksa ya da geri alınacak satır kalmadıysa 404 döner.
- **İstisna, sahadan sahaya taşıma başlığı:** Taşımanın yazdığı başlık (`KaynakSahaProjeId` dolu; S-21) bu işlemle toplu geri alınmaz: 409 ("ürünleri ters yönde yeni bir taşımayla geri götürün") döner ve hiçbir kayıt değişmez; aksi halde ürünler ana projeye dönerdi. Yanlış taşımanın geri dönüşü ters yönde yeni taşımadır; yeni iz yazılır, önceki iz silinmez. Taşınmış satır ise mevcut satır ya da sandık bazlı geri alma ile doğrudan ana projeye dönebilir: saha satırı kök normal satırı gösterdiği için ara sahaya uğramaz.
- **Başarılı geri alma:** Satırlara bağlı bütün defter kalemleri GeriAlindi olur ve `SahaCekiSatiriId` bağı koparılır. Saha çeki satırları ve sandık içerikleri silinir. Boşalan saha sandığı silinmez, Bos durumuna alınır; yeniden aktarımda aynı numarayla kullanılır (S-17). Kaynak projeler saha senkronundan geçer; saha ve kaynak projelere hareket yazılır.
- **Liste:** `GET api/proje/{id}/saha-aktarimlari` satırları ait oldukları aktarım başlığını (`SahaAktarimId`, tarih, açıklama) ve başlığın sahadan sahaya taşıma olup olmadığını (`SahaAktarimTasimaMi`) taşır.

Kaynak: [OtomatikSahaAktarimPlanlayici.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Services/OtomatikSahaAktarimPlanlayici.cs), [OtomatikSahaAktarimHazirlayici.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Services/OtomatikSahaAktarimHazirlayici.cs), [OtomatikSahayaAktarCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Commands/OtomatikSahayaAktarCommand.cs), [OtomatikSahaAktarimOnizleQuery.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Queries/OtomatikSahaAktarimOnizleQuery.cs), [SahaAktarimIslemi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Services/SahaAktarimIslemi.cs), [SahaAktarimSandikKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/SahaAktarimSandikKurali.cs), [SandiklardanSahaProjesiOlusturCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Commands/SandiklardanSahaProjesiOlusturCommand.cs), [SahaAktarimiGeriAlCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Commands/SahaAktarimiGeriAlCommand.cs), [GetSahaAktarimlariQuery.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Queries/GetSahaAktarimlariQuery.cs), [SandikBazliSahaAktarimGuvenlikKural.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Commands/SandikBazliSahaAktarimGuvenlikKural.cs), [SahaAktarimGeriAlmaPolicy.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SahaAktarimGeriAlmaPolicy.cs).

### 5.2 Sahadan sahaya taşıma (22.10.2026)

Bir saha projesine aktarılmış ürünler başka bir saha projesi üzerinden gönderilecekse sahadan sahaya taşınır (`SahadanSahayaTasiCommand`; motor `SahadanSahayaTasimaIslemi`). Önizleme `POST api/proje/sahadan-sahaya-tasima/onizle` ile alınır (`SahadanSahayaTasimaOnizleQuery`, sahaya-aktar R) ve veri değiştirmez. Uygulama `POST api/proje/sahadan-sahaya-tasima` ile yapılır ve mevcut sahaya-aktar W iznini ister; yeni izin kodu yoktur. Önizleme ve uygulama aynı hazırlık ve doğrulama adımını kullanır.

**S-21 — Sahadan sahaya taşımada satır kopyalanmaz; aynı satır hedef sahaya geçer.**
- **Seçim:** Kaynak saha projesinden ya seçilen saha satırları ya da bir saha sandığının bütün içeriği (çeki bağı olmayan manuel içerikler dahil) taşınır. İkisi birlikte ya da hiçbiri seçilmezse 400 döner. Kaynak ve hedef farklı iki saha projesi olmalıdır (400). Proje, satır, kaynak sandık ya da seçilen hedef sandık bulunamazsa 404 döner.
- **Geçen kayıtlar:** Yeni satır üretilmez. Aynı saha satırı (Grid/3K sayaçları, ürün bilgisi ve kalite durumuyla) hedef sahanın Eksik Tamamlama çekisine geçer. Hedefte böyle çeki yoksa "Sahadan taşıma: <kaynak saha>" açıklamalı yeni çeki açılır. Satır hedef çekinin sonuna sıralanır; çekide geçen ve fiili sandık numarası hedef sandığın numarası olur. Satırın sandık içeriği hedef sandığa, aktif defter kaydı (`SahaAktarimKalemi`: saha projesi, saha sandığı ve başlık) hedef sahaya geçer.
- **Çift sayım yok:** Saha satırının `KaynakCekiSatiriId`'si her adımda kök normal satırı gösterir. Kök satırın aktif aktarım toplamı değişmez; aynı miktar iki sahada sayılmaz. Kök satırların projeleri saha senkronundan geçer.
- **Bütün satır:** Satır bütün olarak taşınır; kısmi miktar taşıma yoktur. Birden çok sandığa bölünmüş satır taşınmaz (S-22).
- **Başlık ve iz:** Her taşıma, hedef saha projesine ait yeni bir aktarım başlığı (`SahaAktarim`) yazar. Başlıkta `KaynakSahaProjeId` kaynak sahayı, `IslemAnahtari` isteği gösterir (S-23). Taşınan her satır için `SahaTasimaKalemi` izi yazılır: kök satır, önceki başlık, kaynak ve hedef saha projesi ile sandığı, miktar ve tarih. Proje ve sandık numaraları izde anlık kopya olarak tutulur.
- **İzin kalıcılığı:** Taşıma başlığı, kaynak ya da hedef saha projesi, sandık veya saha satırı silinirse izdeki bağ boşalır, iz kalır. A→B→C zincirinde ara saha B silinse de ürünün A→B adımı numaralarıyla okunur. Yalnız kök normal satır silinirse iz de silinir. Şema `scripts/database/uygulandi/2026-10/20261021_02_Sahadan_Sahaya_Tasima.sql` ile kurulur.
- **Durum ve hareket:** Tamamlandı durumundaki hedef saha projesi Hazırlanıyor'a döner. Kaynak sahaya "Sahadan Sahaya Taşıma (giden)", hedef sahaya "Sahadan Sahaya Taşıma (gelen)", her kök projeye "Saha Taşıma" hareketi yazılır. Sandık durumları S-24'te, yeni sandığın kutu bilgisi S-25'te, numara S-26'dadır. Geri dönüş S-20'deki istisnayla ters yönde yeni taşımadır.

**S-22 — Sahadan sahaya taşımanın engelleri.** Aşağıdakilerden biri varsa uygulama 409 ve engel maddeleriyle (`issues`) reddedilir; hiçbir kayıt değişmez. Önizleme aynı maddeleri listeler ve taşımayı yapılamaz gösterir (`TasinabilirMi = false`).
- Hedef saha projesi tamamen sevk edilmiştir (Sevk Edildi); hedef seçicisi bu sahaları listelemez. Engel proje değil sandık düzeyindedir (24.10.2026, kullanıcı kararı): Eksik Sevk Edildi (ya da Sevk Edildi) kaynak sahanın sevk edilmemiş sandığındaki ürünler taşınır (PA600-42-SAHA, Sandık 2) ve Eksik Sevk Edildi saha da hedeftir; ürün yalnız hedefin sevk edilmemiş bir sandığına ya da yeni açılan sandığa gider. İki projenin de durumu değişmez. Bu gevşetme yalnız sahadan sahaya taşımadadır; normal projeden elle sahaya aktarmada sevk edilmiş ya da eksik sevk edilmiş saha hedef olamaz.
- Kaynak sandık ya da seçilen hedef sandık sevk edilmiştir ya da sevkiyat düzeltmesindedir.
- Yeni sandık için verilen numara hedefte zaten vardır (çeki biçiminde; S-26).
- Satırın sandık içeriği yoktur, satır birden çok sandığa bölünmüştür ("önce tek sandıkta birleştirin") ya da sandığı kaynak sahada değildir.
- Satırın tek ve kaynak sahaya ait aktif defter kaydı yoktur ya da kayıt tutarsızdır.
- Satır sevkiyat kapsamındadır: `SevkiyatKapsamindaMi` işaretlidir ya da kalem Sevk Edildi / Sevkiyat Düzeltmede durumundadır.
- Satırda açık projeden karşılama vardır (satır kaynak ya da hedef ucunda olan aktif `ProjeTransfer`).

Engel listesi dışındaki retler 400 döner. Seçimde normal projeden aktarılmamış (kök bağı olmayan) saha satırı varsa "Yalnız normal projeden aktarılmış saha satırları taşınabilir." mesajı döner. Sandıkta taşınacak ürün yoksa da 400 döner. Seçilen satırlar farklı sandıklardayken numara girilmemişse yeni sandık sıradaki numarayı alır (S-26; 28.10.2026'dan önce numara zorunluydu).

**S-23 — Sahadan sahaya taşımanın tekrarı ve işlem anahtarı.** Uygulama boş olmayan bir `IslemAnahtari` (GUID) ister; anahtar boşsa 400 döner. Taşıma tek bir Serializable transaction içinde (`ExecuteAtomicAsync`) çalışır.
- **Benzersizlik:** Anahtar aktarım başlığında benzersizdir (boş olmayan değer için benzersiz indeks).
- **Aynı istek:** Aynı anahtarla gelen ikinci istek, kaynak saha, hedef saha ve satır ya da sandık seçimi aynıysa yeniden uygulanmaz. İlk taşımanın sonucu döner ve yeni kayıt yazılmaz.
- **Farklı istek:** Anahtar başka bir taşıma için kullanılmışsa 409 döner ("ekranı yenileyip tekrar deneyin") ve hiçbir kayıt değişmez.
- **Eşzamanlı istek:** Aynı anahtarla eşzamanlı iki istekte benzersiz indeks ikinciyi reddeder (409); tek başlık ve tek iz kalır.

**S-24 — İçeriği değişen Kapandı sandık yeniden açılır; boşalan kaynak sandık Boş olur.** Kural proje içi taşımanınkiyle (K-039) aynıdır: içeriği değişen kapalı sandık yeniden kontrol edilmeden sevk edilemez.
- **Sahadan sahaya taşıma:** Ürün alan Boş ya da Kapandı hedef sandık Hazırlanıyor'a döner. Taşımadan sonra içinde ürün kalan Kapandı kaynak sandık da Hazırlanıyor'a döner. Kapandı'dan dönen her sandık için ilgili saha projesine "Sandık Geri Açıldı" hareketi (Kapandi → Hazirlaniyor) yazılır.
- **Boşalan kaynak:** İçeriğinin tamamı taşınan kaynak sandık silinmez, Bos durumuna alınır; numarası ve geçmişi korunur. Boşalacak sandık numaraları önizlemede ve sonuçta listelenir.
- **Saha aktarımı (otomatik ve elle, ortak motor):** Yeniden kullanılan mevcut hedef sandık Bos ya da Kapandı ise Hazırlanıyor olur; Kapandı'dan dönen sandık için "Sandık Geri Açıldı" hareketi yazılır. Bu sandık otomatik aktarımda eksikler "1" sandığı ya da aynı numaralı boş sandık (S-17), elle aktarımda seçilen hedef sandıktır. Sevk edilmiş saha sandığına ürün eklenmez (400).
- **Eşzamanlılık:** Taşıma ve aktarım, içine ürün koyduğu mevcut sandıkları (taşımada kaynak sandıkları da) her durumda günceller. Okumadan sonra başlayan bir sevkiyatla yarışan işlem `xmin` eşzamanlılık çakışmasıyla 409 alır.

**S-25 — Taşımada yeni hedef sandığın kutu bilgisi.** Hedef sandık seçilmediyse taşıma hedef sahada Hazırlanıyor durumunda yeni sandık açar.
- **Kutu taşınıyorsa:** Taşımada tek kaynak sandık varsa ve bu sandık taşımadan sonra boşalıyorsa kutunun kendisi taşınmış sayılır. Kaynak sandığın adı (TR/EN), tipi, yük türü (5 Kasım 2026), ölçüleri (en, boy, yükseklik), net ve brüt ağırlığı ile depo lokasyonu yeni sandığa kopyalanır.
- **Aksi halde:** Kaynakta ürün kalıyorsa ya da satırlar birden çok sandıktan geliyorsa yeni sandık adsız, ölçüsüz ve ağırlıksız açılır; tipi varsayılan (`AhsapKapali`), yük türü Sandık, lokasyonu Belirsiz olur ve ölçüyü kullanıcı girer.
- **Neden:** Aynı kutu iki sahanın packing list ağırlığında ve m³'ünde sayılmaz.

**S-26 — Saha sandık numarası: çakışma normal biçimle aranır, numara sessizce değiştirilmez (28.10.2026).** Saha projesinde yeni sandık açan bütün yollar (sahadan sahaya taşıma, otomatik aktarım, elle ürün ya da sandık bazlı aktarım) istenen numarayı hedefteki numaralarla `KoliNoKurali.Normalize` biçiminde karşılaştırır; sevk edilmiş sandıklar da numarayı tutar.
- **Eşitlik:** "05" ile "5" aynı sandık numarasıdır.
- **Sıradaki numara:** `KoliNoKurali.SiradakiNumara`: hedefteki sayısal numaraların en büyüğü + 1. Sayısal olmayan numaralar ("2-2", "1-SH", "M-7") sıraya katılmaz; hiç sayısal numara yoksa "1".
- **Taşıma:** Numara verilmezse sıradaki numara atanır, kaynak sandığın numarası kullanılmaz; önizleme atanacak numarayı gösterir. Verilen numara hedefte varsa engeldir (önizleme taşınamaz, uygulama 409): kullanıcı o sandığı seçer ya da başka numara verir.
- **Elle aktarım:** Kullanıcının girdiği numara hedefte ya da aynı aktarımda varsa motor 409 döner ve hiçbir sandık açılmaz; numarasız taslak sıradaki numarayı alır. Ekran yeni sandığa sıradaki numarayı önerir ve mükerreri çeki biçimiyle denetler.
- **Numarayı kaynaktan türeten yollar:** Sandık bazlı ve otomatik aktarımda (eksikler "1" sandığı dahil) kaynak numarası hedefte boşsa o kullanılır, doluysa sıradaki numara verilir (`KoliNoKurali.BosNumaraYaDaSiradaki`); otomatik önizleme numaranın değiştiğini bildirir. Numara motora çözülmüş gider.
- **Neden:** Eskiden dolu numaraya "-2", "-3"… eklenirdi. 3K sandık kartı yalnız ilk rakam grubunu gösterdiği için "2-2" ikinci bir "2" gibi görünüyordu (PA600-42-SAHA, 27.10.2026). Kart artık numarayı olduğu gibi gösterir.
- **Eşzamanlılık:** Taşıma ve aktarım Serializable transaction içindedir; aynı hedefe numarasız iki eşzamanlı taşımadan biri 409 alır, yeniden denenince sıradaki numarayı alır. Veritabanında `(ProjeId, SandikNo)` benzersiz indeksi yoktur.
- **Yazılan biçim:** Verilen numara kırpılmış haliyle, otomatik aktarımın kaynak numarası normal biçimiyle ("05" → "5"), sıradaki numara sade sayı olarak yazılır.

Kaynak: [SahadanSahayaTasimaIslemi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Services/SahadanSahayaTasimaIslemi.cs), [SahadanSahayaTasiCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Commands/SahadanSahayaTasiCommand.cs), [SahadanSahayaTasimaOnizleQuery.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Queries/SahadanSahayaTasimaOnizleQuery.cs), [OtomatikSahaAktarimValidators.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Validators/OtomatikSahaAktarimValidators.cs), [SahaAktarimIslemi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Services/SahaAktarimIslemi.cs), [SahaAktarimiGeriAlCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Commands/SahaAktarimiGeriAlCommand.cs), [SahaTasimaKalemi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/SahaTasimaKalemi.cs), [SahaAktarimModelBuilderExtensions.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Data/SahaAktarimModelBuilderExtensions.cs), [KoliNoKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/KoliNoKurali.cs), [20261021_02_Sahadan_Sahaya_Tasima.sql](C:/Users/Watarzie/source/repos/3K_Proje/scripts/database/uygulandi/2026-10/20261021_02_Sahadan_Sahaya_Tasima.sql).

<a id="sandik"></a>

## 6. Sandık kapatma, nihai sevkiyat, silme ve raporlar

### 6.1 Sandık kapatma ve son sevkiyat

**C-01.** Sandık kapatmada sandık var olmalı; sevk edilmiş sandık yeniden kapatılamaz, zaten kapalı sandık tekil işlemde tekrar kapatılamaz.

**C-02.** Sandıkta aktif sahaya aktarılmış normal ürün varsa normal sandığı kapatma reddedilir. `ForceClose` bu saha engelini kaldırmaz.

**C-03.** Bağlı çeki ürünlerinin kalan >0 olması eksik/hatalı uyarısı üretir. Kullanıcı `ForceClose` ile uyarıyı kabul ederse sandık Kapandı olabilir. Bu, ürünlerin kalanını sıfırlamaz ve eksiklerin teslim alındığı anlamına gelmez.

**C-04.** Toplu kapatma, sevkli veya sahaya aktarılmış sandık varsa reddedilir. Eksik/hatalı uyarısında ForceClose yoksa toplu işlem uygulanmaz. Zaten kapalı olanlar normal akışta atlanır. Kapatma kontrolü çeki bağlantılı içerikleri incelemektedir; bağsız manuel içerik için aynı kontrolün otomatik uygulandığı varsayılmaz.

**C-05.** Tekil sandık sevki için sandık istenen projeye ait olmalı ve Kapandı durumunda bulunmalıdır. Aktif saha aktarımındaki kaynak sandık normal projeden yeniden sevk edilemez.

**C-06.** Sevkte eski sandık durumu korunur, yeni durum Sevk Edildi olur, düzeltme kapanır; mevcut ilişki yoksa sevkiyat kaydı oluşturulur. Projenin gerçekleşen ilk sevk tarihi ve sevk durumu güncellenir.

**C-07.** Saha sandığı sevk/düzeltme/geri alma işlemi, kaynak normal proje durumunu bağlantılar üzerinden yeniden eşitler. Grid aktif sevk sayaçlarını sıfırlamak nihai sandık sevkiyatını geri almak yerine geçmez.

**C-08.** Bir tır seferinde birden çok projenin seçilen sandıkları tek işlemde sevk edilir (toplu sevk): en fazla 25 proje ve 250 sandık, her projede en az bir sandık, aynı proje/sandık tekrar edilemez, araç plakası zorunludur. Yetki, her sandığın projesinin gerçek tipine göre o tipin sevk etme (W) iznidir ve bütün projeler için birlikte aranır. Önce bütün projeler tekil sevkle aynı kurallarla doğrulanır (C-05, C-06); bir projede engel varsa hiçbir proje sevk edilmez ve engeller proje ve sandık bazında 409 ile döner. Başarıda tek sefer, proje başına bir sevkiyat (proje içi sevkiyat numarası korunur), sandık ve proje durumları, gerçekleşen ilk sevk tarihi, saha senkronu ve proje başına hareket kaydı (sefer no ve plakayla) aynı transaction'da yazılır. Aynı işlem anahtarı ve aynı istek tekrarlanırsa yeni kayıt oluşmaz; aynı anahtarla farklı istek 409'dur. Tekil sevk gibi onaya düşmez.

**C-09.** Sefer, aynı araçla aynı anda yapılan sevkiyatları gruplar: global sefer numarası (oluşturma yılı + o yılın sırası), normalize plaka (boşluk ve tire atılır, büyük harf; ekranda Türk plakası biçimi), isteğe bağlı şoför, dorse ve açıklama. Tekil proje sevki de yeni sevkiyat oluşturduğunda tek projelik bir sefer açar; yalnız düzeltme sonrası yeniden kilitleme sefer açmaz. Proje bazlı sevkiyat kayıtları ve onları okuyan raporlar değişmez; kilit açma akışları aynen kalır, sefer düzeyinde geri alma yoktur.

**C-10.** Sevkiyat istatistikleri (sefer listesi, sefer detayı; plaka, proje ve ay bazında sayılar) sefer ve sevkiyat kayıtlarından okunur; sevk edilen projelerin hareket geçmişi arşivlendiği için kullanılmaz. Sandığı kalmamış sevkiyat ve boş sefer sayılmaz. Sefere bağlı olmayan eski sevkiyatlar normalize plaka ve sevk günüyle "eski kayıt" sanal seferi olarak gruplanır.

Kaynak: [SandikKapatCommandHandler.cs:30](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikKapatCommandHandler.cs:30), [TopluSandikKapatCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/TopluSandikKapatCommandHandler.cs), [SandikSevkEtCommand.cs:48](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikSevkEtCommand.cs:48).

#### 6.1.1 Kapanma tarihi, eksik uyarısı, geri açma sebebi ve açılış/kapanış olayları (24.10.2026)

**C-11 — Kapanma tarihi son kapanma zamanıdır (24.10.2026).** `Sandik.KapanmaTarihi`, sandık Kapandı'ya girdiği kaydetmede `TurkeyTime.Now` ile yazılır. Bu yol elle, toplu ya da otomatik kapatma veya sandığın Kapandı olarak eklenmesi olabilir. Olayı handler kendisi eklediyse olayın zamanı kullanılır (C-14). Tarih şu durumlarda değişmez:
- Kapandı → Sevk Edildi geçişi.
- Sevkli sandığın kilidi açılıp (sevkiyat geri alınarak) sevk öncesi Kapandı durumuna dönmesi. Bu yeni kapanma sayılmaz.

Sandık Hazırlanıyor'a ya da Boş'a dönünce tarih boşalır; Sevk Edildi'den doğrudan dönüş de buna dahildir. Bu yüzden tarih yalnız kapalı ve sevkli sandıkta doludur. 27 numaralı betikten önce kapanmış sandıkların tarihi eski hareket geçmişindeki (arşiv dahil) son kapanma olayından bir kez doldurulur. Son olay geri açılmaysa ya da kayıt yoksa tarih boş kalır. Kural `SandikDurumOlayKurali.KapanmaTarihi`'ndedir ve kaydetme anında `SandikDurumOlayInterceptor` ile uygulanır. Tarih 3K sandık kartında, Sandık Yönetimi tablosunda ve sandık detayında gösterilir (`SandikDto`/`SandikDetayDto.KapanmaTarihi`); sorgular tarihi değiştirmez.

**C-12 — Sandık listesindeki eksik uyarısı sandık detayıyla aynı hesaptır (24.10.2026).** Sandık listesi (`GetProjeSandiklariQuery`: Sandık Yönetimi tablosu, 3K sandık kartları) her sandık için iki değer döner:
- `EksikUrunSayisi`: eksiği >0 olan satır sayısı.
- `EksikAdet`: satır eksiklerinin toplamı.

Satır eksiği sandık detayındaki hesapla aynıdır (`SandikTahsisHelper.HesaplaIcerikMiktari`):
- Sandık miktarı, çeki satırlı içerikte satırın bu sandığa düşen payıdır (satırın bütün sandıklardaki tahsis kaydı sayısıyla).
- Çeki satırı olmayan içerikte sandık miktarı tahsis miktarıdır, o yoksa içerik miktarıdır.
- Grid Kapandı satır tamam sayılır, eksik üretmez.
- Diğer satırlarda eksik = max(sandık miktarı − konulan, 0); fazla konulan adet eksik üretmez.

Liste değeri bilgidir ve kapatma kararını değiştirmez. Kapatmadaki eksik/hatalı uyarısı C-03'tür ve bağlı çeki satırının kalanına bakar. Liste eksiği, satırın genel kalanı, Grid eksiği ve rapor eksiği (R-02, R-06) birbirinin yerine kullanılmaz.

**C-13 — Kapalı sandığı elle geri açmak sebep ister (24.10.2026).** Sandık Yönetimi'nden kapalı sandığı Hazırlanıyor'a almak (`ProjeIslemleri.SandikKapatCommand`, `Kapali=false`) bir geri açma sebebi ister.
- **Sebep ve not:** Sebepler `LookupSandikAcilmaSebepleri` kayıtlarıdır (tohum: "Trafo kurulum", "Tadilat"). Yeni sebep veritabanından eklenir; ekranı yoktur. Not isteğe bağlıdır: boşlukları kırpılır, boşsa kaydedilmez, en fazla 500 karakterdir.
- **Ret:** Doğrulayıcı `Kapali=false` isteğinde sebebi her zaman ister, sandık zaten Hazırlanıyor olsa da. Şu durumlarda istek 400 alır ve sandık, olay ve hareket değişmez: sebep yok ya da 0, not sınırı aşılmış, sebep kaydı bulunamadı.
- **Başarı:** Sandık Hazırlanıyor olur ve kapanma tarihi boşalır (C-11). Olay sebep ve notla "Elle" kaynağıyla yazılır (C-14). Hareket açıklamasına "Sebep: …" ve varsa "Not: …" eklenir.
- **Diğer durumlar:** Kapatmada (`Kapali=true`) sebep ve not yok sayılır. Sevk edilmiş sandık bu komutla değiştirilemez (mevcut sevk kilidi). Diğer geri açılma yolları sebep istemez; bunlar ürün güncelleme, taşıma ve saha aktarımıyla otomatik açılmadır.

**C-14 — Her kapanma ve geri açılma olay olarak kalır (24.10.2026).** Her kapanma ve geri açılma `SandikDurumOlaylari`'na yazılır. Kapanma, sandığın Kapandı'ya girmesidir; geri açılma, Kapandı'dan Hazırlanıyor'a ya da Boş'a dönmesidir.
- **Kayıt içeriği:** Proje, sandık, sandık numarasının kopyası, tür, kaynak, eski/yeni durum, kullanıcı ve tarih. Elle geri açmada sebep ve not da yazılır.
- **Olay sayılmayan geçişler:** Kapandı → Sevk Edildi (sevkiyat), Sevk Edildi → Kapandı (kilit açma, sevkiyat geri alma), Sevk Edildi → Hazırlanıyor, Hazırlanıyor ↔ Boş ve durumun değişmediği kayıt.
- **Tek kural, tek yazım noktası:** Kural `SandikDurumOlayKurali.OlayTuru`'ndadır. Kaydetme anında `SandikDurumOlayInterceptor` uygular. İzlenmeyen nesneyle `Update`'te eski durum veritabanından okunur.
- **Elle ve toplu olay:** Tekil kapatma (`SandikIslemleri.SandikKapatCommand`), Sandık Yönetimi'nden kapat/geri al (`ProjeIslemleri.SandikKapatCommand`) ve toplu kapatma handler'ları olayı aynı kaydetmede kendisi ekler. Kaynak "Elle" ya da "Toplu"dur, varsa sebep de eklenir. Interceptor o sandık için ikinci olay yazmaz.
- **Otomatik olay:** Diğer bütün yollar "Otomatik" kaynaklı, sebepsiz olay üretir: ürün güncelleme, taşıma ya da saha aktarımıyla geri açılma; Grid'de otomatik kapanma (G-030); sandığın Kapandı olarak eklenmesi. Kullanıcı, işlemi yapan kullanıcıdır; arka plan işlerinde boştur.
- **Kalıcılık:** Kayıt değişmez. Sandık silinince bağ boşalır ve iz sandık numarası kopyasıyla kalır. Proje silinince kayıtları da silinir. Kullanılan sebep silinemez.
- **Geçmişten aktarım:** 27 numaralı betik eski hareket geçmişindeki (arşiv dahil) kapatma kayıtlarını ("Sandık Manuel Kapatma", "Toplu Sandık Kapatma", "Sandık Otomatik Hazır") ve "Sandık Geri Açıldı" kayıtlarını bir kez aktarır. Kaynak "Geçmişten aktarılan"dır; olay sebepsizdir ve notta eski işlem yazar. Silinmiş sandığın kaydı aktarılmaz; aktarım yalnız olay tablosu boşken yapılır, tekrar çalışınca yinelenmez. Hazırlanıyor/Boş sandıkta kalmış kapanma tarihi boşaltılır.

**C-15 — Açılış/kapanış istatistiği ve sandık zaman çizelgesi salt okunurdur (24.10.2026; sayfalama 25.10.2026).** Özet `GET api/sandik-istatistik`, sayfalı tablolar `GET api/sandik-istatistik/{projeler|musteriler|kisiler|olaylar}?sayfa=&boyut=`, Excel `GET api/sandik-istatistik/excel` ile açılır.
- **Yetki:** `sandik-acilis-istatistigi` R ister; proje tipinden bağımsız tek izindir. Düğüm Sandık Yönetimi altında rotasızdır (Id 5261). Ekran `/sandik-acilis-istatistigi` kenar menüde değil, Projeler ve 3K sandık listesinin "Diğer" menüsündedir. Betik Admin'e W, Sandık Yönetimi'nde R ya da W olan rollere R verir.
- **Süzgeç:** Tarih aralığı (başlangıç bitişten sonraysa 400), proje araması ve müşteri. Arama metinleri kırpılır, en fazla 100 karakterdir ve Türkçe büyük/küçük harf duyarsız eşlenir.
- **Özet:** Kapanma (toplu ve otomatik ayrıca), geri açılma (elle, otomatik ve geçmişten aktarılan ayrıca), geri açılan sandık sayısı (proje + sandık numarası) ve proje, müşteri, kişi, olay sayıları (sekme başlıkları).
- **Kırılımlar:**
  - Sebep dağılımı. Sebepsiz açılmalar kaynağa göre ayrı satırdır: "Sebepsiz – Otomatik", "Sebepsiz – Geçmişten aktarıldı".
  - En çok geri açılan 20 sandık (özette).
  - **Sayfalı tablolar (sunucuda, `SayfaliSonuc<T>`; varsayılan 25, en fazla 100 satır, sınır dışı sayfa son sayfaya çekilir):** proje (geri açılması çok olan önce), müşteri (kırpılmış müşteri adıyla gruplanır), kişi (kullanıcısız olaylar "Bilinmiyor / sistem" satırıdır; otomatik olay tetikleyen kullanıcıya yazılır) ve olaylar (en yeniden eskiye). Satırlar DB'de gruplanır, sıralanır ve yalnız istenen sayfa okunur; sekme açılınca yüklenir, süzgeç değişince ilk sayfaya döner.
- **Excel:** Aynı süzgeçle 7 sayfa üretir: Özet, Sebepler, Kişiler, Projeler, Müşteriler, En Çok Açılanlar, Olaylar. Olaylar sayfası en fazla 50.000 satırdır.
- **Zaman çizelgesi:** Sandığın kendi çizelgesi (`GET api/sandik/{sandikId}/durum-gecmisi`, en yeniden eskiye) sandık detayıyla aynı okuma iznini ister (proje tipinin sandık R'si).

Bu ekranların hiçbiri olay, durum ya da kapanma tarihi değiştirmez.

Kaynak: [SandikDurumOlayKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/SandikDurumOlayKurali.cs), [SandikDurumOlayInterceptor.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Data/Interceptors/SandikDurumOlayInterceptor.cs), [SandikDurumOlayYazici.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SandikDurumOlayYazici.cs), [ProjeIslemleri/SandikKapatCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Commands/SandikKapatCommandHandler.cs), [SandikKapatCommandValidator.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Validators/SandikKapatCommandValidator.cs), [SandikTahsisHelper.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SandikTahsisHelper.cs) (`HesaplaIcerikMiktari`), [GetProjeSandiklariQueryHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Queries/GetProjeSandiklariQueryHandler.cs), [SandikDurumIstatistikQueries.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Queries/SandikDurumIstatistikQueries.cs), [SandikDurumIstatistikService.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Raporlar/SandikDurumIstatistikService.cs), [20261024_03_Sandik_Acilis_Kapanis_Gecmisi.sql](C:/Users/Watarzie/source/repos/3K_Proje/scripts/database/uygulandi/2026-10/20261024_03_Sandik_Acilis_Kapanis_Gecmisi.sql).

#### 6.1.2 Barkod etiketi (26.10.2026)

**C-16 — Barkod etiketi seçilen sandık ve ürünler için Grid etiketi üretir, veri değiştirmez (26.10.2026).** Bir projenin seçilen sandıkları ve ürünleri için Godex şablonlarıyla Grid etiketi basılır. Uçlar `api/barkod-etiket` altındadır: `GET projeler`, `GET projeler/{projeId}`, `GET projeler/{projeId}/sandiklar`, `GET projeler/{projeId}/urunler?sandikId=`, `POST projeler/{projeId}/sandik-etiketleri`, `POST projeler/{projeId}/urun-etiketleri`.
- **Yetki:** Bütün istekler, dosya üretenler dahil, `barkod-etiket` R ister. Proje tipinden bağımsız tek izindir; Sandık Yönetimi ya da barkod arama izni yetmez. Düğüm Sandık Yönetimi altında rotasızdır (Id 5262, `MENU.BARKOD_ETIKET`). Ekran `/barkod-etiket` kenar menüde değil, Projeler ve 3K sandık listesinin "Diğer" menüsündedir. 3K listesinden açılınca proje seçili gelir. Betik (29) Admin'e W, Sandık Yönetimi'nde R ya da W olan rollere R verir.
- **Sandık etiketi (100×75 mm):**
  - Barkod: `Sandik.Id`, 12 haneye soldan sıfırla doldurulmuş Code 128'dir (2060008 → `000002060008`).
  - FB NO: `Proje.FBNo`, boşsa `ProjeNo`.
  - CASE NO: `SandikNo`.
  - CLIENT NAME: `Musteri`.
  - DISPATCH DESTINATION: `Lokasyon`.
  - Tarih: ekranda seçilen ay, AA/YY biçiminde (Eylül 2026 → "09/26"). Varsayılan baskı ayıdır. Yıl 2000–2099, ay 1–12 dışındaysa 400.
- **Ürün etiketi (60×40 mm):**
  - Başlık "Grid Solutions ATT / Gebze"dir. Şablondaki "ALSTOM GRID / ATT / GEBZE" basılmaz.
  - Barkod: `BarkodNo` kırpılır, büyük harfe çevrilir ve 16 haneye soldan sıfırla doldurulur (FCT00967433 → `00000FCT00967433`).
  - Basılamayan barkod: boş, 16 karakterden uzun, yazdırılabilir ASCII dışı karakter (Türkçe harf dahil) ya da `^`/`~` içeren barkod basılamaz. Listede etiket barkodu boş gelir ve satır seçilemez; istekte gelirse 400 döner.
  - TANIM/DESCRIPTION: çeki açıklamasının "TR\n\EN" ayrımıdır. İlk satır TANIM'dır. Sonraki satırlar, baştaki ters bölü atılarak, DESCRIPTION olur. Tek satırlı açıklamada DESCRIPTION boştur.
  - REMARKS: ekranda düzenlenir. Çeki satırında çeki `Remarks`'ı ile dolu gelir. En fazla 60 karakterdir; boşsa "-" basılır.
  - FB NO, CLIENT ve DESTINATION sandık etiketiyle aynı proje alanlarıdır.
- **Ürün kaynağı ve seçim:** Ürünler iki kaynaktan gelir:
  - Projenin çeki satırları.
  - Çeki satırı olmayan sandık içerikleri (`CekiSatiriId` boş): saha/yedek sandıklarına elle eklenen malzemeler. Bunların TANIM'ı malzeme adıdır.
  - Seçim (kaynak, kimlik) çiftiyle yapılır, barkodla yapılmaz: barkod satır kimliği değildir. Aynı kimlik farklı kaynakta başka üründür. Çeki satırına bağlı tahsis elle eklenen malzeme olarak seçilemez.
  - Miktar: çeki satırında istenen adet (bütün sandıklar), elle eklenen malzemede kendi miktarıdır. Liste sandıkla süzülünce satır o sandığa tahsis edilen miktarı (`TahsisMiktari`) ayrıca taşır; ekrandaki "= miktar" kısayolu bu değeri kullanır, böylece bölünmüş satırda bütün sandıklar için etiket basılmaz. Etiket adedi kullanıcının seçimidir, miktar alanlarını değiştirmez.
- **Metin:** Yazıcının iç fontu Türkçe harf basamadığı için etiket metni ASCII'ye çevrilir (Ç→C, İ→I, ğ→g…). Aksanlı harf temel harfine iner, karşılığı olmayan karakter "?" olur. Satır sonları boşluk olur, `^`/`~` atılır, art arda boşluklar teke iner. Büyük/küçük harf korunur. PDF ve EZPL aynı değerleri basar.
- **Uzun metin (26.10.2026):** Şablon kısa müşteri adına göre çizilmiştir; veride 44 karaktere kadar ad vardır. Genişlik Godex fontunun basılı ölçüsüyle (Helvetica × 0,93) hesaplanır. Sandıkta "CLIENT NAME: ad" sağ sütuna sığmazsa "CLIENT NAME:" kendi satırına iner, ad kelime sınırından en fazla iki satıra kayar ve DISPATCH DESTINATION altına kayar. Üründe ad varış yerine kadar sığmazsa küçük fontla (A) en fazla iki satıra kayar. Varış yeri tek satırdır. Satırlar yetmezse kalan metin atılır; sığmayan tek kelime harf harf bölünür. Kısa adda şablon birebir kalır. PDF ve EZPL aynı düzeni basar (`GodexYaziOlcusu`, `GodexEtiketSablonu`).
- **Listeler sunucuda sayfalıdır** (`SayfaliSonuc<T>`; varsayılan 25, en fazla 100, sınır dışı sayfa son sayfaya çekilir):
  - Proje: bütün proje tipleri, en yeni önce. Arama proje no, FB no ve müşteride yapılır.
  - Sandık: doğal numara sırasındadır (2 < 10). Arama sandık no ve adında yapılır.
  - Ürün: önce çeki satırları (çeki ve sıra no ile), sonra elle eklenenler. İsteğe bağlı tek sandıkla süzülür. Arama barkod ve açıklamada (elle eklenende ad) yapılır.
  - Arama metni en fazla 100 karakterdir.
- **Sınırlar ve retler:**
  - Tek istekte en az 1, en fazla 200 seçim yapılır. Her seçimde adet 1–100, toplamda en fazla 1000 etiket olur. Aynı sandık ya da ürün iki kez seçilemez (adet artırılır). Bu kurallara uymayan istek 400 alır.
  - Proje bulunamazsa ya da seçilen sandık/ürün, süzgeçteki sandık dahil, projeye ait değilse 404 döner ve dosya üretilmez.
- **Çıktı:**
  - PDF: her etiket bir sayfadır, adedi kadar tekrarlanır. Sayfa etiket boyundadır.
  - EZPL `.prn`: kullanıcının Godex şablonudur (`Label_Sandik` / `Label_Urun`) ve koordinat, font, barkod ve çizgileri birebir korunur. Yalnız ürün başlığı değişir. Adet `^P` ile yazılır. Dosya ASCII ve CRLF'tir.
  - Dosya adı `Sandik_Etiketleri_` / `Urun_Etiketleri_` + proje no + `TurkeyTime` damgasıdır.
- **Salt okunur:** Hiçbir istek kayıt, durum ya da hareket yazmaz.

Kaynak: [BarkodEtiketKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/BarkodEtiketKurali.cs), [Code128.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Helpers/Code128.cs), [BarkodEtiketService.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Etiketler/BarkodEtiketService.cs), [GodexEtiketSablonu.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Etiketler/GodexEtiketSablonu.cs), [BarkodEtiketPdf.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Etiketler/BarkodEtiketPdf.cs), [BarkodEtiketQueries.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Queries/BarkodEtiketQueries.cs), [BarkodEtiketValidators.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Validators/BarkodEtiketValidators.cs), [BarkodEtiketController.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/BarkodEtiketController.cs), [20261026_01_Barkod_Etiket_Yetkisi.sql](C:/Users/Watarzie/source/repos/3K_Proje/scripts/database/uygulandi/2026-10/20261026_01_Barkod_Etiket_Yetkisi.sql).

#### 6.1.3 Sandık kalite onayı (28.11.2026)

**C-17 — Kapalı sandığın kalite onayı bilgi amaçlıdır; sandık açılınca ya da içeriği değişince düşer (28.11.2026, kullanıcı kararı).** Kalite kontrol personeli 3K sandık listesinde kapalı sandığı onaylar. Uçlar `api/sandik` altındadır: `POST kalite-onayla` (tekil, `SandikKaliteOnaylaCommand`), `POST toplu-kalite-onayla` (bir projenin seçili sandıkları, `TopluSandikKaliteOnaylaCommand`) ve `POST kalite-onayi-kaldir` (gerekçeli kaldırma, `SandikKaliteOnayiKaldirCommand`). Bu onay, satır düzeyindeki kalite durumundan (Onaylandı/Tadilatta; L-09–L-11, G-074) ayrı bir kayıttır.
- **Bilgi amaçlıdır:** Sevki, kapatmayı ve hiçbir Grid/3K işlemini engellemez. Raporlara ve PDF/Excel çıktılarına girmez. Onay kuyruğuna alınmaz, 202 dönmez (komutlar onay arabirimi uygulamaz). Sandık satırına yazılmaz, `Sandiklar` xmin'i değişmez; kayıt ayrı `SandikKaliteOnaylari` tablosundadır.
- **Verme:** Yalnız Kapandı sandık onay alır. Boş, Hazırlanıyor ve Sevk Edildi sandık 400 alır ("Yalnız kapalı sandık kalite onayı alabilir."). Eksikle zorla kapatılmış sandık (C-03) ve Tadilattaki satır engel değildir. Sandık yoksa 404, oturum yoksa 401 döner. Kayıt onaylayanı, onay tarihini (`TurkeyTime.Now`), sandık numarasının kopyasını ve sandığın o anki kapanma tarihini (C-11) taşır. Hareket geçmişine "Sandık Kalite Onayı" (toplu onayda "Toplu Sandık Kalite Onayı") yazılır.
- **Tekrar ve eşzamanlılık:** Geçerli onayı olan sandığa tekrar onay yeni kayıt ve hareket yazmaz; sonuç `ZatenOnayliSayisi` = 1'dir. Bir sandıkta aynı anda tek açık kayıt olur (kısmi benzersiz indeks `IX_SandikKaliteOnaylari_SandikId_Aktif`). Eşzamanlı ikinci onay 409 alır ("Sandık bu sırada başka bir kullanıcı tarafından onaylandı."). PostgreSQL bu çakışmayı benzersizlik yerine serileştirme hatası olarak bildirse de onay komutları aynı 409 mesajını döner. Açık kalmış ama geçersiz eski kayıt, yeni onayda "geçersizleşti" türüyle kapatılır.
- **Toplu onay (ya hep ya hiç):**
  - Seçim 1–250 sandıktır; kimlikler pozitif ve tekrarsızdır. Aksi 400 alır.
  - Seçimdeki bütün sandıklar gövdedeki projeye ait olmalıdır. Bulunamayan ya da başka projenin sandığı 404 alır.
  - Seçimde Kapandı olmayan sandık varsa hiçbiri onaylanmaz. 400 yanıtının `issues` alanı bu sandıkların numaralarını doğal sırayla verir.
  - Zaten geçerli onaylı sandıklar atlanır. Sonuç onaylanan (`OnaylananSayisi`) ve atlanan (`ZatenOnayliSayisi`) sayısını döner. Onaylar ve hareketler tek transaction'da, tek kaydetmede yazılır.
- **Geçerlilik:** Onay üç koşulla geçerlidir: kayıt açık; sandık Kapandı ya da Sevk Edildi; onaydaki kapanma tarihi sandığın şimdiki kapanma tarihiyle aynı. İki tarih de boşsa aynı sayılır. Kural `SandikKaliteOnayKurali.GecerliMi`'dedir; liste, onay, kaldırma ve düşürme aynı fonksiyonu kullanır.
- **Korunduğu durumlar:** Sevk (Kapandı → Sevk Edildi) ve sevkiyat geri alınarak kilit açma (Sevk Edildi → Kapandı) kapanma tarihini değiştirmez (C-11). Bu yüzden onay korunur.
- **Düştüğü durumlar:**
  - **Sandık geri açılınca** (Hazırlanıyor ya da Boş; elle, ürün güncelleme, taşıma, saha aktarımı ya da başka bir yolla): Kapanma tarihi boşaldığı için onay kendiliğinden geçersizdir. Kayıt açık kalır ama listede onaylı görünmez. Sandık yeniden kapanınca onay geri gelmez; yeniden onay gerekir.
  - **Sandık açılmadan fiziksel içerik değişince:** İçerik satırı eklenir ya da silinir, ya da satırın sandığı, çeki satırı, `KonulanAdet`, `Miktar`, barkod, ad veya birimi değişir (`SandikKaliteOnayKurali.IcerikAlanlari`). Kapalı sandığa manuel ürün ekleme, 3K teslimi ve çeki revizyonu da buna girer. Kayıt "içerik değişti" türüyle kapanır.
  - **Sevkli sandık sevkiyat kaydı korunarak düzeltmeye açılınca** (L-12; tekil sandık kilidi ve proje kilidi): Kayıt "düzeltmeye açıldı" türüyle, açılışla aynı transaction'da kapanır. Proje kilidinde açılan sandıkların onayları tek sorguda bulunur. Sandık düzeltme boyunca Sevk Edildi kaldığı için (L-15) yeni onay alamaz.
  - **Sandık silinince** (`SandikSilCommand`): Açık kayıt (geçerli ya da bayat) silmeyle aynı transaction'da "içerik değişti" türüyle kapanır. Commit sonrası sandık bağı boşaldığı için içerik düşürmesi onu bulamazdı.
- **Düşürmeyen değişiklikler:**
  - Planlama miktarı (`TahsisMiktari`) ve ondan türeyen `EksikAdet`.
  - Ürün bilgisi (seri no, lot, SKT), açıklama ve kaynak proje no.
  - Karşılama kırılımları (stok/proje/tedarikçi, aktif Grid partisi sayacı).
  - Sandığın kendi alanları (ölçü, net/brüt kg, ad).
- **İçerik düşürmesinin zamanı:**
  - `SandikKaliteOnayInterceptor` değişen içerik satırlarının sandıklarını kaydetme anında yakalar. Eklenen ve silinen satır, izlenen nesnede özgün değeri farklı alan değişikliktir. İzlenmeyen nesneyle Update edilen satırların hepsinin kaydetmeden önceki içeriği iş bağlantısında tek sorguyla okunur; bu satırlar zaten o kaydetmede yazılır. Aday süzmesi okumadan sonra satırın eski ve yeni sandığına uygulanır: izlenen sandığın özgün durumu Kapandı ya da Sevk Edildi değilse ya da sandık siliniyorsa o sandık aday değildir. Böylece aynı işlemde yeni açılan sandığa taşınan satırın eski kapalı sandığının onayı da düşer (ör. çeki satırı ana verisi güncellemesi).
  - Grid/3K iş transaction'ı onay tablosunu okumaz ve yazmaz, ikinci bağlantı da almaz. Böylece eşzamanlı onay ile 3K teslimi birbirini serileştirme hatasına düşürmez.
  - Değişen sandıklar bekletilir. İş commit'i tamamlanıp bağlantı havuza dönünce `SandikKaliteOnayUzlastirici` tek adımda çalışır: ayrı bağlantıda, kısa READ COMMITTED transaction'da önce sandık kilidini alır, sonra açık onayları kısmi indeksle `FOR UPDATE` okur. Sandığın commit sonrası durumuyla geçerli ve commit anından (kesim) önce verilmiş onayları "içerik değişti" ile kapatır. Kilit ve satır beklemesi 2 sn ile sınırlıdır; aşılırsa hata loglanır.
  - **Sandık kilidi:** Transaction düzeyi danışma kilidi (`pg_advisory_xact_lock`, sandık başına, kimlik sırasıyla). Onay, toplu onay ve kaldırma komutları transaction'da önce bu kilidi alır, onay anını kilitten sonra alır. Sandık silme ve transaction'lı düzeltmeye açma da alır. Uzlaştırma, kilidi tutan ve henüz commit edilmemiş bir onayı bekler ve onu görür. Uzlaştırmadan sonra gelen onay ise onun kesiminden sonraya düşer ve kalır. Grid/3K iş transaction'ı bu kilidi almaz.
  - Kaydetmeden sonra ama commit'ten önce verilen onay değişmemiş içeriğe verilmiştir ve commit'te düşer. Commit'ten sonra verilen onaya dokunulmaz. Geri alınan işte onay düşmez.
  - Kapatma hatası (tablo yoksa dahil) iş isteğini bozmaz: sandık ve onay kimlikleriyle Error loglanır ve onay o değişiklik için düşmez.
- **Elle kaldırma:** Aynı izinle yapılır ve gerekçe ister. Gerekçe kırpılır; boşsa 400 alır, en fazla 500 karakterdir. Yalnız geçerli onay kaldırılır; yoksa 400 döner ("Kaldırılacak geçerli bir kalite onayı yok.") ve bayat kayda dokunulmaz. Sevk edilmiş sandıkta da çalışır. Hareket geçmişine "Sandık Kalite Onayı Kaldırıldı" gerekçesiyle yazılır.
- **Kayıt silinmez:** Kapanan kayıt kaldıranı, tarihi, türü (1 elle kaldırıldı, 2 geçersizleşti, 3 içerik değişti, 4 düzeltmeye açıldı) ve elle kaldırmada gerekçeyi saklar. Sandık silinince kayıt kapanır, bağ boşalır ve iz sandık numarası kopyasıyla kalır. Proje silinince kayıtlar da silinir.
- **Yetki:** Üç istek de iki izni birlikte ister: `sandik-kalite-onayi` W **ve** sandığın gerçek proje tipinin 3K modülü ya da sandık okuma (R) izni. Tipin izinleri Normal'de `3k-modulu`/`sandik-yonetimi`, Saha'da `saha-3k-modulu`/`saha-sandiklar`, Yedek'te `yedek-3k-modulu`/`yedek-sandiklar`'dır. Proje tipi kayıttan okunur; Admin bypass'ı yoktur. Düğüm kök düzeyde ve rotasızdır, kenar menüde görünmez (Id 5273, `MENU.SANDIK_KALITE_ONAYI`). Betik (43) yalnız Admin'e W verir.
- **Liste:** Sandık listesi (`GET api/sandik/{projeId}/sandiklar`, `GetProjeSandiklariQuery`) her sandık için `KaliteOnayliMi`, `KaliteOnayTarihi` ve `KaliteOnaylayanAdi` döner. Onay geçersizse üçü de boştur (false/null). Okuma sandık okuma iznidir ve veri değiştirmez. Ön yüzde 3K sandık kartında rozet, onay ve kaldırma düğmeleri, toplu onay ve "Kalite onaylı"/"Onay bekleyen" süzgeci bulunur.

Kaynak: [SandikKaliteOnayKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/SandikKaliteOnayKurali.cs), [SandikKaliteOnayi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/SandikKaliteOnayi.cs), [SandikKaliteOnayKaldirmaTuru.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Enums/SandikKaliteOnayKaldirmaTuru.cs), [SandikKaliteOnayCommandHandlers.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikKaliteOnayCommandHandlers.cs), [SandikKaliteOnayIslemi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Services/SandikKaliteOnayIslemi.cs), [SandikKaliteOnayDusurucu.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Services/SandikKaliteOnayDusurucu.cs), [SandikKaliteOnayValidators.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Validators/SandikKaliteOnayValidators.cs), [SandikKaliteOnayInterceptor.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Data/Interceptors/SandikKaliteOnayInterceptor.cs), [SandikKaliteOnayUzlastirici.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/SandikKaliteOnayUzlastirici.cs), [GetProjeSandiklariQueryHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Queries/GetProjeSandiklariQueryHandler.cs), [RequestMenuPermissionResolver.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/RequestMenuPermissionResolver.cs), [SandikController.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/SandikController.cs), [20261128_02_Sandik_Kalite_Onayi.sql](C:/Users/Watarzie/source/repos/3K_Proje/scripts/database/bekleyen/20261128_02_Sandik_Kalite_Onayi.sql).

### 6.2 Silme türlerinin ayrımı

**D-01.** Manuel ürün silme ile “Çeki satırlarını sil” ayrı işlemlerdir. Birindeki korumalar diğerinin aynısı değildir.

**D-02.** Manuel normal ürün silme yalnız manuel eklenmiş, doğru projeye bağlı ve kaynak bağlantısı olmayan satıra uygulanır. Grid/3K miktarı, sevk, karşılamalar, iade/hata, kalite veya süreç işlemi varsa önce bunların uygun geri alma akışı gerekir.

**D-03.** Saha/yedek manuel silme de çeki/import kaydını veya saha aktarımıyla üretilen bağlı ürünü manuel kabul etmez. Aktif saha bağlantısı ve sevkli sandık silmeye engeldir. Bağlı içerikler birlikte değerlendirilir.

**D-04.** Çeki satırlarını silmede bütün seçili satırlar bulunmalı; aktif saha aktarımı ve sevkli sandık engelleri aşılmamalıdır. Başka seçilmemiş satıra aktif proje transferi veren kaynak doğrudan silinemez; önce hedef karşılaması geri alınmalı veya ilgili hedefler de seçim kapsamında olmalıdır.

**D-05.** Silinen hedefe dışarıdan yapılmış transfer geri alınır, kaynak `ProjeGonderilen` miktarı düşürülür ve kaynak durum/kalanı yeniden hesaplanır. İlgili stok hareketleri stok geri alma yordamıyla çözülür; sadece miktar kolonları silinmez.

**D-06.** İlgili içerikler ve boş kalan sandık/çeki kayıtları temizlenebilir; kalan sandık durumları ve hareket geçmişi güncellenir. Bu nedenle kullanıcı satır iptal etmek istiyorsa silme aynı işlem değildir. İstisna (23.10.2026): sevk edilmiş sandık (sevk sonrası düzeltmedeki dahil) boşalsa da silinmez ve durumu yeniden hesaplanmaz (L-15).

**D-07.** Proje silme (normal, saha, yedek) ambalaj üretim kayıtlarını da değerlendirir. Proje yüklenince her sandık için oluşan dokunulmamış otomatik ambalaj kaydı (planlı, üretime alınmamış) ve kullanıcının iptal ettiği kayıt, hareket geçmişiyle birlikte proje ile aynı işlemde silinir. Üretime alınmış/ilerlemiş ambalaj kaydı, elle eklenmiş aktif bağımsız sandık, ambalaj üretim formu, üretim gerçekleşmesi, başka projedeki iç sandık bağı veya projeye/ambalaj akışına bağlı finans kaydı (iş kaydı, düzenli iş, gider) varsa proje silinmez; mesaj engelleri sayar ve hiçbir kayıt silinmez. Üretim ve finans geçmişi sessizce kaybolmaz.

Kaynak: [ManuelUrunSilmeKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/ManuelUrunSilmeKurali.cs), [ManuelUrunSilCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/ManuelUrunSilCommandHandler.cs), [CekiSatirlariSilCommand.cs:46](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatirlariSilCommand.cs:46), [ProjeSilmeService.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/ProjeSilmeService.cs).

### 6.3 Raporlar

**R-01.** Eksik raporunda istenen proje tipi gerçek projeyle eşleşmelidir. Normal: `eksik-raporu`; saha: `saha-sevk-sonrasi-eksik-raporu`; yedek: `yedek-eksik-raporu` menü yetkisi aranır. Yanlış proje tipiyle farklı rapor yetkisi kullanılamaz.

**R-02.** Normal/yedek eksik raporunda etkin rapor kalanı >0 olanlar ve aktif saha kaynağı olan satırlar listelenir. Saha sevk sonrası eksik raporu tamamlanan ürünleri de listeler; başlığında “eksik” yazması yalnız eksik satır içerdiği anlamına gelmez.

**R-03.** Bu raporun saha haritası bağlı saha satırlarının istenen miktarlarını toplar ve eksik raporda yalnız sevkli sandıklarla sınırlamaz. İş tamamlanma veya sevk edilmiş gerçekleşen haritalarıyla aynı tanım değildir.

**R-04.** Üretilen PDF/Excel raporlarında sandık numarası ortak doğal karşılaştırıcıyla sıralanır (1, 2, 10; SND-1, SND-2, SND-10); rakamlar sayısal tipe çevrilmediğinden büyük değerler taşmaz. Eşit doğal değerler özgün metinle, aynı sandıkta ürünler mevcut sıra numarası ve kayıt kimliğiyle kararlı sıralanır. Boş numaralar sona gelir, özgün numara gösterimi korunur. Miktar gösterimi tam sayıysa ondalık göstermeyebilir, değilse dört ondalığa kadar biçimlenir. Orijinal çeki Excel şablonunu dolduran yol, şablon satır/formül düzenini korur.

**R-05.** Gerçekleşen çeki çıktısı sevk durumundaki veya sevkiyat kaydı bulunan projelerde açılır. Fiili sandık ve gerçekleşen miktar, orijinal çeki planından ayrı değerlendirilir. Saha/yedekte çeki bağlantısı olmayan içeriklerin rapora yansıtılması için içerik bazlı satır üretimi vardır.

**R-06.** Rapor toplamları ile ekrandaki sayaçlar farklı kapsamda olabilir: tamamlanan ürün sayısı, eksik ürün sayısı, toplam miktar ve fiziksel gerçekleşen ayrı değerlerdir. Eşit görünmeleri genel bir kural değildir.

Kaynak: [GetEksikUrunlerPdfQuery.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/PdfIslemleri/Queries/GetEksikUrunlerPdfQuery.cs), [GetEksikUrunlerPdfQueryHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/PdfIslemleri/Queries/GetEksikUrunlerPdfQueryHandler.cs), [PdfService.cs:60](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/PdfService.cs:60), [PdfService.cs:1311](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/PdfService.cs:1311), [PdfService.cs:2119](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/PdfService.cs:2119).

**R-07 — Ürün sevk durumu raporda ayrı sütundur; normal proje kendi sevkiyatının anlık görüntüsüdür (18.10.2026).** Gerçekleşen çeki listesi ile eksik / sevk sonrası eksik raporlarında (normal, saha, yedek; PDF ve Excel; toplu eksik raporu tekil raporla aynı içerikte) ürünün sevki iş tamamlanmasından ayrı **SEVK** sütununda gösterilir (S-03, S-08). Sevk sandık düzeyinde tutulur, ürün için saklanmaz; hesap yalnız raporu okur, hiçbir işlem, durum veya veriyi değiştirmez. Satır yalnız **kendi projesinin sevkiyatıyla** değerlendirilir: normal projenin raporu o projenin sevkiyatının anlık görüntüsüdür; sahaya aktarılan kısmın saha sevki, saha satırının Grid İptal/Grid Kapandı kararı ve saha trafosu normal SEVK'e karışmaz, saha projesinin kendi raporunda okunur. Sandık sevk edilmiş sayılır = sandık durumu Sevk Edildi (sevkiyatı geri alınan sandık sevk öncesi durumuna döner ve sevk edilmemiş sayılır; kayıt korunarak düzeltmeye açılan sandık Sevk Edildi kalır). Kurallar bu sırayla uygulanır: (1) Grid İptal / İptal Edildi ürün sevk edilmez: **Sevk Edilmedi** (sandık izinden bağımsız). (2) Grid Kapandı ürün 3K'ya fiziksel gelmez (kalanı kendiliğinden 0 olur) ama satırın sandığıyla gider: satırın bu projedeki sandıkları sevk edildiyse **Sevk Edildi** (ayrı "Grid Kapandı" etiketi yoktur), hiçbiri sevk edilmediyse ya da sandığı yoksa **Sevk Edilmedi**, sevkli ve sevksiz sandığa bölünmüşse sevkli sandıkların payı kadar **Eksik Sevk** (sistemin sevkiyat raporu da bu ürünü sandık payıyla konmuş sayar; O-05 gereği Grid kapanışı tek başına sevkiyat kaydı değildir). (3) Trafodaki adet de satırın sandığıyla gider: sandığı sevk edildiyse gitmiş sayılır (bölünmüş satırda sevkli sandıkların payı kadar). (4) Diğer adet, raporlanan projenin sevk edilmiş sandıklarına fiilen konan adettir ve 3K'nın teslim aldığı adetle (Gelen + Stok + Proje + Tedarikçi − Gönderilen) sınırlıdır; Grid'in gelen/sevk beyanı (Grid manuel eklemenin sandığa kendiliğinden yazdığı konan adet dahil), sandığa atanmış olmak ve iş tamamlanması sevk değildir. Hiç sandık içeriği olmayan eski satır, sistemin etkin içerik kuralıyla (fiili, yoksa çekideki sandık numarası projede tek sandıkla eşleşirse o sandık) okunur. (5) Giden = sandığa konan + trafoda giden. İstenenin tamamı gittiyse **Sevk Edildi** (yalnız trafoyla gittiyse **Trafoyla**), bir kısmı gittiyse **Eksik Sevk (giden/istenen)** (ör. 40'ın 20'si: "Eksik Sevk (20/40)"; 1 trafoda + 1 sandıkta giden 2 adetlik satır Sevk Edildi), hiç gitmediyse **Sevk Edilmedi**; Grid kararı ve istenen adedi olmayan satırda `-`. Gerçekleşen çekide **Durum** yalnız iş tamamlanmasıdır: Trafoda Sevk, İptal, **Eksik** (bu değişiklikten önce "Eksik Sevk" yazıyordu), Tamamlandı. Normal gerçekleşen çekide **KALAN** projenin kendi kalanıdır (Durum ile aynı kaynak; sahaya aktarılan adedi de içerir); bu değişiklikten önce saha sandığıyla sevk edilen saha tamamlaması düşülüyordu (R-03'teki eksik raporu kalanı değişmedi). Sahaya aktarılan adet için ürün sayfasında sütun yoktur (kullanıcı kararı 18.10.2026); normal eksik raporunda aktarım mevcut Hedef Saha sütunundadır. Sandık özet sayfası her sandığın kendi sevkiyatını verir (sevk tarihi sütunu yoktur): kendi sevkiyatıyla giden Sevk Edildi, diğerleri Sevk Edilmedi; normal raporda sandık bazlı sahaya aktarılan sandık (aktif sandık bazlı kalem; normal sevk listesinden çıkaran kümeyle aynı) ayrı **SAHAYA AKT.** sütununda "Aktarıldı" ya da sevki beklenen ürünlerinin (Grid İptal, Grid Kapandı ve tam trafolu ürün hariç) bir kısmı aktarıldıysa "Kısmen (a/b ürün)" görünür; sahadan gitmiş olsa da Sevk Edildi sayılmaz (Sandık Yönetimi ekranı saha sandığıyla gitmiş sandığı "Sevk Edildi (Saha)" diye gösterir; raporda bunu açıklayan not vardır). "Kısmen" oranı ürün sayısıdır; sistemin kalan bazlı "tamamen aktarıldı" tanımından farklıdır (canlıda yalnız PA600-18 sandık 4: 1/7). Kendi sevkiyat kaydı olan sandık sahaya da aktarılmışsa "Sevk Edildi" ve "Aktarıldı" birlikte görünür, sayaçlar örtüşebilir (canlıda boş giden PA600-12 sandık 21–25, PA600-18 sandık 5). Rapor başlıkları satır bazında sevk özetini ("x sevk edildi / y eksik sevk / z sevk edilmedi / t trafoyla") verir. Projenin gerçekleşen çeki için sevk edilmiş sayılması (R-05) ve proje durumu (S-09) bundan etkilenmez. Rapor güncel veriden hesaplanır; sevk anının kopyası saklanmaz (sevkli sandıktaki satır U-036 ile kilitlidir; sevkiyat düzeltmesi açık sandıkta kilit kalkar ve rapor düzeltme sırasındaki güncel içeriği gösterir). Kaynak: [UrunSevkDurumuKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/UrunSevkDurumuKurali.cs), [RaporSorgulari.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Raporlar/RaporSorgulari.cs), [GerceklesenCekiListesiRaporService.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Raporlar/GerceklesenCekiListesiRaporService.cs), [EksikUrunlerRaporService.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Raporlar/EksikUrunlerRaporService.cs).

**R-08 — Saha projesinin sevk sonrası eksik raporunda "Saha izi" bölümü (22.10.2026).** Bölüm yalnız saha projesinin raporunda bulunur; normal ve yedek eksik raporunda yoktur. PDF'te ürün sayfalarından sonra ayrı yatay "Saha İzi" sayfasıdır, Excel'de "Saha Izi" sayfasıdır. İki çıktı aynı satırları aynı sırayla verir; toplu eksik raporu her saha projesi için aynı servisi kullanır. Rapor salt okunurdur; ürün sayfaları değişmez.
- **Kapsam:** Raporu alınan saha projesine aktarılmış (defter kaydı, durumundan bağımsız) ya da bu sahadan veya bu sahaya taşınmış (S-21) satırların kök normal projeleri belirlenir. Bu kök projelerin bütün sahalardaki aktif (GeriAlindi ya da İptal olmayan) aktarım kayıtları listelenir; bu sahadan başka sahaya taşınan ürün de gittiği sahayla görünür. Liste boşsa bölüm üretilmez.
- **Sütunlar:** Satır numarası (#), kaynak proje, sıra (kök satırın sıra numarası), barkod, ürün açıklaması, aktarım kaydının miktarı, gittiği saha, sandık (aktarım kaydının bugünkü saha sandığı; yoksa "-"), saha izi ve durum.
- **Saha izi metni:** Taşıma izlerinin tarih sırasıyla kaynak saha ve sandığı, sonda bugünkü saha ve sandığıdır: "A (1) → B (3)", zincirde "A (1) → B (3) → C (3)". Taşıma yoksa yalnız bugünkü saha ve sandık yazılır. Silinen saha ya da sandığın adımı izdeki numara kopyasıyla okunur.
- **Durum:** Aktarım kaydının durumundan gelir: "Sevk edildi gg.aa.yyyy" (tarih yoksa "Sevk edildi"), "Sevkiyat düzeltmede" ya da "Bekliyor". Başlıkta ürün sayısı ve sevk edilen ürün sayısı yazılır.
- **Sıra:** Satırlar kaynak proje numarası, kök satırın sıra numarası ve saha proje numarasına göre sıralanır.

Kaynak: [EksikUrunlerRaporService.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Raporlar/EksikUrunlerRaporService.cs) (`GetSahaIziSatirlariAsync`).

### 6.4 Araç yükleme (saha) (9 Kasım 2026)

Yükleme planının yerleşimi sahada tabletle uygulanır: operatör sandık barkodunu el okuyucusuyla okutur, sunucu yükü çözer ve "yüklendi" işaretini kaydeder. Bu bölüm yalnız sahadaki yükleme kaydını ve bunun sandık/sevk kurallarıyla sınırını anlatır. Yükleme planının kendisi (plan ve revizyon, otomatik ve elle yerleşim, ekipman kitaplığı) bu katalogda kural olarak yazılmamıştır. Uçlar `api/arac-yukleme` altındadır; ekran `/arac-yukleme` rotasındadır.

**YK-01 — Yükleme adımı ve yük numarası tek kuraldan türer (9 Kasım 2026).** Bir aracın yükleri `YuklemeSirasiKurali` ile sıralanır; rapor, plan ekranı ve saha ekranı aynı numarayı ve aynı adımı gösterir.
- **Numara ("No"):** Yükler yükleme sırasına (`YuklemeSirasi`), aynı sırada kata (`Kat`, alt kat önce) göre dizilir. Yükün numarası bu listedeki konumudur ve 1'den başlar. Girdi sırası sonucu değiştirmez.
- **Adım:** Aynı yükleme sırasını paylaşan yükler tek adımdır (istif grubu, alt kattan üste). Grup dışarıda hazırlanır ve bütün hâlinde yüklenir; tek yükte adım o yüktür. Adım numarası 1'den başlar ve saklanan yükleme sırası boşluklu olsa da ardışıktır (sıra 1, 3, 7 → adım 1, 2, 3).
- **Kullananlar:**
  - Yükleme planı PDF'inin araç sayfası yük listesindeki "No"yu, çizim etiketini ve istif gruplarını bu adımlardan üretir. İstifin en üst katının etiketi grubun bütün numaralarını taşır ("3/4").
  - Saha servisinde sıradaki adım, sıra dışı denetimi, barkod çözümündeki adım ve numara ile işarete yazılan adım numarası aynı kuraldan gelir.
  - Ön yüzdeki aynası `yukleme-adimlari.ts` dosyasıdır; plan ekranındaki adım adım oynatıcı ve saha ekranı onu kullanır.
- **Motor:** Yerleşim motoru otomatik yerleşimde ve elle yerleşim denetiminde istif numarası ile yükleme sırasını aynı verir; bir istifin bütün katları aynı adımdadır.

**YK-02 — Yükleme oturumu planın son revizyonuyla başlar; planda aynı anda tek açık oturum olur (9 Kasım 2026).** `POST api/arac-yukleme/planlar/{planId}/oturum`; gövdede `beklenenRevizyonNo`.
- **Son revizyon:** Oturum planın son revizyonuna bağlanır. İstekteki beklenen revizyon numarası son revizyondan farklıysa (plan arada revize edilmiş) 409 döner. Numara gönderilmezse 400.
- **Yerleşim şartı:** Son revizyonda yerleşim yoksa 400 ("Planın son revizyonunda yerleşim yok; önce hesaplayın."). Yerleşimde araca konmuş hiç yük yoksa da 400. Yerleşim sonucunun uygunsuz olması başlatmayı engellemez; sonuç, ekranın uyarabilmesi için durum yanıtında (`yerlesimSonucu`) döner.
- **Tek açık oturum:** Planda süren oturum varken ikinci başlatma 409 alır ("Bu planda süren bir yükleme oturumu var."). İki kişi aynı anda başlatırsa kısmi benzersiz indeks (`IX_YuklemeOturumlari_PlanId`, yalnız açık oturumlar) ikincisini reddeder ve aynı 409 döner.
- **Oturum kaydı:** Revizyon kimliği ve numarası, araç sayısı, toplam yük sayısı, başlatan ve başlama zamanı (`TurkeyTime`) yazılır. Sayılar başlangıçtaki yerleşimin kopyasıdır.
- **Plan yoksa** 404.
- **Liste ve durum:**
  - `GET api/arac-yukleme/planlar` yalnız son revizyonunda yerleşim olan ya da yüklemesi süren planları verir. Sayfalıdır (varsayılan 25, en fazla 100); süren oturumu olanlar önce gelir. Arama plan no ve adında yapılır; arama metni en fazla 100 karakterdir, uzunu 400 alır.
  - `GET api/arac-yukleme/planlar/{planId}` süren oturumu, yoksa en son kapanan oturumu ve araçların ilerlemesini verir. `baslatilabilir`, son revizyonda yerleşim varken ve süren oturum yokken doğrudur.
  - Planın ne yükleme oturumu ne de son revizyonunda yerleşimi varsa durum isteği 404 döner (listeyle aynı görünürlük: taslak plan araç yükleme izniyle görülmez). Plan yoksa da 404.

**YK-03 — Oturum başladığı revizyonun yerleşimine sabittir (9 Kasım 2026).** Araçlar, adımlar, barkod çözümü ve işaretleme oturumun revizyonundaki yerleşimden okunur.
- Plan sonradan revize edilse de oturum başladığı revizyonun yerleşimiyle sürer; işaretleme ve geri alma devam eder. İlerleme yeni revizyona taşınmaz.
- **"Plan değişti" uyarısı:** Planın son revizyonu oturumun revizyonundan farklıysa oturum başlığında `planDegisti` doğru döner (araç yükleme liste, durum ve araç yanıtları). Plan detayı (`GET api/yukleme-planlari/{id}`) süren oturumu `surenYukleme` alanında taşır; plan ekranı bununla uyarır.
- Durum yanıtında `yerlesimVar` ve `baslatilabilir` son revizyona, araç listesi oturumun revizyonuna göredir.
- Yükleme kaydı olan plan ve revizyon silinemez (`ON DELETE RESTRICT`). Sandık silinirse işaretin sandık bağı boşalır, yük kodunun kopyası kalır (`ON DELETE SET NULL`).

**YK-04 — Sandık barkodunu sunucu çözer; çözüm hiçbir kaydı değiştirmez (9 Kasım 2026).** `GET api/arac-yukleme/oturumlar/{oturumId}/cozumle?barkod=&aracNo=`; `aracNo` ekranda açık olan araçtır.
- **Barkod:** Sandık barkodu, etiketteki gibi (C-16) `Sandik.Id` değerinin 12 haneye soldan sıfırla doldurulmuş hâlidir. Okutulan metin kırpılır; tam 12 ASCII rakam olmalı ve sıfırdan büyük, `int` sınırı içinde bir kimlik vermelidir (`000002060008` → 2060008). Ürün barkodu (16 hane), harf içeren, 11 ya da 13 haneli, tamamı sıfır olan ve ASCII dışı rakam içeren metin sandık barkodu değildir.
- **Yük anahtarı:** Çözülen kimlik plan yük anahtarına (`s:{sandıkId}`) çevrilir. Plana elle eklenen yükün (`m:{grupNo}:{birimNo}`) barkodu yoktur.
- **Sonuçlar** (bu sırayla değerlendirilir):
  - *Geçersiz barkod* (6): metin sandık barkodu değildir.
  - *Planda yok* (5): sandık oturumun yerleşiminde yoktur (plan dışı, hariç tutulmuş ya da yerleşememiş).
  - *Zaten yüklendi* (4): yükün etkin işareti vardır; yanıt işareti (kim, ne zaman) taşır. Yük başka araca ait olsa da bu sonuç döner.
  - *Başka araçta* (3): yük oturumun başka bir aracına aittir; yanıt doğru aracı gösterir.
  - *Sıra dışı* (2): yük ekrandaki araçtadır ama sıradaki adımdan ileridedir (YK-06).
  - *Yüklenebilir* (1): yük ekrandaki araçta ve sıradadır; yanıt adımı ve numarayı taşır.
- **Doğrulama:** Barkod boşsa ya da 64 karakterden uzunsa, oturum ya da araç numarası pozitif değilse 400.
- **Oturum:** Oturum yoksa 404, kapalıysa 409 (YK-09).
- **Salt okunur:** İstek sorgudur, işaret yazmaz. İşaretleme ayrı komuttur (YK-05).

**YK-05 — Yalnız ekrandaki aracın yerleşimindeki yük işaretlenir; barkod kaynağı sunucuda doğrulanır (9 Kasım 2026).** `POST api/arac-yukleme/oturumlar/{oturumId}/yuklemeler`; gövdede `aracNo`, `yukAnahtari`, `kaynak`, `siraDisiOnayi` ve kaynak Barkod ise `barkod`.
- **İşaretlenmeyenler:**
  - Başka aracın yükü 400 alır; mesaj doğru aracı söyler.
  - Oturumun yerleşiminde olmayan yük 400 alır ("Bu yük bu yükleme planının yerleşiminde yok.").
  - Araç oturumda yoksa 404.
  - Bu retlerin hiçbiri kayıt yazmaz.
- **Kaynak:** Barkodla okutulan yük *Barkod* (1), listeden elle işaretlenen yük *Elle* (2) olarak kaydedilir. Kaynak istemcinin beyanına bırakılmaz:
  - Barkod kaynağında istek okutulan barkodu da taşır; barkod boşsa ya da 64 karakterden uzunsa 400.
  - Sunucu barkodu çözer (YK-04). Çözülen yük işaretlenen yük anahtarıyla eşleşmiyorsa 400 döner ("Okutulan barkod işaretlenen yükün barkodu değil; barkodu yeniden okutun."). Barkodu olmayan "barkodla okutuldu" kaydı yazılamaz.
  - Plana elle eklenen yükün (`m:` anahtarı) barkodu yoktur; Barkod kaynağıyla işaretlenemez (400), listeden Elle işaretlenir.
  - Elle işaretleme her yük için kabul edilir ve barkod istemez. Geçersiz kaynak değeri 400 alır.
- **İşaret kaydı:** Oturum, araç numarası, yük anahtarı, sandık bağı (revizyondaki yük satırından), yük kodunun kopyası, adım numarası, kaynak, sıra dışı işareti, yükleyen ve zaman (`TurkeyTime`).
- **Doğrulama:** Yük anahtarı boşsa ya da 64 karakterden uzunsa, oturum ya da araç numarası pozitif değilse 400.

**YK-06 — Sıra dışı yük onay ister ve işaretiyle kaydedilir (9 Kasım 2026).** Sıra araç bazında, YK-01 adımlarıyla izlenir.
- **Sıradaki adım:** Yüklenmemiş yükü olan ilk adımdır; aracın bütün yükleri yüklendiyse sıradaki adım yoktur. Sıra dışı yüklenmiş sonraki bir adım, önceki eksik adımı sıradaki olmaktan çıkarmaz.
- **Sıra dışı:** Adımı sıradaki adımdan sonra olan yüktür. Bunu sunucu etkin işaretlerden hesaplar. İstemcinin gönderdiği `siraDisiOnayi` yalnız operatörün kabulüdür; sıra dışılığı belirlemez.
- **Onay:** Onaysız sıra dışı işaretleme 409 alır; mesaj sıradaki adımı ve bekleyen yükleri söyler. Onaylı istek kabul edilir ve işaret `siraDisi` doğru olarak kaydedilir. Sırasındaki yük, onay gönderilse de sıra dışı kaydedilmez.
- **İstif grubu:** Aynı adımdaki katlar kendi arasında herhangi bir sırayla işaretlenebilir (grup dışarıda hazırlanıp birlikte yüklenir). Adım, bütün katları işaretlenmeden bitmez.

**YK-07 — Bir yükün oturumda en çok bir etkin işareti olur (9 Kasım 2026).**
- Zaten yüklü yük yeniden işaretlenirse yeni kayıt yazılmaz. İstek başarıyla döner, yanıtta `zatenYuklendi` doğrudur ve aracın güncel durumu gelir. Bu denetim sıra denetiminden önce yapılır.
- İki tablet aynı yükü aynı anda işaretlerse istekler sırayla yürür (YK-09) ve tek kayıt kalır; ikinci istek hata almaz, `zatenYuklendi` döner. Kısmi benzersiz indeks (`IX_YuklemeOturumYukleri_OturumId_YukAnahtari`, yalnız geri alınmamış işaretler) aynı sınırı veritabanında da korur.
- Ayrı bir tekrar anahtarı yoktur; tekillik oturum ve yük anahtarıyla sağlanır. Geri alınmış işaretler bu sınıra girmez (YK-08).

**YK-08 — İşareti geri alma gerekçe ister; işaret silinmez (9 Kasım 2026).** `POST api/arac-yukleme/oturumlar/{oturumId}/yuklemeler/{isaretId}/geri-al`; gövdede `gerekce`.
- Gerekçe kırpıldıktan sonra en az 5, en çok 500 karakterdir; değilse 400.
- İşaret silinmez: geri alan, zaman ve kırpılmış gerekçe aynı satıra yazılır. Geri alınan işaret ilerlemeye ve sıradaki adım hesabına girmez.
- Yük yeniden işaretlenebilir. Yeni işaret yeni satırdır; eski satır geçmişte kalır.
- İşaret bu oturumda yoksa ya da daha önce geri alınmışsa 404; aynı işareti iki tablet aynı anda geri alırsa ikincisi 404 alır ve ilk gerekçe ezilmez. Kapalı oturumda 409 (YK-09).

**YK-09 — Tamamlama ve iptal gerekçe kurallarına bağlıdır; kapanan oturum yeniden açılmaz (9 Kasım 2026).** `POST api/arac-yukleme/oturumlar/{oturumId}/tamamla` ve `POST api/arac-yukleme/oturumlar/{oturumId}/iptal`; gövdede `gerekce`.
- **Tamamlama:** Etkin işaret sayısı oturumun toplam yük sayısından azsa (yüklenmemiş yük var) gerekçe zorunludur; yoksa 400. Bütün yükler yüklendiyse gerekçe isteğe bağlıdır. Yazılan gerekçe her durumda 5–500 karakter olmalıdır.
- **İptal** her zaman gerekçe ister (5–500 karakter).
- **Kapanış kaydı:** Durum *Tamamlandı* (2) ya da *İptal edildi* (3) olur; kapatan, zaman ve kırpılmış gerekçe yazılır. Reddedilen kapatmada oturum açık kalır.
- **Kapalı oturum:** İşaretleme, geri alma, yeniden kapatma ve barkod çözme 409 alır ("Yükleme oturumu kapalı; işaretleme ve geri alma yapılamaz."). Yeniden açma ucu yoktur. Durum ve araç sorguları kapanan oturumu okumayı sürdürür.
- **Sıralı yürütme:** İşaretleme, geri alma ve kapatma oturum satırının kilidi (`FOR UPDATE`) altında sırayla yürür. Kapanmış oturuma işaret düşmez; "zaten yüklendi", sıra dışılık ve tamamlamadaki eksik yük sayımı kilit altında hesaplanır, başka tabletin araya giren işiyle bayatlamaz.
- **Yeni oturum:** Aynı plan için yeniden oturum başlatılabilir (YK-02 şartlarıyla; son revizyonda yerleşim olmalıdır). Yeni oturum sıfırdan başlar; önceki oturumun işaretleri ona taşınmaz.

**YK-10 — Yükleme işareti planlama kaydıdır; sandık durumunu, sevki ve sayaçları değiştirmez (9 Kasım 2026).** Oturum başlatma, işaretleme, geri alma, tamamlama ve iptal yalnız `YuklemeOturumlari` ve `YuklemeOturumYukleri` tablolarına yazar.
- Sandık durumu, sevkiyat ve sefer kayıtları, hareket geçmişi ve plan revizyonu değişmez. Grid/3K miktar sayaçlarına dokunulmaz.
- "Yüklendi" işareti sandık kapatma, Grid sevki ya da son sevkiyat değildir (C ve L kuralları). Bu olayların hiçbirini üretmez ve onların yerine geçmez.
- Bu istekler dinamik onaya girmez; onay işlemi olarak tanımlı değildir.

**YK-11 — Araç yükleme ayrı izindir: `arac-yukleme` R izler, W işler (9 Kasım 2026).**
- **R:** Plan listesi, plan yükleme durumu, oturumdaki araç ve barkod çözümü. **W:** Oturum başlatma, işaretleme, geri alma, tamamlama ve iptal. Sekiz isteğin hepsi yalnız bu kodu ister.
- **Düğüm:** `yukleme-planlama` (Id 5263) altındadır: Id 5268, rota `/arac-yukleme`, `MENU.ARAC_YUKLEME`. Üst düğüm tavandır (Y-03): role `arac-yukleme` W verilmesi için `yukleme-planlama` da W olmalıdır.
- **Ayrım:** `yukleme-planlari` izni bu uçları açmaz, `arac-yukleme` de plan düzenlemeyi açmaz. İzin, saha operatörüne plan düzenleme yetkisi vermeden verilebilsin diye ayrıdır.
- Proje tipinin sandık izni ayrıca sorulmaz (yükleme planıyla aynı model; kullanıcı kararı, 5 Kasım 2026).
- Betik (33, `20261109_01_Arac_Yukleme.sql`) yalnız Admin rolüne W verir (kullanıcı kararı, 9 Kasım 2026). Saha operatörü rolüne izin rol yönetiminden verilir; verilmiş izin betikle değişmez.

Kaynak: [YuklemeSirasiKurali.cs](../../3K.Core/Models/YuklemeSirasiKurali.cs), [YuklemeOturumuKurali.cs](../../3K.Core/Models/YuklemeOturumuKurali.cs), [BarkodEtiketKurali.cs](../../3K.Core/Models/BarkodEtiketKurali.cs) (`SandikBarkoduCoz`), [YuklemeOturumuEntities.cs](../../3K.Core/Entities/YuklemeOturumuEntities.cs), [YuklemeOturumuModelleri.cs](../../3K.Core/Models/YuklemeOturumuModelleri.cs), [IYuklemeOturumuService.cs](../../3K.Core/Interfaces/IYuklemeOturumuService.cs), [YuklemePlaniService.Oturum.cs](../../3K.Infrastructure/Services/YuklemePlanlama/YuklemePlaniService.Oturum.cs), [YuklemePlaniPdfOlusturucu.cs](../../3K.Infrastructure/Services/YuklemePlanlama/YuklemePlaniPdfOlusturucu.cs) (`AracSayfasi`), [YuklemeModelBuilderExtensions.cs](../../3K.Infrastructure/Data/YuklemeModelBuilderExtensions.cs), [AracYuklemeCommands.cs](../../3K.Application/Features/YuklemePlanlamaIslemleri/Commands/AracYuklemeCommands.cs), [AracYuklemeQueries.cs](../../3K.Application/Features/YuklemePlanlamaIslemleri/Queries/AracYuklemeQueries.cs), [AracYuklemeValidators.cs](../../3K.Application/Features/YuklemePlanlamaIslemleri/Validators/AracYuklemeValidators.cs), [AracYuklemeController.cs](../../3K_API/Controllers/AracYuklemeController.cs), [20261109_01_Arac_Yukleme.sql](../../scripts/database/bekleyen/20261109_01_Arac_Yukleme.sql).

---

<a id="grid"></a>

## 7. Grid kuralları

### 7.1. Kapsam ve okuma anahtarı

Bu doküman 12.09.2026 tarihindeki **çalışma ağacında bulunan** backend, frontend ve regresyon testlerinin davranışını tarif eder.
Gelecek tasarım önerisi değildir; mevcut uygulamanın denetlenebilir bir fotoğrafıdır.

- `[KOD]`: Çalışan backend/frontend kodundan doğrudan gözlenen davranış.
- `[SÖZLEŞME]`: Testle sabitlenmiş veya kod yorumunda açıkça tanımlanmış beklenen davranış.
- `[KABUL]`: Kullanıcı tarafından mevcut haliyle kabul edilmiş iş kararı.
- `[FARK]`: Katmanlar, yorumlar veya tekil/toplu yollar arasında gözlenen farklılık; çözüm önerisi içermez.
- Backend yolları depo köküne göredir.
- `_onyuz/` öneki `C:/Users/Watarzie/Desktop/3k_onyuz/` referans frontend kökünü ifade eder.
- Saha senkronizasyonunun iç hesapları, genel yetkilendirme, çeki revizyonu ve 3K'nın kendi karşılama ayrıntıları bu belgenin ilgili bölümlerinin kapsamındadır; burada yalnız Grid davranışını değiştiren sınırlar yazılmıştır.

### 7.2. Temel kavramlar ve iki ayrı durum ekseni

**G-001 `[KOD]` — Grid durumu ayrı bir iş eksenidir.** `GridDurumuId`, ürünün Grid tarafındaki kabul/işleme sonucunu taşır; sevkiyatın durumunu tek başına ifade etmez. Kaynak: [CekiSatiri.cs:31](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:31).

**G-002 `[KOD]` — Grid durum kümesi 14 değerdir.** Bekliyor(1), Üretimde(2), Stok Hazır(3), Sevk Edildi(4), Kısmi Sevk Edildi(5), Bekletiliyor(6), İptal Edildi(7), Tam Geldi(8), Eksik Geldi(9), Gelmedi(10), Trafo Sevk(11), İptal(12), Siparişte(13), Grid Kapandı(14). Kaynak: [GridDurum.cs:6](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Enums/GridDurum.cs:6).

**G-003 `[FARK]` — Enum yorumu sayısal olarak güncel değildir.** Yorum “13 kayıt” derken enumda 14 değer vardır. Kaynak: [GridDurum.cs:3](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Enums/GridDurum.cs:3).

**G-004 `[KOD]` — Grid sevk durumu ikinci ve bağımsız eksendir.** Sevk Edildi(1), Bekliyor(2), Sevk Edilmedi(3), Yeniden Sevk Gerekli(4) değerlerini taşır. Kaynak: [GridSevkDurum.cs:3](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Enums/GridSevkDurum.cs:3).

**G-005 `[KOD]` — Aktif/son sevk partisi ile kümülatif teslim aynı şey değildir.** `GridSevkMiktari` aktif/son partinin miktarını ve teslim tamamlandıktan sonra da bu parti değerini; `GelenMiktar` bütün partilerden 3K'nın teslim aldığı kümülatif miktarı temsil eder. Kaynak: [GridUcKSevkPartisiKurali.cs:7](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:7), [CekiSatiri.cs:49](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:49).

**G-006 `[KOD]` — Aktif parti ayrıca yaşam döngüsü alanlarıyla izlenir.** `AktifGridSevkKarsilananMiktari` yalnız aktif partide karşılanan miktardır; erken sonuçlandırma bayrağında `null=legacy`, `false=takipli ve erken sonuçlandırılmamış`, `true=erken sonuçlandırılmış` anlamı vardır. `false` tek başına teslim edilebilir miktar kaldığını göstermez. Kaynak: [CekiSatiri.cs:53](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:53), [GridUcKSevkPartisiKurali.cs:148](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:148).

**G-007 `[KOD]` — “3K tarafında işlem var” merkezi ölçütü üçlüdür.** 3K durumu Bekliyor değilse veya `GelenMiktar>0` ise veya `KarsilananMiktar>0` ise gerçekleşmiş 3K işlemi vardır. Kaynak: [GridUcKSevkPartisiKurali.cs:80](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:80).

### 7.3. Grid API yüzeyi

**G-008 `[KOD]` — Okuma uçları.** `GET api/Grid/is-listesi` aksiyon işlerini; `GET api/Grid/{projeId}/urunler` proje ürünlerini, isteğe bağlı sandık kimliği/numarası filtresiyle döndürür. Kaynak: [GridController.cs:20](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/GridController.cs:20).

**G-009 `[KOD]` — Yazma uçları.** Tekil durum güncelleme/sıfırlama; toplu sevk; manuel ürün ekleme; kalite/süreç güncelleme; toplu terminal durum ve toplu sıfırlama ayrı komutlardır. Kaynak: [GridController.cs:48](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/GridController.cs:48).

### 7.4. Tekil Grid durum güncelleme

**G-010 `[KOD]` — Komut alanları.** Ürün ve proje kimliği, yeni Grid durumu, opsiyonel Grid gelen/Trafo/sevk miktarları, opsiyonel sevk durumu ve açıklama alınır. 28.11.2026–03.12.2026 arasında alınan `gridSeferiId` ve `irsaliyeyeEkOnayi` alanları Grid Nakliye Faz 5'te kaldırıldı; komut Faz 1 öncesindeki alanlarına döndü ve kaydı irsaliyesizdir (GN-20). Aynı tekil sevk uygulaması (`GridSevkIslemi`) Grid Sahası irsaliyesinin her kalemi için de çalışır (GN-41). Kaynak: [GridDurumGuncelleCommand.cs:10](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommand.cs:10).

**G-011 `[KOD]` — Sayısal doğrulama hassasiyeti.** Kimlikler pozitif olmalı; üç miktar alanı en çok 14 tam + 4 ondalık basamak kabul eder; pozitif sevk miktarı verilirse sevk durumu “Sevk Edildi” olmalıdır. Kaynak: [GridValidators.cs:7](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Validators/GridValidators.cs:7).

**G-012 `[KOD]` — Tekil komutun kabul ettiği durumlar sınırlıdır.** Tam Geldi, Eksik Geldi, Gelmedi, Trafo Sevk, İptal, Siparişte, Bekliyor ve Grid Kapandı kabul edilir; enumdaki diğer altı durum bu komutla atanamaz. Kaynak: [GridDurumGuncelleCommandHandler.cs:19](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:19).

**G-013 `[KOD]` — Satır ve bağlam kilitleri işlemden önce uygulanır.** Aktif saha tamamlaması olan kaynak normal satır ve sevk edilmiş sandıktaki satır güncellenemez. Kaynak: [GridDurumGuncelleCommandHandler.cs:59](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:59).

**G-014 `[KOD]` — Tadilatta blokajı tekil Grid güncellemesinde geneldir.** Kalite metni tam olarak “Tadilatta” ise seçilen yeni Grid durumu ne olursa olsun güncelleme durur. Kaynak: [GridDurumGuncelleCommandHandler.cs:86](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:86).

**G-015 `[KOD]` — Gerçek 3K işlemi sonrası temel kilit vardır.** Merkezi devam-sevk kararı oluşmadıkça Grid durumu değiştirilemez; kullanıcı önce 3K durumunu sıfırlamaya yönlendirilir. Kaynak: [GridDurumGuncelleCommandHandler.cs:66](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:66).

**G-016 `[KOD]` — Tekil yolda 3K kilidinin tek istisnası devam sevkidir.** Karar yeni parti üretmeli, istenen Grid durumu Tam/Eksik/Trafo olmalı ve sevk durumu “Sevk Edildi” gönderilmelidir. Kaynak: [GridDurumGuncelleCommandHandler.cs:69](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:69).

**G-017 `[KOD]` — Kullanıcı izi her başarılı tekil denemede parent satıra yazılır.** Devam sevki dahil `GridPersonelId` oturum kullanıcısı, `GridAciklama` istek açıklaması olur. Kaynak: [GridDurumGuncelleCommandHandler.cs:101](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:101).

#### 7.4.1. Duruma göre alan etkileri

| Kural | Yeni durum | Doğrudan alan etkisi |
|---|---|---|
| G-018 `[KOD]` | Tam Geldi | `GridGelenAdet=IstenenAdet`, `TrafoSevkAdet=0`. Kaynak: [GridDurumGuncelleCommandHandler.cs:118](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:118). |
| G-019 `[KOD]` | Eksik Geldi | Gelen zorunlu, `0<gelen<IstenenAdet`; Trafo sıfırlanır. Kaynak: [GridDurumGuncelleCommandHandler.cs:123](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:123). |
| G-020 `[KOD]` | Gelmedi | Grid/Trafo sıfır; sevk durumu Sevk Edilmedi; aktif sevk miktarı ve parti takibi temizlenir. Kaynak: [GridDurumGuncelleCommandHandler.cs:132](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:132). |
| G-021 `[KOD]` | Trafo Sevk | Trafo `>0` ve `<=IstenenAdet`; Grid gelen verilmezse 0; ikisinin toplamı isteneni aşamaz. Kaynak: [GridDurumGuncelleCommandHandler.cs:140](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:140). |
| G-022 `[KOD]` | İptal | Grid/Trafo sıfır; sevk durumu Sevk Edilmedi; sevk miktarı ve aktif parti takibi temizlenir. Kaynak: [GridDurumGuncelleCommandHandler.cs:152](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:152). |
| G-023 `[KOD]` | Siparişte | İptal ile aynı sayaç/sevk temizliği uygulanır. Kaynak: [GridDurumGuncelleCommandHandler.cs:160](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:160). |
| G-024 `[KOD]` | Grid Kapandı | Mevcut miktarlar korunur; ilgili sandık Grid lokasyonuna alınır. Kaynak: [GridDurumGuncelleCommandHandler.cs:168](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:168). |
| G-025 `[KOD]` | Bekliyor | Yalnız Grid durumu ile personel/açıklama değişir; switch içinde miktar veya sevk alanı temizliği yoktur. Kaynak: [GridDurumGuncelleCommandHandler.cs:108](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:108). |

**G-026 `[KOD]` — Sevk talebi yalnız belirli Grid sonuçlarıyla uyumludur.** “Sevk Edildi” seçimi, devam sevki veya Tam/Eksik ya da Grid geleni pozitif Trafo Sevk satırında mümkündür. Kaynak: [GridDurumGuncelleCommandHandler.cs:179](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:179).

**G-027 `[KOD]` — İlk sevkin üst sınırı Grid gelenidir.** Devam sevkinde merkezi kararın üst sınırı kullanılır; her iki durumda da sevk miktarı pozitif olmalıdır. Kaynak: [GridDurumGuncelleCommandHandler.cs:192](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:192).

**G-028 `[KOD]` — Yeni sevk sandık tahsis kapasitesine sığmalıdır.** Fiziksel mevcut + yeni partiden sandığa girecek ihtiyaç toplam tahsis kapasitesini aşarsa 409 döner. Fazla-geldi olabilecek, proje ihtiyacını aşan parça kapasiteye eklenmez. Kaynak: [GridUcKSevkPartisiKurali.cs:241](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:241).

**G-029 `[KOD]` — Başarılı güncelleme çapraz durumları da senkronlar.** Genel ürün durumu yeniden hesaplanır; süreç otomatik tamamlanma kuralı çalışır; kaynak saha satırıysa kaynak proje senkronu tetiklenir. Kaynak: [GridDurumGuncelleCommandHandler.cs:228](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:228).

**G-030 `[KOD]` — Trafo Sevk sandığı otomatik kapatabilir.** Devam sevki olmayan Trafo işleminden sonra aynı sandıktaki her ürün 3K tamamlanmış tiplerden birinde veya Trafo Sevk ise sandık Kapandı yapılır. Sevk edilmiş (sevk sonrası düzeltmedeki) sandık Kapandı'ya çekilmez (23.10.2026, L-15). Kaynak: [GridDurumGuncelleCommandHandler.cs:238](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:238).

### 7.5. Sevk miktarını 3K işlemi başlamadan değiştirme

**G-031 `[SÖZLEŞME]` — Bekleyen aktif sevk miktarı mutlak toplamdır.** 3K'da henüz hiçbir gerçek işlem yokken mevcut `2` sevk tekrar `3` girilirse sonuç `3` olur; `2+3=5` yapılmaz. Tekil ve toplu yollar aynı beklentidedir. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:838](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:838).

**G-032 `[SÖZLEŞME]` — Legacy bekleyen sevk de yeni takip sözleşmesine alınır.** Sayaç/bayrak alanları null olan, işlemsiz aktif parti üzerine yazıldığında yeni miktar kaydedilir; parent ve child sayaç 0, erken sonuç bayrağı false olur. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:866](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:866).

**G-033 `[SÖZLEŞME]` — Azaltma ve tekrar kaydetme idempotent mutlak davranır.** `3→2→2` çağrıları sonunda aktif sevk 2 kalır; her çağrıda miktar eklenmez. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:893](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:893).

**G-034 `[SÖZLEŞME]` — Ondalıklı miktar korunur.** Dört basamağa kadar ondalıklı yeni mutlak sevk miktarı tekil ve toplu yolda kaybolmadan taşınır. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:956](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:956), [GridUcKParcaliSevkPartisiRegresyonTests.cs:1559](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:1559).

**G-035 `[SÖZLEŞME]` — Çoklu sandıkta overwrite child takibini yeniden başlatır.** Yeni mutlak toplam parent aktif miktarı olur; sandık bazlı aktif sayaçlar sıfırlanır ve sonraki 3K teslimi yeni toplamı tahsis sınırları içinde dağıtır. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:981](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:981), [GridUcKSevkPartisiKurali.cs:397](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:397).

**G-036 `[SÖZLEŞME]` — Gerçek teslim başladıktan sonra overwrite kapanır.** 3K durumu/sayaçları gerçek işlem gösterdiğinde aktif sevk miktarı doğrudan ezilemez; yalnız geçerli devam-sevk kararı yeni parti açabilir. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:929](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:929), [GridDurumGuncelleCommandHandler.cs:69](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:69).

### 7.6. Aktif parti ve devam sevki

**G-037 `[KOD]` — Legacy belirsiz kayıt otomatik tahmin edilmez.** Aktif sevk varken sayaç/bayrak nullable eşleşmiyorsa; Eksik 3K durumu sayaçsızsa; veya kümülatif geçmiş aktif partiyle tek anlamlı değilse kayıt belirsizdir ve devam kararı üretmez. Kaynak: [GridUcKSevkPartisiKurali.cs:114](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:114).

**G-038 `[KOD]` — Erken kapatılmamış parti ile teslim edilebilir parti ayrı kararlardır.** Pozitif aktif miktar gerekir; erken sonuçlandırılmış parti kapalıdır. Sevk Edildi veya güvenli açık Yeniden Sevk parti erken kapatılmamış sayılabilir; fiili teslim edilebilirlik ayrıca legacy belirsizliği olmamasını ve aktif partide kalan `>0` olmasını ister. Kaynak: [GridUcKSevkPartisiKurali.cs:160](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:160).

**G-039 `[KOD]` — Yeniden sevk borcu birinci öncelikli devam türüdür.** Borç ve kalan pozitifse, önceki parti yok/erken sonuçlu/tamam/yorumlanabilir legacy Gelmedi ise üst sınır `min(YenidenSevkGerekliAdet,KalanMiktar)` olur. Kaynak: [GridUcKSevkPartisiKurali.cs:21](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:21).

**G-040 `[KOD]` — Proje transfer telafisi ikinci devam türüdür.** Sevk Edildi durumunda pozitif aktif parti tamamlandıysa, `ProjeGonderilen>0` ve kalan varsa üst sınır `min(ProjeGonderilen,KalanMiktar)` olur. Kaynak: [GridUcKSevkPartisiKurali.cs:37](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:37).

**G-041 `[KOD]` — Eksik Grid tamamlama üçüncü devam türüdür.** Grid Eksik Geldi, sevk Sevk Edildi, önceki aktif parti tamam ve kalan pozitifse yeni partinin üst sınırı kalan miktardır. Kaynak: [GridUcKSevkPartisiKurali.cs:48](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:48).

**G-042 `[KOD]` — Tam Geldi parçalı devam dördüncü türdür.** Önceki aktif parti tamamlandıktan sonra üst sınır `min(KalanMiktar, max(GridGelenAdet-GelenMiktar,0))` olarak hesaplanır. Kaynak: [GridUcKSevkPartisiKurali.cs:63](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:63).

**G-043 `[SÖZLEŞME]` — Borç hiçbir zaman mevcut kalanı aşan yeni parti üretmez.** Ondalıklı kalan da korunur; kalan 0 ise borç pozitif görünse bile devam partisi yoktur. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:1118](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:1118).

**G-044 `[KOD]` — Yeni parti takibi atomik başlar.** Aktif miktar yeni mutlak değere, parent sayaç 0'a, erken sonuç bayrağı false'a; mevcut child aktif sayaçları 0'a çekilir. Kaynak: [GridUcKSevkPartisiKurali.cs:397](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:397).

**G-045 `[KOD]` — Gerçek devam partisi 3K kararını yeniden açar.** 3K durum/tip Bekliyor, teslim tarihi null olur; Eksik Grid tamamlama Grid'i Tam Geldi'ye yükseltir; yeniden-sevk borcu sevk kadar azalır. Kaynak: [GridUcKSevkPartisiKurali.cs:423](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:423).

**G-046 `[KABUL]` — Grid Tam Geldi satırda kalan bulunması tek başına alternatif kaynak kapısını açmaz.** Örneğin istenen 5, tamamlanmış Grid aktif partisi 2 ve kalan 3 ise stok/proje/tedarikçi yolu sırf kalan var diye açılmaz; başka açık istisna yoksa kalan Grid'in parçalı devam sevkiyle ilerler. Bu dokümanda değişiklik önerilmemektedir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:145](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:145), [GridUcKSevkPartisiKurali.cs:63](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:63).

### 7.7. Toplu Grid sevki

**G-047 `[KOD]` — Toplu sevk miktarı satır tipine göre seçilir.** Normal ilk akışta istenen toplam; Trafo satırında yalnız Grid gelen; devam akışında merkezi kararın üst sınırı sevk edilir. 28.11.2026–03.12.2026 arasında alınan `gridSeferiId` ve `irsaliyeyeEkOnayi` alanları Grid Nakliye Faz 5'te kaldırıldı; sevk edilen satırların kaydı irsaliyesizdir ve Grid Sahası'ndan bir irsaliyeye eklenebilir (GN-20, GN-34). Sevk miktarı ve atlama kuralları değişmedi. Kaynak: [GridTopluSevkCommandHandler.cs:101](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs:101).

**G-048 `[KOD]` — Normal toplu sevk satırı Tam Geldi'ye taşır.** Devam olmayan ve Trafo olmayan satırda Grid Tam Geldi, Grid gelen istenen, Trafo 0 yapılır; sonra aktif parti başlatılır. Kaynak: [GridTopluSevkCommandHandler.cs:111](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs:111).

**G-049 `[KOD]` — Toplu sevkin bütün seçimi durduran kilitleri vardır.** Seçimde tek bir sevk edilmiş sandık, sahaya aktarılmış kaynak satır veya Tadilatta ürün varsa hiçbir satır sevk edilmez. Kaynak: [GridTopluSevkCommandHandler.cs:62](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs:62).

**G-050 `[KOD]` — Toplu sevkte bazı engeller satır bazlı atlanır.** Devam kararı olmayan gerçek 3K işlemi ve yetersiz sandık tahsis kapasitesi ilgili satırı atlar; diğer uygun satırlar kaydedilebilir. Kaynak: [GridTopluSevkCommandHandler.cs:101](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs:101).

**G-051 `[KOD]` — Hiç başarı yoksa hata türü nedene bağlıdır.** Kapasite engeli varsa 409 ve örnek detaylar; aksi halde sevke uygun satır bulunamadığına ilişkin 400 döner. Kaynak: [GridTopluSevkCommandHandler.cs:173](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs:173).

**G-052 `[FARK]` — Kısmi başarı ayrıntısı API başarı sonucunda taşınmaz.** Atlanan satırlar hareket açıklamasına yazılır; frontend yalnız genel “başarıyla sevk edildi” bildirimi gösterir. Kaynak: [GridTopluSevkCommandHandler.cs:185](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs:185), [grid-urunler.component.ts:942](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:942).

### 7.8. Toplu terminal durum güncelleme

**G-053 `[KOD]` — Yalnız üç hedef desteklenir.** Toplu komut Tam Geldi, Grid Kapandı veya İptal dışında durum kabul etmez. Kaynak: [GridTopluDurumGuncelleCommandHandler.cs:34](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:34).

**G-054 `[KOD]` — Sevk/saha kilidi tüm toplu terminal işlemi durdurur.** Seçimde bir kilitli sandık ya da sahaya aktarılmış kaynak satır olması yeterlidir. Kaynak: [GridTopluDurumGuncelleCommandHandler.cs:75](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:75).

**G-055 `[KOD]` — 3K blokajı toplu terminalde yalnız Tam Geldi'ye uygulanır.** 3K işlemi olan Tam Geldi satırları atlanır; toplu İptal ve Grid Kapandı bu kontrolden bilinçli olarak muaftır. Kaynak: [GridTopluDurumGuncelleCommandHandler.cs:96](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:96).

**G-056 `[SÖZLEŞME]` — Toplu İptal geçmiş fiziksel kaynakları silmez.** Grid/Trafo ve aktif sevk takibi temizlenir; mevcut 3K gelen, stok/proje/tedarikçi gibi karşılanmış kaynak miktarları korunur. Kaynak: [GridTopluDurumGuncelleCommandHandler.cs:116](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:116), [GridUcKParcaliSevkPartisiRegresyonTests.cs:1014](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:1014).

**G-057 `[SÖZLEŞME]` — Toplu Grid Kapandı aktif sevk geçmişini korur.** Miktarlar ve aktif sayaçlar değişmez; sandık Grid lokasyonuna alınır; terminal kalan görünümü 0 olur. Kaynak: [GridTopluDurumGuncelleCommandHandler.cs:128](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:128), [GridUcKParcaliSevkPartisiRegresyonTests.cs:1055](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:1055).

**G-058 `[FARK]` — Tekil ve toplu terminal 3K davranışı eşit değildir.** Tekil İptal/Grid Kapandı gerçek 3K işlemi sonrası G-015 nedeniyle engellenir; toplu karşılıkları G-055 muafiyetini kullanır. Kaynak: [GridDurumGuncelleCommandHandler.cs:69](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:69), [GridTopluDurumGuncelleCommandHandler.cs:96](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:96).

**G-059 `[FARK]` — Tekil ve toplu Tam Geldi alan etkisi eşit değildir.** Tekil Tam Geldi Trafo'yu 0 yapar; toplu Tam Geldi yalnız Grid geleni istenene çeker ve mevcut Trafo miktarını açıkça sıfırlamaz. Kaynak: [GridDurumGuncelleCommandHandler.cs:118](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:118), [GridTopluDurumGuncelleCommandHandler.cs:109](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:109).

**G-060 `[FARK]` — Tadilatta kontrolü toplu terminal handlerında yoktur.** Tekil Grid güncelleme ve toplu sevk Tadilatta satırı engellerken toplu Tam/Grid Kapandı/İptal handlerı aynı kontrolü yapmaz. Kaynak: [GridDurumGuncelleCommandHandler.cs:86](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:86), [GridTopluSevkCommandHandler.cs:77](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs:77), [GridTopluDurumGuncelleCommandHandler.cs:75](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:75).

**G-061 `[FARK]` — Toplu terminal kısmi başarıyı genel başarı olarak döndürür.** En az bir satır güncellendiyse Tam Geldi nedeniyle atlanan satırlar olsa bile sonuç başarıdır ve atlama listesi istemciye verilmez. Kaynak: [GridTopluDurumGuncelleCommandHandler.cs:91](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:91).

### 7.9. Grid durumunu sıfırlama

**G-062 `[KOD]` — Tekil sıfırlama güçlü geri almadır.** Grid durumu fiilen Gelmedi; Grid/Trafo 0; sevk Sevk Edilmedi; sevk miktarı, aktif takip, yeniden-sevk borcu, tarih, personel, Grid açıklaması, kalite ve süreç null/0 yapılır. Kaynak: [GridDurumSifirlaCommandHandler.cs:82](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumSifirlaCommandHandler.cs:82).

**G-063 `[KOD]` — Sıfırlama gerçek 3K işlemini ezmez.** Tekilde işlem reddedilir; topluda o satır atlanır. Her iki yol da sevk edilmiş sandık ve saha aktarım kilitlerine uyar. Kaynak: [GridDurumSifirlaCommandHandler.cs:53](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumSifirlaCommandHandler.cs:53), [GridTopluSifirlaCommandHandler.cs:60](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSifirlaCommandHandler.cs:60).

**G-064 `[KOD]` — Geri alma sandığı yeniden açabilir.** Alanlar temizlendikten sonra ilgili kapanmış sandıkların durumu ortak senkronizasyon yardımcısıyla yeniden değerlendirilir. Kaynak: [GridDurumSifirlaCommandHandler.cs:100](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumSifirlaCommandHandler.cs:100), [GridTopluSifirlaCommandHandler.cs:148](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSifirlaCommandHandler.cs:148).

**G-065 `[KOD]` — Toplu sıfırlama satır bazlı 3K atlaması yapar.** Zaten sıfır kabul edilen satırlar sessiz, 3K işlemli satırlar hata listesine alınarak atlanır; en az bir başarı varsa genel sonuç başarıdır. Kaynak: [GridTopluSifirlaCommandHandler.cs:81](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSifirlaCommandHandler.cs:81).

**G-066 `[FARK]` — Sıfırlama etiketi ile kaydedilen değer farklıdır.** Kod satırı `GridDurumuId=Gelmedi` yapar; hareket metni ve “YeniDeğer” bunu “Bekliyor (Sıfırlandı)” diye kaydeder. Kaynak: [GridDurumSifirlaCommandHandler.cs:82](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumSifirlaCommandHandler.cs:82).

**G-067 `[FARK]` — “Zaten sıfır” kontrolü bütün temizlenen alanları kapsamaz.** Kontrol Grid sevk miktarı, aktif takip, tarih, personel ve açıklamayı sınamaz; diğer temel alanlar sıfırsa komut bu kalıntıları temizlemeden “zaten sıfır” diyebilir. Kaynak: [GridDurumSifirlaCommandHandler.cs:63](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumSifirlaCommandHandler.cs:63), [GridTopluSifirlaCommandHandler.cs:90](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSifirlaCommandHandler.cs:90).

**G-068 `[FARK]` — Frontend geri-al görünürlüğü backend kontrolünden daha dardır.** UI yalnız Grid metni Bekliyor/Gelmedi dışında veya kalite/süreç doluysa reset durumu görür; sevk miktarı/durumu/borç gibi alanları hesaba katmaz. Kaynak: [grid-urunler.component.ts:871](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:871).

### 7.10. Manuel Grid ürünü

**G-069 `[KOD]` — Manuel ürün son yüklenen çekiye eklenir.** Projenin `YuklemeTarihi` en yeni çekisi seçilir; çeki yoksa 404, sandık numarası boşsa 400 döner. Kaynak: [GridManuelUrunEkleCommandHandler.cs:22](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridManuelUrunEkleCommandHandler.cs:22).

**G-070 `[KOD]` — Sandık bulunamazsa oluşturulur.** Yeni sandık TipId=1, Hazırlanıyor ve Belirsiz lokasyonla açılır; mevcut sevk edilmiş sandığa ürün eklenemez. 23.10.2026'dan beri sevk sonrası düzeltmeye açık sevkli sandık da 409 alır; unutulan ürün Sandık Yönetimi'nden eklenir (L-15). Kaynak: [GridManuelUrunEkleCommandHandler.cs:38](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridManuelUrunEkleCommandHandler.cs:38).

**G-071 `[KOD]` — Manuel satır başlangıç durumu hazır kabul edilir.** Sıra 9999, manuel bayrağı true, Grid Tam Geldi/Grid gelen istenen, sevk Sevk Edilmedi, 3K Bekliyor ve süreç Tamamlandı kaydedilir. Kaynak: [GridManuelUrunEkleCommandHandler.cs:58](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridManuelUrunEkleCommandHandler.cs:58).

**G-072 `[KOD]` — Manuel satırın sandık içeriği tam konulmuş oluşturulur.** Tahsis ve konulan istenen miktara, eksik 0'a eşitlenir. Kaynak: [GridManuelUrunEkleCommandHandler.cs:79](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridManuelUrunEkleCommandHandler.cs:79).

**G-073 `[FARK]` — Miktar doğrulaması katmanlar arasında farklıdır.** Frontend açıklama/sandık ve `miktar>0` ister, boş barkodu “MANUEL” gönderir; backend handlerında yalnız sandık numarası doğrudan doğrulanır ve bu komut için FluentValidator görünmez. Kaynak: [grid-urunler.component.ts:989](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:989), [GridManuelUrunEkleCommandHandler.cs:22](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridManuelUrunEkleCommandHandler.cs:22).

### 7.11. Kalite ve süreç komutları

**G-074 `[KOD]` — Kalite değeri lookup üzerinden doğrulanır.** Seçim boşsa/geçersizse durur; satırlar hem kimlik hem proje ile filtrelenir; saha aktarımı veya sevk edilmiş sandık bütün seçimi engeller. Grid ürün tablosunda kalite ayrıca satırın Kalite hücresinden seçilir (17.11.2026): atanmamışsa "Seç" düğmesi, atanmışsa rozetin açılır menüsü aynı `PUT api/grid/kalite-durum` ucunu tek çeki satırıyla çağırır; hücre yalnız `kalite-modulu` W olan ve seçilebilir satırda (saha manuel içeriği, sahaya aktarılmış veya sevk edilmiş sandıkta değil) açılır. Kalite raporlara eklenmez. Kaynak: [KaliteDurumGuncelleCommandHandler.cs:31](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/KaliteDurumGuncelleCommandHandler.cs:31).

**G-075 `[KOD]` — Süreç değeri hem validator hem lookup ile doğrulanır.** Proje ve her satır kimliği pozitif, liste dolu ve enum değeri geçerli olmalı; handler ayrıca lookup metnini kontrol eder. Kaynak: [GridValidators.cs:43](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Validators/GridValidators.cs:43), [SurecDurumGuncelleCommandHandler.cs:31](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/SurecDurumGuncelleCommandHandler.cs:31).

**G-076 `[KOD]` — Tamamlandı süreç durumu nihaidir.** Seçimde bir tamamlanmış satır varsa süreç toplu güncellemesi 409 ile bütünü durdurur. Grid ürün tablosunda süreç ayrıca satırın Süreç hücresinden seçilir (17.11.2026): atanmamışsa "Seç" düğmesi, atanmışsa rozetin açılır menüsü aynı `PUT api/grid/surec-durum` ucunu tek çeki satırıyla çağırır. Hücre yalnız toplu atamanın satır koşullarında açılır (`surec-modulu` W, satır seçilebilir — saha manuel içeriği, sahaya aktarılmış veya sevk edilmiş sandıkta değil — ve süreç tamamlanmamış); kilitli satır bugünkü rozetle kalır. Satırdan Tamamlandı seçimi kilit uyarısıyla onay ister. Kaynak: [SurecDurumGuncelleCommandHandler.cs:49](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/SurecDurumGuncelleCommandHandler.cs:49), [GridSurecDurumHelper.cs:8](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridSurecDurumHelper.cs:8).

**G-077 `[KOD]` — Süreç otomatik tamamlanabilir.** Persist edilmiş süreç henüz Tamamlandı değilse, Grid durumu İptal dışında ve Grid eksik `<=0` olduğunda Tamamlandı atanır; helper tamamlanmış süreci geri açmaz. Kaynak: [GridSurecDurumHelper.cs:13](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridSurecDurumHelper.cs:13).

**G-078 `[KOD]` — UI aynı otomatik sonucu hesaplanmış olarak da gösterir.** İptal olmayan ve Grid eksiği 0 satır, persisted süreç metni boş olsa bile “Tamamlandı” görünür ve kilitli kabul edilir. Kaynak: [grid-urunler.component.ts:1365](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1365).

### 7.12. Ürün listesi, sandık dağılımı ve miktar görünümü

**G-079 `[KOD]` — Ürün listesi proje bazında tüm satırları çeker.** Proje yoksa 404; satırlar sıra numarasına göre gelir; bu uç DTO listesi döndürür ve backend sayfalama parametresi yoktur. Projede hiç çeki satırı yoksa (Saha/Yedek projesinde manuel sandık içeriği de yoksa) bu uç 404 "Bu projeye ait ürün bulunamadı." verir. Satır ve miktar hesabı `GridUrunListesiOkuyucu` içindedir ve 3K projeden karşılama kaynak listesiyle (U-253) ortaktır; G-080–G-088 bu okuyucuyu tarif eder. Kaynak: [GetGridUrunlerQueryHandler.cs:25](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GetGridUrunlerQueryHandler.cs:25), [GridUrunListesiOkuyucu.cs:50](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:50), [GridController.cs:33](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/GridController.cs:33).

**G-080 `[KOD]` — Bir parent satır çoklu sandıkta çoklu görünür.** Her `SandikIcerik` için ayrı DTO üretilir; tahsis yoksa fiili/çekideki sandık numarasıyla tek fallback görünüm oluşturulur. Kaynak: [GridUrunListesiOkuyucu.cs:118](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:118).

**G-081 `[KOD]` — Ana ve sandık miktarı ayrıdır.** Tek tahsiste ana güncel istenen; çoklu tahsiste ilgili sandık payı birincil miktardır. `AnaIstenenAdet` daima güncel parent toplamını, `SandikMiktari` fiziksel tahsisi taşır. Kaynak: [GridUrunListesiOkuyucu.cs:206](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:206), [GridUrunDto.cs:21](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/DTOs/GridUrunDto.cs:21).

**G-082 `[KOD]` — Orijinal miktar yalnız geçmiş göstergesidir.** `OrijinalIstenenAdet` null değilse ilk gerçek miktar değişikliği görünür; hesaplamalara katılmaz. Kaynak: [CekiSatiri.cs:13](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:13), [GridUrunDto.cs:29](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/DTOs/GridUrunDto.cs:29).

**G-083 `[KOD]` — UI miktar hiyerarşisi.** Birincil satırda güncel/dağıtılmış miktar; çoklu tahsiste farklıysa “Ana toplam”; geçmiş varsa “Çekide/Çeki toplamında … · Miktar güncellendi” gösterilir. Kaynak: [grid-urunler.component.html:218](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.html:218), [grid-urunler.component.ts:1374](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1374).

**G-084 `[KOD]` — Grid ve 3K satır sayaçları sandıklara bölünmez.** Grid gelen, Trafo, aktif sevk partisi (`GridSevkMiktari`), yeniden-sevk borcu, Grid eksik, başka projeye verilen, hatalı ve geri gönderilen değerleri çeki satırında tutulur ve sandığa ait bir kaynağı yoktur; çok sandıklı üründe her sandık DTO'su bu değerleri **satır toplamı** olarak taşır (UI "satır" işaretiyle gösterir). Önceki oranlı paylaştırma adet biriminde kesir üretiyordu (2 tahsis × 1 adette 1 iade → 0,5 + 0,5) ve iadenin yapılmadığı sandığı da etkilenmiş gösteriyordu (PA559-01 vakası). Sandık bazlı değerler ayrı alanlardır: tahsis (`SandikMiktari`), konulan/gelen, stok/proje/tedarikçi karşılamaları ve sandık kalanı. Trafo payı yalnız sandık kalanının iç hesabına girer. Grid komutları da satır bazlıdır; Grid paneli Tam Geldi, sevk üst sınırı ve doğrulamaları satır toplamıyla (`AnaIstenenAdet`) yapar. Kaynak: [GridUrunListesiOkuyucu.cs:145](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:145), [GridUcKCokSandikGeriGonderimRegresyonTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKCokSandikGeriGonderimRegresyonTests.cs).

**G-085 `[KOD]` — Grid eksik formülü.** Normalde `max(Istenen-GridGelen-Trafo,0)`; İptal ve Grid Kapandı için 0'dır. Entity getter aynı terminal kuralı uygular fakat normal sonucu `max(0)` ile sınırlamaz. Kaynak: [GridUrunListesiOkuyucu.cs:150](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:150), [CekiSatiri.cs:160](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:160).

**G-086 `[KOD]` — Kalanın Grid görünümündeki terminal davranışı.** İptal/Grid Kapandı kalan 0; diğerlerinde 3K gelen ve alternatif kaynaklar düşülür, proje gönderilen eklenir, Trafo düşülür; hatalı ürün tamam görünse bile en az 1 kalır. Kaynak: [CekiSatiri.cs:201](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:201).

**G-087 `[KOD]` — Tablodaki “Grid Sevk” ham aktif parti değildir.** Çok sandıklı üründe aktif parti satır bazlı olduğundan formüldeki gelen de satır toplamıdır (`ToplamUcKGelenMiktar`). Aktif miktar yoksa 0; 3K Bekliyor + sevk Sevk Edildi iken `kümülatif gelen + aktif sevk`, diğer durumda `max(kümülatif gelen,aktif sevk)` gösterilir. Kaynak: [grid-urunler.component.ts:1136](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1136), [grid-urunler.component.html:263](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.html:263).

**G-088 `[KOD]` — Saha/Yedek bağımsız sandık içeriği sentetik tamamlanmış satırdır.** Bağlı çeki satırı olmayan içerik negatif sentetik kimlikle; Grid/3K Tam Geldi, Sevk Edildi ve kalan 0 görünür; normal Grid mutasyonuna açılmaz; 3K projeden karşılama kaynak listesinde seçenek olarak da dönmez (U-254). Kaynak: [GridUrunListesiOkuyucu.cs:275](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:275), [grid-urunler.component.ts:1033](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1033).

### 7.13. Grid iş listesi

**G-089 `[KOD]` — İş listesi iki sınıf üretir.** Merkezi devam kararı olan satır `yeniden`, “Yeniden sevk gerekli”, öncelik 1 olur; aksi halde Grid Eksik Geldi + Grid eksiği ve kalan pozitifse `eksik`, öncelik 2 olur. Kaynak: [GridIsListesiSiniflandirma.cs:21](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridIsListesiSiniflandirma.cs:21).

**G-090 `[KOD]` — Teslimatı süren parti iş listesinden geçici düşer.** Yeni devam partisi yokken aktif parti teslim edilebilir ve gerçek 3K işlemi varsa Grid işi üretilmez. 3K hiç başlamadıysa Eksik Grid satırı listede kalabilir ve mevcut sevk toplamı değiştirilebilir. Kaynak: [GridIsListesiSiniflandirma.cs:16](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridIsListesiSiniflandirma.cs:16).

**G-091 `[KOD]` — Sevk edilmiş proje/sandık varsayılan olarak elenir.** Yalnız açık sevkiyat düzeltme penceresiyle eşleşen satır yeniden aday olabilir. Kaynak: [GetGridIsListesiQueryHandler.cs:35](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GetGridIsListesiQueryHandler.cs:35).

**G-092 `[KOD]` — Özet sayaçları filtre öncesidir.** Toplam, Eksik, Yeniden ve Bugün sayaçları sınıflanmış bütün adaylardan hesaplanır; ardından Bugün ve iş tipi filtresi uygulanır. Kaynak: [GetGridIsListesiQueryHandler.cs:101](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GetGridIsListesiQueryHandler.cs:101).

**G-093 `[KOD]` — Sayfalama satır değil proje bazlıdır.** Projeler son işlem tarihi, öncelik ve proje numarasına göre sıralanır; sayfadaki projelerin bütün iş satırları birlikte döner. Sayfa en az 1, boyut 1–100 aralığına sıkıştırılır. Kaynak: [GetGridIsListesiQueryHandler.cs:31](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GetGridIsListesiQueryHandler.cs:31).

**G-094 `[FARK]` — Backend sayfalama SQL seviyesinde değildir.** Önce bütün aday satırlar materialize edilip sınıflanır, sonra proje gruplarına `Skip/Take` uygulanır. Kaynak: [GetGridIsListesiQueryHandler.cs:35](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GetGridIsListesiQueryHandler.cs:35).

**G-095 `[FARK]` — İş listesi araması yalnız açık sayfada istemci tarafındadır.** Frontend arama metnini API'ye göndermez; dönen sayfanın proje/müşteri/sandık/barkod/ürün alanlarını filtreler. Kaynak: [grid-is-listesi.component.ts:59](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-is-listesi/grid-is-listesi.component.ts:59).

**G-096 `[KOD]` — Frontend sayfa boyutu proje adedidir.** Varsayılan 25; seçenekler 15/25/50/100'dür. Önceki/sonraki her tıklama API'yi yeniden çağırır. Kaynak: [grid-is-listesi.component.ts:42](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-is-listesi/grid-is-listesi.component.ts:42), [grid-is-listesi.component.html:213](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-is-listesi/grid-is-listesi.component.html:213).

**G-097 `[KOD]` — Aksiyon miktarı iş tipine göre gösterilir.** Yeniden işte yeniden-sevk borcu; eksik işte Grid eksiği; bunlar yoksa kalan miktar kullanılır. Kaynak: [grid-is-listesi.component.ts:217](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-is-listesi/grid-is-listesi.component.ts:217).

**G-098 `[KOD]` — İşten doğru modül rotasına gidilir.** Normal proje `/grid`, Saha `/saha-yonetimi/grid`, Yedek `/yedek-yonetimi/grid` rotasına ve odak çeki satırı parametresine yönlenir. Kaynak: [grid-is-listesi.component.ts:203](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-is-listesi/grid-is-listesi.component.ts:203).

### 7.14. Doğrulama ve tekil/toplu sınır farkları

**G-099 `[FARK]` — Bazı toplu Grid handlerları proje üyeliğini sorguda doğrulamaz.** Toplu sevk, toplu terminal ve toplu sıfırlama satırları yalnız gönderilen kimliklerle yükler; `request.ProjeId` ayrıca satırın proje kimliğiyle eşleştirilmez. Kalite/süreç handlerları ise iki alanı birlikte filtreler. Kaynak: [GridTopluSevkCommandHandler.cs:49](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs:49), [GridTopluDurumGuncelleCommandHandler.cs:58](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluDurumGuncelleCommandHandler.cs:58), [GridTopluSifirlaCommandHandler.cs:48](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSifirlaCommandHandler.cs:48), [KaliteDurumGuncelleCommandHandler.cs:41](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/KaliteDurumGuncelleCommandHandler.cs:41).

**G-100 `[FARK]` — Tekil Grid handlerı da komuttaki proje ile satırın projesini doğrudan karşılaştırmaz.** Satır kimlikle yüklenir; `ProjeId` lokasyon değişimi ve hareket kaydı gibi yan işlemlerde kullanılır. Kaynak: [GridDurumGuncelleCommandHandler.cs:53](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:53).

**G-101 `[FARK]` — Sevk durumu için backend enum doğrulaması görünmez.** Pozitif sevk miktarında yalnız “Sevk Edildi” eşleşmesi zorlanır; frontend seçimleri dört enum değeriyle sınırlar, ancak handler genel olarak gelen başka bir sayıyı atamadan önce `Enum.IsDefined` kontrolü yapmaz. Kaynak: [GridValidators.cs:22](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Validators/GridValidators.cs:22), [GridDurumGuncelleCommandHandler.cs:179](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:179), [grid-urunler.component.ts:44](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:44).

**G-102 `[FARK]` — Frontend Grid durum seçenekleri backend kabul kümesinden dardır.** UI yalnız Tam, Eksik, Gelmedi, Trafo, İptal ve Grid Kapandı sunar; backend ayrıca Siparişte ve Bekliyor kabul eder. Kaynak: [grid-urunler.component.ts:35](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:35), [GridDurumGuncelleCommandHandler.cs:19](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs:19).

**G-103 `[FARK]` — UI ve backend 3K işlemi algısı birebir aynı değildir.** UI fallback kilidi 3K durumu ve `GelenMiktar` üzerinden kurar; backend merkezi ölçütü bunlara ek olarak `KarsilananMiktar>0` kabul eder. Backend kararı son otoritedir. Kaynak: [grid-urunler.component.ts:1062](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1062), [GridUcKSevkPartisiKurali.cs:80](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:80).

**G-104 `[FARK]` — Checkbox seçilebilirliği bütün operasyon kilitlerini önceden uygulamaz.** UI seçim kutusunu saha manuel/sahaya aktarılmış/sevk edilmiş sandık için kapatır; Tadilatta ve 3K işlemli satırlar seçilebilir kalabilir, nihai sonucu ilgili backend toplu handlerı belirler. Kaynak: [grid-urunler.component.ts:1033](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1033), [GridTopluSevkCommandHandler.cs:77](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs:77).

### 7.15. Kısa tekil/toplu davranış matrisi

| İşlem | Sevk edilmiş sandık | Aktif saha kaynak satırı | Tadilatta | Gerçek 3K işlemi | Kısmi başarı |
|---|---:|---:|---:|---:|---:|
| Tekil Grid güncelle | Engeller | Engeller | Engeller | Yalnız geçerli devam sevki geçer | Yok |
| Toplu sevk | Seçimin tümünü engeller | Seçimin tümünü engeller | Seçimin tümünü engeller | Devam değilse satırı atlar | Var |
| Toplu Tam Geldi | Seçimin tümünü engeller | Seçimin tümünü engeller | Handler kontrol etmez | Satırı atlar | Var |
| Toplu İptal/Grid Kapandı | Seçimin tümünü engeller | Seçimin tümünü engeller | Handler kontrol etmez | Muaf | Normalde tüm seçili uygun satırlar |
| Tekil sıfırlama | Engeller | Engeller | Özel blok yok | Engeller | Yok |
| Toplu sıfırlama | Seçimin tümünü engeller | Seçimin tümünü engeller | Özel blok yok | Satırı atlar | Var |

Matristeki davranışların kaynakları G-013–G-016, G-049–G-061 ve G-063–G-065'te verilmiştir. Grid seferi seçimi (28.11.2026, bölüm 7.20) bu matrisi değiştirmez: tekil ve toplu sevk aynı engellere ve kısmi başarı kuralına uyar.

### 7.16. Talep Formu çıktı akışı

**G-105 `[KOD]` — Talep Formu yalnız seçili ve süreç açısından açık satırlardan başlar.** Buton süreç yazma alanında gösterilir; seçim yoksa veya seçilenlerden biri Tamamlandı süreçteyse kapalıdır. Açılış ayrıca sevk edilmiş sandık kilidini ve tamamlanmış süreç seçimini denetler. Kaynak: [grid-urunler.component.html:78](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.html:78), [grid-urunler.component.ts:1497](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1497).

**G-106 `[KOD]` — PDF kalemleri o anki Grid görünümünden hazırlanır.** Her seçili görünümün çeki satırı kimliği, barkodu, açıklaması, `istenenAdet` değeri ve birimi forma alınır; kullanıcı çıktı miktarını değiştirebilir veya kalemi listeden çıkarabilir. Her kalemin birimin yanında bir Süreç seçimi vardır (17.11.2026; Ambar, İmalat, Tedarik, Tedarik 3K Teslim, Siparişte — Tamamlandı yok); PDF'te İstenen Miktar'ın yanında SÜREÇ sütunu olarak yazılır. Aynı çeki satırının bölünmüş kalemleri aynı süreci alır. Kaynak: [grid-urunler.component.ts:1502](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1502), [grid-urunler.component.html:922](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.html:922).

**G-107 `[KOD]` — Talep kaynağı üç sabit seçenektir.** Varsayılan 1=Ambar; 2 UI'da Üretim ve süreç enumunda İmalat; 3 UI'da Tedarikçi ve süreç enumunda Tedarik anlamına gelir. Kaynak seçimi bütün kalemlerin sürecini kaynağın karşılığına çeker; kalemler sonra tek tek değiştirilebilir. Bütün kalemler kaynağın sürecindeyse PDF'teki "Talep Kaynağı" kaynak adıdır, değilse "Satır bazında (Süreç sütunu)" yazılır. Kaynak: [grid-urunler.component.ts:1514](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1514), [grid-urunler.component.html:913](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.html:913), [SurecDurum.cs:3](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Enums/SurecDurum.cs:3).

**G-108 `[KOD]` — Talep PDF'si tamamen istemcide üretilip indirilir.** A4 PDF proje, kaynak, tarih/saat ve düzenlenmiş kalemleri içerir; bu aşamada ayrı bir backend “talep kaydı oluştur” komutu çağrılmaz. Kaynak: [grid-urunler.component.ts:1536](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1536).

**G-109 `[FARK]` — PDF indirme ile süreç güncellemesi atomik değildir.** Dosya önce indirilir, sonra benzersiz çeki satırı kimlikleriyle süreç durumu asenkron güncellenir; kalemler sürece göre gruplanır ve her süreç için bir istek sırayla gider. Backend güncellemesi başarısız olsa bile indirilmiş PDF geri alınmaz; bir grup reddedilirse diğer grupların uygulanmış hâli liste yenilenerek gösterilir. Kaynak: [grid-urunler.component.ts:1677](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-urunler/grid-urunler.component.ts:1677).

**G-110 `[KOD]` — Toplu talep formu Excel'i sunucuda üretilir (G4).** Proje listesinde seçilen en fazla 25 projenin (seçim kapsamındaki proje tipi) `GridEksikMiktar > 0` **ve** `KalanMiktar > 0` olan çeki satırları tek sayfada listelenir: 3K'nın stoktan, tedarikçiden ya da başka projeden tamamen karşıladığı (kalanı 0 olan) satır Grid'de eksik görünse de forma girmez. Aktif saha aktarımına bağlanmış normal kaynak satır da girmez (S-01): işi saha projesinde sürdüğü için ihtiyaç yalnız saha projesinin formunda, saha satırı olarak çıkar; aktarımı geri alınmış ya da iptal edilmiş satır normal projenin formuna döner. İstenen miktar 3K'nın son durumu olan `KalanMiktar`'dır; kısmen karşılanan satırda kalan kadar, hatalı ürünü olan satırda kalan kuralı gereği en az 1 yazılır. Grid'in teslim aldığı ama henüz 3K'ya göndermediği miktar kalandan düşmediği için o durumda kalan, Grid eksiğinden büyük olabilir. Sütunlar: sıra, Proje No, Barkod, Ürün Adı (çeki açıklaması), İstenen Miktar (3K kalanı), ölçü birimi ve Süreç (satırın süreç durumu, atanmamışsa "-"; 17.11.2026); Ürün Açıklaması (Remarks) sütunu yoktur. Projeler seçim sırasıyla, her projede sandık numarası ve sıra numarasıyla dizilir. Her proje gerçek tipinin Grid okuma izniyle açılır; kapsam dışı proje 403, bulunamayan proje 404 döner. Çıktı salt okunurdur, Talep Formu PDF'inden farklı olarak süreç durumunu değiştirmez. Kaynak: [TalepFormuRaporService.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Raporlar/TalepFormuRaporService.cs), [GetTopluTalepFormuQueryHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/PdfIslemleri/Queries/GetTopluTalepFormuQueryHandler.cs).

### 7.17. Grid Sahası: Grid'e gelen ürünler ve mal kabul kayıtları (23.10.2026)

**G-111 `[KOD]` — Grid Sahası proje tipinden bağımsız, salt okunur bir ekrandır.** `grid-saha-gorunumu` R ister (Sandık Yönetimi altında rotasız izin düğümü, Id 5258; ekran `/grid-saha` kenar menüde değil, Sandık Yönetimi ve Projeler listesindeki "Grid Sahası" düğmesindedir (24.10.2026); betik `20261023_01_Grid_Saha_Gorunumu_Yetkisi.sql`: Admin W, `grid-is-listesi` R/W olan roller R). Uçlar `GET api/grid/saha/urunler`, `GET api/grid/saha/mal-kabul` ve Faz 5'ten (03.12.2026) beri `GET api/grid/saha/irsaliyesiz-sevkler` (GN-34); hepsi durum değiştirmez. Ekrandaki irsaliye oluşturma ve mevcut irsaliyeye ekleme ayrı uçlardır ve `grid-seferleri` W ile satırın tipinin Grid W'sini ister (GN-18, GN-41). Normal, Saha ve Yedek projelerin satırları aynı listede gelir; ekran izni projenin Grid izni değildir: "Grid'e git" bağlantısı satırın tipinin Grid modülü R iznini, "Projeye git" tipin sandık listesi iznini ister; izin yoksa proje numarası düz metin kalır. Kaynak: [GetGridSahaUrunleriQuery.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GetGridSahaUrunleriQuery.cs), [grid-saha.component.ts](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/grid/grid-saha/grid-saha.component.ts).

**G-112 `[KOD]` — "Grid'de bekleyen" miktar, Grid'in teslim alıp 3K'ya ulaştırmadığı ve yolda olmayan miktardır.** Bekleyen miktarı yalnız Tam Geldi, Eksik Geldi ve Trafo Sevk satırında olabilir (24.10.2026): Trafo Sevk'te trafoya giden pay (`TrafoSevkAdet`) `GridGelenAdet`'e girmez, Grid'e gelen pay 3K'ya ulaşana kadar sahada bekler. Grid Kapandı terminal iştir, bekleyeni 0'dır; İptal ve Gelmedi sayılmaz. Yolda = aktif parti Sevk Edildi ve erken sonuçlandırılmamışsa `max(GridSevkMiktari − aktif partiden karşılanan, 0)`, değilse 0; sayaçsız eski partide 3K Tam/Fazla Geldi ve `GelenMiktar = GridSevkMiktari` ise partinin tamamı karşılanmış sayılır. Bekleyen = bu üç durumda `max(GridGelenAdet − GelenMiktar − yolda, 0)`, diğerlerinde 0. Saf kural ve SQL ifadesi aynı sonucu verir. Kaynak: [GridSahaBekleyenKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/GridSahaBekleyenKurali.cs), [GridSorgulari.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridSorgulari.cs).

**G-113 `[KOD]` — Ürün listesinin kapsamları sevk kilidini iş listesiyle paylaşır.** Varsayılan "Grid'de bekleyen" bekleyeni sıfırdan büyük satırları, "Tümü" Tam Geldi, Eksik Geldi, Trafo Sevk ve Grid Kapandı durumundaki bütün satırları (3K'ya ulaşmış, trafoya gitmiş ve Grid'de kapanmış olanlar dahil; 24.10.2026) listeler. Faz 5'ten (03.12.2026) beri üçüncü kapsam "irsaliyesiz", "Tümü" satırlarından irsaliyesiz sevk kaydı olanları listeler; her satır ayrıca irsaliyeye girebilir miktarı, engeli, irsaliyesiz miktarı ve kayıt kimliklerini ve aktif partinin sefer kayıtlarını taşır, özet `irsaliyesizSevkSayisi`'ni de verir (GN-27, GN-34, GN-40). Mevcut iki kapsamın sayıları ve sıralaması değişmedi. Listede trafo sevk adedi ayrı sütundur. Her kapsamda sevk edilmiş sandıktaki veya sevk edilmiş projedeki satır, Grid iş listesindeki aynı ifadeyle elenir. Özet kartları süzgeçten bağımsızdır ve bekleyen satırlardan hesaplanır; "Bugünkü mal kabul" hareket geçmişinden sayılır. Arama sunucuda proje no, müşteri, sandık no, barkod, ürün açıklaması ve poz numarasında yapılır; proje tipi ve Grid durumu süzgeci (Tam Geldi, Eksik Geldi, Trafo Sevk, Grid Kapandı), proje/bekleyen/sandık/son mal kabul sıralaması, son mal kabul tarihi süzgeci (gün, iki uç dahil; süzgeç verilince mal kabul kaydı olmayan satır düşer) ve sunucu sayfalaması vardır (12.11.2026). Son mal kabule göre sıralama, mal kabul kayıtları sekmesi gibi en yeni önce başlar, yön düğmesiyle tersine döner; mal kabul kaydı olmayan satır iki yönde de sondadır. Tarih, satırın G-114 tanımındaki en son mal kabulüdür (canlı ∪ arşiv) ve sıralama/süzgeç SQL'de yapılır. Aktif saha tamamlamasına bağlı satır listeden çıkmaz, "Sahaya aktarıldı" rozetiyle görünür. Kaynak: [GetGridSahaUrunleriQueryHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GetGridSahaUrunleriQueryHandler.cs).

**G-114 `[KOD]` — Mal kabul, hareket geçmişindeki Grid teslim alma kaydıdır.** Canlı ve arşiv hareketleri birlikte okunur (sevk edilen projenin arşive taşınmış kaydı da görünür). Mal kabul = Grid durum güncellemesi (tekil veya toplu), referansı çeki satırı, yeni durumu Tam Geldi, Eksik Geldi, Trafo Sevk ya da Grid Kapandı (24.10.2026, kullanıcı kararı: sahaya gelip oradan trafoya giden ya da Grid'de kapanan ürün de Grid personelinin mal kabulüdür; geçmiş kayıtlara da uygulanır) ve önceki durumdan farklı; ya da Grid'in manuel ürün eklemesi ("Grid Manuel Ürün Eklendi"; 3K'nın manuel ürünü sayılmaz). Grid toplu sevk kaydı yalnız "Toplu sevk" veya "Hepsi" türü seçilince listelenir. Toplu sevk, seçimdeki gelmemiş ya da Eksik Geldi satırları örtük olarak Tam Geldi yapar ama satır bazlı mal kabul kaydı yazmaz: bu satırlar varsayılan mal kabul listesinde, "Bugünkü mal kabul" sayısında ve satırın "Son mal kabul" bilgisinde görünmez (23.10.2026 itibarıyla; mal kabul sayılıp sayılmayacağı kullanıcı kararını bekliyor). Tarih verilmezse son 30 gün gösterilir; yalnız bir uç verilirse öteki varsayılandır (bitiş bugün, başlangıç bitişten 30 gün önce) ve aralık her durumda en çok 366 gündür; 2000–2100 dışındaki tarih doğrulama hatasıdır. Personel özeti personel süzgecinden bağımsızdır; ürün listesindeki "Son mal kabul" satırın en son mal kabul kaydıdır. Kaynak: [GridHareketOkuyucu.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/GridHareketOkuyucu.cs), [GetGridMalKabulGecmisiQueryHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GetGridMalKabulGecmisiQueryHandler.cs).

**G-115 `[KOD]` — Gelen adet hareket açıklamasına yazılır; şema değişmez.** 23.10.2026'dan itibaren tekil Tam/Eksik Geldi, toplu Tam Geldi (toplu komutun Eksik Geldi hedefi yoktur, G-053) ve Grid manuel ürün hareketinin açıklamasına `| Gelen: N` eki eklenir; 24.10.2026'dan itibaren tekil Trafo Sevk'e `| Trafo: T | Gelen: N` (trafoya giden ve Grid'e gelen adet) yazılır. Grid Kapandı miktar değiştirmediği için ek yazmaz ve ekranda gelen adet gösterilmez; mal kabul listesi gelen adedi bu ekten, yalnız açıklamanın sonundan okur (kullanıcı notundaki aynı kalıp sayılmaz). Ek, satırın o anki kümülatif `GridGelenAdet` değeridir, o işlemde gelen artış değildir; durumu değişmeyen kayıt (ör. Eksik Geldi 3 → Eksik Geldi 6) mal kabul sayılmaz (G-114). Ekten önceki kayıtlarda gelen adet bilinmez; ekran yerine satırın güncel Grid'e gelen miktarını yıldızla gösterir. Kaynak: [GridMalKabulAciklamaKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/GridMalKabulAciklamaKurali.cs), [GridDurumGuncelleCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs).

### 7.18. Son not

Bu bölümde `[FARK]` olarak işaretlenen maddeler otomatik olarak hata veya değişiklik talebi sayılmaz.
Özellikle G-046 mevcut ve kabul edilmiş iş kuralıdır; alternatif kaynak açılması önerilmemiştir.
Davranış değişikliği yapılacaksa önce ilgili G-numarası hedeflenmeli, tekil/toplu/UI/API etkisi birlikte kararlaştırılmalı ve sözleşme testiyle sabitlenmelidir.

<a id="grid-nakliye"></a>

### 7.19. Grid Nakliye: araç ve şoför tanımları (27.11.2026)

Grid Nakliye modülünün ilk adımı şirketin kendi araç ve şoför kartlarıdır. Bu kartlar Grid ya da 3K miktarlarını ve durumlarını değiştirmez. Faz 2'de (28.11.2026) Grid sevkine Grid seferi üzerinden bağlandılar; Faz 5'ten (03.12.2026) beri sefer, Grid Sahası'nda irsaliye oluşturulurken seçilen bir araç ve bir şoförle açılır (bölüm 7.20, 7.21). Uçlar `api/araclar` ve `api/soforler`, ekran `/arac-sofor` rotasındadır. Şema ve izin `scripts/database/bekleyen/20261127_01_Arac_Sofor_Tanimlari.sql` (README sıra 40) ile kurulur.

**GN-01 — Araç plakası normalize saklanır ve benzersizdir (27.11.2026).** `AracKurali.PlakaNormalize` önce Türkçe `ı`, `İ` ve `i` harflerini `I` yapar. Sonra `AracPlakaKurali.Normalize` boşluğu ve tireyi atar, harfleri büyütür.
- "34 abc 123", "34-ABC-123" ve "34 abı 123" / "34 ABİ 123" aynı araçtır. Saklanan değer `34ABC123` biçimindedir. Yanıttaki `plakaGosterim` Türk plakası biçimindedir ("34 ABC 123"); plaka bu biçime uymuyorsa normalize hâli gösterilir.
- **Geçerlilik:** Kırpılmış girdi en fazla 30 karakterdir. Normalize hâl yalnız ASCII A–Z ve 0–9 içerir. Noktalama, Türkçeye özgü diğer harfler (Ç, Ş, Ö…), başka alfabenin benzer harfi (Kiril А) ve Arap-Hint rakamı 400 alır.
- **Benzersizlik:** Aynı normalize plakayla ikinci araç eklenemez ve başka aracın plakasına güncellenemez; ikisi de 409 alır. Pasif araç da sayılır. Aynı anda gelen iki eklemenin ön denetimi geçen ikincisi benzersiz indeksten (`IX_Araclar_Plaka`) döner ve yine 409 alır.
- Sevkiyatın kullandığı `AracPlakaKurali` değişmedi; I harfi dönüşümü yalnız araç kartında yapılır.

**GN-02 — Araç alanlarının sınırları (27.11.2026).**
- **Araç tipi:** Zorunludur: 1 Kamyon, 2 Kamyonet, 3 Çekici, 4 Diğer. Sayılar API sözleşmesidir; veritabanında değer kısıtı (`CK_Araclar_AracTipi`) vardır.
- **Marka/model:** En fazla 100 karakter. **Açıklama:** En fazla 500 karakter. İkisi de kırpılarak saklanır; boş metin `null` olur.
- **Azami yük:** Boş bırakılabilir. Girilirse 0'dan büyük, en fazla 1.000.000 kg ve en çok 4 ondalıklıdır (`numeric(18,4)`; veritabanı sessizce yuvarlamasın).
- Doğrulayıcı atlanıp servis doğrudan çağrılsa da aynı Core kuralları (`AracKurali`, `NakliyeTanimKurali`) geçersiz kaydı 400 ile durdurur.

**GN-03 — Kayıt silinmez; güncelleme sürüm ister, aktif/pasif bilgisi zorunludur (27.11.2026).** Araç ve şoför için aynıdır. `PUT api/araclar/{id}`, `PUT api/soforler/{id}`.
- Silme ucu yoktur. Kayıt güncellemede `aktif: false` ile pasife alınır ve aynı yolla yeniden aktif edilir. Yeni kayıt aktif başlar.
- `aktif` gövdede zorunludur: gönderilmezse 400 döner, kayıt sessizce pasife alınmaz. Doğrulama atlansa da handler servisi çağırmadan 400 döner.
- `version` ekranın okuduğu PostgreSQL `xmin` değeridir. Gönderilmezse (0) 400 döner. Kayıttaki sürümden farklıysa ya da okuma ile yazma arasında kayıt değiştiyse 409 döner ("Kayıt başka bir kullanıcı tarafından değiştirildi…") ve öteki isteğin yazdığı korunur.
- Kayıt kimliği rotadan gelir, gövdedeki `id` okunmaz. Olmayan kayıt 404 alır.

**GN-04 — Listeler sunucuda süzülür, sıralanır ve sayfalanır (27.11.2026).** `GET api/araclar`, `GET api/soforler`; parametreler `arama`, `pasifleriGoster`, `sayfa`, `boyut`.
- Pasif kayıtlar yalnız `pasifleriGoster` doğruysa gelir.
- Sayfa boyutu varsayılan 25, en fazla 100'dür. Son sayfadan büyük sayfa son sayfaya çekilir (`SayfaKurali`).
- Arama en fazla 100 karakterdir, uzunu 400 alır. Joker karakterler (`%`, `_`, `\`) düz metin sayılır.
- **Araçlar:** Plakaya göre sıralanır. Arama, GN-01 ile normalize edilmiş plakada ve marka/modelde harf duyarsız yapılır.
- **Şoförler:** Ad soyada göre sıralanır. Arama yalnız ad soyadda yapılır. TC kimlik numarasıyla arama yoktur; numara ya da bir kısmı aranırsa sonuç gelmez.

**GN-05 — Şoför ad soyadı ve TC kimlik numarası doğrulanır (27.11.2026).** `POST api/soforler`, `PUT api/soforler/{id}`.
- **Ad soyad:** Kırpılmış hâliyle 3–150 karakter. **Açıklama:** En fazla 500 karakter.
- **TC kimlik numarası** (`TcKimlikNoKurali`): Eklemede zorunludur. 11 ASCII rakamdır ve ilk hane 0 olamaz.
  - 10. hane = ((1, 3, 5, 7, 9. hanelerin toplamı) × 7 − (2, 4, 6, 8. hanelerin toplamı)) mod 10.
  - 11. hane = ilk 10 hanenin toplamı mod 10.
  - Baştaki ve sondaki boşluk kırpılır. Aradaki boşluk, tire ya da Arap-Hint rakamı numarayı geçersiz kılar.
- **Mesajlar:** Doğrulama ve çakışma mesajları sabit metindir; girilen numara mesaja, hata gövdesine ve istisna metnine yazılmaz.
- Doğrulayıcı atlanıp servis doğrudan çağrılsa da geçersiz ya da boş numara (eklemede) 400 alır.

**GN-06 — TC kimlik numarası yalnız şifreli saklanır; hiçbir yanıt tam numarayı döndürmez (27.11.2026).**
- **Şifreleme:** Numara ASP.NET Core Data Protection ile şifrelenir (`SoforKimlikKoruyucu`, amaç `3K.Sofor.TcKimlikNo.v1`) ve `Soforler.TcKimlikNoSifreli` kolonuna yazılır. Düz metin numara hiçbir kolonda yoktur.
- **Maske:** Maske için yalnız son iki hane ayrıca saklanır (`TcKimlikNoSonIki`). İki kolon birlikte dolar ve birlikte boşalır (veritabanı kısıtı).
- **Yanıt:** Yanıtta yalnız `tcKimlikNoMaskeli` (dokuz yıldız + son iki hane, ör. `*********46`; kimlik yoksa `null`) ve `kimlikVar` vardır. Listeye şifreli değer okunmaz.
- **Anahtar halkası:** 2FA sırlarıyla aynı halkadır (`TwoFactor:DataProtectionKeysPath`). Amaç metni ayrı olduğu için başka amaçla şifrelenmiş değer burada çözülmez. Halka kaybolursa saklanan numaralar çözülemez ve yeniden girilir. Çözülemeyen kayıt aynı numara denetiminde atlanır; istek çökmez, atlanan kayıt sayısı numarasız Warning olarak loglanır.
- Ayrıntı: [Kişisel veri ve hata logu maskesi](../guvenlik/KISISEL_VERI_VE_LOG_MASKESI.md).

**GN-07 — Aynı TC kimlik numarası tek şoförde bulunur (27.11.2026).**
- Numara başka bir şoförde kayıtlıysa ekleme ve güncelleme 409 alır ("Bu TC kimlik numarasıyla kayıtlı bir şoför var."). Pasif şoför de sayılır; kimliği silinmiş şoför sayılmaz.
- **Neden indeks yok:** Şifreleme belirlenimci değildir (aynı numara her seferinde farklı metne şifrelenir). Bu yüzden benzersiz indeks yoktur. Son iki hanesi aynı kayıtlar çözülür ve bellekte karşılaştırılır.
- **Eşzamanlılık:** Denetim ve yazma, numaranın son iki hanesine göre alınan `pg_advisory_xact_lock` altında tek READ COMMITTED transaction'da yapılır. Aynı numarayı aynı anda yazan isteklerden yalnız biri başarılı olur, ötekiler 409 alır.

**GN-08 — Güncellemede boş TC kimlik numarası "değişmesin" demektir (27.11.2026).**
- `tcKimlikNo` boş, `null` ya da yalnız boşluksa kayıtlı kimlik aynen kalır (şifreli değer yeniden yazılmaz). Doluysa GN-05 ile doğrulanır ve GN-07 denetiminden geçer.
- Kayıtlı numaranın aynısı yeniden gönderilirse şifreli değer yeniden üretilmez ve kimlik değişikliği sayılmaz.

**GN-09 — Kimlik bilgisi yalnız pasif şoförde silinir (27.11.2026).** `POST api/soforler/{id}/kimlik-sil`; gövdede `version`.
- Şoför aktifse 409 döner ("…önce şoförü pasife alın."). Eski sürüm 409, olmayan kayıt 404 alır.
- Silme şifreli değeri ve son iki haneyi boşaltır; ad soyad, açıklama ve pasiflik kalır. Silinen numara başka şoföre verilebilir.
- Kimlik zaten boşsa istek 200 döner, hiçbir şey yazılmaz (sürüm değişmez) ve iz bırakılmaz.
- **Yeniden aktif etme (kullanıcı kararı, 27.11.2026):** Kimliği silinmiş şoför `aktif: true` ile güncellenirken `tcKimlikNo` boşsa 400 döner ("Şoförü aktif etmek için TC kimlik numarası girilmelidir.") ve kayıt değişmez; numara girilerek aktif edilir. Pasif kalan kimliksiz şoför boş numarayla güncellenebilir; kimlikli şoförde boş numara yine "değişmesin" demektir (GN-08). Kural tek yerdedir: `SoforKurali.AktifEtmeKimligiGecerli`.

**GN-10 — Kimliğin değiştirilmesi ve silinmesi numarasız iz bırakır (27.11.2026).**
- TC kimlik numarası değişince ya da silinince servis loguna Warning yazılır: "Şoför {SoforId} kimlik bilgisi değiştirildi/silindi; işlemi yapan kullanıcı {KullaniciId}." Numara ve maske yazılmaz.
- Kimlik değişikliğinin izi transaction commit edildikten sonra yazılır.
- Kimliği değiştirmeyen güncelleme, reddedilen istek ve boş kimliğin silinmesi iz bırakmaz.
- Hareket geçmişine (`HareketGecmisleri`) kayıt yazılmaz.

**GN-11 — Başarısız isteğin log girdisinde TC kimlik numarası gizlenir (27.11.2026).** Kural bütün istekler için geçerlidir: `IsHatasiLoglamaBehavior` (iş hatası) ve `UnhandledExceptionBehavior` (beklenmeyen hata) girdiyi `IstekGirdisi` ile yazar.
- **Alan adı:** Adında `kimlik` ya da `tckn` geçen alan, iç içe nesnelerde de, `***` yazılır (`tcKimlikNo`, `soforTcKimlikNo`). `FormKimligi` gibi "…Kimligi" adlı teknik alanlar eşleşmez.
- **Metin değeri:** Alan adından bağımsız olarak, herhangi bir metin değerindeki 11 haneli dizi `***` olur; dizi harf ya da rakamla bitişik olmamalı ve GN-05 denetim hanelerini sağlamalıdır (açıklama, araç araması, liste öğesi). Denetim haneleri tutmayan 11 haneli sayı görünür kalır. Maske uzun metin kısaltmasından önce uygulanır; kesilen yerde yarım numara kalmaz.
- **İşaretli alan:** `[LogdaRakamGizle]` ile işaretli alanın bütün rakamları `*` olur, harfler kalır ("ali 1000000" → "ali *******"). Yarım yazılmış numara da gizlenir. Şu an yalnız şoför araması (`SoforlerQuery.Arama`) işaretlidir; araç araması işaretli değildir, plaka rakamları görünür kalır.
- Ayrıntı: [Kişisel veri ve hata logu maskesi](../guvenlik/KISISEL_VERI_VE_LOG_MASKESI.md).

**GN-12 — Araç ve şoför tanımları ayrı izindir: `arac-sofor-tanimlari` R listeler, W yazar; onaya bağlanmaz (27.11.2026).**
- **R:** İki liste. **W:** Araç ekleme/güncelleme, şoför ekleme/güncelleme ve kimlik silme. Yedi isteğin hepsi yalnız bu kodu ister (`YetkiKodlari.GridNakliye.AracSoforTanimlari`) ve proje tipinden bağımsızdır. Sefer penceresinin araç/şoför seçenekleri ayrı uçtan gelir (`GET api/grid-seferleri/secenekler`, `grid-seferleri` W).
- **Düğüm:** Id 5270, rota `/arac-sofor`, `MENU.ARAC_SOFOR_TANIMLARI`. Üst düğümü `grid-nakliye`dir (Id 5269, `MENU.GRID_NAKLIYE`; kenar menü grubu, rotasız, üst düzeyin sonunda). Üst düğüm tavandır (Y-03): role W verilmesi için `grid-nakliye` de W olmalıdır.
- **Onay yok:** İstekler `IRequireApproval` / `IAlwaysRequireApproval` / `IApprovalOperation` uygulamaz, 202 dönmez. Böylece TC kimlik numarası taşıyan istek gövdesi onay kuyruğuna yazılmaz.
- Betik (40) yalnız Admin rolüne W verir; diğer roller rol yönetiminden eklenir, verilmiş izin betiğin tekrarında değişmez.

**GN-13 — Ön yüz TC kimlik numarasını göstermez ve göndermez (27.11.2026).** Ekran `/arac-sofor`, Araçlar ve Şoförler sekmeleri.
- **Gösterim:** Listede ve düzenleme penceresinde yalnız sunucunun maskeli değeri görünür. Düzenlemede TC kutusu boş açılır; yer tutucu maskeli değerdir, kimlik yoksa "Kimlik yok" yazar. Kutu boş bırakılırsa istekte `tcKimlikNo` gönderilmez (GN-08).
- **Girdi:** TC kutusu yalnız rakam alır ve 11 haneyle sınırlıdır. İstemci denetimi sunucu kuralının aynasıdır, ondan katı değildir. Ekrandaki hata ve bildirim metnindeki 11 haneli diziler yıldızlanır.
- **Arama:** Şoför arama kutusu rakam kabul etmez. Yazılan rakamlar kutudan silinir, "TC ile aranmaz" ipucu çıkar; numara istek adresine gitmez.
- **Kimlik silme:** Düğmesi yalnız pasif ve kimliği kayıtlı şoförde görünür.

Kaynak: [AracSoforKurallari.cs](../../3K.Core/Models/AracSoforKurallari.cs), [TcKimlikNoKurali.cs](../../3K.Core/Models/TcKimlikNoKurali.cs), [AracSoforModelleri.cs](../../3K.Core/Models/AracSoforModelleri.cs), [GridNakliyeEntities.cs](../../3K.Core/Entities/GridNakliyeEntities.cs), [AracCommands.cs](../../3K.Application/Features/GridNakliyeIslemleri/Commands/AracCommands.cs), [SoforCommands.cs](../../3K.Application/Features/GridNakliyeIslemleri/Commands/SoforCommands.cs), [AracSoforQueries.cs](../../3K.Application/Features/GridNakliyeIslemleri/Queries/AracSoforQueries.cs), [AracSoforValidators.cs](../../3K.Application/Features/GridNakliyeIslemleri/Validators/AracSoforValidators.cs), [IstekGirdisi.cs](../../3K.Application/Behaviors/IstekGirdisi.cs), [LogdaRakamGizleAttribute.cs](../../3K.Application/Common/LogdaRakamGizleAttribute.cs), [AracService.cs](../../3K.Infrastructure/Services/GridNakliye/AracService.cs), [SoforService.cs](../../3K.Infrastructure/Services/GridNakliye/SoforService.cs), [SoforKimlikKoruyucu.cs](../../3K.Infrastructure/Services/GridNakliye/SoforKimlikKoruyucu.cs), [GridNakliyeModelBuilderExtensions.cs](../../3K.Infrastructure/Data/GridNakliyeModelBuilderExtensions.cs), [AraclarController.cs](../../3K_API/Controllers/AraclarController.cs), [SoforlerController.cs](../../3K_API/Controllers/SoforlerController.cs), [20261127_01_Arac_Sofor_Tanimlari.sql](../../scripts/database/bekleyen/20261127_01_Arac_Sofor_Tanimlari.sql); ön yüz `_onyuz/src/app/features/grid-nakliye/` (`ortak/tc-kimlik-no.ts`, `ortak/arac-sofor-formlari.ts`, `sofor-listesi`, `sofor-duzenle`).

<a id="grid-seferleri"></a>

### 7.20. Grid Nakliye: Grid seferleri ve sevk kayıtları (28.11.2026; Faz 5 ile 03.12.2026'da güncellendi)

Grid seferi, şirket aracının Grid'den 3K'ya yaptığı bir taşımadır: araç, şoför ve durum taşır. **Faz 5'ten (03.12.2026) beri sefer = irsaliye:** sefer elle açılmaz; yalnız Grid Sahası'nda irsaliye oluşturulunca (GN-41) yola çıkmış (Yolda) ve irsaliye numaralı doğar. Grid sevk kaydı, çeki satırının bir Grid sevk partisinin (tamamının ya da bir parçasının) hangi sefere (irsaliyeye) konduğunu, konmadıysa irsaliyesiz (sefersiz) kaldığını yazar. Bir parti birden çok kayda bölünebilir: 10 ürünün 6'sı A irsaliyesiyle, 4'ü B irsaliyesiyle gidebilir. Proje sevkiyatlarıyla (3K → müşteri, `SevkSeferi`, Sevkiyatlar ekranı, `SevkSeferiKurali`) ilgisi yoktur. Uçlar `api/grid-seferleri`, ekranlar `/grid-seferleri` ve `/grid-seferleri/:id` rotasındadır. Şema ve izin `scripts/database/bekleyen/20261127_02_Grid_Seferleri.sql` (README sıra 41) ile kurulur; irsaliye 42, Grid Sahası irsaliyesi 44 numaralı betiktedir (bölüm 7.21). Kaydı seferden sefere taşıma ve seferden kayıt çıkarma yoktur.

**Kaldırılan Faz 2/3 akışı (tarihçe, 03.12.2026):** Elle sefer açma (`POST api/grid-seferleri`), Yükleniyor aşaması ve yola çıkış (`POST api/grid-seferleri/{id}/yola-cikti`), sevk penceresindeki açık sefer listesi (`GET api/grid-seferleri/acik`), Grid tekil ve toplu sevk gövdesindeki `gridSeferiId` ile `irsaliyeyeEkOnayi` alanları, sefer ekranından sefersiz kayıt bağlama (`GET api/grid-seferleri/{id}/baglanabilir-kayitlar`, `POST api/grid-seferleri/{id}/kayit-bagla`) ve ön yüzdeki sefer seçimi kaldırıldı. Kural kodları yeniden numaralanmadı: GN-14–GN-39 metinleri Faz 5 davranışını yazar, yeni davranışlar GN-40–GN-42'dedir (bölüm 7.21).

Enum sayıları API sözleşmesidir ve veritabanı kısıtlarıyla aynıdır. `GridSeferDurum`: 1 Yükleniyor, 2 Yolda, 3 İptal; 1 yalnız Faz 5 öncesi kayıtlar için sözleşmede kalır, yeni sefer Yükleniyor üretilmez (betik 44'ün geçişi GN-29'dadır). `GridSevkKaydiDurum`: 1 Yolda, 2 Teslim Alındı, 3 Eksik Teslim, 4 Teslim Alınmadı, 5 Geri Alındı. `GridSevkPartiTuru`: 1 İlk Sevk, 2 Parçalı Devam, 3 Eksik Tamamlama, 4 Yeniden Sevk, 5 Transfer Telafisi, 6 Bilinmiyor. "Etkin kayıt" Geri Alındı olmayan kayıttır; sefer toplamlarına ve parti toplamına yalnız etkin kayıtlar girer.

**GN-14 — Sefer yalnız irsaliye oluşturulunca, aktif araç ve aktif, kimliği kayıtlı şoförle, yola çıkmış olarak açılır (28.11.2026; 03.12.2026).** `POST api/grid-seferleri/irsaliye`; gövde ve kalem kuralları GN-41'dedir.
- **Denetim:** `aracId` ve `soforId` zorunludur (doğrulayıcı: "Araç seçilmelidir.", "Şoför seçilmelidir."). Araç yoksa ya da pasifse, şoför yoksa ya da pasifse 400 döner. Şoförün TC kimlik numarası kayıtlı değilse de 400 döner ("Şoförün TC kimlik numarası kayıtlı değil…"). Kimlik yalnız varlığıyla (`TcKimlikNoSonIki` dolu) denetlenir, şifreli değer okunmaz. Açıklama en fazla 500 karakterdir, kırpılarak saklanır. Reddedilen istekte sefer açılmaz, satır ve kayıt değişmez (irsaliye hepsi ya da hiçbiridir).
- **Numara:** `SeferNo` = `GS-{yıl}-{sıra:D6}` (ör. `GS-2026-000001`). Yıl açılış anının `TurkeyTime` yılıdır; sıra o yılın son numarasından devam eder, yıl değişince 1'den başlar. Proje sevkiyatlarının numarası bu sırayı etkilemez. Numara benzersizdir (`IX_GridSeferleri_SeferNo`); çakışma 409 alır ("Sefer numarası aynı anda açılan başka bir seferle çakıştı; tekrar deneyin."). İrsaliye numarası aynı işlemde verilir (GN-29).
- **Açılış:** `Durum` = Yolda, `CikisTarihi` = `IrsaliyeTarihi` = `TurkeyTime.Now`, `IrsaliyeRevizyonNo` = 0. Açan ve çıkaran kullanıcı işlemi yapan kullanıcıdır (yalnız iz).
- **Kopyalar:** Araç plakası (normalize hâliyle, GN-01) ve şoför ad soyadı sefere kopyalanır. Yanıtta plaka gösterim biçimindedir ("34 ABC 123"). Seferde TC kimlik numarası, maskesi ya da şifreli değeri yoktur.
- Sefer silinmez; silme ucu yoktur. Sefer komutları onaya bağlanmaz (202 yok). Hareket geçmişine sefer bilgisi yazılmaz.

**GN-15 — Sefer iptal edilmemişse düzenlenir; kesilmiş irsaliyede araç ya da şoför değişirse revizyon artar (28.11.2026; 03.12.2026).** `PUT api/grid-seferleri/{id}`, gövde `{ aracId, soforId, aciklama?, version }`; kimlik rotadan gelir.
- İptal seferi düzenleme 409 alır ("İptal edilmiş sefer düzenlenemez."). Yolda (ve Faz 5 öncesinden kalmış Yükleniyor) sefer düzenlenir.
- Araç ve şoför aynı kaldıysa yalnız açıklama değişir; araç sonradan pasife alınmış olsa da düzenleme yapılır. Araç ya da şoförden biri değiştiyse ikisi de GN-14 kurallarıyla yeniden denetlenir ve plaka/ad soyad kopyaları yenilenir. Şoför kartında ad sonradan değişse de seferde eski kopya kalır.
- **Revizyon:** Yolda seferde araç ya da şoför gerçekten değişirse (ikisi irsaliyede yazar) `IrsaliyeRevizyonNo` bir artar ve numarasız Information logu yazılır (GN-32). Açıklama irsaliyede olmadığı için açıklama değişikliği revizyon artırmaz. Hiçbir alan değişmediyse kayıt yazılmaz: 200 döner, sürüm değişmez.
- `version` ekranın okuduğu `xmin` değeridir. 0 ise 400 döner. Kayıttaki sürümden farklıysa ya da okuma ile yazma arasında sefer değiştiyse 409 döner ("Kayıt başka bir kullanıcı tarafından değiştirildi…"). Olmayan sefer 404 alır. Bu sürüm kuralı iptalde ve mevcut irsaliyeye ekte de aynıdır.

**GN-16 — Yola çıkış ayrı bir adım değildir; seferin sürümü ek, revizyon ve düzenlemeyle değişir (28.11.2026; 03.12.2026).**
- **Faz 5:** Sefer irsaliyeyle yola çıkmış olarak doğar (GN-14). `POST api/grid-seferleri/{id}/yola-cikti` ucu, yola çıkışta ekranda görülen yükün karşılaştırması (`kalemSayisi`, `toplamMiktar`) ve "boş sefer yola çıkamaz" kuralı kaldırıldı.
- **Sürüm:** Seferin `version` değeri şu işlemlerde değişir: mevcut irsaliyeye ek (GN-31; sefer satırı `FOR UPDATE` okunur, revizyon ve güncelleme tarihi yazılır), kesilmiş irsaliyenin içerik revizyonu (commit sonrası uzlaştırma, satır silme kapatıcısı, proje silme; GN-32) ve araç/şoför ya da açıklama düzenlemesi (GN-15). Ekranda eski sürümle kalmış düzenleme, iptal ve ek 409 alır; ekran yenilenmelidir. Teslim dağıtımı ve parti kapanışı sefer satırına yazmaz, sürümü değiştirmez.
- Seferdeki kayıtlar yola çıktıktan sonra da uzlaştırılır: 3K teslimi, azaltma ve parti kapanışı kayıtların miktarını ve durumunu değiştirebilir. Bunlardan miktar değişimi ve geri alma irsaliye revizyonudur (GN-32).

**GN-17 — Sefer yalnız etkin kaydı yokken, gerekçeyle iptal edilir; verilmiş irsaliye numarası kalır (28.11.2026; 03.12.2026).** `POST api/grid-seferleri/{id}/iptal`, gövde `{ gerekce, version }`.
- Gerekçe kırpılmış hâliyle 5–500 karakterdir; değilse 400. Kırpılmış gerekçe saklanır.
- Zaten iptal edilmiş sefer 409 alır ("Sefer zaten iptal edilmiş."). Seferde etkin (Geri Alındı olmayan) kayıt varsa 409 döner ("…önce sevkleri geri alın, sonra seferi iptal edin."). Kısmen teslim alınmış (Eksik Teslim) ya da Teslim Alınmadı kayıt etkin sayılır; böyle yük kalan sefer iptal edilemez.
- Faz 5'te iptal Yolda seferde de yapılır (kayıtları geri alınmış irsaliye). İrsaliye numarası ve tarihi silinmez (Grid'e iletilmiş olabilir); veritabanı kısıtı iptal seferde numaraya izin verir (GN-29).
- İptal edilen sefer düzenlenmez, yeniden iptal edilmez (409) ve irsaliyeye ek almaz (GN-30).

**GN-18 — Sefer ekranı `grid-seferleri` iznidir; irsaliye oluşturma ve ekleme ayrıca her satırın proje tipinin Grid W'sini ister (28.11.2026; 03.12.2026).**
- **Düğüm:** Id 5271, kod `grid-seferleri` (`YetkiKodlari.GridNakliye.GridSeferleri`), rota `/grid-seferleri`, `MENU.GRID_SEFERLERI`, ikon `ri-route-line`, üst düğüm `grid-nakliye` (5269). Üst düğüm tavandır (Y-03). Betik (41) yalnız Admin rolüne W verir; diğer roller rol yönetiminden eklenir. Faz 5 yeni izin eklemedi.
- **R:** Liste (`GET api/grid-seferleri`), detay (`GET api/grid-seferleri/{id}`), irsaliye kalemleri Excel'i (`GET api/grid-seferleri/{id}/irsaliye-excel`, GN-42), sefer raporu ve dönem raporu (GN-37, GN-38). İrsaliye PDF'i ayrıca `grid-sefer-irsaliye` R ister (GN-35).
- **W:** Düzenleme, iptal, irsaliye ve düzenleme penceresinin araç/şoför seçenekleri (`GET api/grid-seferleri/secenekler`) ve "mevcut irsaliyeye ekle" seçenekleri (`GET api/grid-seferleri/eklenebilir`, GN-30).
- **İrsaliye oluşturma ve ekleme** (`POST api/grid-seferleri/irsaliye`, `POST api/grid-seferleri/{id}/irsaliyeye-ekle`): `grid-seferleri` W **ve** her kalemin çeki satırının ve her bağlanan irsaliyesiz kaydın projesinin gerçek tipinin Grid W'si (`grid-modulu`, `saha-grid-modulu`, `yedek-grid-modulu`; AND). İzin istekte bildirilmez, `RequestMenuPermissionResolver` kataloğundadır; proje tipi istemciden değil veritabanından (satır → çeki → proje; kayıt → `ProjeId`) okunur. Projeler farklı tiplerden olabilir. Biri eksikse 403 döner ve hiçbir şey yazılmaz. Olmayan ya da silinmiş `cekiSatiriId` ve projesi silinmiş (`ProjeId` boş) `kayitId` de 403 alır: çözümleyici kapalı başarısızdır, kaydın varlığı söylenmez. Seçim geçersizse (boş, 200'ü aşan, sıfır/negatif kimlik) yalnız `grid-seferleri` W istenir ve doğrulayıcının 400'ü korunur.
- **Grid Sahası okumaları** (`GET api/grid/saha/urunler`, `GET api/grid/saha/irsaliyesiz-sevkler`) `grid-saha-gorunumu` R ister (G-111, GN-34); düğmeler yetkiye göre ön yüzde görünür.
- **Grid sevk komutlarının izni değişmez:** `PUT api/Grid/durum-guncelle` ve `POST api/Grid/toplu-sevk` projenin gerçek tipinin Grid W'sini ister; Faz 5'te sefer alanı yoktur (GN-20).
- **Araç/şoför tanım listeleri** (`api/araclar`, `api/soforler`) yine yalnız `arac-sofor-tanimlari` R ister (GN-12). İrsaliye penceresi araç ve şoförü `secenekler` ucundan alır.
- İsteklerin hiçbiri onaya bağlanmaz.

**GN-19 — Sefer listesi sunucuda süzülür ve sayfalanır; detaydaki kayıtlar kullanıcının Grid R'si olan proje tipleriyle sınırlıdır (28.11.2026; 03.12.2026).**
- **Liste:** En yeni önce, sunucuda sayfalı (`SayfaKurali`: varsayılan 25, en fazla 100). Süzgeçler: `durum`, `baslangic`/`bitis` (oluşturma günü, iki uç dahil; bitiş başlangıçtan önceyse 400), `arama` (en fazla 100 karakter; joker karakterler düz metin). Arama sefer no, irsaliye no (Faz 5), normalize plaka ("34 abc" bulur), şoför ad soyad ve kayıtlardaki proje no'da yapılır.
- **Özet sayılar** etkin kayıtlardandır: proje sayısı (farklı proje no), kalem sayısı (farklı çeki satırı; satırı silinmiş kayıt ayrı sayılır), toplam miktar, teslim alınan miktar ve Yolda kalem sayısı. Geri Alındı kayıt sayılmaz.
- **Proje tipi sınırı:** Bir araç birden çok projenin yükünü taşıyabilir; sefer ekranı izni tek başına proje tipinin Grid verisini açmaz. Detaydaki kayıtlar yalnız kullanıcının Grid R'si olan tiplerden döner (`grid-modulu`, `saha-grid-modulu`, `yedek-grid-modulu`; `GridSeferGorunurlugu`). Tip, `ProjeId` doluysa `Projeler`'den, proje silinmişse kayıttaki kopyadan okunur. Görünmeyen etkin kayıtların yalnız sayısı döner (`gizliKalemSayisi`). Özet sayılar araç yükünün tamamıdır (görünmeyenler dahil). Listede proje no eşleşmesi de yalnız görünür tiplerde aranır.
- **Detay kayıtları:** Geri Alındı dahil, sayfasız (tek seferin alt satırları); proje no, doğal sandık no ve sevk tarihi sırasıyla. Her kayıtta proje no, proje tipi, barkod, ürün açıklaması, sandık no ve birim kopyası vardır; satır ya da proje silinmişse `cekiSatiriId`/`projeId` boştur. Her kayıt `irsaliyeSonrasiEklendi`, `sefereEklenmeTarihi`, `sefereEkleyen` (ad soyad) ve Faz 5'ten beri `eklendigiRevizyonNo` taşır (kesimde 0, sonradan ekte eklendiği revizyon, Faz 5 öncesi sonradan eklenmiş kayıtta boş). Özet ve detay `irsaliyeNo`, `irsaliyeTarihi`, `irsaliyeRevizyonNo` taşır; detay ayrıca `ekRevizyonlari` (etkin ek kalemi olan revizyon numaraları, artan) taşır (GN-42).
- **Seçenekler:** Yalnız aktif araçlar (plakaya göre, gösterim biçiminde) ve yalnız aktif ve kimliği kayıtlı şoförler (ad soyada göre; kimlik bilgisi yok). Sayfasızdır; sefere bağlı değildir (`GET api/grid-seferleri/secenekler`).

**GN-20 — Grid ürünler ekranındaki tekil ve toplu sevk sefer almaz; kaydı irsaliyesizdir (28.11.2026; 03.12.2026).** `PUT api/Grid/durum-guncelle` ve `POST api/Grid/toplu-sevk` (G-010, G-047).
- Faz 5'te `gridSeferiId` ve `irsaliyeyeEkOnayi` alanları kaldırıldı; iki komut Faz 1 öncesindeki gövdesine döndü (`GridDurumGuncelleCommand`: `Aciklama`, `CekiSatiriId`, `GridGelenAdet`, `GridSevkDurumuId`, `ProjeId`, `SevkMiktari`, `TrafoSevkAdet`, `YeniDurumId`; `GridTopluSevkCommand`: `Aciklama`, `CekiSatiriIdler`, `ProjeId`).
- Sonuç, sayaçlar ve hareket açıklaması kayıtsız ikizle aynıdır; commit sonrası yalnız sefersiz kayıt yazılır (GN-22). Bu kayıtlar "irsaliyesiz kayıt"tır ve Grid Sahası'ndan bir irsaliyeye eklenebilir (GN-34).
- Grid sevkinin uygulaması tekdir (`GridSevkIslemi`): tekil ve toplu sevk handler'ları ile irsaliye komutları (GN-41) aynı kodu kullanır. Sevk kuralları (G-010–G-052, 7.15) değişmedi.
- Hareket geçmişine sefer bilgisi yazılmaz: Grid mal kabul listesi hareket açıklamasının sonundaki `| Gelen: N` ekini okur (G-115) ve açıklama değişmemelidir.

**GN-21 — Sevk kaydı Grid/3K sayaçlarının girdisi değildir; Grid ve 3K kuralları değişmedi (28.11.2026; 03.12.2026).**
- Kayıtlar yalnız iz ve gösterim kaynağıdır. `GridSevkMiktari`, `AktifGridSevkKarsilananMiktari`, `AktifGridSevkPartisiErkenSonuclandirildiMi`, `GelenMiktar`, `YenidenSevkGerekliAdet` ve genel durum hesapları kayıtları okumaz. Kayıtlar satırın bu alanlarından türetilir.
- G-031–G-045 (mutlak sevk düzeltmesi, legacy parti, devam türleri), G-112 (Grid'de bekleyen), 7.15 matrisi ve bölüm 8'in aktif parti yaşam döngüsü (8.5, 8.6) değişmedi. Kayıt kuralları bu kuralların sonucunu izler.
- Kayıtlı ve kayıtsız (interceptor'sız) koşan aynı komutlar aynı sonucu, aynı sayaçları ve aynı hareket açıklamasını üretir. İrsaliyeyle sevk edilen satır da aynı mutlak miktarları tekil Grid sevkiyle alan ikiz satırla aynı sayaçları ve hareket açıklamasını üretir (testle ölçüldü); farklar yalnız GN-41'deki iki istisnadır (satırın Grid açıklaması harekete "Not:" olarak yeniden yazılmaz, Trafo Sevk sandık otomatik kapanma denetimi çalışmaz).

**GN-22 — Grid/3K kayıtları iş commit'inden sonra ayrı bir adımda, satırın güncel değerleriyle durum tabanlı uzlaştırılır; irsaliye komutu kendi kayıtlarını kendi transaction'ında yazar (28.11.2026; 03.12.2026).**
- **Tek yazım noktası:** Satırın parti alanlarını çok sayıda yol yazar (Grid tekil/toplu sevk, Gelmedi/İptal/Siparişte, Grid sıfırlama, 3K teslim ve geri alma, ürün güncelleme, çeki revizyonu, taşıma). Handler'lara kayıt kodu eklenmedi. `GridSevkKaydiInterceptor` kaydetme anında yalnız parti alanı değişen satırların kimliğini ve ipucunu bellekte yakalar. İpucu eski/yeni parti değerleri ve sevkin parti türüdür; Faz 5'ten beri sefer taşımaz. Parti alanları: `GridSevkMiktari`, karşılanan, erken sonuç bayrağı; sayaçsız eski parti için `UcKDurumuId` ve `GelenMiktar`. Yeni eklenen satırın partisi olmaz.
- **Grid/3K iş transaction'ı kayıt tablosunu ne okur ne yazar.** Grid/3K handler'ları Serializable çalışır; ortak bir tabloya dokunmak farklı satırlardaki eşzamanlı işlemleri birbirine 409 ile düşürebilirdi. Tek istisna Grid Sahası irsaliye komutlarıdır (GN-41).
- **Commit sonrası:** Transaction commit edilince (transaction yoksa kaydetmeden sonra) `GridSevkKaydiUzlastirici` ayrı bir bağlantıda kısa READ COMMITTED transaction'lar açar. En çok 500 satırlık parçalar hâlinde önce kayıt tablosunda yazma kilidi (`LOCK TABLE … IN ROW EXCLUSIVE MODE`; uzlaştırmalar birbirini beklemez, yalnız irsaliye komutunun tablo kilidini bekler), sonra satır başına `pg_advisory_xact_lock` alır ve satırların güncel parti değerlerini okur. Satırın en büyük parti numaralı kayıtlarını `GridSevkKaydiKurali.Uzlastir` ile günceller. **Commit sonrası yazılan yeni kayıt her zaman sefersizdir;** sefere (irsaliyeye) yalnız irsaliye komutu yazar. İş geri alınırsa (başarısız `Result` dâhil) uzlaştırma koşmaz.
- **Kilit beklemesi (Faz 5):** Tablo ve danışma kilitleri `lock_timeout` = 5 sn ile sınırlıdır (`GridSevkKaydiUzlastirici.KilitBeklemeSiniri`). Kilit beklemesi aşılırsa (55P03; kilit komutunda doğrudan, kaydetmede `DbUpdateException` içinde) parça bir kez yeniden denenir ve numarasız Warning yazılır ("… kilit beklemesini aştı ({SatirSayisi} satır); bir kez yeniden deneniyor."); başka hata yeniden denenmez. İkinci deneme de aşılırsa aşağıdaki hata davranışı uygulanır.
- **İrsaliye komutunun satırları:** İrsaliye komutu kalemlerinin satırlarını bağlamda işaretler (`GridSevkBaglamDurumu.IslemdeYazilacak`). Interceptor bu satırların gerçek ipucunu komuta bırakır, commit sonrası uzlaştırmaya "değişmedi" ipucu verir: uzlaştırma güncel durumu tutarlı bulur ve hiçbir şey yazmaz (idempotent; testle ölçüldü).
- **Durum tabanlı ve tekrarlanabilir:** Sonuç güncel değerlerden çıkar; aynı uzlaştırma ikinci kez koşarsa hiçbir şey yazmaz. İpucu yalnız partinin yeni mi aynı partinin düzeltmesi mi olduğunu ve yeni kaydın türünü belirler. İpucunun tazeliği saate değil değerlere bakar: commit'in yazdığı parti alanları satırın güncel değerleriyle aynıysa ipucu tazedir. Eskimiş ipucu yeni parti açmaz ve tür vermez.
- **Hata davranışı:** Uzlaştırma hata verirse Grid/3K isteği başarılı kalır. Kayıt tablosu yoksa (betik 41 uygulanmamış) da böyledir. Numarasız bir Error yazılır (yalnız satır sayısı; satır kimliği ya da kişisel veri yok). Eksik kalan kayıt yalnız satırın sonraki Grid sevk miktarı değişikliğinde (mutlak düzeltme, yeni parti, parti temizliği) güncel durumdan sefersiz yeniden kurulur; 3K teslimi tek başına onarmaz. O zamana kadar kayıt sevk kaydı listelerinde görünmeyebilir; bu işlemin sefer ve parti ayrımı kaybolabilir (GN-26).

**GN-23 — Yeni parti yalnız sevkin devam kararıyla ya da açık parti yokken açılır; diğer miktar değişiklikleri aynı partinin düzeltmesidir (28.11.2026; 03.12.2026).**
- **Parti numarası** satır başına 1'den artar. Bir partinin kayıtları aynı `PartiNo`'yu taşır; satırın aktif partisi en büyük parti numarasıdır.
- **Yeni parti:** İki durumda açılır. (a) Sevk (tekil, toplu ya da irsaliye kalemi) devam kararıyla (İlk Sevk dışındaki tür, G-039–G-042) partiyi yazar; miktar aynı görünse de yeni partidir. (b) Satırda açık parti yokken (önceki parti yok/0, ya da önceki parti kapanmış) miktar yazılır. Önce açık parti son uzlaştırılmış değerleriyle kapanır (GN-24), sonra `PartiNo + 1` ile parti miktarı kadar tek kayıt yazılır: irsaliye komutunda o irsaliyenin seferine, commit sonrası uzlaştırmada sefersiz.
- **Aynı partide mutlak düzeltme (G-031, G-033):** Fark = güncel `GridSevkMiktari` − partinin etkin kayıtlarının toplamı. Fark > 0 ise fark kadar yeni kayıt yazılır (irsaliye komutunda irsaliyenin seferine, aksi hâlde sefersiz); parti numarası ve türü aynı kalır. Fark < 0 ise azalış en yeni kayıttan başlayarak düşülür. Tamamı düşülen kayıt Geri Alındı olur ve miktarı iz için kalır.
- **Sevk dışındaki yollar** (saha ürün güncellemesi, revizyon, taşıma, 3K) parti miktarını değiştirirse bu aynı partinin düzeltmesidir; her düzenleme yeni parti açmaz.
- **Değişmez:** Her uzlaştırmadan sonra açık parti için etkin kayıtların toplamı `GridSevkMiktari`'dır. `GridSevkMiktari` değişmediyse yeni kayıt yazılmaz (aynı miktarın tekrarı, yalnız 3K işlemi).
- **Parti türü** sevkin devam kararından gelir (`GridUcKDevamSevkKarari.SevkPartiTuru`; üst sınırı 0 olan karar İlk Sevk sayılır). Sevk dışındaki yolda ilk partide İlk Sevk, sonrakilerde Bilinmiyor yazılır.
- Ondalıklı miktar (G-034) kayıtlarda korunur.

**GN-24 — Karşılanan miktar partinin etkin kayıtlarına eskiden yeniye (FIFO) dağıtılır; durum partiden türetilir (28.11.2026).**
- **Karşılanan:** Aktif partinin karşılananı `GridSahaBekleyenKurali.AktifPartidenKarsilananMiktar` ile okunur ve [0, parti miktarı] aralığına çekilir. Sayaçsız (null) eski partide G-112 istisnası aynen uygulanır: 3K Tam/Fazla Geldi ve `GelenMiktar = GridSevkMiktari` ise partinin tamamı, değilse 0.
- **Dağıtım:** Her uzlaştırmada karşılanan etkin kayıtlara kimlik sırasıyla (eskiden yeniye) dağıtılır → `teslimAlinanMiktar`. Örnek: 6 A + 4 B, 3K Eksik Geldi 7 → A 6/6, B 1/4.
- **Durum:** Alınan = miktar ise Teslim Alındı. Değilse parti erken sonuçlanmışsa alınan > 0 için Eksik Teslim, 0 için Teslim Alınmadı; parti erken sonuçlanmamışsa Yolda.
- **3K geri alma:** 3K geri alması ya da sıfırlaması partiyi yeniden açarsa kayıtlar Yolda'ya ve 0 teslime döner.
- **Yenilenen parti:** Yeni parti açılınca eski partinin kayıtları son uzlaştırılmış teslimleriyle kapanır (`PartiKapandi`): tamamı alınan Teslim Alındı, kısmen alınan Eksik Teslim, hiç alınmayan Teslim Alınmadı. Kapanan parti sonradan değişmez.

**GN-25 — Kayıtlar silinmez: temizlenen partide teslimsiz kayıt Geri Alındı olur; satır ve proje silme kayıtları önce kapatır (28.11.2026; 03.12.2026).**
- **Parti temizlendi** (`GridSevkMiktari` boş/0: Gelmedi, İptal, Siparişte, Grid sıfırlama vb.): Açık partinin hiç teslim alınmamış kaydı Geri Alındı olur; miktarı iz için kalır. Teslim alınan kısmı olan kayıt son uzlaştırılmış teslimiyle kalır (Teslim Alındı / Eksik Teslim). Parti kapanır. Sonraki sevk yeni partidir.
- **Çeki satırı silme** (`CekiSatirlariSilCommand`): Silinecek satırların açık kayıtları aynı kaydetmede kapanır (`GridSevkKaydiKapatici`). Hiç teslim alınmamış kayıt Geri Alındı, kısmen alınmış Eksik Teslim, tamamı alınmış Teslim Alındı olur (`GridSevkKaydiKurali.SilinenSatirDurumu`). Satır bağı boşalır; kopyalar (proje no, barkod, ürün, sandık, birim) kalır.
- **Proje silme** (`ProjeSilmeService`): Satırlar `ExecuteDelete` ile silindiği için interceptor atlanır. Projenin açık kayıtları satırlar silinmeden önce aynı transaction'da toplu kapatılır (aynı durum kuralı). Satır ve proje bağları boşalır; proje no ve proje tipi kopyası kalır.
- Kapatma, uzlaştırmayla aynı danışma kilidini (satır kimliği sırasıyla) alır; kayıt tablosu yoksa atlanır ve silme bozulmaz. Veritabanında satır/proje bağları `ON DELETE SET NULL`, sefer bağı `RESTRICT`'tir. **Faz 5:** Bir irsaliye komutu kayıt tablosunu tutarken (GN-41) kapatıcı ve SET NULL güncellemesi tabloya yazmak için bekler; irsaliye bitince silme tamamlanır ve kayıtlar tutarlı kapanır (en çok bir irsaliye süresi). Diğer Grid/3K iş transaction'ları bu kilidi beklemez.
- **Diğer silme yolları** (`ManuelUrunSil`, `SandikSil`, saha aktarımını geri alma, revizyonda satır silme) kapatıcı çağırmaz. Bu yollar yalnız hiç işlem görmemiş satırı siler: `IslemGormusMu` ve saha geri alma politikası açık partiyi, Grid durumunu ve sevk miktarını engeller. Böyle satırın açık kaydı olmaz; kapanmış kayıtları SET NULL ile kopyalarıyla kalır. İstisna: o satırın partisini temizleyen commit'in uzlaştırması başarısız olduysa açık kayıt kalabilir (Error logu vardır).
- Satırı silinmiş ya da kapanmış kayıtlar sefer toplamında etkin kalabilir (Eksik Teslim, Teslim Alınmadı). Böyle yükü olan sefer iptal edilemez (GN-17).
- Geri Alındı'ya geçen kayda geri alma anı (`GeriAlinmaTarihi`) yazılır; uzlaştırma, irsaliye komutu, satır silme ve proje silme aynı kuralı kullanır (GN-33). Proje silmenin toplu kapanışı kayıtların `UpdatedDate` alanını da yazar. Yola çıkmış seferdeki kaydın geri alınması irsaliye revizyonudur (GN-32).

**GN-26 — Kayıt dağılımı "en iyi çaba"dır; parti toplamı korunur (28.11.2026; 03.12.2026, kabul edilen sınırlar).**
- **Ters sıra:** İki Grid/3K commit'inin uzlaştırması ters sırada koşarsa (sonrakininki önce) partinin parçalara bölünmesi kaybolabilir: 6 + 4 yerine tek kayıt 10. Gecikmiş ilk uzlaştırmanın ipucu eskimiş olduğu için ikinci parti açmaz. Etkin kayıtlar = `GridSevkMiktari` korunur. Normal sırada (uzlaştırma sürerken sonraki commit gelse de) fark kaybolmaz. Faz 5'te commit sonrası kayıtlar sefersiz olduğu için ters sıra sefer dağılımını bozamaz; irsaliyenin kayıtları komutun kendi transaction'ında yazılır.
- **Başarısız ya da sıra dışı uzlaştırma:** Uzlaştırma başarısız olduysa (kayıt tablosu yok, iki denemede kilit alınamadı) eksik kayıt yalnız satırın sonraki Grid sevk miktarı değişikliğinde güncel durumdan sefersiz kurulur; 3K teslimi tek başına onarmaz (GN-22). Var olan kayıtların teslim durumu her uzlaştırmada güncel karşılanandan yeniden dağıtılır. O commit'in parti ayrımı kaybolabilir.
- **Kayıtsız eski parti:** Betik geçmiş partiler için kayıt üretmez. Özellik öncesi açılmış parti, miktarı değişmeden (ör. yalnız 3K teslimi) kayda girmez; ürün listesinde sefer bilgisi görünmez. Miktarı commit sonrası uzlaştırmada ilk kez değişince toplam 0 sayılır ve güncel miktarın tamamı tek sefersiz kayıt olarak yazılır. **Faz 5:** Kaydı olmayan eski açık partiye irsaliyeyle ek yapılırsa (G-031) partinin ekten önceki miktarı ayrı bir sefersiz kayda alınır (aracı bilinmez; irsaliyesiz kayıt olarak kalır), irsaliyeye yalnız eklenen miktar girer.
- Aynı miktarla yeniden sevk hiçbir kaydı değiştirmez. Kayıt seferden sefere taşınmaz ve seferden çıkarılmaz. İrsaliyesiz kayıt Grid Sahası'ndan bir irsaliyeye eklenebilir (GN-34).

**GN-27 — Grid, 3K ve Grid Sahası ürün listeleri satırın aktif partisindeki etkin kayıtları taşır (28.11.2026; 03.12.2026).** `GET api/Grid/{projeId}/urunler` (`GridUrunDto`), `GET api/UcK/{projeId}/urunler` (`UcKUrunDto`) ve Faz 5'ten beri `GET api/grid/saha/urunler` (`GridSahaUrunDto`): `aktifSevkSeferleri: GridSatirSeferi[]`.
- Her öğe `{ seferId, seferNo, aracPlaka, miktar, teslimAlinanMiktar, durum }`'dur; sefersiz (irsaliyesiz) kayıtta sefer alanları boştur. Liste satırda parti varken (`GridSevkMiktari > 0`) en büyük parti numaralı, kapanmamış ve etkin kayıtlardır; kimlik sırasıyla gelir. Kayıt yoksa boş dizidir.
- Parti satır düzeyindedir: çok sandıklı satırda her sandık satırı aynı listeyi taşır. Satırı olmayan manuel saha içeriğinde liste boştur. Sorgu dönen satırlar için tek ek sorgudur; mevcut alanlar ve sıralama değişmez.
- Kayıt tablosu ya da kolonu yoksa (42P01/42703) liste boş dizi döner, uyarı loglanır; ürün listesi 500 vermez.

**GN-28 — Ön yüzde Grid ürünler ekranı sefer seçmez; rozet yalnız sefere bağlı kayıt varsa çizilir (28.11.2026; 03.12.2026).**
- **Seçim (kaldırıldı):** Faz 2/3'teki `grid-sefer-secimi` bileşeni, tekil sevk paneli ve toplu sevk penceresindeki "Sefer (araç)" seçimi, Yolda sefere ek onay penceresi ve "seçim düştü" notu kaldırıldı; sevk gövdeleri Faz 1 öncesindeki hâlindedir (GN-20).
- **Rozet** (`grid-sefer-rozeti`, Grid ve 3K ürün satırı): Yalnız en az bir kayıt bir sefere bağlıysa çizilir; yalnız sefersiz kayıt varsa satır eskisi gibi kalır. En çok iki rozet ve "+n" gösterilir; `grid-seferleri` R varsa rozet sefer detayına bağlantıdır. Rozet satırın kilit, seçim ve işlem kararlarına katılmaz.

Kaynak: [GridSevkKaydiKurali.cs](../../3K.Core/Models/GridSevkKaydiKurali.cs), [GridSeferModelleri.cs](../../3K.Core/Models/GridSeferModelleri.cs), [GridSeferEnumlari.cs](../../3K.Core/Enums/GridSeferEnumlari.cs), [GridSahaBekleyenKurali.cs](../../3K.Core/Models/GridSahaBekleyenKurali.cs), [IGridSevkBaglami.cs](../../3K.Core/Interfaces/IGridSevkBaglami.cs), [GridSeferCommands.cs](../../3K.Application/Features/GridSeferIslemleri/Commands/GridSeferCommands.cs), [GridIrsaliyeCommands.cs](../../3K.Application/Features/GridSeferIslemleri/Commands/GridIrsaliyeCommands.cs), [GridSeferQueries.cs](../../3K.Application/Features/GridSeferIslemleri/Queries/GridSeferQueries.cs), [GridSeferValidators.cs](../../3K.Application/Features/GridSeferIslemleri/Validators/GridSeferValidators.cs), [GridSeferGorunurlugu.cs](../../3K.Application/Features/GridSeferIslemleri/GridSeferGorunurlugu.cs), [RequestMenuPermissionResolver.cs](../../3K.Application/Common/RequestMenuPermissionResolver.cs), [GridUcKSevkPartisiKurali.cs](../../3K.Application/Common/GridUcKSevkPartisiKurali.cs) (`SevkPartiTuru`), [GridSevkIslemi.cs](../../3K.Application/Features/GridIslemleri/Services/GridSevkIslemi.cs), [GridDurumGuncelleCommandHandler.cs](../../3K.Application/Features/GridIslemleri/Commands/GridDurumGuncelleCommandHandler.cs), [GridTopluSevkCommandHandler.cs](../../3K.Application/Features/GridIslemleri/Commands/GridTopluSevkCommandHandler.cs), [GetGridUrunlerQueryHandler.cs](../../3K.Application/Features/GridIslemleri/Queries/GetGridUrunlerQueryHandler.cs), [GetUcKUrunlerQueryHandler.cs](../../3K.Application/Features/UcKIslemleri/Queries/GetUcKUrunlerQueryHandler.cs), [CekiSatirlariSilCommand.cs](../../3K.Application/Features/CekiIslemleri/Commands/CekiSatirlariSilCommand.cs), [GridSevkKaydiInterceptor.cs](../../3K.Infrastructure/Data/Interceptors/GridSevkKaydiInterceptor.cs), [GridSevkKaydiUzlastirici.cs](../../3K.Infrastructure/Services/GridNakliye/GridSevkKaydiUzlastirici.cs), [GridSevkKaydiOkumaVeKapatma.cs](../../3K.Infrastructure/Services/GridNakliye/GridSevkKaydiOkumaVeKapatma.cs), [GridSeferService.cs](../../3K.Infrastructure/Services/GridNakliye/GridSeferService.cs), [GridSevkBaglami.cs](../../3K.Infrastructure/Services/GridNakliye/GridSevkBaglami.cs), [ProjeSilmeService.cs](../../3K.Infrastructure/Services/ProjeSilmeService.cs), [GridSeferleriController.cs](../../3K_API/Controllers/GridSeferleriController.cs), [20261127_02_Grid_Seferleri.sql](../../scripts/database/bekleyen/20261127_02_Grid_Seferleri.sql); ön yüz `_onyuz/src/app/features/grid-nakliye/` (`grid-seferleri`, `grid-sefer-detay`, `grid-sefer-duzenle`), `_onyuz/src/app/shared/components/grid-sefer-rozeti/`.

<a id="grid-sefer-irsaliyesi"></a>

### 7.21. Grid Nakliye: irsaliye, Grid Sahası'ndan irsaliye oluşturma, sonradan ek ve raporlar (28.11.2026; Faz 5 ile 03.12.2026'da güncellendi)

Her Grid seferinin bir irsaliyesi vardır; Faz 5'ten beri sefer irsaliyeyle doğar (GN-14). İrsaliye, seferin araç yükünü gösteren sistem içi sevk belgesidir (PDF) ve Grid'in irsaliye programına aktarılan kalem Excel'idir; resmi e-İrsaliye değildir. Grid Sahası'nda personel istediği projelerden ürünleri bir sepete seçer (kısmi miktar girebilir), araç ve şoför seçer ve "İrsaliye oluştur" der: tek bir hepsi-ya-hiçbiri komutu her kalemi tekil Grid sevk kurallarıyla sevk eder, irsaliyesiz sevk kayıtlarını bağlar ve otomatik numaralı irsaliyeyi açar (GN-40, GN-41). Unutulan ürün, irsaliye numarası değişmeden, çıkıştan sonraki 30 gün içinde mevcut irsaliyeye eklenir; revizyon numarası artar (GN-30–GN-32). Grid/3K sayaç kuralları değişmedi (GN-21); irsaliye Grid'e gelen adedi asla değiştirmez. Şema: `scripts/database/bekleyen/20261128_01_Grid_Irsaliye.sql` (README sıra 42; numara, revizyon, geri alma anı, `grid-sefer-irsaliye` izni) ve `scripts/database/bekleyen/20261203_01_Grid_Irsaliye_Sahadan.sql` (README sıra 44; tekrar anahtarı, eklendiği revizyon, `GridIrsaliyeEkleri`, Yükleniyor sefer geçişi; izin eklemez).

**GN-29 — İrsaliye numarası ve tarihi irsaliye oluşturulduğu anda verilir; numara değişmez (28.11.2026; 03.12.2026).** `POST api/grid-seferleri/irsaliye` (GN-41).
- **Biçim:** `IrsaliyeNo` = `IRS-{yıl}-{sıra:D6}` (ör. `IRS-2026-000001`, 15 karakter; kolon en çok 20). Yıl oluşturma anının `TurkeyTime` yılıdır. Sıra o yılın en büyük irsaliye numarasından devam eder, yıl değişince 1'den başlar. Sefer numarası (`GS-…`) ve biçime uymayan değer sırayı etkilemez. `IrsaliyeTarihi` = `CikisTarihi` = oluşturma anı, `IrsaliyeRevizyonNo` = 0. Sefer ve irsaliye numarası aynı işlemde üretilir (Faz 2/3'te numara yola çıkışta veriliyordu).
- **Eşzamanlılık:** Numara benzersizdir (`IX_GridSeferleri_IrsaliyeNo`, boşlar hariç kısmi indeks). İrsaliye komutları kayıt tablosu kilidiyle sıraya girer (GN-41); başka bir yazıcıyla yarışta aynı numara okunursa irsaliye benzersiz indekste bekler, öteki commit edince 409 alır ("İrsaliye numarası aynı anda oluşturulan başka bir irsaliyeyle çakıştı; tekrar deneyin.") ve hiçbir şey yazmaz; tekrar denemede sıradaki numarayı alır.
- **Kısıt (betik 44):** `CK_GridSeferleri_Irsaliye`: numara ve tarih birlikte dolar; Yolda seferde numara her zaman vardır, Yükleniyor seferde hiç yoktur, İptal seferde olabilir (etkin kaydı kalmayan irsaliye iptal edilince numara silinmez, GN-17). `CK_GridSeferleri_IrsaliyeRevizyonNo`: revizyon ≥ 0. Ayrı bir "irsaliye no" ucu yoktur.
- **Betik 42 (tarihçe):** Numarası boş Yolda seferlere çıkış tarihi sırasıyla (eşitlikte kimlik sırasıyla), çıkış yılına göre numara verdi; tarih çıkış tarihidir (boşsa oluşturma), revizyon 0. Dolu numara tekrar çalıştırmada değişmez.
- **Betik 44 geçişi (yalnız yerel/test; canlıda Faz 2 alınmadığı için Yükleniyor sefer yoktur):** Etkin (Geri Alındı olmayan) kaydı olan Yükleniyor sefer Yolda olur (çıkış = betik anı) ve betik 42'nin kuralıyla numara alır. Kalan Yükleniyor seferler (kaydı olmayan ya da yalnız Geri Alındı kaydı olan) İptal olur, gerekçe "Faz 5 geçişi: manuel sefer kaldırıldı". İrsaliye numaralı seferde sonradan eklenmemiş kayıtların `EklendigiRevizyonNo`'su 0 olur; Faz 3'te sonradan eklenmiş kayıtlarınki boş kalır (tahmin edilmez). Tekrar çalıştırma hiçbir şeyi değiştirmez. Betik 44 yeni API'den önce uygulanır; Faz 2/3 API'si ile birlikte çalıştırılmaz (README).
- Sefer listesi, detayı, eklenebilir listesi ve irsaliye yanıtları `irsaliyeNo`, `irsaliyeTarihi` ve `irsaliyeRevizyonNo` taşır.

**GN-30 — Mevcut irsaliyeye yalnız çıkıştan sonraki 30 gün içinde ve yalnız yola çıkmış seferde ek yapılır (28.11.2026; 03.12.2026).**
- **Kural** (`GridIrsaliyeKurali.EkDurumu`): Yolda sefere `CikisTarihi + 30 gün ≥ TurkeyTime.Now` iken eklenir. Sınır saat bazlıdır ve dahildir: 01.11.2026 09:30'da çıkan sefere 01.12.2026 09:30'a kadar eklenir. Çıkış tarihi boş Yolda sefer eklemeye kapalıdır.
- **Ret (409, `GridIrsaliyeKurali.EkRetMesaji`):** Süresi geçmiş Yolda sefer "İrsaliye 30 günden eski; yeni irsaliye oluşturun.", İptal sefer "Sefer iptal edilmiş; irsaliyeye ekleme yapılamaz.", Faz 5 öncesinden kalmış Yükleniyor sefer "Bu seferin irsaliyesi yok; ekleme yapılamaz." alır. Faz 3'te Yükleniyor sefere her zaman eklenirdi; Faz 5'te Yükleniyor sefer üretilmez.
- **Eklenebilir listesi** (`GET api/grid-seferleri/eklenebilir`, `grid-seferleri` W): Yolda, irsaliye numaralı ve çıkışı ek süresi içindeki seferler; en yeni çıkış önce (eşitlikte kimlik azalan), en çok 100 (`GridIrsaliyeKurali.EklenebilirSeferEnFazla`). Her seçenek `{ id, seferNo, irsaliyeNo, irsaliyeRevizyonNo, aracPlaka, soforAdSoyad, cikisTarihi, version }` taşır; `irsaliyeNo` ve `cikisTarihi` boş olmaz, plaka gösterim biçimindedir, `version` ek isteğinde aynen gönderilir. Liste süzgeci kuralla aynı sınırı kullanır (`EkSuresiBaslangici`).
- Ön yüz aynı 30 günü istemci saatiyle yaklaşık uygular; kesin karar sunucunundur, sınırda 409 dönebilir.

**GN-31 — Mevcut irsaliyeye ek tek işlemde bir revizyondur; eklenenler eklendiği revizyonla işaretlenir (28.11.2026; 03.12.2026).** `POST api/grid-seferleri/{id}/irsaliyeye-ekle`, gövde `{ islemAnahtari, kalemler: [{ cekiSatiriId, miktar }], kayitIdler, version }`, yanıt `GridSeferDetayi`. İzin GN-18'dedir.
- **Önce sefer:** Tablo ve satır kilitlerinden ve tekrar anahtarı denetiminden sonra, satırlara dokunmadan önce sefer satırı `FOR UPDATE` okunur. Sefer yoksa 404. `version` uyuşmazsa 409 ("Kayıt başka bir kullanıcı tarafından değiştirildi…"). GN-30'a uymayan sefer 409. `version` 0 ise doğrulayıcı 400 verir.
- **Revizyon:** Kaç kalem ya da kayıt eklenirse eklensin `IrsaliyeRevizyonNo` bu işlemde bir artar; seferin güncelleme tarihi yazılır (sürüm değişir). Her ek `GridIrsaliyeEkleri`'ne bir satır yazar (sefer, tekrar anahtarı, istek özeti, oluşan revizyon, ekleyen kullanıcı); numarasız revizyon logu yazılmaz. İrsaliye numarası değişmez.
- **İşaret:** Eklenen yeni sevk kayıtları ve bağlanan irsaliyesiz kayıtlar `IrsaliyeSonrasiEklendi = true`, `SefereEklenmeTarihi` = işlem anı, `SefereEkleyenKullaniciId` = işlemi yapan ve `EklendigiRevizyonNo` = yeni revizyon taşır. Kısıt `CK_GridSevkKayitlari_IrsaliyeSonrasi`: sonradan eklenmiş kayıt bir sefere bağlıdır ve eklenme anını taşır; `CK_GridSevkKayitlari_EklendigiRevizyonNo`: değer varsa ≥ 0 ve kayıt seferlidir.
- **Kalem ve kayıt kuralları** oluşturmayla aynıdır (GN-40, GN-41): hepsi ya da hiçbiri, satır/kayıt bazında `issues` ile 409, en çok 200 kalem + 200 kayıt, her kalem tekil Grid sevkiyle.
- **Tekrar anahtarı:** Aynı `islemAnahtari` ile aynı kullanıcı ve aynı gövde (sefer, sürüm, kalemler, kayıtlar) ikinci kez eklemez; seferin güncel detayı döner (revizyon yeniden artmaz). Farklı gövde ya da başka kullanıcı 409 ("İşlem anahtarı farklı bir irsaliye isteği için kullanılmış."). Eşzamanlı aynı anahtar benzersiz indeksten (`IX_GridIrsaliyeEkleri_IslemAnahtari`) yakalanır ve aynı kurala döner.
- **Grid/3K değişmez:** Ek yapılan satırın sonucu, sayaçları ve hareket açıklaması tekil Grid sevkiyle aynı mutlak miktarı alan ikizle aynıdır (GN-21).

**GN-32 — Kesilmiş irsaliye her içerik değişikliğinde bir revizyon alır; artış işlem başına birdir, teslim revizyon değildir (28.11.2026; 03.12.2026).**
- **Ne zaman:** İlk kesimde revizyon 0'dır. Yolda seferde aşağıdakilerden biri olursa `IrsaliyeRevizyonNo` bir artar ve seferin güncelleme tarihi yazılır (sürüm değişir):
  - mevcut irsaliyeye ek (GN-31; iz `GridIrsaliyeEkleri` satırıdır);
  - araç ya da şoför değişikliği (GN-15);
  - var olan kaydın miktar değişimi (aynı partide azalış, G-031);
  - kaydın Geri Alındı olması ya da Geri Alındı'dan çıkması (Gelmedi, İptal, Siparişte, Grid sıfırlama gibi parti temizliği; GN-25);
  - satır silmede (`GridSevkKaydiKapatici`) ve proje silmede (`ProjeSilmeService`) teslimsiz kaydın Geri Alındı olarak kapanması.
- **Artış birimi:** Sefer başına bir commit sonrası uzlaştırmada (500 satırlık parçalar boyunca), bir ek işleminde, bir düzenlemede ve bir silme kapanışında en çok bir artış olur; kaç kayıt değişirse değişsin. Bir irsaliye komutu yeni parti açarken başka bir seferin eski parti kaydının içeriğini değiştirirse o seferin revizyonu da aynı kuralla artar; komutun kendi seferinin revizyonunu komut yönetir.
- **Revizyon sayılmaz:** Teslim dağıtımı ve teslim durumu (3K Tam/Eksik Geldi; Teslim Alındı, Eksik Teslim, Teslim Alınmadı), parti kapanışı, kısmen teslim alınmış kaydın silmede Eksik Teslim kapanması ve açıklama düzenlemesi. Yükleniyor ve İptal seferde revizyon artmaz.
- İçerik değişikliği revizyonu ek süresinden bağımsızdır: 30 günü geçmiş Yolda seferde de azalış ya da geri alma revizyon alır (ek yapılamaz, GN-30).
- **İz:** Uzlaştırma, silme kapanışı ve araç/şoför düzenlemesi numarasız Information yazar: "Grid sefer irsaliyesi revize edildi: sefer {Id}, {K} kayıt, yeni revizyon {N}, kullanıcı {Id}." Proje silmede kullanıcı silen kullanıcıdır; düzenlemede kayıt sayısı 0'dır. Revizyon geçmişi ayrıca tutulmaz: kısmi azalış irsaliyede güncel miktarla ve artmış revizyonla görünür. Hangi kalemin hangi ekle girdiği `EklendigiRevizyonNo`'dadır (GN-42).

**GN-33 — Geri alma anı saklanır; irsaliyede kesimden sonra geri alınan kalemler ayrı bölümdedir (28.11.2026; 03.12.2026).**
- **`GeriAlinmaTarihi`:** Kayıt Geri Alındı'ya geçtiği an yazılır, Geri Alındı'dan çıkınca boşalır, durumu değişmeyen yazımda (ör. sonradan parti kapanışı) korunur (`GridIrsaliyeKurali.GeriAlinmaTarihi`). Uzlaştırma, irsaliye komutu, satır silme ve proje silme aynı kuralı kullanır. Betik 42 var olan Geri Alındı kayıtları bir kez son yazım anıyla (`UpdatedDate`, yoksa `CreatedDate`) doldurur.
- **Bölüm:** "İrsaliye kesildikten sonra geri alınan kalemler". Seferin Geri Alındı kayıtlarından irsaliyede yer almış olanlar girer: kayıt `CreatedDate` ≤ `IrsaliyeTarihi` olmalı, ya da sonradan eklenmiş olmalı, ya da `EklendigiRevizyonNo` dolu olmalı (Faz 5: irsaliyeyle aynı işlemde yazılan kaydın oluşturma anı kesimden milisaniyeler sonra olabilir) ve geri alma anı kesimden sonra olmalıdır (`GridIrsaliyeKurali.KesimSonrasiGeriAlindi`). Kalemler son miktarlarıyla yazılır, genel toplama girmez. Kesimden önce geri alınmış kayıt, partisi kesimden sonra kapansa da bölüme girmez.
- İrsaliye gövdesinde Geri Alındı kayıt yoktur. İrsaliye kalemleri Excel'inde de Geri Alındı kayıt yoktur (GN-42).

**GN-34 — İrsaliyesiz sevk kaydı yolda, partisi açık ve projeli sefersiz kayıttır; Grid Sahası'nda listelenir ve irsaliyeye yalnız sefer bağıyla eklenir (28.11.2026; 03.12.2026).**
- **Tanım (tek yer, `GridIrsaliyeKurali.IrsaliyesizKayitIfadesi`):** `GridSeferiId` boş, `Durum` = Yolda, `TeslimAlinanMiktar` = 0, `PartiKapandi` = false ve `ProjeId` dolu. Grid ürünler ekranındaki tekil/toplu sevkin kayıtları (GN-20) ve Faz 2/3'ten kalan sefersiz kayıtlar böyle doğar. 3K'nın teslim aldığı, eksik kapanan, teslim almadığı, geri alınan, partisi kapanmış ve projesi silinmiş kayıt irsaliyesiz değildir: listede ve sayıda yer almaz, irsaliyeye eklenemez. 3K'ya kısmen ulaşmış kayıt da (açık partide Yolda kalır ama teslim alınanı > 0; araç 3K'ya varmıştır) irsaliyesiz değildir (03.12.2026 ek kararı).
- **Grid Sahası listesi** (`GET api/grid/saha/irsaliyesiz-sevkler?arama&sayfa&boyut`, `grid-saha-gorunumu` R): Bütün proje tipleri (G-111; Grid R görünürlük sınırı uygulanmaz), en yeni sevk önce (eşitlikte kimlik azalan), sunucuda sayfalı (`SayfaKurali`); arama proje no, barkod ve ürün açıklamasında (en çok 100 karakter, doğrulayıcı ve servis 400; joker karakterler düz metin). Yanıt `SayfaliSonuc<GridSevkKaydi>`.
- **Ürün listesi alanları** (`GET api/grid/saha/urunler`): Her satır `irsaliyesizYoldaMiktar` (irsaliyesiz kayıtların toplam miktarı) ve `irsaliyesizKayitIdler` (kimlik sırasıyla; yoksa boş dizi) taşır; ön yüz bunları irsaliye isteğinin `kayitIdler`'ine koyar. Yeni kapsam `irsaliyesiz`: "Tümü" kapsamındaki satırlardan irsaliyesiz kaydı olanlar (G-113). Özet `irsaliyesizSevkSayisi` bütün tiplerdeki irsaliyesiz kayıt sayısıdır. Kayıt tablosu yoksa sayı 0 döner ve uyarı loglanır.
- **Bağlama (irsaliye ve ek komutunda):** Kayıtlardan biri yoksa ("Sevk kaydı bulunamadı.") ya da irsaliyesiz değilse ("Sevk kaydı irsaliyeye eklenemez: başka bir irsaliyede, 3K'da (kısmen de olsa) teslim alınmış, kapanmış ya da geri alınmış; listeyi yenileyin.") kayıt bazında engelle 409 döner ve hiçbir şey yazılmaz (GN-41). Projesi silinmiş ya da olmayan kayıt kimliği yetki aşamasında 403 alır (GN-18). Yazım yalnız `GridSeferiId`, `SefereEklenmeTarihi`, `SefereEkleyenKullaniciId`, `EklendigiRevizyonNo` ve ekte `IrsaliyeSonrasiEklendi`'dir; miktar, durum, teslim, parti ve satırın Grid/3K sayaçları değişmez. Aynı satırın aynı partisindeki diğer kayıtlar etkilenmez. Yazım anında kayıt kilit altında yeniden denetlenir (aradan bağlanmışsa 409).
- **Yeni sevki engelli satır** (ör. "Önceki sevk 3K'da işlemde") yalnız irsaliyesiz kaydıyla irsaliyeye girebilir; aynı satır kalem olarak gelirse satırın engeliyle 409 alır.
- **Eşzamanlılık:** Aynı irsaliyesiz kaydı aynı anda bağlayan iki irsaliye kayıt tablosu kilidiyle sıraya girer; biri kazanır, öteki 409 alır ve hiçbir şey yazmaz.
- Faz 3'teki sefer ekranından bağlama (`baglanabilir-kayitlar`, `kayit-bagla`; açılıştan en çok 1 gün önceki sevk sınırı, görünür tip sınırı, 400 mesajı) kaldırıldı. Seferden kayıt çıkarma ve kaydı seferden sefere taşıma yoktur.

**GN-35 — İrsaliye PDF'i ayrı izin ister, aracın tamamını gösterir; şoförün tam TC kimlik numarası yalnız bu belgededir (28.11.2026).** `GET api/grid-seferleri/{id}/irsaliye`.
- **İzin:** `grid-sefer-irsaliye` R **ve** `grid-seferleri` R birlikte gerekir (`MenuPermissionMatch.All`). Biri tek başına (sefer ekranı W dahil) 403'tür. Düğüm: Id 5272, kod `grid-sefer-irsaliye` (`YetkiKodlari.GridNakliye.GridSeferIrsaliye`), üst düğüm `grid-seferleri` (5271), rota yok, `MENU.GRID_SEFER_IRSALIYE` ("Sefer İrsaliyesi (TC içerir, tüm proje tipleri)"), ikon `ri-file-text-line`. Betik 42 yalnız Admin rolüne W verir. Onaya bağlanmaz. Yanıt `Result<DosyaIcerigi>` olduğu için dışa aktarım hız sınırına kendiliğinden girer.
- **Görünürlüğü aşar:** Proje tipi sınırı (GN-19) uygulanmaz. Belge aracın bütün etkin yüküdür; kullanıcının Grid R'si olmayan tiplerin kalemleri de yazılır. Bu yüzden izin yalnız aracın bütün yükünü görmesi gereken rollere verilir.
- **Durum:** Yalnız Yolda sefer için alınır. Yükleniyor ya da İptal sefer (numarası olsa da) 409 alır ("İrsaliye yalnız yola çıkmış sefer için alınır."); olmayan sefer 404 alır. Sorgu durum ve sürüm değiştirmez.
- **Anlık görüntü:** Sefer, kalemler, geri alınanlar ve şoförün şifreli kimliği tek salt okunur REPEATABLE READ transaction'da okunur. Aynı anda uzlaştırılan ek ya da azalış belgeyi yarım değiştirmez; revizyon numarası ile kalemler tutarlı kalır.
- **TC:** Numara yalnız bu uçta `ISoforKimlikKoruyucu` ile çözülür ve yalnız PDF'e yazılır. JSON yanıtına, loga, hata mesajına, hareket kaydına ve irsaliye kalemleri Excel'ine (GN-42) girmez. Kimliği silinmiş şoförde "Kayıtlı değil", çözülemeyen değerde "Okunamadı" yazılır. Numara seferde saklanmaz, indirme anındaki şoför kartından okunur. Ad soyad ise seferdeki kopyadır (GN-14). Kart sonradan değiştiyse eski seferin irsaliyesi kartın güncel numarasını yazar.
- **İz ve önbellek:** Her hazırlanış numarasız bir Warning yazar (sefer Id, kullanıcı Id; şoför adı, numara ya da şifreli değer yok). Yanıt `Cache-Control: no-store` taşır (yalnız bu uç).
- **Dosya adı:** `Irsaliye_{IrsaliyeNo}_{yyyyMMdd_HHmmss}.pdf` (`TurkeyTime`).

**GN-36 — İrsaliye PDF'inin içeriği sabittir; belge resmi e-İrsaliye değildir (28.11.2026).**
- **Sayfa:** A4 dikey, ortak rapor başlık bandı. Başlık "SEVK İRSALİYESİ"; alt başlıkta irsaliye no, N > 0 ise "· Rev. N". Sağda belge tarihi (indirme anı) ve sefer no yazılır.
- **Bilgi tablosu:** İrsaliye no, İrsaliye tarihi, Revizyon ("Rev. N", yalnız N > 0), Sefer no, Araç plakası (gösterim biçimi "34 ABC 123"), Şoför (ad soyad kopyası), Şoför TC kimlik no (GN-35), Çıkış yeri "Grid sahası", Varış yeri "3K". Dorse, firma unvanı, adres, vergi no ve imza alanı yoktur. N > 0 ise turuncu bir not belgenin ilk kesimden sonra değiştiğini, sonradan eklenenlerin işaretli ve geri alınanların sonda olduğunu söyler.
- **Kalemler:** Proje proje (proje no sırasıyla) yazılır. Proje başlığında proje no ve müşteri vardır; proje silinmişse müşteri "-" olur. Proje içinde doğal sandık no, sevk tarihi ve kayıt sırası uygulanır (R-04). Sütunlar: #, BARKOD (metin; çizgi barkod yok), ÜRÜN AÇIKLAMASI (çeki açıklamasının Türkçe satırı), SANDIK NO, MİKTAR, BİRİM. Sonradan eklenen kalemin ürün hücresinde "Sonradan eklendi gg.aa.yyyy ss:dd" yazar (eklenme anı; yoksa sevk tarihi). Geri Alındı kayıtlar gövdede yoktur.
- **Toplamlar:** Proje toplamı ve genel toplam birim başınadır, ör. "3 kalem · 11 Adet, 2,5 Metre"; kalem yoksa "0 kalem". Kalem sayısı farklı çeki satırıdır; satırı silinmiş kayıt ayrı kalemdir.
- **Sonda** GN-33 bölümü yer alır: proje no, barkod, ürün, sandık, son miktar, birim.
- **Altbilgi:** "Bu belge 3K sistem içi sevk belgesidir; resmi e-İrsaliye değildir." ve "Sayfa N / M".

**GN-37 — Sefer raporu TC'siz, her durumda ve görünürlük kuralıyla alınır (28.11.2026).** `GET api/grid-seferleri/{id}/rapor`, `grid-seferleri` R.
- **Kapsam:** Yükleniyor, Yolda ve İptal seferde alınır; olmayan sefer 404 alır. A4 yataydır. Başlık "Grid Sefer Raporu", sefer no ve durum etiketidir. Bilgi tablosu: sefer no, durum, irsaliye no (N > 0 ise "· Rev. N"), irsaliye tarihi, plaka, şoför, oluşturma (tarih · açan), çıkış (tarih · çıkaran), açıklama ve toplam. TC kimlik numarası yoktur.
- **Kalemler:** İrsaliye sütunlarına ek olarak TESLİM ALINAN, DURUM (etiket, ör. "Teslim Alındı"; enum adı yazılmaz), SEVK EDEN ve SEVK TARİHİ vardır. Sonradan eklenen işareti irsaliyedeki gibidir. Etkin kalem yoksa "Seferde gösterilecek etkin kalem yok." yazar.
- **Geri alınanlar:** Görünür tiplerin bütün Geri Alındı kayıtları (kesim anından bağımsız) ayrı "Geri alınan kayıtlar (sefer toplamlarına girmez)" bölümündedir.
- **Görünürlük (GN-19):** Kalemler yalnız kullanıcının Grid R'si olan tiplerdendir. Görünmeyen etkin kayıtların yalnız sayısı yazılır ("… kalem bu raporda yoktur; toplamlara dahil değildir"); raporun toplamları görünen kalemlerdir.
- Altbilgi "3K – Grid Sefer Raporu | {sefer no}" ve sayfa no'dur. Dosya adı `Grid_Sefer_{SeferNo}_{yyyyMMdd_HHmmss}.pdf`. Önbellek başlığı eklenmez.

**GN-38 — Dönem raporu liste süzgeçleriyle en çok 1000 sefer verir; PDF özet, Excel dökümdür (28.11.2026; 03.12.2026).** `GET api/grid-seferleri/rapor/{format}`; sorgu `durum, baslangic, bitis, arama`; `grid-seferleri` R.
- **Biçim:** `pdf` ya da `excel` (`xlsx` de kabul edilir, harf duyarsız). Başka değer 400 alır ("Rapor biçimi pdf veya excel olmalıdır.").
- **Süzgeç** sefer listesiyle aynıdır (GN-19): durum, oluşturma günü aralığı, sefer no / irsaliye no / plaka / şoför araması ve yalnız görünür tiplerde proje no araması; 400'ler de aynıdır. Seferler en yeni öncedir, sayfasızdır.
- **Sınırlar:** Süzgece uyan sefer yoksa 404 döner ("Seçilen süzgeçlere uyan sefer bulunamadı."). 1000'den fazlaysa 400 döner ("Süzgece uyan N sefer var; bir raporda en çok 1000 sefer olabilir. Süzgeci daraltın.").
- **Sayılar** araç yükünün tamamıdır (görünmeyen tipler dahil, etkin kayıtlar). Kalem dökümü yalnız görünür tiplerdendir; görünmeyen etkin kayıt sayısı rapor notunda yazılır. TC yoktur. Rapor başlığındaki süzgeç özeti kullanıcının yazdığı arama metnini içerir (ör. "01.11.2026 – 28.11.2026 · Durum: Yolda · Arama: PA-500").
- **PDF** (A4 yatay) kalem okumaz. İçerik: süzgeç özeti; özet kutuları (Sefer, Araç, Kalem, Toplam miktar, Teslim alınan); araç (plaka) özeti ve şoför özeti (sefer, kalem, miktar, teslim alınan, ilk ve son sefer; en çok seferden aza); sefer tablosu (sefer no, irsaliye, durum, plaka, şoför, oluşturma, çıkış, proje, kalem, miktar, teslim alınan, yolda; toplam satırı).
- **Excel** sayfaları (Faz 5'ten beri beş sayfa):
  - Seferler: Sefer no, İrsaliye no, Rev., Durum, Plaka, Şoför, Oluşturma, Çıkış, Proje sayısı, Kalem sayısı, Toplam miktar, Teslim alınan, Yolda kalem.
  - Projeler (Faz 5): Proje no, Müşteri, Sefer (irsaliye) sayısı, Kalem sayısı, Toplam miktar, Teslim alınan, İlk sevk, Son sevk. Kalem dökümüyle aynı kümeden (görünür, etkin kalemler, ilk 50.000) proje no sırasıyla hesaplanır; kalem sayısı farklı çeki satırıdır, müşteri projeden gelir (silinmişse "-").
  - Araçlar ve Şoförler: ad, Sefer sayısı, Kalem sayısı, Toplam miktar, Teslim alınan, İlk sefer, Son sefer.
  - Kalemler: Sefer no, İrsaliye no, Rev., Proje no, Barkod, Ürün, Sandık, Parti, Miktar, Birim, Teslim alınan, 3K teslim durumu, Sonradan eklendi (Evet/Hayır), Eklendiği rev., Sevk eden, Sevk tarihi. Geri Alındı kayıtlar da yazılır.
  - Her sayfada 1. satır başlık, 2. satır süzgeç, 3. satır rapor tarihi ve not, 5. satır sütun başlıklarıdır.
- **Kalem sınırı:** Kalemler en çok 50.000 satırdır (en yeni seferden başlayarak). Aşarsa ilk 50.000 kalem yazılır ve "Kalemler" sayfasının ilk satırı "(İlk 50.000 kalem; süzgeci daraltın)" der.
- Dosya adı `Grid_Sefer_Donem_Raporu_{yyyyMMdd_HHmmss}.pdf` ya da `.xlsx`.

**GN-39 — Ön yüzde irsaliye Grid Sahası'ndan oluşturulur; Grid Seferleri ekranı raporlama ve takip içindir (28.11.2026; 03.12.2026).**
- **Grid Sahası (`/grid-saha`):** Ürünler sekmesinde satır seçimi yalnız `grid-seferleri` W ile vardır. Seçilebilir satır: `irsaliyeyeGirebilirMiktar > 0` ya da irsaliyesiz kaydı olan; engelli satırda kutu kapalıdır ve neden ipucuyla gösterilir. Kapsam düğmelerine "irsaliyesiz" eklendi; "Yoldaki irsaliyesiz sevkler" görünümü GN-34 listesini gösterir ve kayıtlar sepete eklenebilir.
- **Seçim sepeti:** Sayfalar ve süzgeçler arasında korunur, sayfa yenilenince boşalır. Satır başına miktar düzenlenir (varsayılan girebilir miktarın tamamı; > 0 ve ≤ girebilir; ondalık). İrsaliyesiz kaydı olan satırda "Yoldaki irsaliyesiz … de eklensin" seçeneği `irsaliyesizKayitIdler`'i isteğe koyar. Sınır sunucuyla aynıdır: en çok 200 ürün ve 200 kayıt (`IRSALIYE_SINIRI`).
- **İrsaliye penceresi:** Araç ve şoför seçimi (`secenekler`), açıklama, kalem özeti ve onay. Başarıda irsaliye no, "Excel indir", izin varsa "PDF indir" ve sefer detayı bağlantısı. 409/400'de satır bazında engel listesi gösterilir ve sepette ilgili satırlar işaretlenir; 403'te Grid Sahası verisi yenilenir, artık bulunmayan sepet satırları "bulunamadı" işaretlenir.
- **Mevcut irsaliyeye ekle:** `eklenebilir` listesinden seçim ve "geri alınamaz, Rev. N+1" onayı; başarıda "Bu ekin Excel'i" (revizyon) ve "Tüm kalemler Excel'i".
- **Grid Seferleri (`/grid-seferleri`):** "Yeni sefer", "Yola çıktı" ve "Sevk kaydı bağla" kaldırıldı; bilgi metni "Seferler Grid Sahası'nda irsaliye oluşturulunca açılır. Bu ekran raporlama ve takip içindir." Detayda irsaliye Excel'i (tümü) ve `ekRevizyonlari` için "Rev. N ekleri", irsaliye PDF'i (`grid-sefer-irsaliye` R), sefer raporu, düzenleme (araç/şoför değişince revizyon uyarısı) ve etkin kaydı yokken iptal vardır. Liste ve dönem raporu Faz 3'teki gibidir (GN-38).
- **Grid ürünler ekranı:** Sefer seçimi kaldırıldı (GN-28); satır rozeti kalır.
- İndirme 429 alırsa bekleme mesajı gösterilir. Hata metnindeki 11 haneli diziler ekrana yazılmaz (maskelenir).

**GN-40 — "İrsaliyeye girebilir miktar" tek kuraldır: mevcut tekil Grid sevk kurallarıyla şimdi sevk edilebilecek, Grid'de bekleyen miktar (03.12.2026).** `GridIrsaliyeGirebilirKurali.Hesapla` (saf kural; Grid Sahası okuması ve irsaliye komutunun ön denetimi aynı fonksiyonu ve aynı girdi okuyucusunu, `GridIrsaliyeSatirOkuyucu`, kullanır). Kural sevki gevşetemez: komut her kalemi ayrıca tekil Grid sevkinin kendisiyle uygular (GN-41).
- **Engeller (tekil sevkle aynı sıra; engel varsa girebilir 0):** satır aktif saha tamamlamasına bağlı ("Ürün sahaya aktarılmış; işlem saha projesinde yürütülür."), sevk edilmiş sandıkta ("Ürün sevk edilmiş bir sandıkta."; G-013), Grid durumu Tam Geldi, Eksik Geldi ya da Trafo Sevk değil (Grid İptal, Grid Kapandı, Gelmedi, Bekliyor; "Ürün Grid'de teslim alınmamış ya da Grid'de sonuçlanmış …"), 3K işlem yapmış ve devam kararı yok ("Önceki sevk 3K'da işlemde." parti hâlâ teslim edilebilirken, değilse "3K tarafında işlem yapılmış; yeni sevk partisi açılamaz."), kalite "Tadilatta" (G-014).
- **İrsaliye Grid'e gelen adedi değiştirmez:** Tekil komut satırın Grid durumunu yeniden uygularken Grid'e geleni ya da Trafo payını değiştirecekse satır girmez ve "Grid'e gelen miktar çeki miktarıyla uyumsuz; Grid ekranından düzeltin." engeli alır: Tam Geldi satırı yalnız `GridGelenAdet` = `IstenenAdet` ve `TrafoSevkAdet` = 0 ise (çeki revizyonu istenen adedi Grid durumuna dokunmadan değiştirebilir), Eksik Geldi satırı yalnız 0 < `GridGelenAdet` < `IstenenAdet` ve `TrafoSevkAdet` = 0 ise, Trafo Sevk satırı yalnız Grid'e gelen ve trafo payı tutarlıysa (> 0, toplamı istenen adedi aşmaz) girer.
- **Aynı partiye ek (3K işlem yapmamış; G-031):** Girebilir = `GridGelenAdet` − yoldaki açık parti (G-112 "yolda"); bu, Grid Sahası'ndaki "Grid'de bekleyen" miktardır (engel yoksa ikisi eşittir). Komut tekil sevke mutlak miktar gönderir: açık parti + eklenen (ör. 6 yolda, 4 eklenince 10). Hepsi yoldaysa girebilir 0'dır, engel yoktur.
- **Devam partisi (G-039–G-042):** Merkezi devam kararı yeni parti veriyorsa (yeniden sevk, parçalı devam, transfer telafisi) girebilir = min(devam kararının üst sınırı, Grid'de bekleyen); tekil sevke eklenen miktar gider. Devam hakkı olup Grid'de bekleyen 0 ise (ör. gelen adedin tamamı 3K'da olan transfer telafisi) ayrı engel döner (03.12.2026 ek kararı): "Grid'de bekleyen ürün yok; Grid ürünler ekranından sevk edip yoldaki irsaliyesiz kaydı ekleyin."
- **Eksik tamamlama devamı** satırı Tam Geldi'ye çekip Grid'e geleni yükselttiği için irsaliyeye kalem olarak giremez ("Eksik gelen ürünün tamamlanması Grid'e gelen adedi değiştirir; Grid ürünler ekranından sevk edip irsaliyesiz kaydı ekleyin."). Akış: önce Grid ürünler ekranından sevk edilir, sonra irsaliyesiz kayıt olarak eklenir (GN-34).
- **Kapasite (G-028):** Sandık tahsis kapasitesi üst sınırı daraltır (`GridUcKSevkPartisiKurali.YeniSevkTahsisUstSiniri`; mevcut kapasite doğrulamasıyla eşdeğerliği testle sabit); kapasite yeni sevki hiç karşılamıyorsa "Sandık tahsis kapasitesi yeni sevki karşılamıyor; sandık tahsislerini güncelleyin." engeli.
- **Miktar:** Kalem miktarı > 0, en çok 4 ondalık ve ≤ girebilir olmalıdır; aşarsa "Miktar, irsaliyeye girebilir miktarı (N) aşıyor." Kalan miktar Grid'de bekler.
- **Grid Sahası alanları** (`GET api/grid/saha/urunler`, yalnız sayfadaki satırlar): `irsaliyeyeGirebilirMiktar` (engelde 0) ve `irsaliyeEngeli` (boş ya da kısa Türkçe neden). Mevcut kapsamlar, sayılar ve sıralama değişmedi.

**GN-41 — İrsaliye oluşturma ve ekleme hepsi-ya-hiçbiri tek komuttur; her kalem tekil Grid sevkinin kendisiyle uygulanır (03.12.2026).** `POST api/grid-seferleri/irsaliye`, gövde `{ islemAnahtari, aracId, soforId, aciklama?, kalemler: [{ cekiSatiriId, miktar }], kayitIdler: number[] }`, yanıt `GridSeferDetayi`; ek için GN-31. İzin GN-18'dedir; onaya bağlanmaz (202 yok).
- **Seçim (400; doğrulayıcı ve handler aynı Core kuralını kullanır):** `islemAnahtari` boş olamaz ("İşlem anahtarı zorunludur."). En az bir kalem ya da kayıt, en çok 200 kalem ve 200 kayıt, kimlikler pozitif (`GridIrsaliyeKurali.SecimGecerli`, `KalemEnFazla` = `KayitEnFazla` = 200). Aynı satır ya da aynı kayıt iki kez seçilemez. Miktar > 0 ve en çok 4 ondalık. Sınır ölçümle seçildi: izole PostgreSQL'de (03.12.2026) 200 kalem ~1,6–1,9 sn, 300 kalem ~3,3 sn, 500 kalem ~8 sn sürdü (kod yorumu, `GridIrsaliyeKurali.KalemEnFazla`).
- **Sıra (tek Serializable transaction, `ExecuteAtomicAsync`):** (1) `lock_timeout` 5 sn ile kayıt tablosu `SHARE ROW EXCLUSIVE` kilitlenir (kendisiyle ve uzlaştırmanın yazma kilidiyle çakışır; iki irsaliye komutu sıraya girer), sonra kalemlerin ve bağlanacak kayıtların çeki satırları için danışma kilitleri (satır kimliği sırasıyla) alınır; (2) tekrar anahtarı yeniden denetlenir; (3) bütün kalemler GN-40, bütün kayıtlar GN-34 ile ön denetlenir; (4) her kalem `GridSevkIslemi.IrsaliyeKalemiSevkEtAsync` ile satırın bugünkü Grid durumu ve miktarları aynen, Sevk Edildi ve mutlak sevk miktarıyla sevk edilir (kilitler, devam kararı, G-031, kapasite, genel durum, süreç ve saha senkronu, hareket kaydı tekil sevkteki gibi); (5) sefer ve irsaliye açılır (GN-14, GN-29) ya da ek açılır (GN-31); (6) kayıtlar aynı transaction'da yazılır.
- **Engel (409 + `issues`):** Ön denetimde bir kalem ya da kayıt giremiyorsa hiçbir şey yazılmaz; gövde `{ message: "Seçilen kalemlerden bazıları irsaliyeye giremiyor; hiçbir şey kaydedilmedi.", issues: [{ cekiSatiriId?, kayitId?, mesaj }] }`. Ön denetimi geçen kalemi tekil sevk yine de reddederse işlem geri alınır ve aynı biçimde o satırın mesajıyla döner (tekil komutun 404'ü 409'a çevrilir). Var olmayan kimlikler yetki aşamasında 403'tür (GN-18); 409 yalnız var olan ama engelli ya da bayat kalemler içindir.
- **Kilit ve çakışma:** Tablo ya da danışma kilidi 5 sn içinde alınamazsa 409 ("Başka bir irsaliye işlemi sürüyor; birkaç saniye sonra tekrar deneyin. Hiçbir şey kaydedilmedi."). Sevk adımında Grid/3K satır kilitleri her zamanki gibi beklenir. Serileştirme çakışması (aynı satırları değiştiren eşzamanlı işlem) 409 ("İrsaliye sırasında seçilen ürünler ya da sevk kayıtları başka bir işlemle değişti; hiçbir şey kaydedilmedi. Listeyi yenileyip tekrar deneyin.").
- **Tekrar anahtarı:** `GridSeferleri.IslemAnahtari` (uuid, benzersiz kısmi indeks `IX_GridSeferleri_IslemAnahtari`) ve `IstekHash` (SHA-256; araç, şoför, kırpılmış açıklama, satır sırasıyla kalemler ve miktarları, sıralı kayıtlar; seçim sırasından bağımsız). Aynı kullanıcı ve aynı gövde ikinci sefer açmaz, aynı seferin güncel detayını döndürür; farklı gövde ya da başka kullanıcı 409 ("İşlem anahtarı farklı bir irsaliye isteği için kullanılmış."). Eşzamanlı aynı anahtarda benzersiz indeks ikincisini durdurur ve aynı kurala döner.
- **Tekil sevkten iki fark:** Komut satırın mevcut `GridAciklama`'sını isteğin açıklaması olarak gönderir: alan korunur ve harekete "Not:" olarak yeniden yazılmaz (hareket açıklaması ör. "Durum: TamGeldi | Sevk Durumu: SevkEdildi (10 Adet) | Gelen: 10"; mutlak miktar veritabanı ölçeğindeki sondaki sıfırlar olmadan yazılır). Trafo Sevk satırında sandık otomatik kapanma denetimi çalışmaz (irsaliye satırın Grid durumunu değiştirmez, yalnız sevk eder). Bunların dışında sonuç, sayaçlar ve hareket açıklaması tekil sevkle aynıdır (GN-21).
- **Kayıtlar:** Yeni sevk kayıtları GN-22/GN-23 kuralıyla, interceptor'ın bu satırlar için sakladığı gerçek ipucuyla irsaliyenin seferine yazılır; kesimde `EklendigiRevizyonNo` = 0. Sevk edilen her satır en az bir seferli kayıt üretmelidir, üretmezse işlem geri alınır. Bağlanan irsaliyesiz kayıtlar GN-34'teki gibi yazılır; kesimde bağlanan kayıt da eklenme anını ve ekleyeni taşır. Commit sonrası uzlaştırma bu satırlarda hiçbir şey yazmaz (GN-22).
- **Etki:** Komut sürerken Grid/3K iş transaction'ları tablo kilidini beklemez; commit sonrası uzlaştırmaları (en çok 5 sn ve bir yeniden deneme, GN-22) ile kayıt tablosuna yazan silme yolları (GN-25) bekler.

**GN-42 — İrsaliye kalemleri Excel'i kullanıcının "İrsaliye Kalem Ekleme" şablonuyla üretilir; tüm kalemler ya da bir revizyonun ekleri (03.12.2026).** `GET api/grid-seferleri/{id}/irsaliye-excel?revizyon=`, `grid-seferleri` R; TC ve kişi adı yoktur; yanıt `Result<DosyaIcerigi>` olduğu için dışa aktarım hız sınırına girer; onaya bağlanmaz.
- **Kapsam:** `revizyon` boşsa seferin bütün etkin (Geri Alındı olmayan) kalemleri; doluysa yalnız `EklendigiRevizyonNo` = `revizyon` olan etkin kalemler. `revizyon` < 1 ise 400 ("Revizyon 1 ya da daha büyük olmalıdır."). O revizyonda etkin ek kalemi yoksa 404 ("Bu revizyonda eklenen kalem yok."); detaydaki `ekRevizyonlari` hangi revizyonların alınabileceğini söyler (GN-19). Betik 44 öncesi sonradan eklenmiş (revizyonu boş) kayıt yalnız "tüm kalemler" Excel'indedir.
- **Durum ve görünürlük:** Yalnız Yolda ve irsaliye numaralı sefer; değilse 409 ("İrsaliye yalnız yola çıkmış sefer için alınır."), olmayan sefer 404. Kapsamda kullanıcının Grid R'si olmayan proje tipinden kalem varsa 409 ("Bu irsaliyede görüntüleme yetkiniz olmayan proje tiplerinden kalem var; irsaliye Excel'i alınamaz."): eksik irsaliye üretilmez, görünmeyen veri de sızmaz. Sefer ve kalemler tek salt okunur REPEATABLE READ anlık görüntüsünden okunur.
- **Şablon:** Gömülü kaynak `3K.Infrastructure/Resources/Irsaliye/IrsaliyeKalemEkleme.xlsx` ClosedXML ile açılır; yalnız `KALEMLER` sayfasının 2. satırdan sonraki içeriği temizlenip yazılır. `BIRIM_KODLARI`, gizli `GIZLI_ALAN`, başlıklar (SIRA NO, MAL, MİKTAR, BİRİM KODU, BİRİM FİYAT), sütun genişlikleri ve veri doğrulamaları korunur.
- **Satırlar:** Aynı çeki satırının kapsamdaki etkin kayıtları tek satırda toplanır (satırı silinmiş kayıt ayrı satırdır). Sıra proje no, doğal sandık no, satır sıra no, kayıt kimliği; SIRA NO 1'den. MAL = "{ProjeNo} {ürün açıklamasının Türkçe satırı}" (ör. "PA519-12 DEPO"; açıklama boşsa yalnız proje no). MİKTAR sayı hücresidir. BİRİM KODU tek eşlemedir (`GridIrsaliyeExcelKurali.BirimKodu`): Adet C62, Set SET, Metre MTR, Kg KGM, Litre LTR, Takım 11, Paket PA, Ton 26, Metrekare MTK, Metreküp MTQ; sayısal kodlar sayı hücresidir. Bilinmeyen birim isteği bozmaz: C62 yazılır ve numarasız Warning loglanır. BİRİM FİYAT 0'dır. Barkod Excel'de yoktur (PDF ve raporlarda vardır).
- **Belge özellikleri:** Yazar ve son değiştiren "3K", kuruluş boştur. Gömülü şablonda kişi adı, kayıt klasörü yolu, son yazdırma anı, yazıcı ayarı ve örnek satır yoktur.
- **Dosya adı:** `Irsaliye_Kalemleri_{IrsaliyeNo}[_Rev{N}]_{yyyyMMdd_HHmmss}.xlsx` (revizyon yalnız ek Excel'inde).

Kaynak: [GridIrsaliyeKurali.cs](../../3K.Core/Models/GridIrsaliyeKurali.cs), [GridIrsaliyeModelleri.cs](../../3K.Core/Models/GridIrsaliyeModelleri.cs), [GridSeferRaporModelleri.cs](../../3K.Core/Models/GridSeferRaporModelleri.cs), [GridSeferModelleri.cs](../../3K.Core/Models/GridSeferModelleri.cs), [GridNakliyeEntities.cs](../../3K.Core/Entities/GridNakliyeEntities.cs), [IGridSeferService.cs](../../3K.Core/Interfaces/IGridSeferService.cs), [GridIrsaliyeGirebilirKurali.cs](../../3K.Application/Common/GridIrsaliyeGirebilirKurali.cs), [GridIrsaliyeSatirOkuyucu.cs](../../3K.Application/Common/GridIrsaliyeSatirOkuyucu.cs), [RequestMenuPermissionResolver.cs](../../3K.Application/Common/RequestMenuPermissionResolver.cs), [GridIrsaliyeCommands.cs](../../3K.Application/Features/GridSeferIslemleri/Commands/GridIrsaliyeCommands.cs), [GridSeferQueries.cs](../../3K.Application/Features/GridSeferIslemleri/Queries/GridSeferQueries.cs), [GridSeferRaporQueries.cs](../../3K.Application/Features/GridSeferIslemleri/Queries/GridSeferRaporQueries.cs), [GridSeferValidators.cs](../../3K.Application/Features/GridSeferIslemleri/Validators/GridSeferValidators.cs), [GridSevkIslemi.cs](../../3K.Application/Features/GridIslemleri/Services/GridSevkIslemi.cs), [GetGridSahaUrunleriQuery.cs](../../3K.Application/Features/GridIslemleri/Queries/GetGridSahaUrunleriQuery.cs), [GetGridSahaUrunleriQueryHandler.cs](../../3K.Application/Features/GridIslemleri/Queries/GetGridSahaUrunleriQueryHandler.cs), [GridIrsaliyeKayitService.cs](../../3K.Infrastructure/Services/GridNakliye/GridIrsaliyeKayitService.cs), [GridSeferService.cs](../../3K.Infrastructure/Services/GridNakliye/GridSeferService.cs), [GridSeferRaporService.cs](../../3K.Infrastructure/Services/GridNakliye/GridSeferRaporService.cs), [GridSevkKaydiUzlastirici.cs](../../3K.Infrastructure/Services/GridNakliye/GridSevkKaydiUzlastirici.cs), [GridSevkKaydiOkumaVeKapatma.cs](../../3K.Infrastructure/Services/GridNakliye/GridSevkKaydiOkumaVeKapatma.cs), [ProjeSilmeService.cs](../../3K.Infrastructure/Services/ProjeSilmeService.cs), [GridSeferRaporDosyaService.cs](../../3K.Infrastructure/Services/Raporlar/GridSeferRaporDosyaService.cs), [GridNakliyeModelBuilderExtensions.cs](../../3K.Infrastructure/Data/GridNakliyeModelBuilderExtensions.cs), [GridSeferleriController.cs](../../3K_API/Controllers/GridSeferleriController.cs), [GridController.cs](../../3K_API/Controllers/GridController.cs), [20261128_01_Grid_Irsaliye.sql](../../scripts/database/bekleyen/20261128_01_Grid_Irsaliye.sql), [20261203_01_Grid_Irsaliye_Sahadan.sql](../../scripts/database/bekleyen/20261203_01_Grid_Irsaliye_Sahadan.sql); ön yüz `_onyuz/src/app/features/grid/` (`grid-saha`, `irsaliye-sepeti`, `irsaliye-penceresi`, `irsaliyesiz-sevkler`, `ortak/irsaliye-sepeti.ts`), `_onyuz/src/app/shared/components/arac-sofor-secici/`, `_onyuz/src/app/features/grid-nakliye/` (`grid-seferleri`, `grid-sefer-detay`, `grid-sefer-duzenle`, `ortak/grid-sefer-gorunumu.ts`).

---

<a id="uck"></a>

## 8. 3K karşılama kuralları

Belge tarihi: 12.09.2026

### 8.1. Amaç, kapsam ve okuma anahtarı

Bu belge, 3K ürün karşılama modülünün bugün kodda çalışan iş kurallarını tarif eder.

Backend referansları 3K_Proje depo köküne, önyüz referansları 3k_onyuz depo köküne göredir.

Belge üretim kodunu değiştirmez; veri düzeltme veya veritabanı mutabakat betiği değildir.

Global kalan, proje tamamlama, yetki ve saha kurallarının ayrıntıları bu belgenin ortak bölümlerine bırakılmıştır.

Buradaki formüller yalnız 3K akışında karar vermek için doğrudan kullanılan kısımları gösterir.

Etiketler:

- [MEVCUT]: Kodun şu an gözlenen ve uygulanmakta olan davranışı.
- [KABUL EDİLEN HEDEF]: Kullanıcı tarafından korunması özellikle kabul edilen davranış.
- [UYUMSUZLUK]: İki akışın veya istemci-sunucu sözleşmesinin bugün farklı davrandığı nokta.
- [LEGACY]: Yeni aktif-parti takip alanlarından önce oluşmuş kayıtların özel davranışı.
- [TEST]: Davranışın mevcut otomatik test karşılığı.

### 8.2. Temel kavramlar ve veri anlamları

- U-001 [MEVCUT] IstenenAdet, çeki satırının güncel ana ihtiyacıdır; sandık tahsisi değildir. Kaynak: [UcKUrunDto.cs:26](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/DTOs/UcKUrunDto.cs:26)
- U-002 [MEVCUT] SandikMiktari, ilgili SandikIcerik kaydının güncel tahsis payıdır. Kaynak: [UcKUrunDto.cs:30](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/DTOs/UcKUrunDto.cs:30)
- U-003 [MEVCUT] Bir satır birden fazla sandığa dağıtılmışsa API her sandık tahsisi için ayrı UcKUrunDto döndürür. Kaynak: [GetUcKUrunlerQueryHandler.cs:142](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKUrunlerQueryHandler.cs:142) Grid gelen, Trafo, aktif Grid sevki, hatalı, geri gönderilen ve başka projeye verilen bu satırlarda satır toplamıyla döner (sandığa oranla bölünmez, bkz. G-084); seçili sandığın fiziksel teslim/iade sınırı `AktifGridSevkPartisi*` ve `GridGeriGonderilebilirMiktar` alanlarından gelir.
- U-004 [MEVCUT] Sandık tahsisi yoksa sorgu, çeki/fiili sandık numarası üzerinden tek bir fallback satırı üretir. Kaynak: [GetUcKUrunlerQueryHandler.cs:135](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKUrunlerQueryHandler.cs:135)
- U-005 [MEVCUT] GelenMiktar, tüm Grid sevk partilerinden 3K'nın fiziksel olarak teslim aldığı kümülatif miktardır. Kaynak: [GridUcKSevkPartisiKurali.cs:7](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:7)
- U-006 [MEVCUT] GridSevkMiktari kümülatif toplam değil, son takip edilen Grid sevk partisinin miktarıdır; bu alan tek başına partinin hâlâ açık veya teslim edilebilir olduğunu göstermez. Kaynak: [GridUcKSevkPartisiKurali.cs:7](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:7)
- U-007 [MEVCUT] AktifGridSevkKarsilananMiktari yalnız mevcut Grid sevk partisinde 3K tarafından karşılanan miktarı tutar. Kaynak: [GridUcKSevkPartisiKurali.cs:89](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:89)
- U-008 [MEVCUT] Aktif parti kalanı max(GridSevkMiktari - AktifPartiKarsilanan, 0) formülüdür. Kaynak: [GridUcKSevkPartisiKurali.cs:148](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:148)
- U-009 [MEVCUT] KarsilananMiktar, alternatif kaynak toplamıdır; stok, proje ve tedarikçi kırılımları ayrıca tutulur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:445](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:445)
- U-010 [MEVCUT] ProjeGonderilen, bu satırdan başka projelere fiziksel olarak verilen miktardır ve net tamamlanandan düşülür. Kaynak: [UcKDurumGuncelleCommandHandler.cs:727](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:727)
- U-011 [MEVCUT] YenidenSevkGerekliAdet, eksik, gelmedi veya geri gönderim sonrasında Grid'den yeniden beklenen açık borçtur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:426](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:426)
- U-012 [MEVCUT] AktifGridSevkPartisiErkenSonuclandirildiMi false ise parti erken sonuçlandırılmamıştır; teslimi tamamlanmış bir partide de false kalabilir. true Eksik/Gelmedi/Geri ile erken sonuçlandırmayı, null ise legacy veya aktif-parti bilgisinin yokluğunu taşıyabilir. Açık/teslim-edilebilir kararı ayrıca hesaplanır. Kaynak: [GridUcKSevkPartisiKurali.cs:160](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:160)
- U-013 [MEVCUT] Parent ve SandikIcerik üzerindeki aktif-parti sayaçları birlikte tutulur; parent toplamı child toplamlarıyla uyumlu olmalıdır. Kaynak: [GridUcKSevkPartisiKurali.cs:344](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:344)
- U-014 [MEVCUT] Tüm adet alanları decimal akıştadır; komut doğrulaması en çok 18 basamak ve 4 ondalık kabul eder. Kaynak: [UcKDurumGuncelleCommandValidator.cs:10](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Validators/UcKDurumGuncelleCommandValidator.cs:10)
- U-015 [MEVCUT] UcKDurumuId genel 3K durumunu, UcKKarsilamaTipiId son seçilen karşılama tipini temsil eder; Fazla Geldi işleminde bu ikisi farklı olabilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:494](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:494)
- U-016 [MEVCUT] Genel ürün durumu ve merkezi kalan, işlem sonlarında IDurumHesaplaService üzerinden yeniden hesaplanır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:549](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:549)
- U-017 [MEVCUT] 3K liste DTO'su ana toplam, sandık miktarı ve sandık/ana kalanlarını ayrı alanlarla taşır. Kaynak: [UcKUrunDto.cs:26](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/DTOs/UcKUrunDto.cs:26)
- U-018 [MEVCUT] OrijinalIstenenAdet yalnız miktar revizyonu geçmişini göstermek içindir; 3K hesap üst sınırı olarak kullanılmaz. Kaynak: [UcKUrunDto.cs:26](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/DTOs/UcKUrunDto.cs:26)

### 8.3. Endpoint ve komut sözleşmesi

- U-019 [MEVCUT] Güncel tekil işlem PUT api/UcK/durum-guncelle endpointidir. Kaynak: [UcKController.cs:59](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/UcKController.cs:59)
- U-020 [MEVCUT] Güncel tekil geri alma PUT api/UcK/durum-sifirla endpointidir. Kaynak: [UcKController.cs:69](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/UcKController.cs:69)
- U-021 [MEVCUT] Güncel toplu Tam Geldi POST api/UcK/toplu-tam-geldi endpointidir. Kaynak: [UcKController.cs:79](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/UcKController.cs:79)
- U-022 [MEVCUT] Güncel toplu tedarikçi POST api/UcK/toplu-tedarikci endpointidir. Kaynak: [UcKController.cs:89](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/UcKController.cs:89)
- U-023 [MEVCUT] Güncel toplu geri alma PUT api/UcK/toplu-sifirla endpointidir. Kaynak: [UcKController.cs:99](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/UcKController.cs:99)
- U-024 [MEVCUT] Tekil güncelleme komutu CekiSatiriId, opsiyonel SandikIcerikId, ProjeId ve KarsilamaTipiId taşır. Kaynak: [UcKDurumGuncelleCommand.cs:62](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommand.cs:62)
- U-025 [MEVCUT] Miktar alanı GelenAdet adını taşır; Tam/Gelmedi dışında işlemdeki artış, fazla veya iade adedidir. Kaynak: [UcKDurumGuncelleCommand.cs:65](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommand.cs:65)
- U-026 [MEVCUT] Komut ISecuredRequest ve dinamik onay sözleşmelerini uygular; onay operasyon kodu karşılama tipinden türetilir. Kaynak: [UcKDurumGuncelleCommand.cs:13](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommand.cs:13)
- U-026A [MEVCUT] Dinamik onay işaretleyicisi yalnız tekil UcKDurumGuncelleCommand üzerindedir; durum sıfırlama ile toplu Tam Geldi, tedarikçi ve sıfırlama komutları ISecuredRequest uygular fakat IRequireApproval/IApprovalOperation/IApprovalReference uygulamaz. Bu nedenle toplu endpointler tekil işlemin dinamik onay akışına kendiliğinden girmez. Kaynak: [UcKDurumGuncelleCommand.cs:13](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommand.cs:13); [UcKDurumSifirlaCommand.cs:10](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommand.cs:10); [UcKTopluTamGeldiCommand.cs:9](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTamGeldiCommand.cs:9); [UcKTopluTedarikciCommand.cs:10](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommand.cs:10); [UcKTopluSifirlaCommand.cs:9](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommand.cs:9)
- U-027 [MEVCUT] Onay açıklaması proje, stok ve tedarikçi kaynaklarında kaynak/miktar bilgisini içerir. Kaynak: [UcKDurumGuncelleCommand.cs:35](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommand.cs:35)
- U-028 [MEVCUT] Toplu secimler gönderilmişse onlar kullanılır; gönderilmemişse CekiSatiriIdler sandıksız seçimlere çevrilir. Kaynak: [UcKSandikSecimDto.cs:9](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikSecimDto.cs:9)
- U-029 [MEVCUT] Toplu seçimler CekiSatiriId + SandikIcerikId ikilisine göre tekilleştirilir. Kaynak: [UcKSandikSecimDto.cs:27](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikSecimDto.cs:27)

### 8.4. Tüm tekil işlemlerde ortak blokajlar

- U-030 [MEVCUT] Geçerli işlem tipleri Tam, Eksik, Gelmedi, Projeden, Stoktan, Tedarikçiden, Geri Gönderildi ve Fazla Geldi'dir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:20](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:20)
- U-031 [MEVCUT] Bu küme dışındaki tip handler tarafından reddedilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:51](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:51)
- U-032 [MEVCUT] CekiSatiri bulunamazsa 404 döner. Kaynak: [UcKDurumGuncelleCommandHandler.cs:54](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:54)
- U-033 [MEVCUT] Gönderilen SandikIcerikId satıra ait değilse işlem reddedilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:59](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:59)
- U-034 [MEVCUT] Birden çok sandığa dağıtılmış satırda geri gönderim için sandık seçimi zorunludur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:67](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:67)
- U-035 [MEVCUT] Normal proje satırı sahaya aktarılmışsa 3K işlemi normal projede yapılamaz; saha projesine yönlendirilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:91](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:91)
- U-036 [MEVCUT] Ürünün bulunduğu sandık sevk kilidindeyse 3K işlemi yapılamaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:95](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:95)
- U-037 [MEVCUT] Grid İptal satırında hiçbir 3K işlemi yapılamaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:100](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:100)
- U-038 [MEVCUT] Grid Kapandı satırında hiçbir 3K işlemi yapılamaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:103](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:103)
- U-039 [MEVCUT] Kalite durumu metni Tadilatta olan satırda tüm 3K güncellemeleri reddedilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:129](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:129)
- U-040 [MEVCUT] Trafo Sevk satırında fiziksel işlem, yalnız 3K'ya sevk edilmiş aktif Grid partisi varsa açıktır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:106](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:106)
- U-041 [MEVCUT] Trafo Sevk satırında Geri Gönderildi için genel fiziksel gate yerine özel geri-gönderim kararı kullanılır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:120](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:120)
- U-042 [MEVCUT] Grid Gelmedi satırında yalnız Projeden, Stoktan veya Tedarikçiden karşılama yapılabilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:137](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:137)
- U-043 [MEVCUT] Fiziksel tipler legacy aktif-parti geçmişi belirsizse 409 ile durur; sistem miktar tahmin etmez. Kaynak: [UcKDurumGuncelleCommandHandler.cs:177](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:177)
- U-044 [MEVCUT] Kaynak karşılamaları satır ve toplam tahsis kapasitesini aşamaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:290](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:290)
- U-045 [MEVCUT] İşlem sonunda toplam fiziksel + alternatif - proje çıkışı + trafo miktarı ana ihtiyacı aşamaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:549](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:549)
- U-046 [MEVCUT] Başarılı tekil işlem satırı, sandık içeriği ve yan kaynak hareketleri aynı UnitOfWork işlemi içinde kaydedilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:37](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:37)

### 8.5. Aktif Grid sevk partisi yaşam döngüsü

- U-047 [MEVCUT] Aktif parti yoksa, yani GridSevkMiktari sıfır veya negatifse, teslim kapalıdır. Kaynak: [GridUcKSevkPartisiKurali.cs:160](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:160)
- U-048 [MEVCUT] Erken sonuçlandırılmış parti, yalnız açık borcun alternatif kaynaktan kapanmasıyla yeniden teslimata açılmaz; resmi 3K reseti veya Grid'in yeni bir sevk partisi başlatması ayrı yaşam-döngüsü işlemleridir. Kaynak: [GridUcKSevkPartisiKurali.cs:167](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:167); [UcKDurumSifirlaCommandHandler.cs:121](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:121); [GridUcKSevkPartisiKurali.cs:397](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:397)
- U-049 [MEVCUT] GridSevkDurumu SevkEdildi ise ve parti sonuçlanmamışsa parti teslimata açıktır. Kaynak: [GridUcKSevkPartisiKurali.cs:173](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:173)
- U-050 [MEVCUT] GridSevkDurumu YenidenSevkGerekli ise açık takip bayrağı false olan kısmi parti teslimata açık kalabilir. Kaynak: [GridUcKSevkPartisiKurali.cs:176](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:176)
- U-051 [MEVCUT] Liste/UI için teslim edilebilir kararı: legacy belirsiz değil, parti açık ve parti kalanı pozitif olmalıdır. Kaynak: [GridUcKSevkPartisiKurali.cs:216](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:216)
- U-052 [MEVCUT] Fazla teslim kararı normal kalan sıfır olsa dahi, güvenli ve açık aktif parti üzerinden açık kalabilir. Kaynak: [GridUcKSevkPartisiKurali.cs:227](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:227)
- U-053 [MEVCUT] Yeni parti başlatıldığında GridSevkMiktari yeni partinin mutlak miktarına yazılır; önceki partiyle toplanmaz. Kaynak: [GridUcKSevkPartisiKurali.cs:397](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:397)
- U-054 [MEVCUT] Yeni parti başlatıldığında parent aktif sayaç sıfır, sonuçlandırma bayrağı false olur. Kaynak: [GridUcKSevkPartisiKurali.cs:407](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:407)
- U-055 [MEVCUT] Yeni parti başlatıldığında child aktif sayaçları da sıfırlanır. Kaynak: [GridUcKSevkPartisiKurali.cs:411](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:411)
- U-056 [MEVCUT] Devam partisi ise UcKDurumu, UcKKarsilamaTipi ve TeslimTarihi tekrar bekleyen başlangıca alınır. Kaynak: [GridUcKSevkPartisiKurali.cs:423](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:423)
- U-057 [MEVCUT] Grid Eksik tamamlama partisi Grid durumunu Tam Geldi'ye çekebilir ve GridGelenAdet'i ihtiyaca yükseltir. Kaynak: [GridUcKSevkPartisiKurali.cs:430](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:430)
- U-058 [MEVCUT] Yeniden sevk partisi açılırken açık yeniden-sevk borcu sevk miktarı kadar azaltılır. Kaynak: [GridUcKSevkPartisiKurali.cs:438](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:438)
- U-059 [MEVCUT] Yeni yeniden-sevk borcu ve kalan varsa parti üst sınırı min(borç, kalan) olur. Kaynak: [GridUcKSevkPartisiKurali.cs:21](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:21)
- U-060 [MEVCUT] Proje çıkışı telafisinde parti üst sınırı min(ProjeGonderilen, kalan) olur. Kaynak: [GridUcKSevkPartisiKurali.cs:37](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:37)
- U-061 [MEVCUT] Grid Eksik satırın önceki partisi tamamlandıysa kalan ihtiyacın tamamı için EksikGridTamamlama kararı üretilebilir. Kaynak: [GridUcKSevkPartisiKurali.cs:48](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:48)
- U-062 [MEVCUT] Grid Tam satırda devam üst sınırı min(kalan, max(GridGelenAdet - GelenMiktar, 0)) formülüdür. Kaynak: [GridUcKSevkPartisiKurali.cs:63](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:63)
- U-063 [MEVCUT] Belirsiz legacy aktif parti için hiçbir otomatik devam sevki kararı üretilmez. Kaynak: [GridUcKSevkPartisiKurali.cs:14](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:14)
- U-064 [MEVCUT] Aktif parti teslim üst sınırı aktif parti kalanı, satır kalanı ve sandık kalanın en küçüğüdür. Kaynak: [GridUcKSevkPartisiKurali.cs:449](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:449)
- U-065 [MEVCUT] Sandık seçilmişse ayrıca o sandığın aktif parti payı üst sınırı uygulanır. Kaynak: [GridUcKSevkPartisiKurali.cs:495](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:495)
- U-066 [MEVCUT] Sandık seçilmemişse fiziksel miktar child tahsislerine sıra ile, her child hedefini aşmadan dağıtılır. Kaynak: [GridUcKSevkPartisiKurali.cs:570](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:570)
- U-067 [MEVCUT] Parent aktif sayaç hiçbir koşulda aktif Grid sevk miktarını aşamaz. Kaynak: [GridUcKSevkPartisiKurali.cs:521](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:521)
- U-068 [MEVCUT] Child sayaçlarının null/0 sözleşmesi ve toplamı tutarsızsa işlem 409 ile durur. Kaynak: [GridUcKSevkPartisiKurali.cs:526](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:526)
- U-069 [MEVCUT] Aktif parti child hedefi, parti öncesi sandık açıkları üzerinden hesaplanır; dolu sandığa yeni pay ayrılmaz. Kaynak: [GridUcKSevkPartisiKurali.cs:364](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:364)

### 8.6. Legacy NULL aktif-parti kayıtları

- U-070 [LEGACY] Aktif sevk yoksa nullable takip alanları karşılama kararını etkilemez. Kaynak: [GridUcKSevkPartisiKurali.cs:667](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:667)
- U-071 [LEGACY] Parent sayaç ve sonuç bayrağından yalnız birinin dolu olması belirsizliktir. Kaynak: [GridUcKSevkPartisiKurali.cs:121](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:121)
- U-072 [LEGACY] Yeni sayaçları olmayan UcK Eksik Geldi kaydı daima belirsiz kabul edilir. Kaynak: [GridUcKSevkPartisiKurali.cs:129](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:129)
- U-073 [LEGACY] UcK Tam/Fazla kaydı yalnız GelenMiktar aktif parti miktarına tam eşitse tamamlanmış parti olarak türetilebilir. Kaynak: [GridUcKSevkPartisiKurali.cs:100](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:100)
- U-074 [LEGACY] Gelen miktarı aktif partiden farklı Tam/Fazla kaydı otomatik yorumlanmaz. Kaynak: [GridUcKSevkPartisiKurali.cs:132](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:132)
- U-075 [LEGACY] Bekliyor/Gelmedi ve fiziksel geleni sıfır olan eski kayıt güvenli yorumlanabilir. Kaynak: [GridUcKSevkPartisiKurali.cs:141](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:141)
- U-076 [LEGACY] Güvenli Bekliyor kayıt materialize edilirken aktif sayaç 0, sonuç bayrağı false yapılır. Kaynak: [GridUcKSevkPartisiKurali.cs:707](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:707)
- U-077 [LEGACY] Güvenli Gelmedi kayıt materialize edilirken aktif sayaç 0, sonuç bayrağı true yapılır. Kaynak: [GridUcKSevkPartisiKurali.cs:707](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:707)
- U-078 [LEGACY] Kaynak karşılaması, UcK durumunu değiştirmeden önce güvenli legacy materializasyonunu çalıştırır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:333](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:333)
- U-079 [LEGACY] Belirsiz geçmişte kaynak karşılama veya fiziksel teslim tahminle ilerlemez, veri mutabakatı ister. Kaynak: [GridUcKSevkPartisiKurali.cs:678](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:678)
- U-080 [LEGACY] Aktif sevki olmayan tam sıfırlamada parent ve child takip alanları 0 değil null yapılır. Kaynak: [GridUcKSevkPartisiKurali.cs:612](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:612)

### 8.7. Sevk Adeti Tam Geldi

- U-081 [MEVCUT] Tam Geldi yalnız teslimata açık aktif Grid partisi varken seçilebilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:170](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:170)
- U-082 [MEVCUT] Tam Geldi ana çeki miktarını değil, aktif partinin güvenli kalanını teslim alır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:365](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:365)
- U-083 [MEVCUT] Tam miktarı kullanıcı girişinden alınmaz; merkezi aktif-parti helper'ı hesaplar. Kaynak: [UcKDurumGuncelleCommandHandler.cs:368](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:368)
- U-084 [MEVCUT] Hesaplanan miktar aktif parti sayaçlarına ve uygun child'a yazılır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:388](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:388)
- U-085 [MEVCUT] Aynı miktar kümülatif GelenMiktar'a eklenir; önceki teslimler korunur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:397](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:397)
- U-086 [MEVCUT] Başarılı işlem UcKDurumuId=TamGeldi ve TeslimTarihi=şimdi yapar. Kaynak: [UcKDurumGuncelleCommandHandler.cs:397](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:397)
- U-087 [MEVCUT] Tek sandıklı proje-transfer telafi paketinde sandık dolu görünse bile yeni Grid paketi ayrıca teslim alınabilir. Kaynak: [UcKProjeTransferTelafiTeslimKural.cs:7](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKProjeTransferTelafiTeslimKural.cs:7)
- U-088 [MEVCUT] Telafi paketinde alınacak miktar aktif Grid sevk miktarıdır; ham kalanı aşarsa 409 döner. Kaynak: [UcKProjeTransferTelafiTeslimKural.cs:29](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKProjeTransferTelafiTeslimKural.cs:29)

### 8.8. Sevk Adeti Eksik Geldi

- U-089 [MEVCUT] Eksik Geldi için işlem adedi pozitif olmalıdır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:218](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:218)
- U-090 [MEVCUT] Girilen adet seçili sandığın tahsis miktarından küçük olmalıdır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:221](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:221)
- U-091 [MEVCUT] Girilen adet aktif parti/satır/sandık üst sınırını aşamaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:402](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:402)
- U-092 [MEVCUT] Girilen adet aktif parti sayacına ve kümülatif GelenMiktar'a eklenir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:415](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:415)
- U-093 [MEVCUT] İşlemden sonra aktif partide kalan miktar yeniden-sevk borcuna eklenir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:426](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:426)
- U-094 [MEVCUT] Eksik işlem GridSevkDurumu'nu YenidenSevkGerekli yapar ve aktif partiyi erken sonuçlandırır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:429](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:429)
- U-095 [MEVCUT] Erken sonuçlandırma nedeniyle aynı eski partinin kalanı sonradan tekrar Tam Geldi ile alınamaz. Kaynak: [GridUcKSevkPartisiKurali.cs:167](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:167)

### 8.9. Gelmedi

- U-096 [MEVCUT] Gelmedi için açık ve sevk edilmiş bir aktif Grid partisi bulunmalıdır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:188](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:188)
- U-097 [MEVCUT] Aktif partide daha önce karşılanan miktar varsa Gelmedi reddedilir; önce o parti işlemi geri alınmalıdır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:188](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:188)
- U-098 [MEVCUT] Gelmedi aktif-parti sayaçlarını sıfırlar. Kaynak: [UcKDurumGuncelleCommandHandler.cs:435](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:435)
- U-099 [MEVCUT] Aktif GridSevkMiktari'nin tamamı yeniden-sevk borcuna eklenir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:439](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:439)
- U-100 [MEVCUT] UcK durumu Gelmedi, Grid sevk durumu YenidenSevkGerekli ve parti erken sonuçlandırılmış olur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:437](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:437)
- U-101 [MEVCUT] Gelmedi işlemi sandığı varsayılan 3K depo lokasyonuna taşıyan tipler arasında değildir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:647](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:647)

### 8.10. Alternatif kaynak uygunluğu

- U-102 [MEVCUT] Alternatif kaynak tipleri Projeden, Stoktan ve Tedarikçiden karşılama seçenekleridir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:145](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:145)
- U-103 [MEVCUT] Bu üç tip Grid durumu Eksik Geldi, Gelmedi veya Trafo Sevk ise açıktır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:146](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:146)
- U-104 [MEVCUT] Kalan pozitifken son işlem Geri Gönderildi ise alternatif kaynaklar açıktır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:151](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:151)
- U-105 [MEVCUT] Kalan pozitifken GeriGonderilenMiktar veya YenidenSevkGerekliAdet pozitifse alternatif kaynaklar açıktır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:151](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:151)
- U-106 [MEVCUT] Projeden karşılama için ayrıca kalan ve ProjeGonderilen pozitifse proje-transfer telafi istisnası vardır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:157](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:157)
- U-107 [KABUL EDİLEN HEDEF] Grid durumu Tam Geldi, ihtiyaç 35, aktif Grid sevki/3K teslimi 32 ve kalan 3 olan satır; yukarıdaki istisnalardan biri yoksa proje, stok veya tedarikçiden karşılamaya kapalı kalır.
- U-108 [KABUL EDİLEN HEDEF] U-107 davranışı aktif-parti değişikliğinin açtığı bir regresyon değildir; aynı gate hem mevcut backend hem önyüz kodunda açıkça vardır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:145](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:145); Önyüz: [uck-urunler.component.ts:1001](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:1001)
- U-109 [MEVCUT] Alternatif kaynak miktarı pozitif olmalı ve satırın merkezi kalanını aşmamalıdır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:225](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:225)
- U-110 [MEVCUT] Alternatif kaynak kullanıldığında açık yeniden-sevk borcu kullanılan miktar kadar azaltılır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:679](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:679)
- U-111 [MEVCUT] Borç sıfırlanınca GridSevkDurumu YenidenSevkGerekli'den SevkEdildi'ye döner. Kaynak: [UcKDurumGuncelleCommandHandler.cs:687](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:687)
- U-112 [MEVCUT] Kaynak işlemi aktif eski partiyi yeniden açmaz; güvenli legacy takip önce materialize edilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:333](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:333)

### 8.11. Projeden Karşılandı

- U-113 [MEVCUT] Pozitif miktar, kaynak proje numarası ve kaynak CekiSatiriId zorunludur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:225](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:225)
- U-114 [MEVCUT] Kendi projesinden karşılama blokajı, request.KaynakHedefProjeNo metnini hedef satırın gerçek ProjeNo değeriyle karşılaştırır; seçilen KaynakCekiSatiriId kaydının gerçek proje kimliği bu kontrolde kullanılmaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:232](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:232)
- U-115 [MEVCUT] Kaynak satır sahaya aktarılmışsa normal projeden kaynak olarak kullanılamaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:704](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:704)
- U-116 [MEVCUT] Backend kaynak kullanılabilirini max(GelenMiktar + ProjeKarsilanan - ProjeGonderilen, 0) hesaplar. Kaynak: [UcKDurumGuncelleCommandHandler.cs:714](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:714)
- U-117 [MEVCUT] Kaynak stok/tedarikçi kırılımları backend proje-kaynak kullanılabilir formülüne dahil değildir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:780](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:780)
- U-118 [MEVCUT] Hedefte KarsilananMiktar ve ProjeKarsilanan artırılır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:445](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:445)
- U-119 [MEVCUT] Kaynakta ProjeGonderilen artırılır, kalan ve durum yeniden hesaplanır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:719](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:719)
- U-120 [MEVCUT] Kaynak kalan açılmışsa, kaynak daha önce sevk edilmiş aktif bir satırsa yeniden-sevk ihtiyacı açılabilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:787](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:787)
- U-121 [MEVCUT] Aktif ProjeTransfer kaydı kaynak/hedef satır, miktar ve zincir alanlarıyla oluşturulur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:735](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:735)
- U-122 [MEVCUT] Önyüz kaynak proje listesinden mevcut projeyi çıkarır. Kaynak: Önyüz [uck-urunler.component.ts:173](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:173)
- U-123 [MEVCUT] Önyüz kaynak ürünü ad benzerliği ve pozitif kullanılabilir miktarla filtreler; liste U-250 ucundan gelir ve kullanılabilir değeri `max(NetKullanilabilir, 0)` olarak okunur. Kaynak: Önyüz [uck-urunler.component.ts:183](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:183)
- U-124 [MEVCUT] Ad benzerliği tam eşleşme değildir; hedefteki en az üç karakterlik anlamlı kelimelerden birinin kaynak açıklamada geçmesi yeterlidir. Kaynak: Önyüz [uck-urunler.component.ts:882](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:882)
- U-125 [UYUMSUZLUK] Backend projeden karşılama handler'ı ürün adı/barkod eşitliğini ve seçilen kaynak satırın gerçek projesinin request.KaynakHedefProjeNo ile eşleşmesini yeniden doğrulamaz; burada doğrulananlar kaynak satırın varlığı, saha aktarım blokajı ve net kullanılabilir miktardır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:699](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:699)

Kaynak ürün listesi (14.10.2026'dan beri 3K'nın kendi ucu):

- U-250 [MEVCUT] Panelin kaynak ürün listesi `GET api/UcK/{hedefProjeId}/projeden-karsilama-kaynaklari?kaynakProjeId=` ucundan (`GetProjedenKarsilamaKaynaklariQuery`) gelir. Yetki, hedef projenin veritabanındaki gerçek türüne göre 3K menüsünün W iznidir (Normal `3k-modulu`, Saha `saha-3k-modulu`, Yedek `yedek-3k-modulu`; `IRequiresProjectMenuPermission` + `ProjectMenuOperation.UcK`); karşılamayı kaydeden `UcKDurumGuncelleCommand` de aynı izni ister. Kaynak projenin Grid izni sorulmaz; 3K R izni veya yalnız `grid-modulu` W listeyi açmaz (403), olmayan hedef proje de 403 alır. Önceki davranış: panel listeyi Grid ekranının `GET api/Grid/{kaynakProjeId}/urunler` ucundan (kaynak projede `grid-modulu` R) okuyordu; Grid izni olmayan 3K personeli 403 alıyor, ön yüz hatayı yutup "Bu projede eşleşen isimli veya 3K'ya gelmiş ürün bulunamadı." gösteriyordu. Kaynak: [UcKController.cs:45](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/UcKController.cs:45); [GetProjedenKarsilamaKaynaklariQuery.cs:14](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetProjedenKarsilamaKaynaklariQuery.cs:14); [RequestMenuPermissionResolver.cs:137](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/RequestMenuPermissionResolver.cs:137)
- U-251 [MEVCUT] Kaynak listesi isteğinde hedef ve kaynak proje kimlikleri pozitif olmalıdır; kaynak proje hedefle aynıysa liste açılmaz ("Bir proje kendi ürünlerinden karşılama yapamaz.", 400). Bu kimlik kontrolü yalnız listeyi korur; kaydetme komutundaki metin tabanlı kendi proje kontrolü (U-114) ve U-125 boşluğu değişmedi. Kaynak: [GetProjedenKarsilamaKaynaklariQueryValidator.cs:10](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Validators/GetProjedenKarsilamaKaynaklariQueryValidator.cs:10)
- U-252 [MEVCUT] Kaynak proje yoksa 404 "Kaynak proje bulunamadı." döner. Ürünü olmayan kaynak proje hata değildir: 200 ve boş liste döner; aynı durumda Grid ürün ucu 404 verir (G-079). Kaynak: [GetProjedenKarsilamaKaynaklariQueryHandler.cs:29](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetProjedenKarsilamaKaynaklariQueryHandler.cs:29); [GetProjedenKarsilamaKaynaklariQueryHandler.cs:34](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetProjedenKarsilamaKaynaklariQueryHandler.cs:34)
- U-253 [MEVCUT] Kaynak satırları ve miktarları Grid ürün listesiyle aynı hesaptan gelir (`GridUrunListesiOkuyucu`; Grid ucunun davranışı değişmedi). Çok sandığa tahsisli çeki satırı her tahsis için ayrı satırdır; `CekiSatiriId`, `SiraNo`, `BarkodNo`, `OlcuResmiPozNo`, `Aciklama`, `GelenMiktar` (sandık satırının 3K geleni) ve `NetKullanilabilir` (sandık satırının `KonulanAdet` değeri) Grid DTO'sundakiyle birebir aynıdır; liste yalnız bu alanları taşır. Listedeki `NetKullanilabilir` yalnız ön yüz süzgecinin (U-123) değeridir; kaydetme sınırı komutta U-116 formülüyle yeniden hesaplanır (K-007). Kaynak: [GetProjedenKarsilamaKaynaklariQueryHandler.cs:40](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetProjedenKarsilamaKaynaklariQueryHandler.cs:40); [GridUrunListesiOkuyucu.cs:234](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:234); [GridUrunListesiOkuyucu.cs:249](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:249)
- U-254 [MEVCUT] Saha/Yedek projelerindeki manuel sandık içerikleri (çeki satırı yok; Grid listesinde negatif kimlikli sentetik satır, G-088) kaynak seçeneği olarak dönmez, çünkü karşılama komutu pozitif `KaynakCekiSatiriId` ister (U-113). Kaynak: [GetProjedenKarsilamaKaynaklariQueryHandler.cs:39](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetProjedenKarsilamaKaynaklariQueryHandler.cs:39)
- U-255 [MEVCUT] Önyüz kaynak proje seçilince U-250 ucunu hedef proje kimliğiyle çağırır. Yanıt beklenirken "yükleniyor" gösterir (boş liste "ürün bulunamadı" sayılmaz); sunucu reddini boş liste gibi yutmaz, sunucu mesajını takip koduyla kırmızı hata olarak gösterir. Proje değişince önceki liste ve seçili kaynak satır bırakılır, önceki istek iptal edilir; geç gelen eski yanıt yeni seçimin listesine yazılmaz. Ad eşleşmesi ve pozitif kullanılabilir süzgeci (U-123, U-124) ön yüzde aynen kaldı. Kaynak: Önyüz [uck-urunler.component.ts:677](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:677); [uck-urunler.component.ts:703](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:703); [uck-urunler.component.html:700](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.html:700)

### 8.12. Stoktan Karşılandı

- U-126 [MEVCUT] Pozitif miktar ve geçerli StokKaydiId zorunludur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:244](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:244)
- U-127 [MEVCUT] Stok malzeme adı ile satır açıklaması noktalama/çoklu boşluk temizlenip Türkçe küçük harfe çevrildikten sonra tam eşit olmalıdır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:255](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:255)
- U-128 [MEVCUT] Stok bakiyesi işlem miktarından azsa işlem reddedilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:266](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:266)
- U-129 [MEVCUT] Hedefte KarsilananMiktar ve StokKarsilanan artırılır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:457](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:457)
- U-130 [MEVCUT] Stok bakiyesi azaltılır; sıfır olursa stok durumu Tükendi yapılır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:463](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:463)
- U-131 [MEVCUT] Aynı transaction içinde StoktanKarsilandi hareketi oluşturulur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:472](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:472)
- U-132 [MEVCUT] Önyüz stok seçiminde yalnız ilk 500 kayıt içinden miktarı pozitif ve durumu Aktif olanları gösterir. Kaynak: Önyüz [uck-urunler.component.ts:307](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:307)
- U-133 [UYUMSUZLUK] Önyüz stok listesi tüm aktif stoğu garanti etmez; 500'den sonraki uygun kayıt seçim ekranına gelmez, backend ise gönderilen geçerli ID'yi işleyebilir. Kaynak: Önyüz [uck-urunler.component.ts:307](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:307)

### 8.13. Tedarikçiden Geldi

- U-134 [MEVCUT] Tekil tedarikçi işleminde miktar pozitif olmalıdır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:270](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:270)
- U-135 [MEVCUT] Hedefte KarsilananMiktar ve TedarikciKarsilanan artırılır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:486](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:486)
- U-136 [MEVCUT] Toplu tedarikçi işleminde her seçim için seçili sandığın kalanının tamamı karşılanır; kullanıcı adet göndermez. Kaynak: [UcKTopluTedarikciCommandHandler.cs:68](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:68)
- U-137 [MEVCUT] Toplu tedarikçi gate'i Eksik/Gelmedi/Trafo veya geri gönderim/yeniden-sevk borcu istisnasını kullanır. Kaynak: [UcKTopluTedarikciCommandHandler.cs:167](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:167)
- U-138 [MEVCUT] Proje-transfer telafi istisnası toplu tedarikçi için geçerli değildir. Kaynak: [UcKTopluTedarikciCommandHandler.cs:167](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:167)
- U-139 [MEVCUT] Toplu tedarikçi uygun satırları kaydeder; bazı satırlar hatalıysa kayıt sonrası başarısız Result döndürür. Kaynak: [UcKTopluTedarikciCommandHandler.cs:125](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:125)
- U-140 [UYUMSUZLUK] Toplu tedarikçi handler'ı açık bir ExecuteInTransactionAsync sarmalayıcısı kullanmaz. Kaynak: [UcKTopluTedarikciCommandHandler.cs:33](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:33)

### 8.14. Fazla Geldi

- U-141 [MEVCUT] Fazla miktar pozitif olmalı ve StogaAktar true gönderilmelidir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:274](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:274)
- U-142 [MEVCUT] Fazla işlemi yalnız güvenli ve açık aktif Grid partisi varken yapılabilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:206](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:206)
- U-143 [MEVCUT] Sistem önce normal ihtiyacın açık kısmını aktif partiden fiziksel GelenMiktar'a alır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:494](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:494)
- U-144 [MEVCUT] Kullanıcının girdiği Fazla Gelen Adet normal teslim miktarına eklenmez; ayrı stok girişi olarak ele alınır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:521](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:521)
- U-145 [MEVCUT] Satır UcKDurumuId TamGeldi olur, UcKKarsilamaTipiId ise FazlaGeldi olarak kalır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:521](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:521)
- U-146 [MEVCUT] Fazla miktar için yeni stok kaydı ve FazlaTeslimStogaAktarildi hareketi oluşturulur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:574](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:574)
- U-147 [MEVCUT] Önyüz Fazla Geldi adet alanını manuel açar ve stoka aktar checkbox'ını zorunlu tutar. Kaynak: Önyüz [uck-urunler.component.html:581](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.html:581)

### 8.15. Geri Gönderildi ve Hatalı Ürün

- U-148 [MEVCUT] Geri gönderim yeni inbound teslim değildir; daha önce fiziksel alınan Grid payını geri çevirir. Kaynak: [GridUcKSevkPartisiKurali.cs:321](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:321)
- U-149 [MEVCUT] Geri gönderilebilir parent miktar max(GelenMiktar - ProjeGonderilen, 0) ile sınırlıdır. Kaynak: [GridUcKSevkPartisiKurali.cs:302](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:302)
- U-150 [MEVCUT] Sandık seçilmişse üst sınır ayrıca KonulanAdet - stok - proje - tedarikçi fiziksel Grid payıyla sınırlanır. Kaynak: [GridUcKSevkPartisiKurali.cs:285](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:285)
- U-151 [MEVCUT] Devam eden, tamamlanmamış aktif parti varken geri gönderim kapalıdır. Kaynak: [GridUcKSevkPartisiKurali.cs:327](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:327)
- U-152 [MEVCUT] Geri gönderim için pozitif adet ve GeriGonderilmeSebebiId zorunludur. Kaynak: [UcKDurumGuncelleCommandHandler.cs:280](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:280)
- U-153 [MEVCUT] Geri gönderilen miktar aktif-parti sayacından ve kümülatif GelenMiktar'dan düşülür. Kaynak: [UcKDurumGuncelleCommandHandler.cs:526](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:526)
- U-154 [MEVCUT] Aynı miktar GeriGonderilenMiktar ve YenidenSevkGerekliAdet alanlarına eklenir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:537](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:537)
- U-155 [MEVCUT] GridSevkDurumu YenidenSevkGerekli, UcK durumu GeriGönderildi olur ve aktif parti sonuçlandırılır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:539](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:539)
- U-156 [MEVCUT] Bu handler GridGelenAdet'i azaltmaz; 527. satırdaki yorum mevcut uygulamayla birebir uyuşmaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:526](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:526)
- U-157 [MEVCUT] Hatalı Ürün, çalıştırılabilir bir güncel 3K karşılama tipi değildir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:20](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:20)
- U-158 [MEVCUT] Hatalı Ürün enumda legacy UcKDurumu=13 olarak yaşamaya devam eder. Kaynak: [UcKDurum.cs:6](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Enums/UcKDurum.cs:6)
- U-159 [MEVCUT] Hatalı Ürün, Geri Gönderildi işlemindeki sebep seçeneklerinden biridir ve sebep enum değeri 4'tür. Kaynak: [GeriGonderilmeSebebi.cs:6](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Enums/GeriGonderilmeSebebi.cs:6); Önyüz [uck-urunler.component.html:605](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.html:605)
- U-160 [UYUMSUZLUK] Önyüzde Hatalı Ürün için kalmış bir validasyon dalı vardır; seçenek listesinde bulunmadığından güncel panelden erişilemez. Kaynak: Önyüz [uck-urunler.component.ts:26](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:26)

### 8.16. Sandık içeriği ve lokasyon senkronizasyonu

- U-161 [MEVCUT] Başarılı 3K işleminden sonra SandikIcerik kayıtları merkezi helper ile senkronize edilir. Kaynak: [UcKDurumGuncelleCommandHandler.cs:561](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:561)
- U-162 [MEVCUT] Hedef KonulanAdet, Gelen + StokKarsilanan + ProjeKarsilanan + TedarikciKarsilanan - ProjeGonderilen toplamından türetilir. Kaynak: [UcKSandikIcerikSenkronizasyonHelper.cs:55](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikIcerikSenkronizasyonHelper.cs:55)
- U-163 [MEVCUT] Hedef fiziksel miktar toplam tahsis kapasitesini aşarsa senkronizasyon başarısız olur. Kaynak: [UcKSandikIcerikSenkronizasyonHelper.cs:59](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikIcerikSenkronizasyonHelper.cs:59)
- U-164 [MEVCUT] Dağıtımda seçili sandık varsa öncelik ona verilir; kalan fark diğer child kayıtlara deterministik sırayla dağıtılır. Kaynak: [UcKSandikIcerikSenkronizasyonHelper.cs:65](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikIcerikSenkronizasyonHelper.cs:65)
- U-165 [MEVCUT] Her child EksikAdet değeri max(etkin tahsis miktarı - KonulanAdet, 0) olarak yenilenir; etkin tahsis, helper'ın TahsisMiktari hesabından gelir ve ham child alanıyla her durumda özdeş olmak zorunda değildir. Kaynak: [UcKSandikIcerikSenkronizasyonHelper.cs:97](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikIcerikSenkronizasyonHelper.cs:97)
- U-166 [MEVCUT] Tam, Eksik, Proje, Stok, Tedarikçi ve Fazla işlemleri belirsiz sandık lokasyonunu varsayılan 3K deposuna taşır. Kaynak: [UcKDurumGuncelleCommandHandler.cs:647](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:647)
- U-167 [MEVCUT] Gelmedi ve Geri Gönderildi varsayılan 3K depo lokasyonu atamaz. Kaynak: [UcKDurumGuncelleCommandHandler.cs:669](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:669)

### 8.17. Tekil geri alma

- U-168 [MEVCUT] Tekil geri alma transaction içinde çalışır. Kaynak: [UcKDurumSifirlaCommandHandler.cs:37](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:37)
- U-169 [MEVCUT] Seçili SandikIcerik satıra ait olmalıdır. Kaynak: [UcKDurumSifirlaCommandHandler.cs:48](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:48)
- U-170 [MEVCUT] Seçilen sandık parçasında stok veya proje kaynağı varsa: ürünün birden çok sandık tahsisi varsa yalnız o child'ın geri alınması reddedilir, tüm satır geri alınmalıdır; ürünün tek tahsisi varsa (07.11.2026) sandık bazlı istek tüm satır geri alması olarak uygulanır (U-173, U-174, U-180: stok iadesi, donöre transfer iadesi). Ekran sandığa konmuş satırı her zaman sandık içeriğiyle geri aldığı için aksi halde projeden karşılanan ürün hiçbir yoldan geri alınamıyor, donör de U-172 ile kilitli kalıyordu. Kaynak: [UcKDurumSifirlaCommandHandler.cs:62](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:62)
- U-171 [MEVCUT] Sahaya aktarılmış, sevk kilitli veya Grid İptal satırı geri alınamaz. Kaynak: [UcKDurumSifirlaCommandHandler.cs:74](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:74)
- U-172 [MEVCUT] Başka projeye aktif kaynak veren satır, hedef transfer geri alınmadan sıfırlanamaz. Kaynak: [UcKDurumSifirlaCommandHandler.cs:89](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:89)
- U-173 [MEVCUT] Tüm satır geri almada stok kullanımı iade edilir; fazla teslimden doğan stok güvenle silinemiyorsa işlem durur. Kaynak: [UcKDurumSifirlaCommandHandler.cs:113](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:113); [UcKStokHareketGeriAlHelper.cs:15](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKStokHareketGeriAlHelper.cs:15)
- U-174 [MEVCUT] Tüm satır geri almada aktif sayaçlar sıfırlanır/reopen edilir ve tüm 3K kaynak kırılımları sıfıra çekilir. Kaynak: [UcKDurumSifirlaCommandHandler.cs:121](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:121)
- U-175 [MEVCUT] Tüm satır geri almada TeslimTarihi, açıklama, kaynak proje, geri gönderim sebebi ve yeniden-sevk borcu temizlenir. Kaynak: [UcKDurumSifirlaCommandHandler.cs:121](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:121)
- U-176 [MEVCUT] Sandık bazlı geri almada o child'ın fiziksel Grid miktarı aktif sayaçtan ve GelenMiktar'dan düşülür. Kaynak: [UcKDurumSifirlaCommandHandler.cs:143](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:143)
- U-177 [MEVCUT] Sandık bazlı geri almada yalnız o child'ın TedarikciKarsilanan payı ayrıca düşülür. Kaynak: [UcKDurumSifirlaCommandHandler.cs:164](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:164)
- U-178 [MEVCUT] Sandık bazlı geri alma önce kalan 3K tamamlanan miktar varsa Eksik, yoksa Bekliyor durumunu hesaplar. **Geri alınan miktar mevcut Grid sevk partisinden pozitif bir pay içeriyorsa**, sonraki parti helper'ı mevcut partiyi tekrar açar: 3K durum/karşılama tipi Bekliyor olur, teslim tarihi/açıklaması temizlenir. Diğer sandıklardaki kümülatif fiziksel teslim korunur; Bekliyor etiketi bütün eski teslimlerin sıfırlandığı anlamına gelmez. Kaynak: [UcKDurumSifirlaCommandHandler.cs:168](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:168), [GridUcKSevkPartisiKurali.cs:831](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:831). Aktif payın tekil/toplu geri alınması `GridUcKParcaliSevkPartisiRegresyonTests.EksikPartiSandikBazliSifirlaninca_YalnizPartiEksigiBorctanDusulurVeKalanBorcKorunur` ile doğrulanır.
- U-179 [MEVCUT] Eksik parti finalizasyonundan child geri alınırsa yalnız ilgili parti eksik borcu geri düzeltilir; önceki borç korunur. Kaynak: [GridUcKSevkPartisiKurali.cs:831](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:831)
- U-180 [MEVCUT] Tüm satır geri almada hedefe gelen aktif proje transferleri pasife çekilir ve kaynak ProjeGonderilen azaltılır. Donörün yeniden sevk borcu yeni kalanı aşamaz (07.11.2026): transferin donörde açtığı borç kapanır, başka nedenle açılmış ve hâlâ kalanı olan borç korunur; borç kalmazsa "Yeniden Sevk Gerekli" durumu aktif parti varsa Sevk Edildi'ye, yoksa Bekliyor'a döner. Aynı kural hedef satır silme ve çeki revizyonu geri almalarında da uygulanır (`ProjeTransferIadeKurali`). Önceden borç kalıyor, karşılanmış donör satır "Yeniden Sevk Gerekli" görünüyordu. Kaynak: [UcKDurumSifirlaCommandHandler.cs:196](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:196)
- U-181 [MEVCUT] Kalite ve Süreç yalnız satır tüm 3K hareketleriyle gerçekten başlangıç seviyesine döndüyse temizlenir. Kaynak: [UcKDurumSifirlaCommandHandler.cs:187](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:187)
- U-249 [MEVCUT] Sandık satırının kalıcı ürün bilgisi (`SandikIcerik.UrunBilgisi`: seri no, son kullanma tarihi, lot) işlem açıklamasından (`UcKAciklama`) bağımsızdır. 18 Ekim 2026'dan beri Grid ve 3K ekranları aynı alanı gösterir ve aynı kuralla düzenler: bilgi ürün adının altında görünür; iki ekranda da satırdaki etiket düğmesi ortak "Ürün bilgisi" penceresini açar (`UrunBilgisiDuzenleComponent`), 3K karşılama panelindeki ayrı "Ürün bilgisini kaydet" alanı da kalır. Düzenleme Grid/3K işlem kilitlerine (3K işlemi yapılmış, Grid İptal/Kapandı, Tadilatta, tam trafo) bağlı değildir ve karşılama/Grid Kaydet'iyle birleştirilmez; bilgi girmek yeni hareket üretmez. Sandık ekranı bilgiyi yalnız gösterir. Satır düğmesinin penceresi ("Ürün bilgisi ve açıklama", 08.11.2026) aynı kayıtla ekranın açıklamasını da düzenler: Grid ekranında Grid açıklaması, 3K ekranında 3K açıklaması (`AciklamaAlani`; Grid açıklaması Grid W, 3K açıklaması 3K W ister). İşlem sonrası not eklemenin yolu budur: tamamı teslim alınmış üründe 3K panelinin "Kaydet"i yeni teslim işlemi gönderdiği için reddedilir, pencere ise Grid/3K durumunu, miktarları ve sevk partisini değiştirmez. Açıklama çeki satırındadır (ürünün bütün sandık parçalarında ortaktır); çeki bağı olmayan saha manuel satırında düzenlenmez. Sevk kilidi ve ekrandaki eski değer kuralı (409) açıklamaya da uygulanır; çakışma varsa hiçbir alan yazılmaz. Değişen her alan ayrı hareket kaydı alır ("Grid/3K Açıklaması Güncellendi"). 3K karşılama panelindeki ürün bilgisi alanı değişmedi. Gerçekleşen çeki raporu (normal ve saha, PDF ve Excel; 08.11.2026) bilgiyi ayrı sütun açmadan AÇIKLAMA hücresinde, çeki/Grid/3K açıklamalarının altında "Ürün bilgisi: …" satırı olarak yazar; alt satırlara yazılmış bilgi virgülle tek satıra birleşir; bölünmüş üründe parçalar farklı bilgi taşıyorsa her biri "Ürün bilgisi (Sandık N): …" olarak doğal sandık sırasıyla ayrı satırdır, aynı bilgi bir kez yazılır (`RaporBicimleri.GetGerceklesenRaporAciklama`). Kayıt gerçek sandık tahsisi gerektirir (satır `SandikId` ve `SandikIcerikId` taşır; Grid listesi `GridUrunDto.SandikId`/`UrunBilgisi` ile 3K listesiyle aynı sandık satırının değerlerini döner); bölünmüş üründe her sandık parçası kendi bilgisini taşır. Sunucu gerçek proje tipinin Sandıklar, 3K veya Grid modülü W izinlerinden birini (`ProjectMenuOperation.ProductInfoWrite`; Grid W sandık yazmanın geri kalanını açmaz) ve sevk kilidini uygular; eski/yeni değer hareket geçmişine yazılır. İstek düzenlemeye başlanırken ekranda görülen değeri (`OncekiUrunBilgisi`) taşır: kayıtlı değer farklıysa (başka biri arada değiştirdiyse) 409 döner, kayıtlı bilgi ezilmez ve ekran listeyi tazeler; aynı değerin tekrarı çakışma sayılmaz. Grid/3K karşılama, Geri Gönderildi, tekil/sandık bazlı/toplu geri alma, kapatma ve sevk akışları bu alana yazmaz; U-175 ve U-178 açıklama temizliği ürün bilgisini etkilemez. Sandık taşımasında yeni hedef satıra kopyalanır, hedefte aynı ürünün satırı varsa iki bilgi birleştirilir. Kaynak: [SandikIcerikBilgisiGuncelleCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikIcerikBilgisiGuncelleCommandHandler.cs), [SandikIcerikUrunBilgisiKurali.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Models/SandikIcerikUrunBilgisiKurali.cs), [SandikUrunTasimaIslemi.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Services/SandikUrunTasimaIslemi.cs), [RequestMenuPermissionResolver.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/RequestMenuPermissionResolver.cs), [GridUrunListesiOkuyucu.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs).

### 8.18. Toplu geri alma

- U-182 [MEVCUT] Toplu geri alma, başarısız Result için özel exception üretip transaction'ı rollback eder. Kaynak: [UcKTopluSifirlaCommandHandler.cs:35](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:35)
- U-183 [MEVCUT] Seçimlerden herhangi biri sahaya aktarılmışsa tüm toplu istek işlem başlamadan reddedilir. Kaynak: [UcKTopluSifirlaCommandHandler.cs:83](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:83)
- U-184 [MEVCUT] Sevk kilitli, Grid İptal, zaten başlangıçta veya geçersiz child olan seçimler hata listesine alınır/atlanır. Kaynak: [UcKTopluSifirlaCommandHandler.cs:91](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:91)
- U-185 [MEVCUT] Child stok/proje kaynağı içeriyorsa sandık bazlı toplu geri alma çok tahsisli üründe reddedilir; tek tahsisli üründe U-170 gibi tüm satır geri alınır. Kaynak: [UcKTopluSifirlaCommandHandler.cs:110](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:110)
- U-186 [MEVCUT] Aktif giden proje transferi bulunan satır atlanır. Kaynak: [UcKTopluSifirlaCommandHandler.cs:139](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:139)
- U-187 [MEVCUT] Hiçbir satır geri alınamadıysa bütün transaction başarısızdır. Kaynak: [UcKTopluSifirlaCommandHandler.cs:307](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:307)
- U-188 [MEVCUT] En az bir başarı varsa diğer seçim hataları istemciye başarısızlık olarak dönmez; endpoint Success döner. Kaynak: [UcKTopluSifirlaCommandHandler.cs:322](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:322)
- U-189 [MEVCUT] Geri alınan satır/sandıklar için sandık durumu yeniden açma senkronizasyonu çalışır. Kaynak: [UcKTopluSifirlaCommandHandler.cs:310](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:310)

### 8.19. Toplu Tam Geldi

- U-190 [MEVCUT] Toplu Tam Geldi transaction içinde çalışır ve seçimleri parent+child bazında işler. Kaynak: [UcKTopluTamGeldiCommandHandler.cs:35](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTamGeldiCommandHandler.cs:35)
- U-191 [MEVCUT] Sevk kilitli, sahaya aktarılmış, Grid İptal/Kapandı veya Kalite Tadilatta satırlar atlanır. Kaynak: [UcKTopluTamGeldiCommandHandler.cs:69](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTamGeldiCommandHandler.cs:69)
- U-192 [MEVCUT] Açık aktif Grid partisi olmayan seçim atlanır. Kaynak: [UcKTopluTamGeldiCommandHandler.cs:87](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTamGeldiCommandHandler.cs:87)
- U-193 [MEVCUT] Tekil Tam Geldi ile aynı aktif-parti üst sınırı ve child sayaçları kullanılır. Kaynak: [UcKTopluTamGeldiCommandHandler.cs:95](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTamGeldiCommandHandler.cs:95)
- U-194 [MEVCUT] Dolu child, proje-transfer telafi paketi değilse atlanır. Kaynak: [UcKTopluTamGeldiCommandHandler.cs:109](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTamGeldiCommandHandler.cs:109)
- U-195 [MEVCUT] Başarılı seçimler kaydedildikten sonra hata varsa endpoint başarısız Result döndürür; Result dönmesi transaction rollback'i tetiklemez. Kaynak: [UcKTopluTamGeldiCommandHandler.cs:208](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTamGeldiCommandHandler.cs:208); [UnitOfWork.cs:86](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Repositories/UnitOfWork.cs:86)
- U-196 [UYUMSUZLUK] Bu nedenle toplu Tam Geldi istemcide hata gösterirken uygun satırlar kalıcı olarak güncellenmiş olabilir. Kaynak: [UcKTopluTamGeldiCommandHandler.cs:191](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTamGeldiCommandHandler.cs:191)

### 8.20. İş listesi

- U-197 [MEVCUT] İş listesi sayfa numarasını en az 1, sayfa boyutunu 1-100 aralığında sınırlar. Kaynak: [GetUcKIsListesiQueryHandler.cs:27](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKIsListesiQueryHandler.cs:27)
- U-198 [MEVCUT] Sevk edilmiş proje/sandıklar yalnız sevkiyat düzeltmesi açıksa iş listesinde kalabilir. Kaynak: [GetUcKIsListesiQueryHandler.cs:35](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKIsListesiQueryHandler.cs:35)
- U-199 [MEVCUT] İstatistik sayaçları SadeceBugun ve IsTipi filtreleri uygulanmadan önce hesaplanır. Kaynak: [GetUcKIsListesiQueryHandler.cs:87](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKIsListesiQueryHandler.cs:87)
- U-200 [MEVCUT] 3K iş listesi yalnız "3K Teslim Bekliyor" işi üretir (öncelik 1). Yeniden sevk gerekli ve Grid eksik geldi işleri Grid'in aksiyonudur ve yalnız Grid iş listesinde (G-089) görünür; 3K listesinde kart, sekme ve satır olarak yer almaz. Eski 'yeniden'/'eksik' tip filtresi tanınmaz, bütün teslim işleri döner. Kaynak: [GetUcKIsListesiQueryHandler.cs:182](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKIsListesiQueryHandler.cs:182)
- U-201 [MEVCUT] Teslim bekleyen işi yalnız aktif parti güvenle teslim edilebilir ve min(parti kalanı, satırın KalanMiktar'ı) pozitifse üretilir. Açık Grid partisi varken ihtiyaç stok/proje/tedarikçiyle kapanıp kalan 0 olmuşsa, karşılama kaynağı ne olursa olsun 3K işi yoktur; satır listeden ve özet sayaçlarından (Toplam, Teslim bekleyen, Bugün) düşer. Sınır 3K ürünler ekranı ve teslim komutuyla aynıdır; parti açık kaldığı için fiziksel gelirse Fazla Geldi yolu korunur (canlı PA600-27, 25.11.2026). Kaynak: [GetUcKIsListesiQueryHandler.cs:183](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKIsListesiQueryHandler.cs:183)
- U-202 [MEVCUT] İş listesi kalanı satırın merkezi `CekiSatiri.KalanMiktar`'ıdır: max(istenen - gelen - stok - proje - tedarikçi + proje çıkışı - trafo, 0); Grid İptal/Kapandı için sıfır, hatalı ürün veya Hatalı/Uyumsuz Gönderim varken en az 1. Kaynak: [GetUcKIsListesiQueryHandler.cs:188](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKIsListesiQueryHandler.cs:188)
- U-203 [MEVCUT] Pagination satır sayısına değil proje grubu sayısına uygulanır; bir sayfa seçilen projelerin tüm iş satırlarını döndürür. Kaynak: [GetUcKIsListesiQueryHandler.cs:112](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKIsListesiQueryHandler.cs:112)
- U-204 [MEVCUT] Sorgu aday satırları önce veritabanından listeye alır, tip eşleme/filtre/gruplama ve pagination'ı bellekte yapar. Kaynak: [GetUcKIsListesiQueryHandler.cs:49](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKIsListesiQueryHandler.cs:49)

### 8.21. Ürün listesi DTO ve önyüz davranışı

- U-205 [MEVCUT] Backend aktif parti teslim, aktif parti kalan, fazla teslim ve geri gönderim kararlarını DTO'da ayrı alanlarla gönderir. Kaynak: [UcKUrunDto.cs:42](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/DTOs/UcKUrunDto.cs:42)
- U-206 [MEVCUT] Her sandık satırının aktif parti kalanı parent parti kalanı, merkezi kalan ve child aktif payının en küçüğüdür. Kaynak: [GetUcKUrunlerQueryHandler.cs:210](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKUrunlerQueryHandler.cs:210)
- U-207 [MEVCUT] Proje transfer telafi paketinde child boşluğu yerine satırın merkezi kalanı kullanılabilir. Kaynak: [GetUcKUrunlerQueryHandler.cs:210](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKUrunlerQueryHandler.cs:210)
- U-208 [MEVCUT] Önyüz yeni backend alanı varsa fiziksel işlem uygunluğunda bu alanı tek otorite kabul eder. Kaynak: Önyüz [uck-urunler.component.ts:927](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:927)
- U-209 [MEVCUT] Yeni alanlar hiç yoksa önyüz enum tabanlı legacy fallback kullanır. Kaynak: Önyüz [uck-urunler.component.ts:942](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:942)
- U-210 [MEVCUT] Geri gönderim sözleşmesinin yalnız yarısı gelirse önyüz güvenli biçimde aksiyonu kapatır; tam legacy payload'da GelenMiktar fallback'i vardır. Kaynak: Önyüz [uck-urunler.component.ts:975](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:975)
- U-211 [MEVCUT] Panel Tam Geldi miktarını aktif Grid partisinin backend'den gelen kalanından otomatik doldurur ve input'u kapatır. Kaynak: Önyüz [uck-urunler.component.ts:607](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:607)
- U-212 [MEVCUT] Eksik/Fazla/Geri/Kaynak işlemlerinde panel açılış miktarı kümülatif değer değildir; yeni hareket için sıfırdan başlar, Geri iade üst sınırıyla açılır. Kaynak: Önyüz [uck-urunler.component.ts:607](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:607)
- U-213 [MEVCUT] Panel Güncel Kalan değerini frontend'de yeniden hesaplamaz; DTO'daki kalan alanını gösterir. Kaynak: Önyüz [uck-urunler.component.ts:1081](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:1081)
- U-214 [MEVCUT] Kaydetme sonrası önyüz UCK_UPDATED bildirimi yayıp listeyi API'den tekrar yükler. Kaynak: Önyüz [uck-urunler.component.ts:1276](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:1276); [uck.service.ts:30](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/core/services/uck.service.ts:30)
- U-215 [MEVCUT] Satır anahtarı child varsa SandikIcerikId, yoksa CekiSatiriId ile kurulur; çoklu sandık seçimleri ayrışır. Kaynak: Önyüz [uck-urunler.component.ts:338](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:338)
- U-216 [MEVCUT] Toplu istek hem parent ID listesini hem child seçim listesini gönderir. Kaynak: Önyüz [uck-urunler.component.ts:1393](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:1393)
- U-217 [MEVCUT] Saha/yedek manuel SandikIcerik satırları sorguda tamamlanmış gösterilir ve 3K işlemine kapalıdır. Kaynak: [GetUcKUrunlerQueryHandler.cs:325](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKUrunlerQueryHandler.cs:325); Önyüz [uck-urunler.component.ts:226](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:226)
- U-218 [MEVCUT] Ürün ekranı proje/sandık listesini tek çağrıda alır ve görünen filtreyi istemcide uygular; ürün pagination sözleşmesi yoktur. Kaynak: Önyüz [uck.service.ts:35](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/core/services/uck.service.ts:35); [uck-urunler.component.ts:318](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:318)
- U-219 [MEVCUT] Güncel 3K ürün ekranının aktif işlem çağrıları api/UcK servislerini kullanır; bu ekran eski Sandik teslim endpointlerini çağırmaz. Sandik servisinde legacy teslimAl/topluTeslimAl metotlarının hâlâ tanımlı olması bu ekranın sözleşmesini değiştirmez. Kaynak: Önyüz [uck-urunler.component.ts:1276](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler.component.ts:1276); [uck.service.ts:66](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/core/services/uck.service.ts:66); [sandik.service.ts:50](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/core/services/sandik.service.ts:50)

### 8.22. Eski UcKTeslimAl endpointleri

- U-220 [MEVCUT] Eski tekil PUT api/Sandik/teslim-al ve toplu POST api/Sandik/toplu-teslim-al endpointleri hâlâ controller'da açıktır. Kaynak: [SandikController.cs:108](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/SandikController.cs:108)
- U-221 [MEVCUT] Eski tekil endpoint de saha, sevk kilidi, İptal/Kapandı, Tadilatta ve aktif-parti üst sınırını uygular. Kaynak: [UcKTeslimAlCommandHandler.cs:48](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UcKTeslimAlCommandHandler.cs:48)
- U-222 [MEVCUT] Eski tekil endpoint istenen miktar üst sınırı aşarsa reddeder; sessiz kırpma yapmaz. Kaynak: [UcKTeslimAlCommandHandler.cs:75](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UcKTeslimAlCommandHandler.cs:75)
- U-223 [UYUMSUZLUK] Eski tekil endpoint UcK Tam/Eksik etiketini yalnız kümülatif GelenMiktar >= IstenenAdet karşılaştırmasıyla seçer; alternatif kaynakları hesaba katmaz. Kaynak: [UcKTeslimAlCommandHandler.cs:98](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UcKTeslimAlCommandHandler.cs:98)
- U-224 [MEVCUT] Eski toplu endpoint istenen miktarı aktif-parti üst sınırına Math.Min ile kırpar. Kaynak: [UcKTopluTeslimAlCommandHandler.cs:105](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UcKTopluTeslimAlCommandHandler.cs:105)
- U-225 [UYUMSUZLUK] Böylece eski toplu endpoint aşan miktarı reddetmek yerine izin verilen kadarını işler. Kaynak: [UcKTopluTeslimAlCommandHandler.cs:108](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UcKTopluTeslimAlCommandHandler.cs:108)
- U-226 [UYUMSUZLUK] Eski toplu endpoint de Tam/Eksik etiketini yalnız GelenMiktar ile ana istek karşılaştırmasından üretir. Kaynak: [UcKTopluTeslimAlCommandHandler.cs:128](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UcKTopluTeslimAlCommandHandler.cs:128)
- U-227 [MEVCUT] Her iki eski endpoint aktif-parti sayacını ve SandikIcerik senkronizasyonunu kullanır; çift saymayı merkezi helper engeller. Kaynak: [UcKTeslimAlCommandHandler.cs:75](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UcKTeslimAlCommandHandler.cs:75); [UcKTopluTeslimAlCommandHandler.cs:108](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UcKTopluTeslimAlCommandHandler.cs:108)

### 8.23. Test kapsamı ve görünür boşluklar

- U-228 [TEST] İkinci Grid partisi ile tekil/toplu 3K kombinasyonları ve çift saymama regresyon testleri vardır. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:25](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:25)
- U-229 [TEST] Legacy açık parti, Gelmedi materializasyonu ve kaynak sonrası davranış testleri vardır. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:180](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:180)
- U-230 [TEST] Eksik/Gelmedi borcunun bir kez eklenmesi ve child geri alma testleri vardır. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:533](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:533)
- U-231 [TEST] Geri gönderim; proje çıkışı, karışık kaynak, açık parti blokajı ve tekrarlı parçalı iade ile test edilir. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:668](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:668)
- U-232 [TEST] Çoklu tahsis parent-child sayaç, seçili sandık ve seçimsiz dağıtım senaryoları test edilir. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:1388](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:1388)
- U-233 [TEST] Eski tekil/toplu teslim endpointlerinin aktif-parti üst sınırı test edilir. Kaynak: [GridUcKParcaliSevkPartisiRegresyonTests.cs:1314](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:1314)
- U-234 [TEST] Proje transfer telafi adaylığı, tek sandık şartı, miktar üst sınırı ve tekrar çalıştırmama testleri vardır. Kaynak: [UcKProjeTransferTelafiTeslimKuralTests.cs:11](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/UcKProjeTransferTelafiTeslimKuralTests.cs:11)
- U-235 [TEST] Kaynak sonrası tam/sandık bazlı reset ve sahte yeniden-sevk borcu bırakmama testleri vardır. Kaynak: [UcKSevkKaynakSonrasiSifirlamaTests.cs:18](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/UcKSevkKaynakSonrasiSifirlamaTests.cs:18)
- U-236 [TEST] Önyüz aktif parti gate'i, otomatik Tam miktarı, Eksik input'u, Fazla ve Geri sözleşmesi test edilir. Kaynak: Önyüz [uck-urunler-sevk-partisi.spec.ts:70](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler-sevk-partisi.spec.ts:70)
- U-237 [TEST] Güncel ana miktar, orijinal miktar ve çoklu tahsis gösterim ayrımı önyüz testlerine sahiptir. Kaynak: Önyüz [uck-urunler-miktar.spec.ts:15](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler-miktar.spec.ts:15)
- U-238 [DOĞRULANDI] Grid Tam + kısmi 3K teslim + pozitif kalan satırında alternatif kaynakların kapalı kalması `UcKKaynakTransferStokIadeKatalogTests.GridTam_OtuzBesHedeftenOtuzIkiTeslimde_AlternatifKaynakKapaliKalirVeYazmaYapilmaz` testiyle doğrudan doğrulanır. Grid'e gelen 35 adedin yalnız 32'sinin teslim edilmesi, kalan 3'ün farklı kaynaktan tekrar karşılanmasına izin vermez; miktar sonradan 32'den 35'e artırılıp Grid kabulü gerçekten eksik kalan senaryo farklıdır.
- U-239 [UYUMSUZLUK] Projeden karşılama endpointine UI filtrelerini aşan farklı ürün kaynağı gönderilmesini reddeden bir backend testi/kuralı bulunmamaktadır.
- U-240 [UYUMSUZLUK] Toplu Tam Geldi'nin kısmi başarı kaydedip hata Result döndürmesi, kullanıcı arayüzünde işlem başarısız sanılmasına yol açabilecek mevcut sözleşmedir.

### 8.24. Kabul edilen hedefler ve değişiklik sınırı

- U-241 [KABUL EDİLEN HEDEF] Aktif Grid partisi miktarı ile kümülatif 3K gelen miktarı ayrı tutulmaya devam etmelidir.
- U-242 [KABUL EDİLEN HEDEF] Yeni parti teslimleri yalnız o partinin karşılanan sayacını artırmalı ve kalanını azaltmalı; önceki partinin teslimi tekrar sayılmamalıdır.
- U-243 [KABUL EDİLEN HEDEF] Çoklu sandıkta parent ve child aktif sayaçları birlikte, tahsis paylarını aşmadan ilerlemelidir.
- U-244 [KABUL EDİLEN HEDEF] Legacy geçmiş kesin değilse otomatik tahmin yerine 409/veri mutabakatı davranışı korunmalıdır.
- U-245 [KABUL EDİLEN HEDEF] Grid Tam + 35 ihtiyaç + 32 sevk/teslim + 3 kalan örneği, tanımlı geri gönderim/borç/proje-transfer istisnası yoksa alternatif kaynağa açılmamalıdır.
- U-246 [KABUL EDİLEN HEDEF] Önyüz fiziksel teslim miktarını kendisi türetmemeli; backend aktif-parti kararını kullanmalıdır.
- U-247 [KABUL EDİLEN HEDEF] Orijinal çeki miktarı yalnız geçmiş/gösterim alanı olmalı, güncel tahsis ve teslim hesaplarına geri sokulmamalıdır.
- U-248 [KABUL EDİLEN HEDEF] Bu belgede [UYUMSUZLUK] olarak işaretlenen maddeler otomatik değişiklik talebi değildir; ayrı iş kararı ve regresyon testi olmadan üretim davranışı değiştirilmemelidir.

---

<a id="kaynak-tahsis"></a>

## 9. Kaynak, tahsis, taşıma ve çeki güncelleme kuralları

Bu bölüm mevcut çalışma ağacındaki backend kodunun ve belirtilen testlerin envanteridir; yeni bir iş kuralı önerisi değildir. Kaynak referansları depo köküne göre `dosya: satır` yerine doğrudan `dosya:satır` biçimindedir. Veritabanında işlem yapılmamıştır.
“Ana 3K yolu”, `api/UcK/durum-guncelle` komutunu ifade eder. Ayrı Sandık/Stok uçları aynı işlem adı kullanılsa da aynı kurallara sahip kabul edilmemelidir. Ekranın hangi eski ucu çağırdığı bu bölümün kapsamı dışında kalır.
Tamamlanma, liste görünürlüğü, genel yetki/onay ve sandık sevkiyat durumları ana dokümanın diğer bölümlerinde ele alınır. Burada bu konuların kaynak/tahsis işlemlerine sınır koyan tarafı belirtilmiştir.

### 9.A. Miktarların anlamı ve kaynak karşılama ön koşulları

- **K-001 — Ana talep, sandık tahsisi ve fiili teslim farklı verilerdir.** `IstenenAdet` güncel çeki toplamı; `TahsisMiktari` belirli sandığın ayrılmış payı; `KonulanAdet` sandıkta karşılanan fiziksel miktardır. Birini artırmak diğerinin gerçekleştiği anlamına gelmez.
  Ana kümülatif fiziksel toplam `GelenMiktar + StokKarsilanan + ProjeKarsilanan + TedarikciKarsilanan - ProjeGonderilen` olarak hesaplanır; kaynak kalemleri ayrıca tekrar toplanmamalıdır.
  Kaynak: [CekiSatiri.cs:193](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:193); [UcKSandikIcerikSenkronizasyonHelper.cs:55](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikIcerikSenkronizasyonHelper.cs:55).

- **K-002 — Ana 3K yolunda terminal Grid durumları kaynak karşılamasını da kapatır.** Grid `Iptal` veya `GridKapandi` iken tekli karşılama kabul edilmez; sevk kilitli sandık ve aktif saha kaynağı kontrolleri ayrıca uygulanır.
  `KaliteDurumu` lookup kaydının adı `Tadilatta` ise tekli 3K işlemi engellenir. Bu kontrolün toplu tedarikçi ucunda da bulunduğu varsayılmamalıdır; fark K-058'de belirtilmiştir.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:91](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:91); [UcKDurumGuncelleCommandHandler.cs:129](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:129).

- **K-003 — Kabul edilmiş alternatif kaynak kapısı korunur.** Proje/stok/tedarikçi karşılaması Grid `EksikGeldi`, `Gelmedi` veya `TrafoSevk` durumunda açılır; yahut kalan pozitifken iade tipi, iade miktarı veya yeniden sevk ihtiyacı bulunmalıdır.
  Yalnız `Grid=TamGeldi` ve sıradan pozitif kalan bulunması kaynak karşılamasını açmaz. Başka projeye verilen miktarın telafisi için, kalan pozitif ve `ProjeGonderilen>0` olduğunda yalnız `ProjedenKarsilandi` özel dalı vardır.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:145](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:145); [UcKTopluTedarikciCommandHandler.cs:166](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:166).

- **K-004 — Kaynak karşılaması hedef ana talebi ve fiziksel tahsis kapasitesini aşamaz.** Ana 3K yolunda yeni miktarla oluşacak `Gelen + Karsilanan - ProjeGonderilen + Trafo` toplamı `IstenenAdet` sınırını geçemez.
  Sandık kaydı varsa `Gelen + Stok + Proje + Tedarikci - ProjeGonderilen + yeniKaynak` toplamı ayrıca etkin tahsis toplamına karşı doğrulanır. Tahsis yetersizliğinde teslimi sessizce kırpmak veya tahsisi büyütmek yerine işlem reddedilir. Tek istisna tekil tedarikçi teslimidir: kalanı veya kapasiteyi aşan adet kırpılmaz, kullanıcının açık stoka aktarma onayıyla fazla teslim olarak stoğa alınır (K-061).
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:290](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:290); test: [GridUcKParcaliSevkPartisiRegresyonTests.cs:63](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:63).

- **K-005 — Kaynak karşılaması eski aktif sevkin izini kaybettirmemelidir.** Ana tekli kaynak işlemi ve toplu tedarikçi, son 3K tipini değiştirmeden önce güvenli legacy aktif sevk bilgisini somutlaştırır; belirsiz eski dağılımda reddeder.
  Yeni takip sayacı ile eski `null` değerleri aynı anlamda değildir. Kaynak karşılaması Grid teslimi olarak sayılmaz; kendi kaynak kırılımına eklenir ve mevcut yeniden sevk ihtiyacı karşılanan miktar kadar azaltılır.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:333](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:333); [UcKDurumGuncelleCommandHandler.cs:682](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:682).

### 9.B. Başka projeden karşılama ve transfer zinciri

- **K-006 — Ana 3K proje karşılamasında kaynak satır açıkça seçilir.** Miktar pozitif, kaynak proje metni dolu ve `KaynakCekiSatiriId` pozitif olmalıdır; satır ID üzerinden bulunur, bulunamazsa 404 döner.
  Aynı proje kontrolü hedef projenin gerçek `ProjeNo` değeri ile istek içindeki `KaynakHedefProjeNo` metnini karşılaştırır. Bu kontrolü kaynak satırın gerçek proje ID'siyle yapılan bir eşitlik kontrolü gibi yorumlamamak gerekir.
  Seçilecek kaynak satırların listesi ayrı bir okuma ucundan, hedef projenin 3K W izniyle gelir; kaynak projenin Grid izni gerekmez ve manuel saha/yedek içerikleri listelenmez (U-250–U-255).
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:225](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:225); [UcKDurumGuncelleCommandHandler.cs:699](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:699).

- **K-007 — Donör projenin kullanılabilir miktarı özel bir formüldür.** Ana 3K ve FB karşılamasında `max(GelenMiktar + ProjeKarsilanan - ProjeGonderilen, 0)` kullanılır; istek bundan büyük olamaz.
  Stoktan/tedarikçiden karşılananlar ve `TrafoSevkAdet` bu kaynak havuzuna dahil değildir. Liste DTO'sundaki `NetKullanilabilir=Konulan` alanıyla aynı kavrammış gibi kullanılmamalıdır.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:780](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:780); [FBDenKarsilaCommandHandler.cs:78](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/FBDenKarsilaCommandHandler.cs:78); [GetUcKUrunlerQueryHandler.cs:301](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Queries/GetUcKUrunlerQueryHandler.cs:301).

- **K-008 — Aktif saha kaynağı normal projeden yeniden tüketilemez.** Ana 3K yolunda hem hedef normal kaynak satır hem donör kaynak satır için saha ilişkisi kontrol edilir; işlem ilişkili saha projesinde yürütülmelidir.
  `KaynakCekiSatiriId` taşıyan türetilmiş saha satırı bu “normal kaynak satır” blokajına girmez. Aktif ilişki yeni aktarım defterinden, eski kayıtlarda saha proje türü + kaynak satır bağlantısından bulunabilir.
  Kaynak: [SahaAktarimBlokajHelper.cs:12](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SahaAktarimBlokajHelper.cs:12); [SahaTamamlamaService.cs:153](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/SahaTamamlamaService.cs:153); [UcKDurumGuncelleCommandHandler.cs:710](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:710).

- **K-009 — Kaynak ve hedef farklı sayaçlarla izlenir.** Hedefte `KarsilananMiktar` ve `ProjeKarsilanan` artar; donörde `ProjeGonderilen` artar, durum ve kalan yeniden hesaplanır.
  Donörün eski `GelenMiktar` değeri silinmez: başka projeye gönderim ayrı düşüm olarak taşınır. Donörün `SandikIcerik` dağılımını bu helper doğrudan yeniden dağıtmaz; bunu eşzamanlı fiziksel sandık taşıma işlemi olarak yorumlamamak gerekir.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:445](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:445); [UcKDurumGuncelleCommandHandler.cs:719](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:719).

- **K-010 — Donörde telafi sevki ihtiyacı koşullu açılır.** Kaynak verdikten sonra donörde kalan pozitif, Grid sevk durumu `SevkEdildi` ve sevk miktarı pozitifse borç `max(eskiBorç, KalanMiktar)` olur ve sevk durumu `YenidenSevkGerekli` yapılır.
  Bu dal yeni bir fiziksel teslim yaratmaz; önceki sevk miktarını da sıfırlamaz. Sevk edilmemiş donörün durumu bu helper tarafından zorla yeniden sevke çevrilmez.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:789](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:789); [FBDenKarsilaCommandHandler.cs:161](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/FBDenKarsilaCommandHandler.cs:161).

- **K-011 — Ana 3K yolu transfer defteri oluşturur.** Kaynak/hedef projeler satırların çekileri üzerinden çözülür; `ProjeTransfer` kaydı iki proje, iki satır, miktar, kullanıcı, tarih ve aktif durum içerir.
  Hedefin önceki aktif dışarı verme kaydı varsa zincir seviyesi/tarihe göre ilk kayıt ebeveyn seçilir; yeni kayıt `Telafi`, aksi halde `Karsilama` olur. `ParentTransferId`, `RootTransferId`, `ZincirSeviyesi` ilişkiyi taşır.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:735](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:735); [UcKDurumGuncelleCommandHandler.cs:748](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:748).

- **K-012 — Tek sandıklı proje-transfer telafisinde özel teslim hesabı vardır.** Daha önce başka projeye vermiş, yeniden sevki yapılmış, iki 3K alanı Bekliyor ve teslim tarihi boş satırda ham kalan pozitifse telafi adayı oluşur; uygulama yalnız bir tahsiste etkindir.
  Yeni sevk miktarı ham kalanı aşmıyorsa yeni sevkin tamamı karşılanır; eski fiziksel sandık tutarı bir kez daha sevkten düşülmez. Çoklu tahsis için bu tek-sandık kestirmesi uygulanmaz.
  Kaynak: [UcKProjeTransferTelafiTeslimKural.cs:13](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKProjeTransferTelafiTeslimKural.cs:13); test: [UcKProjeTransferTelafiTeslimKuralTests.cs:11](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/UcKProjeTransferTelafiTeslimKuralTests.cs:11).

### 9.C. Stok, tedarikçi ve fazla teslim

- **K-013 — Ana 3K stok karşılaması ürün adına göre eşleşir.** Pozitif miktar ve stok ID gerekir; stok bulunmalı, `MalzemeAdi` ile satır `Aciklama` normalize edilerek eşit olmalıdır.
  Normalizasyon harf/rakam/boşluk dışını temizler, boşlukları birleştirir ve Türkçe küçük harfe çevirir. Bu handler'da ayrıca barkod veya birim eşitliği aranmadığından “barkodu eşleşen stok şartı” şeklinde yazılmamalıdır.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:244](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:244).

- **K-014 — Stok miktarı tüketilir ve tüketim deftere yazılır.** `StokKaydi.Miktar` istek kadar azalır; sıfırsa durum `Tukendi` olur. Hedefte `StokKarsilanan` ile `KarsilananMiktar` artar.
  `StokHareketi` stok, çeki satırı, proje, kullanıcı, miktar, işlem tipi ve tarihi tutar. Ana 3K yolunda tüketim miktarı pozitif yazılır; ayrı Sandık yolunda negatif olması nedeniyle ters işlem mutlak değeri kullanır.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:457](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:457); [StoktanKarsilaCommandHandler.cs:78](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/StoktanKarsilaCommandHandler.cs:78).

- **K-015 — Uygun stok listesi ve işlem doğrulaması aynı katman değildir.** `GetUygunStoklarAsync` yalnız Aktif ve miktarı pozitif stokları, kod/ad aramasıyla listeler.
  Ana 3K kaydetme yolu stok ID üzerinden varlık, ad eşleşmesi ve yeterli miktarı yeniden kontrol eder; bu handler'da stok durumu için ayrı Aktif kontrolü yoktur. Liste filtresi tek başına kayıt işlemi güvencesi sayılmaz.
  Kaynak: [StokService.cs:39](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/StokService.cs:39); [UcKDurumGuncelleCommandHandler.cs:249](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:249).

- **K-016 — Tedarikçi karşılaması manuel miktar kaydıdır.** Tekli ana 3K yolunda miktar pozitif olmalıdır; kaynak kapısı geçerli kalır. Hedef toplam/tahsis sınırını aşan adet reddedilmez, K-061'e göre fazla teslim olarak ayrılır; sayaçlara yalnız sınır içindeki adet eklenir.
  `TedarikciKarsilanan` ve `KarsilananMiktar` artar. Bu komutta tedarikçi kartı/ID/adı eşleştirilmez ve stok bakiyesi düşülmez; işlem “hangi tedarikçi kartından tüketildi” defteri olarak değerlendirilmemelidir.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:270](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:270); [UcKDurumGuncelleCommandHandler.cs:486](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:486).

- **K-017 — Toplu tedarikçi ayrı ayrı kalanları kapatır.** Seçili içerik yoksa ana kalan, içerik varsa `max(etkinTahsis - KonulanAdet, 0)` kullanılır; kalan sıfırsa satır atlanır.
  Çocuk ID'si satıra ait olmalıdır. Seçimler `(CekiSatiriId, SandikIcerikId)` çiftine göre tekilleştirilir; içerikli seçim listesi doluysa yalın satır ID listesi yerine o liste kullanılır.
  Kaynak: [UcKTopluTedarikciCommandHandler.cs:60](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:60); [UcKSandikSecimDto.cs:11](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikSecimDto.cs:11).

- **K-018 — Toplu tedarikçide uygunsuz satırlar atlanabilir.** Bulunamayan, kilitli, normal-saha kaynağı, terminal Grid durumlu veya kaynak kapısı kapalı satırlar hata listesine eklenir; uygun satırlar işlenir.
  Sonunda Save yapılır ve hata varsa “N ürün güncellendi, M hata” sonucu dönebilir. Bunu “bir hata varsa bütün toplu tedarikçi geri alınır” garantisi olarak belgelememek gerekir; toplu resetin davranışı farklıdır.
  Kaynak: [UcKTopluTedarikciCommandHandler.cs:46](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:46); [UcKTopluTedarikciCommandHandler.cs:143](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:143).

- **K-019 — Fazla teslim normal talep ve stok fazlasını ayırır.** Pozitif fazla adet ve `StogaAktar=true` gerekir; güvenli, açık fiziksel Grid sevki bulunmalıdır.
  Önce normal ihtiyaç/aktif sevk sınırında teslim karşılanır, istek miktarındaki fazla ayrı stok kaydı olur. Fazla miktar talep satırının normal `GelenMiktar` değerine sınırsız eklenmez.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:210](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:210); [UcKDurumGuncelleCommandHandler.cs:274](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:274); [UcKDurumGuncelleCommandHandler.cs:495](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:495).

- **K-020 — Fazla teslim stoğunun menşei korunur.** Yeni stok kaydına barkod, ürün adı, birim, kaynak proje, `Fazla teslim` (tedarikçi fazlasında `Tedarikçi fazla teslim`) giriş nedeni ve aktif durum yazılır.
  `FazlaTeslimStogaAktarildi` hareketi stokla kaynak çeki satırını ilişkilendirir. Aynı isimli mevcut stoğa sessizce birleştirmek bu helper'ın davranışı değildir.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:607](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:607).

- **K-061 — Tekil tedarikçi teslimi kalanı aşarsa fazlası stoğa alınır.** Sunucu normal adedi `min(gelen, satır kalanı, sandık tahsis kapasitesi kalanı)` olarak hesaplar (K-004 formülleri); `TedarikciKarsilanan`, `KarsilananMiktar`, borç kapatma ve sandık senkronu yalnız normal adetle yapılır.
  Aşan adet Fazla Geldi ile aynı yoldan ayrı stok kaydı ve `FazlaTeslimStogaAktarildi` (34) hareketiyle stoğa alınır; mevcut stoğa birleştirilmez (K-020), tam geri alma bu stoğu tersler (K-028). Aşan adet varken `StogaAktar` işaretli değilse veya ürünün kalanı yoksa (yalnız fazla) işlem hiçbir sayaç değiştirmeden reddedilir; ikinci durumda Fazla Geldi kullanılır. Ekrandaki sandık kalanı yalnız ön izlemedir. Toplu tedarikçi (`UcKTopluTedarikciCommand`) kalanın tamamını karşılar ve bu kuralın kapsamı dışındadır.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs) (`TedarikciTeslimBolumu`).

- **K-021 — Kaynaktan fiziksel karşılama depo konumunu yalnız belirsizse doldurur.** Tam/eksik teslim, proje/stok/tedarikçi ve fazla teslim sonucunda ilgili sandıkların Belirsiz lokasyonu 3K olur.
  Kullanıcı tarafından belirlenmiş başka bir lokasyon burada ezilmez. Gelmedi/iade işlemleri bu pozitif fiziksel konum tetikleyicileri arasında sayılmaz.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:647](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:647); [UcKDurumGuncelleCommandHandler.cs:669](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:669).

### 9.D. İade ve kaynak işlemlerini geri alma

- **K-022 — Grid'e iade edilebilir miktar tüm kaynakların toplamı değildir.** Ana düzeyde sınır `max(GelenMiktar - ProjeGonderilen, 0)`; seçili içerikte ek sınır `max(Konulan - Stok - Proje - Tedarikci, 0)` olur.
  Stok/proje/tedarikçi karşılamaları Grid'e iade edilecek fiziksel Grid payına dahil edilmez. Çoklu tahsiste hangi sandıktan iade edildiği belirtilmeden iade kabul edilmez.
  Kaynak: [GridUcKSevkPartisiKurali.cs:292](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:292); [GridUcKSevkPartisiKurali.cs:305](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:305); [UcKDurumGuncelleCommandHandler.cs:64](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:64).

- **K-023 — İade için neden, miktar ve güvenli sevk durumu gerekir.** Geçerli iade nedeni, pozitif miktar ve hesaplanan iade üst sınırı kontrol edilir; tamamlanmamış açık aktif sevk varken iade dalı açılmaz.
  İadede gerçek Grid gelen ve ilgili aktif karşılanan sayaç düşer, iade ve yeniden sevk miktarı artar. Stok/proje/tedarikçi sayaçları iade adı altında azaltılmaz.
  Kaynak: [UcKDurumGuncelleCommandHandler.cs:203](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:203); [UcKDurumGuncelleCommandHandler.cs:280](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:280); [UcKDurumGuncelleCommandHandler.cs:524](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:524).

- **K-024 — Başka projeye verilmiş malzeme donörde önce sıfırlanamaz.** Aktif dışarı giden `ProjeTransfer` kaydı bulunan satırda 3K reset, hedefteki karşılamanın önce geri alınmasını ister.
  Bu sıra donörde kullanılabilir stoğu geri yaratıp aynı anda hedefteki teslimi geçerli bırakmayı önler. Tekli ve toplu sıfırlama aynı dışarı-giden transfer koşulunu kontrol eder.
  Kaynak: [UcKDurumSifirlaCommandHandler.cs:90](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:90); [UcKTopluSifirlaCommandHandler.cs:139](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:139).

- **K-025 — Hedefte tam 3K reset gelen proje transferlerini tersler.** Donör `ProjeGonderilen` değeri transfer miktarı kadar, sıfır altına inmeyecek şekilde azaltılır; donör durumu/kalanı yeniden hesaplanır.
  Defter silinmez; transfer `GeriAlindi` olur, iptal tarihi ve açıklaması yazılır. Seçili tek sandık reseti bu transfer tersleme dalını çalıştırmaz; proje kaynağı içeren seçili parçalar zaten engellenir.
  Kaynak: [UcKDurumSifirlaCommandHandler.cs:198](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:198); [UcKTopluSifirlaCommandHandler.cs:247](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:247).

- **K-026 — Tam reset stok defterini de geri alır.** Stoktan karşılamaların `abs(Miktar)` toplamı stoğa geri eklenir; fazla teslimden yaratılan miktar ilgili stoktan düşülür ve stok durumu pozitif/sıfır bakiyeye göre güncellenir.
  Geri alınan satıra ait hareket kayıtları kaldırılır. Helper önce bütün mevcut stok gruplarını doğrular, sonra bakiyeleri değiştirir; bir gruptaki engel yüzünden önceki grup yarım değişmez.
  Kaynak: [UcKStokHareketGeriAlHelper.cs:35](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKStokHareketGeriAlHelper.cs:35); [UcKStokHareketGeriAlHelper.cs:80](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKStokHareketGeriAlHelper.cs:80).

- **K-027 — Fazla teslimden oluşan stok tüketilmişse kök işlem hemen geri alınamaz.** Aynı stokta geri alınan hareket kümesi dışında başka hareket bulunması veya stok miktarının oluşturulan miktardan az olması geri almayı engeller.
  Önce tüketen işlemlerin terslenmesi gerekir. Veri bozukluğu notu: ilgili stok kartı hiç bulunamazsa helper o grubu atlar; “eksik stok kartı daima hata verir” garantisi kodda yoktur.
  Kaynak: [UcKStokHareketGeriAlHelper.cs:43](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKStokHareketGeriAlHelper.cs:43).

- **K-028 — Seçili sandık reseti ana satırın tamamını sıfırlamaz.** Seçili içerikte stok/proje karşılaması varsa çok tahsisli üründe reddedilir, tek tahsisli üründe tüm satır geri alınır (U-170); uygunsa seçili Grid fiziksel payı ile tedarikçi payı ana toplamdan çıkarılır ve diğer sandıkların payları korunur.
  Aktif sevk erken sonuçlandırma bayrağı son kaynak tipi değişmiş olsa da esas alınır; geri açılan mevcut sevkin hesaplanan açığı borçtan sıfır altına inmeyecek şekilde düşülür. `false` bayrağında sırf türetilmiş `EksikGeldi` etiketiyle eski borç silinmez; toplam borç kökenlere ayrılmış bir defter olmadığından karmaşık eski-borç/kaynak mahsup senaryoları ayrıca doğrulanmalıdır.
  Kaynak: [UcKDurumSifirlaCommandHandler.cs:62](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:62); [UcKDurumSifirlaCommandHandler.cs:143](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:143); test: [UcKSevkKaynakSonrasiSifirlamaTests.cs:18](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/UcKSevkKaynakSonrasiSifirlamaTests.cs:18).

- **K-029 — Resetin kapsamı ve toplu sonucu önemlidir.** Tam reset 3K gelen/kaynak/iade/yeniden-sevk değerlerini temizler, aktif Grid karşılamasını sıfırlayıp Grid sevk durumunu borç/sevk miktarından senkronize eder; çeki talebi/tahsis bu işlemle yeniden yazılmaz.
  Toplu resette bazı geçersiz satırlar atlanabilir; en az bir başarı varsa sonuç Success olabilir. Senkronizasyon gibi işlem düzeyi failure, özel exception ile transaction rollback'e çevrilir; bu davranış toplu tedarikçiyle aynı değildir.
  Kaynak: [UcKDurumSifirlaCommandHandler.cs:123](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumSifirlaCommandHandler.cs:123); [UcKTopluSifirlaCommandHandler.cs:33](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:33); [UcKTopluSifirlaCommandHandler.cs:312](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:312).

### 9.E. Sandık tahsisi ve fiziksel taşıma

- **K-030 — Legacy tahsis fallback'i tek ve çok sandıkta farklıdır.** Pozitif `TahsisMiktari` korunur. Tahsis yoksa tek içerikte ana istenen miktar, çok içerikte yalnız mevcut fiziksel konulan miktar güvenli fallback olarak kullanılır.
  Her sandığa ana toplamın tamamını kopyalamak yoktur. Okuma helper'ı veritabanında tahsis düzeltmesi yapmaz; sandık taşıma komutunun manuel satır fallback'i `max(Miktar,Konulan)`dır.
  Kaynak: [SandikTahsisHelper.cs:14](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SandikTahsisHelper.cs:14); [SandikUrunTasiCommandHandler.cs:508](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:508).

- **K-031 — 3K sandık senkronizasyonu fark kadar dağıtır.** Hedef fiziksel toplam ana satırın kaynaklı kümülatif netidir; tüm sandıkların etkin tahsisini aşarsa reddedilir.
  Önce seçili içerik, sonra ID sırası kullanılarak artış boş kapasiteye, azalış mevcut miktara uygulanır. Bütün çocuklara aynı ana toplamı atamak yerine mevcut dağılım korunarak gereken fark işlenir.
  Kaynak: [UcKSandikIcerikSenkronizasyonHelper.cs:13](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikIcerikSenkronizasyonHelper.cs:13); [UcKSandikIcerikSenkronizasyonHelper.cs:156](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikIcerikSenkronizasyonHelper.cs:156).

- **K-032 — Sandık kaynak kırılımları fiziksel toplamı aşacak şekilde dağıtılmaz.** Stok, proje, tedarikçi alanları ayrı eşitlenir; her kaynak için kapasite konulan miktardan diğer kaynak payları çıkarılarak bulunur.
  Sonrasında her içeriğin eksik miktarı `max(etkinTahsis-Konulan,0)` olur. Bu fiziksel eksik alanı, terminal durumları veya hatalı ürün uyarısını içeren ana iş kalanı ile özdeş değildir.
  Kaynak: [UcKSandikIcerikSenkronizasyonHelper.cs:75](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikIcerikSenkronizasyonHelper.cs:75); [CekiSatiri.cs:205](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:205).

- **K-033 — Miktarlı taşıma aynı proje içindeki farklı sandıklar içindir.** Kaynak/hedef sandıklar ve istekteki proje eşleşmelidir; bağlı çeki de aynı projeye ait olmalıdır.
  Pozitif, en çok 14 tam/4 ondalık basamaklı miktar ve boş olmayan işlem anahtarı gerekir; istenen taşıma kaynak etkin tahsisinden büyük olamaz. Bu işlem başka projeden karşılama yerine kullanılamaz.
  Kaynak: [SandikUrunTasiCommandHandler.cs:30](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:30); [SandikUrunTasiCommandHandler.cs:122](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:122); [SandikUrunTasiCommandHandler.cs:426](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:426).

- **K-034 — Miktarlı taşıma sevkli sandığı yalnız sevk sonrası düzeltmeye açıkken kabul eder (23.10.2026).** Kaynak veya hedef `Sevkedildi` ve `SevkiyatDuzeltmeAcikMi` kapalıysa (sandık kilitli) tekil ve toplu taşıma 409 ile reddedilir, hiçbir kayıt değişmez; mesaj sandığı sevk sonrası düzeltmeye açmayı önerir. Düzeltme açıksa sevkli kaynak/hedef taşımaya katılır; iki sandık aynı projede olmalıdır (L-14). Sandıklar Sevk Edildi kalır; boşalan sevkli kaynak Boş'a çekilmez (L-15). Önceki davranış: düzeltme açık olsa da resmi sevkiyat geri alma isteniyordu.
  Aktif saha aktarımı olan normal kaynak satır, negatif içerik miktarları ve tutarsız aktif sevk sayaçları ayrıca engeldir. Salt sayısal taşıma isteği tarihsel sevkiyat içeriğini değiştirme yetkisi vermez.
  Kaynak: [SandikUrunTasiCommandHandler.cs:87](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:87); [SandikUrunTasiCommandHandler.cs:133](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:133); [SandikUrunTasiCommandHandler.cs:181](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:181).

- **K-035 — Tahsis taşıma ile fiziksel taşıma aynı miktar olmak zorunda değildir.** Tahsis istek kadar kayar; fiziksel taşınan `min(istek, kaynakKonulan)`dır. Hiç gelmemiş tahsis de taşınabilir ama teslim yaratılmaz.
  Eksik pay tahsis oranıyla, kaynak kırılımları fiziksel taşıma oranıyla bölünür; dört ondalık aşağı yuvarlama ve tam taşıma bakiyesi korunur. Ana `GelenMiktar` veya diğer ana kaynak toplamları taşıma diye artırılmaz.
  Kaynak: [SandikUrunTasiCommandHandler.cs:193](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:193); [SandikUrunTasiCommandHandler.cs:461](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:461); [SandikUrunTasiCommandHandler.cs:591](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:591).

- **K-036 — Aktif Grid teslim payı fiziksel kaynakla birlikte taşınır.** Grid fiziksel payı konulandan kaynak karşılamalarını çıkararak hesaplanır; aktif karşılanan sayacın taşınan kısmı bu Grid payından türetilir.
  Ana/çocuk nullable sayaç sözleşmesi ve toplam eşitliği doğrulanır. Yeni çocuk takipli ana satıra bağlanıyorsa sayacı sıfırdan başlar; legacy ana satırda null korunur; taşımada ana aktif toplam değişmez.
  Kaynak: [SandikUrunTasiCommandHandler.cs:181](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:181); [SandikUrunTasiCommandHandler.cs:626](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:626); test: [GridUcKParcaliSevkPartisiRegresyonTests.cs:1468](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:1468).

- **K-037 — Hedef içerik kimliği barkoddan ibaret değildir.** Aynı çeki satırının hedef sandıkta bir kaydı varsa miktarlar o kayda eklenir; birden fazla eşleşme veri belirsizliği olarak reddedilir.
  Çeki bağlantısı olmayan manuel içerik, barkod/ad aynı diye başka manuel kayıtla birleştirilmez; ayrı hedef kayıt açılır. Kaynak tahsis ve konulan sıfırsa içerik kaldırılır; rapor gölgesi `Miktar` iki tarafta tahsise eşitlenir.
  Kaynak: [SandikUrunTasiCommandHandler.cs:532](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:532); [SandikUrunTasiCommandHandler.cs:239](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:239).

- **K-038 — Taşıma tekrarında çift hareket oluşmamalıdır.** `IslemAnahtari` daha önce aynı proje/kaynak içerik/hedef sandık/miktarla kullanılmışsa işlem tekrar uygulanmadan başarılı döner; farklı yükle kullanılmışsa 409 olur.
  Tahsis/fiziksel paylar, transfer defteri ve hareket kaydı transaction kapsamındadır; eşzamanlılık/benzersiz anahtar çakışmaları ayrıca ele alınır. Bu idempotency sözleşmesi bütün 3K komutları için genellenmez.
  Kaynak: [SandikUrunTasiCommandHandler.cs:47](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:47); [SandikUrunTasiCommandHandler.cs:330](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:330); [SandikUrunTasiCommandHandler.cs:402](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:402).

- **K-039 — Taşıma sonrası konum ve saha izi tekilleştirilir.** Tek aktif sandık kalırsa `FiiliSandikNo` ona güncellenir; birden çok sandık varsa tek bir metinle dağılım uydurulmaz.
  Aktif saha aktarımının hedefi tek sandığa düşerse `SahaSandikId` güncellenir; parçalıysa null yapılarak geri alma gerçek içeriklerden çözülür. Kapanmış sandık değişince Hazırlanıyor'a, boş kaynak Bos'a alınır ve ilgili saha kaynakları senkronize edilir.
  Kaynak: [SandikUrunTasiCommandHandler.cs:253](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:253); [SandikUrunTasiCommandHandler.cs:670](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:670); [SandikUrunTasiCommandHandler.cs:727](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/SandikUrunTasiCommandHandler.cs:727).

- **K-040 — Fiili sandığı bütünüyle değiştirme parçalı taşıma değildir.** Birden fazla tahsis varsa `FiiliSandikDegistir` reddeder ve miktarlı taşımaya yönlendirir; tek içerikte tahsis, konulan, eksik, kaynak kırılımları ve aktif sayaç korunur.
  Hedef sandık veri kontrollerinden sonra oluşturulur. Fark: bu eski komutta kaynak içerik hiç yoksa Konulan fallback'i ana istenendir; `SandikService.SandikDegistirAsync` aynı durumda sıfır kullanır. Bu iki yolu eşdeğer saymamak gerekir.
  Kaynak: [FiiliSandikDegistirCommandHandler.cs:58](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/FiiliSandikDegistirCommandHandler.cs:58); [FiiliSandikDegistirCommandHandler.cs:103](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/FiiliSandikDegistirCommandHandler.cs:103); [SandikService.cs:112](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/SandikService.cs:112).

- **K-041 — Sandık Yönetimi aktif normal Grid/3K akışını doğrudan ezemez.** Sevk miktarı, takip sayacı veya 3K işlemi bulunan normal satırda yeni tahsis ekleme ve fiziksel miktar/Grid-3K durumunu doğrudan değiştirme reddedilir.
  Personel/açıklama gibi miktarı değiştirmeyen güncellemeler ayrı kalır. Saha/Yedek içerik güncellemesi farklı daldır: seçili tahsise uyar, diğer içerikleri koruyup toplam konulandan bağlı satırı senkronize eder; normal dalın yasağı ona genellenmez.
  Kaynak: [UrunGuncelleCommandHandler.cs:121](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UrunGuncelleCommandHandler.cs:121); [UrunGuncelleCommandHandler.cs:290](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/UrunGuncelleCommandHandler.cs:290); test: [GridUcKParcaliSevkPartisiRegresyonTests.cs:817](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:817).

### 9.F. Manuel çeki ana verisi, revizyon ve orijinal miktar

- **K-042 — İlk miktar değişikliğinde orijinal miktar tek kez tutulur.** Gerçek miktar farkında `OrijinalIstenenAdet ??= eskiIstenenAdet` uygulanır; ilk değişiklikteki başlangıç değeri sonraki düzenlemelerde ezilmez.
  Aynı miktarla kayıt bir snapshot yaratmaz. Miktar orijinale geri getirilse de “sonradan düzenlendi” izi silinmez. Reddedilen değişiklikte orijinal snapshot da kaydedilmez.
  Kaynak: [CekiSatiriAnaVeriGuncelleCommand.cs:181](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:181); test: [CekiSatiriAnaVeriTahsisTests.cs:171](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:171).

- **K-043 — Orijinal miktar hesaplama kaynağı değil tarihsel tabandır.** Güncel operasyonun hedefi `IstenenAdet`tir; `OrijinalIstenenAdet` yalnız ilk değişiklik öncesini gösterir.
  Tahsis eski olduğu için eski tahsis değerini “orijinal çeki” diye üretmek yoktur. Normal yeni yükleme ve A revizyonuyla eklenen satırda snapshot null kalır; değişiklik oluşana kadar tarihsel miktar iddiası kurulmaz.
  Kaynak: [CekiSatiri.cs:13](C:/Users/Watarzie/source/repos/3K_Proje/3K.Core/Entities/CekiSatiri.cs:13); test: [GridUcKSatirMiktarSenkronizasyonTests.cs:17](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKSatirMiktarSenkronizasyonTests.cs:17); [CekiOrijinalMiktarTests.cs:91](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiOrijinalMiktarTests.cs:91).

- **K-044 — Manuel miktar değişikliği yalnız tek tam tahsisi otomatik takip ettirir.** Tek içerik ve tahsis eski ana miktara eşitse veya legacy sıfır/negatifse, gerçek miktar değişikliğinde tahsis yeni ana miktara alınır.
  Eksik `max(yeniTahsis-Konulan,0)` olur; kesirli miktarlar integer'a çevrilmez. Eski ana miktardan farklı pozitif tek tahsis bilinçli kısmi tahsis kabul edilir ve otomatik büyütülmez.
  Kaynak: [CekiSatiriAnaVeriGuncelleCommand.cs:103](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:103); [CekiSatiriAnaVeriGuncelleCommand.cs:191](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:191); test: [CekiSatiriAnaVeriTahsisTests.cs:287](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:287).

- **K-044A — Manuel miktar değişikliği normal Grid kabulünün Tam/Eksik durumunu güncel tutar.** Gerçek miktar farkında, mevcut durum Tam Geldi veya Eksik Geldi, Grid gelen miktarı pozitif ve trafo miktarı sıfırsa durum gerçek Grid gelen ile yeni talep karşılaştırılarak belirlenir. Miktar artışı fiziksel Grid gelişini, 3K teslimini veya aktif parti sayaçlarını artırmaz/sıfırlamaz.
  Örnek: 2 adet sevk edilip 3K'da tamamen teslim alındıktan sonra çeki 3'e çıkarılırsa tahsis 3, teslim 2, kalan 1 ve Grid Eksik Geldi olur. Önceki parti tamamlandığından kalan 1 mevcut eksik tamamlama sevkiyle gönderilebilir; tekil/toplu 3K tesliminin sonunda toplam 3 olur. Eski parti henüz tamamlanmadıysa bu miktar düzenlemesi devam sevki kilidini kaldırmaz. Miktar gerçek gelen seviyesine düşürülürse Tam Geldi etiketi geri gelir.
  İptal/Grid Kapandı, trafo ve diğer durumlar; kalite/süreç, saha ve nihai sandık sevk kilitleri bu düzenlemeyle yeniden açılmaz. Çoklu/kısmi tahsis kapasiteleri ayrıca korunur. Aynı miktarla kaydetmek eski tutarsız kayıtlar için toplu veri onarma işlemi değildir.
  Kaynak: [CekiSatiriAnaVeriGuncelleCommand.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs); test: `CekiSatiriAnaVeriTahsisTests.TamamlanmisTeslimSonrasiArtis_GridKabulDurumuYeniIhtiyaciIzler`, `GridUcKParcaliSevkPartisiRegresyonTests.TamTeslimdenSonraCekiIkiUcDuzenlenir_KalanBirTekliVeTopluAkistaTamamlanir`.

- **K-045 — Çoklu/kısmi tahsis artışında sandık dağılımı tahmin edilmez.** Ana çeki miktarı artırılabilir ama mevcut çoklu tahsisler ve eksik paylar otomatik dağıtılmaz.
  Daha sonra yeni talebi karşılamak için fiziksel tahsis kapasitesi yetmiyorsa karşılama/sevk sınırı işlemi durdurur. Manuel kayıt aynı miktarla tekrar gönderilerek eski tahsisleri genel onarma davranışı yoktur.
  Kaynak: [CekiSatiriAnaVeriGuncelleCommand.cs:191](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:191); test: [CekiSatiriAnaVeriTahsisTests.cs:417](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:417); [CekiSatiriAnaVeriTahsisTests.cs:466](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:466).

- **K-046 — Manuel miktar azaltmanın fiziksel alt sınırları vardır.** Yeni miktar `max(GridGelen+Trafo, max(Gelen+Stok+Proje+Tedarikci-ProjeGonderilen,0))` değerinden küçük olamaz; tüm içeriklerin konulan toplamı ayrıca kontrol edilir.
  Tam tek-tahsis dışındaki azaltma etkin tahsis toplamının altına da inemez. “Ana miktarı azaltıp fazlayı görünmez yapmak” yerine reddedilir; uygun tek tahsis konulan miktara kadar azaltılabilir.
  Kaynak: [CekiSatiriAnaVeriGuncelleCommand.cs:95](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:95); [CekiSatiriAnaVeriGuncelleCommand.cs:114](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:114); [CekiSatiriAnaVeriGuncelleCommand.cs:271](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:271).

- **K-047 — Manuel ana veri düzeltmesi teslim geçmişini sıfırlamaz.** Talep/tahsis güncellenirken gerçekleşmiş Grid sevk, 3K teslim, kaynak karşılama ve konulan değerleri korunur; durum/kalan güncel talep üzerinden yeniden hesaplanır.
  Miktar, birim ve planlanan sandık birlikte değişiyorsa aynı transaction kapsamındadır. Aktif saha kaynağı veya sevk kilitli kaynak/hedef sandık bütün bu değişikliği engeller; yalnız miktar artırılıyor olması istisna değildir.
  Kaynak: [CekiSatiriAnaVeriGuncelleCommand.cs:68](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:68); test: [CekiSatiriAnaVeriTahsisTests.cs:320](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:320); [CekiSatiriAnaVeriTahsisTests.cs:516](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:516).

- **K-048 — Manuel planlanan sandık değişikliği özel fiili konumu ezmez.** Fiili sandık boşsa veya eski planlanan sandıkla aynıysa yeni planı takip eder; daha önce kullanıcıca başka yere taşınmışsa korunur.
  Çoklu tahsis varken bu yoldan sandık no değiştirerek bütün parçaları tek sandığa toplamak reddedilir. Tek içerik taşınırken miktar/birim güncellemesiyle uyumlu kalır.
  Kaynak: [CekiSatiriAnaVeriGuncelleCommand.cs:125](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:125); [CekiSatiriAnaVeriGuncelleCommand.cs:135](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:135); test: [CekiSatiriAnaVeriTahsisTests.cs:495](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:495); [CekiSatiriAnaVeriTahsisTests.cs:548](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:548).

- **K-049 — Excel U revizyonu manuel ana veri düzeltmesiyle aynı yan etkiye sahip değildir.** İşlem görmüş U satırında mevcut akış önce Grid/3K/stok/proje işlemlerini otomatik geri alır, ardından yeni ana veriyi uygular.
  Önizlemede geri alma etkisi/uyarısı gösterilir. Dolayısıyla “revizyon miktarı değişti ama eski teslim her koşulda korunur” iddiası doğru değildir; koruma K-047'deki manuel güncelleme yoluna aittir.
  Kaynak: [CekiService.cs:704](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:704); [CekiService.cs:1318](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:1318); [CekiService.cs:1929](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:1929).

- **K-050 — Revizyonun otomatik geri alması kaynak bağımlılıklarını gözetir.** Sevk kilitli sandıkta veya aktif dışarı giden proje transferinde otomatik geri alma yapılamaz; önce ilgili resmi karşı işlem gerekir.
  Gelen transferler donörde terslenip pasife alınır; stok hareketleri terslenir; Grid/3K miktarları, aktif sayaçlar, kaynaklar, kalite/süreç/personel izleri başlangıca çekilir ve ayrı hareket kaydı yazılır.
  Kaynak: [CekiService.cs:1977](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:1977); [CekiService.cs:1988](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:1988); [CekiService.cs:2042](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:2042).

- **K-051 — U revizyonu tek tam tahsisi günceller, çoklu dağılımı uydurmaz.** Tek içerikte eski ana miktarı izleyen/legacy tahsis `max(yeniIstenen, Konulan)` yapılır; böylece helper tek başına çağrılsa da fiziksel alt sınır korunur.
  Kasıtlı farklı tahsis ve çoklu tahsisler değişmeden kalır. İçerik hiç yoksa yeni planlanan sandığa talep kadar tahsis oluşturulur. U revizyonundaki gerçek miktar farkı ilk orijinal snapshot'ı koruyarak yazar.
  Kaynak: [CekiRevizyonUygulayici.cs:518](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Cekiler/CekiRevizyonUygulayici.cs:518); [CekiRevizyonUygulayici.cs:530](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Cekiler/CekiRevizyonUygulayici.cs:530); test: [CekiOrijinalMiktarTests.cs:106](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiOrijinalMiktarTests.cs:106).
  Not: İçerik yokken açılan tahsis `KonulanAdet = 0`, `EksikAdet = 0` ile yazılır; 3K toplamları yansıtılmaz. Çeki ana veri düzenlemesindeki karşılığı (K-062) aynı değerleri üretmez.

- **K-052 — Aktif saha kaynağının U revizyonu önizleme ve uygulamada denetlenir.** Normal projenin kök kaynak satırı aktif saha ilişkisi taşıyorsa değişim engellenir; onay sonrası yeni ilişki oluşmasına karşı uygulama anında yeniden sorgulanır.
  Bütün U kaynakları herhangi bir geri alma/hedef sandık oluşturma yapılmadan kontrol edilir. Normal olmayan proje türleri veya kendisi türetilmiş satır U kontrolü açısından ayrı ele alınır; D silme korumasının daha geniş kapsamı daraltılmaz.
  Kaynak: [CekiService.cs:675](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:675); [CekiService.cs:1560](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:1560); test: [CekiRevizyonAktifSahaKaynakKorumaTests.cs:97](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiRevizyonAktifSahaKaynakKorumaTests.cs:97).

- **K-053 — Revizyonda plan/fiili sandık ayrımı korunur.** Fiili sandık eski planı izliyorsa yeni plana güncellenir; özel fiili konum ezilmez. İçerik taşıma için plan değişikliği, fiili-plan eşliği ve taşınabilir içerik koşulları birlikte aranır.
  Plan değişmemişse de, plan/fiili aynı hedefi gösterirken aynı projedeki tek tam/legacy tahsis başka sandığa bağlı kalmışsa bu bağlantı revizyonla düzeltilebilir. Çoklu/kısmi tahsis ve özel fiili konum bu ek düzeltmeye alınmaz; kaynak ve hedef sevk kilitleri aşılamaz. Önizlemede gerçek tahsis sandığının değişimi ve kaynak sandık etkisi gösterilir, onay bütünlüğüne dahil edilir.
  Taşınabilirlik sevk kilidinin olmaması ve konulan/eksik/kaynak paylarının sıfır olmasıdır; revizyonun kendi eksik hesabından önce değerlendirilir. U otomatik geri alması bu alanları önce temizleyebildiği için önizleme uyarısı ile son hareket sırası birlikte okunmalıdır.
  Kaynak: [CekiService.cs:2165](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:2165); [CekiService.cs:2218](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:2218); [CekiService.cs:2671](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/CekiService.cs:2671).

- **K-054 — Ekran toplamı ile kapasite düzeltmesi birbirine karıştırılmamalıdır.** Grid tek-tahsis görünümünde güncel ana talep ve operasyon toplamlarını eski tahsisle kırpmaz; çoklu sandıkta paylar korunur ve filtre gerçek tahsis sayısını değiştirmez.
  Okuma helper'ı ana kalanı dört ondalık hassasiyetle sandıklara dağıtır; fiziksel açıklık yokken hatalı ürün gibi iş uyarısı ilk pozitif tahsiste gösterilebilir. Görsel toplam düzeldi diye veritabanındaki tahsisin kendiliğinden onarıldığı varsayılmaz.
  Kaynak: [GridUrunListesiOkuyucu.cs:130](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:130); [GridUrunListesiOkuyucu.cs:157](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:157); [SandikTahsisHelper.cs:51](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SandikTahsisHelper.cs:51); [SandikTahsisHelper.cs:69](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/SandikTahsisHelper.cs:69).

- **K-062 — Tahsisi olmayan satıra ana veri düzenlemesiyle sandık numarası verilince hedef sandıkta tahsis oluşur.** "Çeki verisi düzenle" ekranında etkin sandık numarası (Fiili; boşsa çekide geçen) değişen satırın hiç `SandikIcerik` kaydı yoksa, hedef sandıkta tahsis oluşturulur. Hedef sandık projede aynı numaralı sandıktır; yoksa Ahşap Kapalı, Hazırlanıyor, Belirsiz lokasyonla oluşturulur (K-048'deki tek içerik taşıma ile aynı hedef).
  Değerler yazmadan önce 3K senkronunun hesabıyla (`UcKSandikIcerikSenkronizasyonHelper.Yansit`, K-031/K-032) belirlenir: Tahsis = yeni istenen; Konulan = `max(Gelen + Stok + Proje + Tedarikçi - ProjeGonderilen, 0)`; Stok/Proje/Tedarikçi kırılımı bu sırayla konulana sığacak kadar; Eksik = Tahsis - Konulan; birim istekteki birimdir. Böylece tahsis 3K işlemleriyle oluşmuş gibi tutarlıdır (örnek: istenen 4, gelen 3 + stok 1 → konulan 4, stok 1, eksik 0; istenen 4, gelen 1 → konulan 1, eksik 3).
  Satır, yeni sandık ve tahsis aynı transaction'dadır. Hesap reddederse (3K toplamı tahsisi aşarsa) veya K-046/K-047/K-048 retlerinden biri (alt sınır, saha/sevk kilidi, kilitli hedef sandık) oluşursa hiçbir kayıt yazılmaz.
  Sandık numarası değişmeden yapılan düzenleme tahsissiz satıra tahsis oluşturmaz; aynı değerle kaydetmek veri onarımı değildir (K-045). Bu durumda kalan eski kayıtlar ayrı onarım betiğiyle bağlanır (K-064).
  Mevcut uygulama farkı: Excel U revizyonu da içerik yoksa tahsis açar (K-051) ama Konulan ve Eksik alanlarını 0 yazar; iki yolun ürettiği tahsis değerleri eşdeğer sayılmamalıdır.
  Vaka (14 Ekim 2026): PA600-51 Öz Nakliyat'ta çekide sandık numarası boş gelen iki satıra bu ekrandan 36/37 verilmiş; sandıklar oluşmuş ama tahsis oluşmamıştı. Sandık Yönetimi 24, Depo Durumu 22 sandık gösteriyordu (K-064).
  Kaynak: [CekiSatiriAnaVeriGuncelleCommand.cs:139](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:139); [CekiSatiriAnaVeriGuncelleCommand.cs:157](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:157); [CekiSatiriAnaVeriGuncelleCommand.cs:207](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:207); [UcKSandikIcerikSenkronizasyonHelper.cs:50](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKSandikIcerikSenkronizasyonHelper.cs:50); test: `CekiSatiriAnaVeriTahsisTests.TahsissizSatiraSandikNumarasiVerilince_HedefSandiktaTahsisOlusur` (hedef sandık var/yok), `CekiSatiriAnaVeriTahsisTests.TahsissizKismenGelmisSatir_YeniTahsisteKalanEksikOlarakKalir`.

- **K-063 — Çeki ana veri düzenlemesi hareket geçmişine yazılır.** Başarılı düzenlemede sıra, barkod, poz, açıklama, miktar+birim veya etkin sandık değiştiyse ya da K-062 ile tahsis oluştuysa aynı transaction'da bir `HareketGecmisi` kaydı yazılır: İşlem "Çeki Verisi Düzenlendi", işlem tipi `UrunGuncellendi`, referans tipi "CekiSatiri" ve satır kimliği, proje çekinin projesi, kullanıcı oturumdaki kullanıcıdır.
  Eski/yeni değer "Sıra, Barkod, Poz, Açıklama, Miktar Birim, Sandık" özetidir (boş poz ve sandık "-"). Tahsis oluştuysa açıklama bunu ve sandık numarasını söyler; aksi halde açıklama boştur. Özet değişmeyen kayıt hareket yazmaz; reddedilen düzenleme (doğrulama, saha/sevk kilidi, alt sınırlar, çoklu tahsis) hareket de yazmaz.
  Önceden bu ekran hareket yazmıyordu. Excel revizyonunun "Revizyon Satırı Güncellendi" hareketi ayrı yoldur; bu kural ona genellenmez.
  Kaynak: [CekiSatiriAnaVeriGuncelleCommand.cs:219](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:219); [CekiSatiriAnaVeriGuncelleCommand.cs:308](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/CekiIslemleri/Commands/CekiSatiriAnaVeriGuncelleCommand.cs:308); test: `CekiSatiriAnaVeriTahsisTests.AnaVeriDuzenlemesi_EskiVeYeniDegerleHareketGecmisineYazilir`, `CekiSatiriAnaVeriTahsisTests.TahsissizSatiraSandikNumarasiVerilince_HedefSandiktaTahsisOlusur`; ret dalları `TumKayitlar` karşılaştırmasıyla (hareketler dahil) sınanır.

### 9.G. Ayrı uçların mevcut farklılıkları ve sınırlar

- **K-055 — Eski FB karşılaması ana 3K komutuyla aynı değildir.** `api/Sandik/fbden-karsila`, kaynak projeyi `AlinanFB` ile bulur ve aynı barkodlu ilk satırı seçer; donör sevk kilidini ve normal-saha ilişkisini kontrol eder.
  Ana 3K `ProjedenKarsilandi` açık kaynak satır ID'si kullanır; kendi helper'ında donör sevk kilidi ve barkod/ad/birim eşitliği ayrı doğrulanmaz. Bu gerçek uç farkıdır; üst yetki/onay katmanlarından bağımsız “hepsinde aynı kontrol” yazılmamalıdır.
  Kaynak: [SandikController.cs:91](C:/Users/Watarzie/source/repos/3K_Proje/3K_API/Controllers/SandikController.cs:91); [FBDenKarsilaCommandHandler.cs:51](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/FBDenKarsilaCommandHandler.cs:51); [UcKDurumGuncelleCommandHandler.cs:699](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:699).

- **K-056 — Eski FB ucunda hedef sayaç davranışı da farklıdır.** Hedef `KarsilananMiktar` artar ve ilk sandık içeriğinin konulan/eksik alanları değiştirilir; ana 3K yolundaki `ProjeKarsilanan` ve ortak çoklu-sandık senkronizasyonu burada yoktur.
  Kaynak proje bulunamazsa kaynak dalı atlanıp hedef güncellemesine ilerleyen bir kod yolu vardır. Bu durum önerilen iş kuralı değil, mevcut endpoint farklılığıdır; güncel UI kullanımının ve ek korumaların ayrıca doğrulanması gerekir.
  Kaynak: [FBDenKarsilaCommandHandler.cs:54](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/FBDenKarsilaCommandHandler.cs:54); [FBDenKarsilaCommandHandler.cs:118](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/FBDenKarsilaCommandHandler.cs:118).

- **K-057 — Eski stok uçlarının kapsamı farklıdır.** `api/Sandik/stoktan-karsila` stok yeterliliği/saha/sevk kilidi kontrolüyle ilk içeriği günceller; ana 3K'daki normalize ad eşleşmesi ve ortak tahsis senkronizasyonunu kullanmaz.
  `api/Stok/karsila` ayrıca ayrı bir handler'dır: önce stok servisini çağırır, seçilen ilk içeriğe `(int)Miktar` uygular; ana kaynak sayaçlarını aynı biçimde güncellemez. Pozitif miktar validator'ı bulunması bu iki yolu ana 3K ile eşdeğer yapmaz.
  Kaynak: [StoktanKarsilaCommandHandler.cs:28](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/SandikIslemleri/Commands/StoktanKarsilaCommandHandler.cs:28); [StokKarsilaCommandHandler.cs:23](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/StokIslemleri/Commands/StokKarsilaCommandHandler.cs:23); [StokValidators.cs:6](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/StokIslemleri/Validators/StokValidators.cs:6).

- **K-058 — Tekli ve toplu tedarikçi tamamen aynı doğrulama listesine sahip değildir.** Tekli yol Tadilatta kontrolü ve yeni toplam+Trafo ana talep sınırını açıkça yapar; toplu yol kendi kalan hesabı ve ortak sandık kapasite senkronizasyonunu kullanır.
  Toplu seçili sandık kalanı formülünde ana kalanla ayrıca `min` yoktur. Bu fark kayıt bazlı iş kuralı analizi gerektirir; doküman bunu eşdeğer güvence ya da bu çalışma kapsamında düzeltilmiş davranış olarak sunmaz.
  Kaynak: [UcKTopluTedarikciCommandHandler.cs:67](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluTedarikciCommandHandler.cs:67); [UcKDurumGuncelleCommandHandler.cs:129](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:129); [UcKDurumGuncelleCommandHandler.cs:290](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKDurumGuncelleCommandHandler.cs:290).

- **K-059 — Transaction kapsamı, bütün Result.Failure sonuçlarının otomatik rollback'i demek değildir.** Genel UnitOfWork exception'da rollback yapar; normal dönen sonuçtan sonra commit eder ve `Result.IsSuccess` incelemez.
  Bu nedenle tekli ana 3K yolundaki kaynak/tahsis ön doğrulamaları ve stok tüketiminden önce yapılan kontroller önemlidir. Toplu reset başarısız sonucu özel exception'a çevirir; diğer uçlar için aynı davranış varsayılmamalıdır.
  Kaynak: [UnitOfWork.cs:86](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Repositories/UnitOfWork.cs:86); [UcKTopluSifirlaCommandHandler.cs:33](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/UcKIslemleri/Commands/UcKTopluSifirlaCommandHandler.cs:33); test: [GridUcKParcaliSevkPartisiRegresyonTests.cs:63](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:63).

- **K-060 — Legacy veriyi okumak ve düzeltmek ayrı işlemlerdir.** Fiziksel içerik yoksa `SandikService`, benzersiz proje+sandık numarası eşleşmesinden yalnız okuma için negatif ID'li sentetik içerik üretir; belirsiz eşleşmeyi üretmez.
  Stale tahsis, kayıp stok kartı, sayacı belirsiz eski sevk veya eski uçlardan gelen farklı kırılımlar için “görüntü mevcut, veri tutarlı” sonucu çıkarılamaz. Bu bölüm bunları DB üzerinde topluca onaran bir script veya veri doğrulaması değildir. Sentetik içeriği hangi ekranların okuduğu, depo sayımıyla farkı ve tahsissiz satırlar için tek amaçlı onarım betiği K-064'tedir.
  Kaynak: [SandikService.cs:181](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/SandikService.cs:181); [SandikService.cs:274](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/SandikService.cs:274); [GridUcKSevkPartisiKurali.cs:650](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Common/GridUcKSevkPartisiKurali.cs:650).

- **K-064 — Sandık içeriğini okuyan ekranlar fiziksel ve sentetik içerikte ayrışır (mevcut uygulama farkı).** Hiç tahsisi olmayan satır, etkin sandık numarası (Fiili; boşsa çekide geçen; boşluk kırpılmış, büyük/küçük harf duyarsız) projede tek bir sandıkla eşleşiyorsa K-060'taki sentetik içerikle o sandıkta görünür. Bu içerik veritabanında yoktur; okuma yolları şöyle ayrışır:

  | Okuyan | İçerik kaynağı |
  |---|---|
  | Sandık Yönetimi sandık listesi ve Depo Durumu'nun açılır sandık listesi (`GetProjeSandiklariQuery` → `SandikService.GetProjeSandiklariAsync`); sandık kartı/içeriği (`GetSandikIcerikQuery` → `GetSandikIcerikAsync`); sandık lokasyon kuralı (`SandikLokasyonGuncellemeService`), sandık silme ve sandıklardan saha projesi oluşturma (`GetEtkinSandikIcerikleriAsync`) | Fiziksel + sentetik |
  | Grid ve 3K ürün listeleri (`GridUrunListesiOkuyucu`) | Fiziksel; tahsis yoksa satırı aynı numaralı sandıkta gösterir (aynı numarada birden çok sandık varsa ilkini alır) |
  | Depo Durumu proje satırı sayımı (`ProjeListeleQueryHandler.DepodaSayilacakSandik`, `ProjeRepository.GetFilteredPagedAsync` Include'u), panel/Depo Durumu özet depo sayıları (`DashboardStatsProvider`), depo sandık raporu (`DepoSandikRaporService`) | Yalnız fiziksel `SandikIcerik` |

  Sonuç: tek içeriği tahsissiz satır olan sandık listede, kartta ve 3K ekranında dolu görünür ama depo sayımında boş sandık gibi değerlendirilip sayılmaz (Depo Durumu proje satırı yalnız Grid Kapandı ürününü sandık numarasıyla da eşler). Bu iş kuralı değil eski veri kalıntısıdır; yazma yolları tahsis oluşturur (K-051, K-062) ve sayım tarafı değiştirilmemiştir.
  Kalan kayıtlar `scripts/database/20261014_03_Sandik_Tahsissiz_Satir_Onarimi.sql` ile onarılır: tahsisi olmayan, etkin sandık numarası aynı eşleşme kuralıyla projede TEK ve sevk edilmemiş (DurumId ≠ 4) sandığı gösteren satıra K-062'deki değerlerle tahsis eklenir (Tahsis konulanın altına inmez; `CreatedBy` = betik adı; kullanıcı olmadığı için hareket yazılmaz). Sandık yok, aynı numarada birden çok sandık veya sevk edilmiş sandık durumları NOTICE ile listelenip atlanır; sevk edilmiş sandık zaten depo sayımına girmez ve sevk kaydı değişmesin diye dokunulmaz. Betik tekrar çalıştırılabilir; `scripts/database/kontrol/Betik_Durumu.sql` onarılabilir satır kalmadıysa "uygulanmış" gösterir. Betik bir veri onarımıdır, normal operasyon adımı değildir (F-06).
  Kaynak: [SandikService.cs:20](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/SandikService.cs:20); [SandikService.cs:153](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/SandikService.cs:153); [GridUrunListesiOkuyucu.cs:83](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/GridIslemleri/Queries/GridUrunListesiOkuyucu.cs:83); [ProjeListeleQueryHandler.cs:190](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application/Features/ProjeIslemleri/Queries/ProjeListeleQueryHandler.cs:190); [ProjeRepository.cs:102](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Repositories/ProjeRepository.cs:102); [DashboardStatsProvider.cs:160](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/DashboardStatsProvider.cs:160); [DepoSandikRaporService.cs:283](C:/Users/Watarzie/source/repos/3K_Proje/3K.Infrastructure/Services/Raporlar/DepoSandikRaporService.cs:283); [20261014_03_Sandik_Tahsissiz_Satir_Onarimi.sql](C:/Users/Watarzie/source/repos/3K_Proje/scripts/database/20261014_03_Sandik_Tahsissiz_Satir_Onarimi.sql); test: `SandikTahsissizSatirOnarimiBetigiTests.Postgres_TahsissizSatirlar_TekSevkEdilmemisSandigaBaglanir_TekrarindaDegismez` (izole PostgreSQL).

### 9.H. Test dayanakları ve doğrulama sınırı

- Manuel miktar/orijinal snapshot, tek-tam/kısmi/çoklu tahsis, kesir, miktar azaltma ve saha/sevk blokajı: [CekiSatiriAnaVeriTahsisTests.cs:17](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:17).
- Tahsissiz satıra sandık numarası verilince hedef sandıkta tahsis oluşması, kısmi teslimde kalanın eksik kalması ve ana veri düzenlemesinin hareket geçmişi (K-062, K-063): [CekiSatiriAnaVeriTahsisTests.cs:587](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs:587). Tahsissiz satır onarım betiği, izole PostgreSQL (K-064): [SandikTahsissizSatirOnarimiBetigiTests.cs:20](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SandikTahsissizSatirOnarimiBetigiTests.cs:20).
- Revizyon snapshot, yeni A satırı, tek tahsis 2→4 örneği, çoklu dağılım ve otomatik geri almanın sayaçları temizlemesi: [CekiOrijinalMiktarTests.cs:66](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiOrijinalMiktarTests.cs:66).
- U revizyonunun aktif saha kaynağını önizlemede ve uygulama anında yeniden engellemesi: [CekiRevizyonAktifSahaKaynakKorumaTests.cs:16](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiRevizyonAktifSahaKaynakKorumaTests.cs:16).
- Kaynak karşılaması tahsisi aşınca stok/ana satırın değişmemesi; legacy kaynak işlemleri; çoklu tahsis, miktarlı/fiili taşıma: [GridUcKParcaliSevkPartisiRegresyonTests.cs:63](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:63), [GridUcKParcaliSevkPartisiRegresyonTests.cs:1468](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs:1468).
- Eksik teslim→tedarikçi→seçili reset→yeniden teslimde sahte borç kalmaması; önceki bağımsız borcun korunması: [UcKSevkKaynakSonrasiSifirlamaTests.cs:18](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/UcKSevkKaynakSonrasiSifirlamaTests.cs:18).
- Donörün telafi teslimi ile sıradan ilk/kümülatif teslimin ayrılması: [UcKProjeTransferTelafiTeslimKuralTests.cs:11](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/UcKProjeTransferTelafiTeslimKuralTests.cs:11).
- Eski tahsisten sahte orijinal miktar üretilmemesi ve filtre altında çoklu tahsis davranışı: [GridUcKSatirMiktarSenkronizasyonTests.cs:17](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKSatirMiktarSenkronizasyonTests.cs:17).

Bu bölüm testlerin mevcut niyetini dayanak gösterir; burada yeni bir tüm-test çalıştırması veya canlı veri doğrulaması yapıldığı anlamına gelmez. K-055–K-059 farklılıkları açıkça işaretlenmiş mevcut uygulama sınırlarıdır; ana GridTam alternatif-kaynak kapısını değiştirme önerisi değildir.

---

<a id="ornekler"></a>

## 10. Kullanıcı senaryoları: sonuç nasıl okunmalı?

Bu örnekler diğer engellerin olmadığı varsayımıyla okunmalıdır. Onay, kalite, saha, sevk kilidi, yeterli kaynak ve doğru tahsis kontrolleri ayrıca geçerlidir.

| Senaryo | Beklenen yorum |
|---|---|
| İhtiyaç 35; Grid gelen 35; Grid sevk 32; 3K teslim 32 | Aktif sevk tamamdır, genel ihtiyaç 3 açıktır. Sevk tam ile ihtiyaç tam aynı değildir. |
| Aynı senaryoda kalan 3'ü projeden/tedarikçiden karşılamak | Yalnız kalan >0 olması yetmez. Mevcut kaynak uygunluk kuralı ayrıca geçmelidir. Grid Tam Geldi/3K Tam Geldi durumunda özel bir istisna yoksa kaynak karşılaması otomatik açılmaz. |
| İhtiyaç 3; henüz 3K işlemi yok; Grid sevki 2 girilmiş, 3 yapılacak | Güncel sevk miktarı 3 olarak üzerine yazılabilir; 2+3=5 diye eklenmez. Kullanıcı mutlaka 3K'nın ilk 2'yi almasını beklemek zorunda değildir. |
| 3K önceki sevki gerçekten teslim almış; sonra kalan sevk edilecek | Önceki teslim korunur; uygun devam sevki aktif sevk olarak açılır. İlk sevki körlemesine ezme ile devam sevki ayrı akıştır. |
| Güncel ihtiyaç 1'den 3'e çıkarılmış, tek uygun tahsis var | Tahsis 3'e eşitlenir; ilk miktar referansı 1 kalır. Sevk/teslim geçmişi sırf miktar düzenlendi diye 3'e çıkarılmaz. |
| Aynı ürün iki sandığa dağıtılmış, toplam ihtiyaç değişiyor | Sandık dağılımı keyfî biçimde yeniden paylaştırılmaz. Dağılım/taşıma kuralları ve güvenli kontrol sonucu belirleyicidir. |
| Çekide sandık numarası boş gelen satıra "Çeki verisi düzenle" ile numara veriliyor | Hedef sandık (yoksa oluşturulur) üzerinde tahsis oluşur; konulan/eksik satırın 3K toplamlarından gelir ve hareket geçmişine yazılır (K-062, K-063). Sandık Yönetimi ile Depo Durumu sayısı farklıysa önce tahsissiz satır aranır (K-064). |
| Ürün “iptal”, kalan 0 | İş talebi kapatılmıştır; fiziksel 3K teslimi/stok kendiliğinden artmış değildir. |
| Hatalı ürün var, sayısal ihtiyaç karşılanmış | Açık hata nedeniyle kalan 1 işareti görülebilir. Bu tek başına 1 yeni adet sevk kapasitesi anlamına gelmez. |
| Saha son eksik ürünü iptal ediyor, diğerleri tamam | Saha iş tamamlanmasına ve bağlantılı normal iş ilerlemesine yansıyabilir; yeni fiziksel sevkiyat sayılmaz. |
| Sevk kaydı korunsun ile kilit açılıyor | Sevkiyat geçmişi ve sevk durumu korunarak kapsamlı olmayan düzeltme açılır; iş bittiğinde Düzeltmeyi Tamamla ile yeniden kilitlenir. Gerekçe ve düzeltme izni gerekir; neyin değiştiği düzeltme kaydındaki "önce → sonra" farkından okunur, sevkiyat raporundan değil (L-12, L-13). |
| Onay verildi, o sırada kaynak tüketildi veya kilit değişti | Talep onaylı olsa da çalıştırma mevcut iş kurallarında reddedilebilir. |
| Tamamlanma %99, proje Kısmi Sevk | Tek başına tutarsızlık kanıtı değildir; ürün işi, sandık sevki ve kayıtlı proje durumu birlikte incelenir. |
| Aynı barkod farklı miktarlarla birden fazla satırda | Bir satırın teslimi diğer satırı otomatik kapatmaz; satır ve sandık kimliği kontrol edilmelidir. |
| Sandik “Ürün İptal” alternatifi çağrılıyor | Eski/alternatif komut yalnız genel durumu İptal/Pasif yapıp açıklama yazar; GridDurumu'nu İptal yapmaz. Grid ekranındaki İptal ile aynı sıfırlama hesabı varsayılmaz. |

<a id="farklar"></a>

## 11. Farklı işlem yolları ve dikkat edilmesi gereken sınırlar

**F-01. Tekil ve toplu işlem aynı sözleşme değildir.** Satır seçme/atlama, onay, kalite, süreç ve hata davranışları komuta göre değişir. “Toplu” kelimesinden bütün endpointlerin ya hep ya hiç veya her zaman kısmi başarı döndürdüğü çıkarılamaz.

**F-02. Güncel 3K ve eski Sandık/Stok karşılama yolları aynı değildir.** U/K bölümlerinde ayrı yazılan teslim-al, FB'den karşıla, stoktan karşıla gibi komutların ekranda çağrılıp çağrılmadığı ile backend'de varlığı ayrıdır. Aynı kullanıcı ifadesiyle anılsalar bile veri dağıtımı ve korumaları farklı olabilir.

**F-03. Genel iptal ile Grid iptal farklıdır.** `SandikIslemleri/UrunIptalCommandHandler` genel `DurumId` ve `Remarks` alanlarını değiştirir. Grid iptal kalan formülünün kontrol ettiği `GridDurumuId` alanıdır. Bu fark belgede korunmuştur.

**F-04. Süreç tamamlandı ve ürünün ihtiyacı tamamlandı eş anlamlı değildir.** Özellikle Grid gelme miktarı tamamlanınca süreç tamamlanabilir; bu, bütün miktarın 3K'ya sevk/teslim edildiğini göstermez. Devam sevki istisnaları bu ayrımı gözetir.

**F-05. Eksik seçim API'leri bile farklı kapsam taşır.** `GetEksikUrunlerQuery` saha **iş tamamlama** etkisinden sonraki kalan >0 satırları döndürür. `GetEksikUrunlerByProjeQuery` yalnız normal kaynak projeden, bağlı tamamlama satırlarının **planlanan istenen miktarını** düşerek planlanabilir kalan >0 satırları döndürür. Eksik PDF ise ayrı rapor kapsamını kullanır.

**F-06. SQL'le durum düzeltme iş kuralı değildir.** Geçmiş anomalileri düzeltmek için hazırlanmış kayıt bazlı scriptler, normal operasyonun veya bu kataloğun otomatik adımları değildir. Doğrudan SQL değişikliği uygulama doğrulamaları, kaynak hareketleri ve saha eşitleme adımlarını atlayabilir.

**F-07. Yeni sayaçlar geçmiş tablosu değildir.** Aktif sevk karşılanan ana/alt sayaçları ve erken sonuçlandırma bayrağı mevcut hesaplamada kullanılır; ekranda parti tablosu gösterilmemesi bu alanları gereksiz yapmaz. Null değer eski kayıt uyumluluğunu temsil eder.

**F-08. Mevcut davranış ile onaylanmış iş politikası ayrıdır.** Özellikle Admin onay istisnası, farklı API'lerde onay kapsamı, eski iptal yolu ve farklı rapor/eksik haritaları bu incelemede tespit edilen uygulama gerçekleridir. Bu dokümanda bunlar değiştirilmemiş veya yeni politika olarak onaylanmış sayılmamıştır.

<a id="kaynaklar"></a>

## 12. Kaynak ve doğrulama envanteri

### 12.1 İncelenen akışlar

| Alan | İncelenen uygulama kaynakları |
|---|---|
| Grid | GridController; iş listesi/ürün sorguları; tekil durum/sevk; toplu sevk/durum; tekil/toplu sıfırlama; manuel ekleme; kalite ve süreç; validator ve önyüz |
| 3K | UcKController; iş listesi/ürün sorguları; bütün aktif karşılama tipleri; tekil/toplu tam geldi/tedarikçi; tekil/toplu sıfırlama; validator, önyüz ve alternatif teslim komutları |
| Miktar | CekiSatiri, SandikIcerik; kalan/durum hesaplayıcıları; GridUcKSevkPartisiKurali; miktar hassasiyeti |
| Kaynak | Projeden/FB'den, stoktan, tedarikçiden; stok hareket geri alma, proje transferi, geri gönderme ve kapasite |
| Tahsis/çeki | Ana veri güncelleme; orijinal miktar; Excel revizyonu; sandık değiştirme/taşıma; doğrudan içerik düzenleme |
| Ortak koruma | Menü yetkisi; dinamik onay; Admin istisnası; kalite/süreç; proje ve sandık sevk kilidi; onay yürütme |
| Saha bağlantısı | Aktif aktarım blokajı; iş tamamlama ve sevk haritaları; normal/saha/yedek proje sayaç/durumları; liste filtreleri; elle/otomatik saha aktarımı, 1 numaralı sandık kuralı ve aktarımın tamamını geri alma; sahadan sahaya taşıma, taşıma izi ve saha izi raporu (22.10.2026) |
| Son işlemler | Sandık kapatma/sevk/düzeltme; manuel ve çeki satırı silme; eksik ve gerçekleşen raporların ilgili hesapları |

### 12.2 Mevcut test kaynakları

Aşağıdaki test dosyaları kuralların bakımında kullanılabilecek mevcut regresyon kaynaklarıdır. **Bu belgeleme çalışmasında test paketi yeniden koşturulmadı; dosyaların varlığı bütün olası senaryoların kanıtı değildir.**

| Kural alanı | Test kaynakları |
|---|---|
| Miktar/tahsis/orijinal referans | [CekiSatiriAnaVeriTahsisTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiSatiriAnaVeriTahsisTests.cs), [CekiOrijinalMiktarTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiOrijinalMiktarTests.cs), [GridUcKSatirMiktarSenkronizasyonTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKSatirMiktarSenkronizasyonTests.cs), [SandikTahsissizSatirOnarimiBetigiTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SandikTahsissizSatirOnarimiBetigiTests.cs) |
| Aktif sevk/devam/kapasite | [GridUcKParcaliSevkPartisiRegresyonTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKParcaliSevkPartisiRegresyonTests.cs), [GridUcKSevkPartisiYasamDongusuTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridUcKSevkPartisiYasamDongusuTests.cs), [GridSevkTahsisKapasitesiTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridSevkTahsisKapasitesiTests.cs) |
| Kaynak sonrası sıfırlama/telafi | [UcKSevkKaynakSonrasiSifirlamaTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/UcKSevkKaynakSonrasiSifirlamaTests.cs), [UcKProjeTransferTelafiTeslimKuralTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/UcKProjeTransferTelafiTeslimKuralTests.cs) |
| Grid iş listesi | [GridIsListesiTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridIsListesiTests.cs) |
| Projeden karşılama kaynak listesi | [ProjedenKarsilamaKaynaklariTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/ProjedenKarsilamaKaynaklariTests.cs), [ServerAuthorizationRegressionTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/ServerAuthorizationRegressionTests.cs) (`ProjedenKarsilamaKaynaklari_*`); önyüz [uck-urunler-kaynak.spec.ts](C:/Users/Watarzie/Desktop/3k_onyuz/src/app/features/uck/uck-urunler/uck-urunler-kaynak.spec.ts) |
| Saha ilerleme ve güvenlik | [SahaIsTamamlamaServiceTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SahaIsTamamlamaServiceTests.cs), [SahaProjeTamamlanmaRegresyonTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SahaProjeTamamlanmaRegresyonTests.cs), [GridSahaIsTamamlamaSenkronizasyonTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/GridSahaIsTamamlamaSenkronizasyonTests.cs), [SahaAkisiGuvenlikKurallariTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SahaAkisiGuvenlikKurallariTests.cs) |
| Saha aktarımı (S-16–S-20) | [OtomatikSahaAktarimPlanlayiciTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/OtomatikSahaAktarimPlanlayiciTests.cs), [OtomatikSahayaAktarCommandTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/OtomatikSahayaAktarCommandTests.cs), [OtomatikSahaAktarimPostgresTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/OtomatikSahaAktarimPostgresTests.cs) |
| Sahadan sahaya taşıma ve saha izi (S-21–S-26, R-08) | [SahadanSahayaTasimaTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SahadanSahayaTasimaTests.cs), [SahadanSahayaTasimaPostgresTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SahadanSahayaTasimaPostgresTests.cs), [CanliyaAlimBetikleriTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CanliyaAlimBetikleriTests.cs) |
| Saha kaynak revizyonu | [CekiRevizyonAktifSahaKaynakKorumaTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CekiRevizyonAktifSahaKaynakKorumaTests.cs), [SahaKaynakAnaVeriKorumaTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SahaKaynakAnaVeriKorumaTests.cs) |
| Fiziksel sevk ve düzeltme | [NormalProjeSevkDurumHelperTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/NormalProjeSevkDurumHelperTests.cs), [NormalProjeSevkDurumHesaplayiciTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/NormalProjeSevkDurumHesaplayiciTests.cs), [NormalProjeSevkKomutlariTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/NormalProjeSevkKomutlariTests.cs), [SevkiyatKilidiAcRegresyonTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SevkiyatKilidiAcRegresyonTests.cs), [ProjectLockCorrectionScopeTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/ProjectLockCorrectionScopeTests.cs) |
| Sevk sonrası düzeltme (L-12–L-17) | [SevkSonrasiDuzeltmeTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SevkSonrasiDuzeltmeTests.cs), [SevkSonrasiDuzeltmePostgresTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SevkSonrasiDuzeltmePostgresTests.cs), [ProjectLockCorrectionScopeTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/ProjectLockCorrectionScopeTests.cs), [ServerAuthorizationRegressionTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/ServerAuthorizationRegressionTests.cs), [SandikTasimaKatalogKurallariTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SandikTasimaKatalogKurallariTests.cs), [SandikTopluTasimaTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SandikTopluTasimaTests.cs) |
| Sandık açılış/kapanış (C-11–C-15) | [SandikAcilisKapanisTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SandikAcilisKapanisTests.cs), [SandikAcilisKapanisPostgresTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/SandikAcilisKapanisPostgresTests.cs), [CanliyaAlimBetikleriTests.cs](C:/Users/Watarzie/source/repos/3K_Proje/3K.Application.Tests/CanliyaAlimBetikleriTests.cs) |
| Araç yükleme (YK-01–YK-11) | [AracYuklemeTests.cs](../../3K.Application.Tests/AracYuklemeTests.cs), [YuklemeSirasiKuraliTests.cs](../../3K.Application.Tests/YuklemeSirasiKuraliTests.cs), [YuklemePlanlamaPostgresTests.cs](../../3K.Application.Tests/YuklemePlanlamaPostgresTests.cs), [CanliyaAlimBetikleriTests.cs](../../3K.Application.Tests/CanliyaAlimBetikleriTests.cs) |
| Grid Nakliye araç ve şoför tanımları (GN-01–GN-13) | [AracSoforTanimlariTests.cs](../../3K.Application.Tests/AracSoforTanimlariTests.cs), [TcKimlikNoKuraliTests.cs](../../3K.Application.Tests/TcKimlikNoKuraliTests.cs), [AracSoforTanimlariPostgresTests.cs](../../3K.Application.Tests/AracSoforTanimlariPostgresTests.cs), [IsHatasiLoglamaBehaviorTests.cs](../../3K.Application.Tests/IsHatasiLoglamaBehaviorTests.cs), [CanliyaAlimBetikleriTests.cs](../../3K.Application.Tests/CanliyaAlimBetikleriTests.cs); ön yüz `_onyuz/src/app/features/grid-nakliye/**/*.spec.ts` |
| Grid seferleri, sevk kayıtları, irsaliye, Grid Sahası'ndan irsaliye ve raporlar (GN-14–GN-42) | [GridSeferleriTests.cs](../../3K.Application.Tests/GridSeferleriTests.cs), [GridSevkKaydiKuraliTests.cs](../../3K.Application.Tests/GridSevkKaydiKuraliTests.cs), [GridIrsaliyeTests.cs](../../3K.Application.Tests/GridIrsaliyeTests.cs), [GridIrsaliyeSahadanTests.cs](../../3K.Application.Tests/GridIrsaliyeSahadanTests.cs), [GridSeferleriPostgresTests.cs](../../3K.Application.Tests/GridSeferleriPostgresTests.cs), [GridSeferleriPostgresTests.Irsaliye.cs](../../3K.Application.Tests/GridSeferleriPostgresTests.Irsaliye.cs), [GridSeferleriPostgresTests.IrsaliyeRevizyon.cs](../../3K.Application.Tests/GridSeferleriPostgresTests.IrsaliyeRevizyon.cs), [GridSeferleriPostgresTests.Duzeltme.cs](../../3K.Application.Tests/GridSeferleriPostgresTests.Duzeltme.cs), [ServerAuthorizationRegressionTests.cs](../../3K.Application.Tests/ServerAuthorizationRegressionTests.cs), [CanliyaAlimBetikleriTests.cs](../../3K.Application.Tests/CanliyaAlimBetikleriTests.cs); ön yüz `_onyuz/src/app/features/grid/` (`grid-saha`, `irsaliye-*`, `irsaliyesiz-sevkler`, `ortak`), `_onyuz/src/app/features/grid-nakliye/**/*.spec.ts` |

### 12.3 Belgenin güncel tutulması

Yeni bir değişiklikte yalnız ekran yazısı değil; ilgili G/U/K kuralı, ortak kalan formülü, tekil/toplu yol, saha etkisi, ters işlem, yetki/onay ve regresyon senaryosu birlikte kontrol edilmelidir. Böylece bir akış düzeltilirken diğer akışın sessizce değişmesi daha kolay fark edilir.

**İnceleme özeti:** Bu katalog mevcut uygulamayı tarif eder. Kod satırları ve tarihli DB ayarlarıyla desteklenmiştir; canlı veri üzerinde düzeltme yapılmamıştır.
