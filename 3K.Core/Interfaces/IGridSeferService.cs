using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>
/// Grid seferleri (Grid Nakliye Faz 5: sefer = irsaliye; yalnız Grid Sahası'ndaki irsaliye komutuyla doğar, bkz.
/// <see cref="IGridIrsaliyeKayitService"/>): sayfalı liste, mevcut irsaliyeye ek için seçenekler, araç/şoför seçenekleri,
/// detay, düzenleme, iptal ve Grid Sahası'nın irsaliyesiz sevk listesi. Sefer komutları ekranın okuduğu sürümle (xmin)
/// yapılır; uyuşmazlık 409. Sefer silinmez, onaya bağlanmaz. Kalem görünürlüğü (<see cref="GridKalemGorunurlugu"/>):
/// kullanıcının Grid R'si olan proje tipleri ve proje görünürlük kapsamı (Y-21). Detaydaki kayıtlar ve listedeki proje no
/// araması görünür kalemlerle sınırlıdır, özet sayılar araç yükünün tamamıdır. Kapsamı sınırlı kullanıcı yalnız en az bir
/// kalemi kapsamında olan seferi görür; düzenleme ve iptal seferin bütün etkin kalemlerinin kapsamda olmasını ister (403).
/// </summary>
public interface IGridSeferService
{
    /// <summary>En yeni önce, veritabanında süzülmüş ve sayfalanmış seferler.</summary>
    Task<SayfaliSonuc<GridSeferOzeti>> ListeleAsync(
        GridSeferFiltresi filtre, GridKalemGorunurlugu gorunurluk, CancellationToken cancellationToken);

    /// <summary>
    /// "Mevcut irsaliyeye ekle" seçenekleri: çıkışı ek süresi (<see cref="GridIrsaliyeKurali.EkSuresiGun"/> gün) içindeki
    /// yola çıkmış seferler, en yeni çıkış önce, en çok <see cref="GridIrsaliyeKurali.EklenebilirSeferEnFazla"/>.
    /// </summary>
    Task<IReadOnlyList<GridSeferEklenebilir>> EklenebilirSeferlerAsync(ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken);

    /// <summary>Aktif araçlar (plakaya göre) ve aktif, kimliği kayıtlı şoförler (ada göre).</summary>
    Task<GridSeferSecenekleri> SeceneklerAsync(CancellationToken cancellationToken);

    /// <summary>Sefer yoksa 404.</summary>
    Task<GridSeferDetayi> DetayAsync(int id, GridKalemGorunurlugu gorunurluk, CancellationToken cancellationToken);

    /// <summary>
    /// Tekil sefer komutlarının kapsam denetimi (Y-21): kapsamı sınırlı kullanıcı için seferin hiçbir kalemi kapsamda değilse
    /// <see cref="Exceptions.KayitBulunamadiException"/> (404, var olmayan seferle aynı ileti). Sürüm ya da durum
    /// karşılaştırmasından önce çağrılır ki görünmeyen seferin varlığı ve sürümü sızmasın. Bütün projeleri gören kapsamda
    /// hiçbir şey yapmaz.
    /// </summary>
    Task GorunurSeferiDenetleAsync(int id, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken);

    /// <summary>
    /// Araç, şoför ve açıklama düzenlemesi; iptal edilmiş sefer 409. Araç ya da şoför değiştiyse yenisi aktif (şoför kimlikli)
    /// olmalı ve kopyalar yenilenir; değişmediyse aktiflik denetlenmez. Yola çıkmış seferde yalnız araç ya da şoför değişirse
    /// irsaliye revizyonu bir artar (açıklama irsaliyede yoktur). Hiçbir şey değişmezse yazılmaz, sürüm değişmez. Sürüm
    /// uyuşmazlığı 409.
    /// </summary>
    Task<GridSeferDetayi> GuncelleAsync(
        int id, int aracId, int soforId, string? aciklama, uint version, GridKalemGorunurlugu gorunurluk,
        CancellationToken cancellationToken);

    /// <summary>Yalnız etkin (geri alınmamış) kaydı yokken; gerekçe 5–500 karakter. Zaten iptal edilmiş sefer 409.</summary>
    Task<GridSeferDetayi> IptalAsync(
        int id, string gerekce, uint version, GridKalemGorunurlugu gorunurluk, CancellationToken cancellationToken);

    /// <summary>
    /// Grid Sahası'nın irsaliyesiz sevkleri: sefersiz, geri alınmamış ve ürünü duran (satırı silinmemiş) kayıtlar; bütün
    /// proje tipleri (Grid Sahası tipten bağımsızdır, G-111); en yeni sevk önce, sayfalı. Arama proje no, barkod ve ürün
    /// açıklamasında.
    /// </summary>
    Task<SayfaliSonuc<GridSevkKaydiModeli>> IrsaliyesizSevklerAsync(
        string? arama, int? sayfa, int? boyut, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken);
}

/// <summary>
/// İrsaliye komutlarının (Grid Sahası'ndan irsaliye oluşturma ve mevcut irsaliyeye ek) kayıt tarafı. Bütün metotlar
/// çağıranın açtığı TEK transaction'da çalışır (Grid sevkleriyle birlikte hepsi ya da hiçbiri); sevk kayıtları commit
/// sonrası uzlaştırmayı beklemeden bu transaction'da, uzlaştırmayla aynı kural (<see cref="GridSevkKaydiKurali"/>) ve aynı
/// satır danışma kilidiyle yazılır. Commit sonrası uzlaştırma aynı satırları tutarlı bulur ve hiçbir şey yazmaz.
/// </summary>
public interface IGridIrsaliyeKayitService
{
    /// <summary>
    /// Transaction'ın İLK komutu olmalıdır (anlık görüntü kilitten sonra alınsın): kayıt tablosunu irsaliye komutları ve
    /// uzlaştırmalara karşı kilitler, seçilen satırların ve kayıtların satırlarının danışma kilitlerini alır ve
    /// <paramref name="cekiSatiriIdler"/> satırlarının kayıtlarının bu transaction'da yazılacağını bildirir.
    /// </summary>
    Task KilitleAsync(IReadOnlyCollection<int> cekiSatiriIdler, IReadOnlyCollection<int> kayitIdler, CancellationToken cancellationToken);

    /// <summary>Aynı işlem anahtarıyla oluşturulmuş irsaliye (sefer); yoksa <c>null</c>.</summary>
    Task<GridIrsaliyeTekrari?> SeferTekrariAsync(Guid islemAnahtari, CancellationToken cancellationToken);

    /// <summary>Aynı işlem anahtarıyla yapılmış irsaliye eki; yoksa <c>null</c>.</summary>
    Task<GridIrsaliyeTekrari?> EkTekrariAsync(Guid islemAnahtari, CancellationToken cancellationToken);

    /// <summary>
    /// Bağlanacak irsaliyesiz kayıtların engelleri: kayıt yok, başka irsaliyeye bağlanmış ya da geri alınmış, ürünü (satırı)
    /// silinmiş. Engel yoksa boş.
    /// </summary>
    Task<IReadOnlyList<GridIrsaliyeEngeli>> KayitEngelleriAsync(IReadOnlyCollection<int> kayitIdler, CancellationToken cancellationToken);

    /// <summary>
    /// İrsaliyeyi (seferi) açar: araç aktif, şoför aktif ve kimlikli olmalıdır (değilse 400). Sefer no ve irsaliye no aynı
    /// işlemde verilir; sefer doğrudan yoldadır (çıkış = irsaliye tarihi = şimdi, revizyon 0).
    /// </summary>
    Task<int> SeferAcAsync(int aracId, int soforId, string? aciklama, Guid islemAnahtari, string istekHash, CancellationToken cancellationToken);

    /// <summary>
    /// Mevcut irsaliyeye eki hazırlar: sefer yoksa 404; sürüm farklıysa, sefer yola çıkmış değilse ya da ek süresi geçtiyse
    /// 409. Revizyon bir artar (eklenen kalem sayısından bağımsız) ve ek işlemi (tekrar anahtarı) yazılır. Yeni revizyonu
    /// döndürür.
    /// </summary>
    Task<int> EkAcAsync(int seferId, uint version, Guid islemAnahtari, string istekHash, CancellationToken cancellationToken);

    /// <summary>
    /// Kayıtları yazar: <paramref name="satirlar"/> (bu işlemde Grid sevki yapılmış satırlar) güncel değerleriyle uzlaştırılır
    /// ve yeni sevkin kayıtları sefere yazılır; <paramref name="kayitIdler"/> (irsaliyesiz kayıtlar) sefere bağlanır. Kısmi
    /// seçilen kaydın miktarı <paramref name="kismiMiktarlar"/>'daki miktara iner (GN-43; satırın sevki çağıranca aynı oranda
    /// geri alınmıştır); diğer kayıtların miktarı değişmez. Kesimde <paramref name="eklendigiRevizyonNo"/> 0'dır; ekte yeni
    /// revizyondur ve kayıtlar "sonradan eklendi" işaretlenir.
    /// </summary>
    Task KayitlariYazAsync(
        int seferId, IReadOnlyCollection<GridIrsaliyeSatirYazimi> satirlar, IReadOnlyCollection<int> kayitIdler,
        IReadOnlyDictionary<int, decimal> kismiMiktarlar, int eklendigiRevizyonNo, CancellationToken cancellationToken);
}

/// <summary>Önceki irsaliye isteğinin (sefer ya da ek) tekrar bilgisi.</summary>
public sealed record GridIrsaliyeTekrari(int SeferId, string IstekHash, int? KullaniciId);

/// <summary>
/// İrsaliyeye yeni sevkle giren satır: <see cref="AcikPartiMiktari"/> aynı açık partiye ek yapıldıysa (G-031) ekten önceki
/// parti miktarı, yeni parti açıldıysa 0. Kaydı olmayan eski (özellik öncesi) açık parti bu miktarla sefersiz kayda
/// alınır; böylece irsaliyeye yalnız eklenen miktar girer.
/// </summary>
public sealed record GridIrsaliyeSatirYazimi(int CekiSatiriId, decimal AcikPartiMiktari);

/// <summary>
/// Grid sefer belgelerinin verisi: irsaliye (şoförün tam TC kimlik numarasıyla; yalnız yola çıkmış sefer), irsaliye
/// kalemleri Excel'i, sefer raporu (TC'siz, her durumda, görünürlük kuralıyla) ve dönem raporu (liste süzgeçleriyle).
/// Okumalar durum değiştirmez.
/// </summary>
public interface IGridSeferRaporService
{
    /// <summary>
    /// Yalnız Yolda sefer (değilse 409, yoksa 404). Kapsamı (<paramref name="kapsam"/>, Y-21) sınırlı kullanıcı için
    /// kapsamında hiç kalemi olmayan sefer yoktur (404, durum denetiminden önce). Kalemler aracın bütün etkin yüküdür (proje
    /// tipi ve kapsam sınırı kalemlere uygulanmaz); kesimden sonra geri alınan kalemler ayrı bölümdedir. Tek salt okunur
    /// REPEATABLE READ anlık görüntüsünden okunur. TC kimlik numarası yalnız burada çözülür; her çağrı numarasız uyarı logu yazar.
    /// </summary>
    Task<GridSeferBelgesi> IrsaliyeAsync(int id, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken);

    /// <summary>
    /// İrsaliye kalemleri Excel'inin verisi (yalnız Yolda sefer; değilse 409, yoksa 404): <paramref name="revizyon"/> boşsa
    /// bütün etkin kalemler, doluysa yalnız o revizyonda eklenen etkin kalemler (o revizyonda kalem yoksa 404). Kullanıcının
    /// Grid R'si olmayan tipte etkin kalem varsa 409 (eksik irsaliye üretilmez). Tek salt okunur anlık görüntü.
    /// </summary>
    Task<GridIrsaliyeExcelVerisi> IrsaliyeKalemleriAsync(
        int id, int? revizyon, GridKalemGorunurlugu gorunurluk, CancellationToken cancellationToken);

    /// <summary>Her durumda; kalemler yalnız görünür tiplerden, görünmeyen etkin kayıtların yalnız sayısı. Sefer yoksa 404.</summary>
    Task<GridSeferBelgesi> SeferRaporuAsync(int id, GridKalemGorunurlugu gorunurluk, CancellationToken cancellationToken);

    /// <summary>
    /// Liste süzgeçleriyle seçilen seferler (en yeni önce), en çok <see cref="GridIrsaliyeKurali.RaporEnFazlaSefer"/>
    /// (aşarsa 400); hiç sefer yoksa 404. Sefer sayıları araç yükünün tamamıdır. Kalemler yalnız
    /// <paramref name="kalemleriOku"/> ise (Excel) ve yalnız görünür tiplerden okunur, en çok
    /// <see cref="GridIrsaliyeKurali.RaporEnFazlaKalem"/>.
    /// </summary>
    Task<GridSeferDonemRaporu> DonemRaporuAsync(
        GridSeferFiltresi filtre, GridKalemGorunurlugu gorunurluk, bool kalemleriOku, CancellationToken cancellationToken);
}

/// <summary>İrsaliye kalemleri Excel'inin verisi: irsaliye no, istenen revizyon (yoksa tümü) ve yazılacak satırlar.</summary>
public sealed record GridIrsaliyeExcelVerisi(string IrsaliyeNo, int? Revizyon, IReadOnlyList<GridIrsaliyeExcelSatiri> Satirlar);

/// <summary>Grid sefer belgelerinin dosyaları (QuestPDF / ClosedXML).</summary>
public interface IGridSeferRaporDosyaService
{
    /// <summary>A4 dikey "SEVK İRSALİYESİ": şoförün TC kimlik numarasıyla.</summary>
    byte[] IrsaliyePdf(GridSeferBelgesi belge, DateTime olusturmaTarihi);

    /// <summary>
    /// İrsaliye kalemleri Excel'i: kullanıcının "İrsaliye Kalem Ekleme" şablonu (gömülü kaynak) açılır, yalnız KALEMLER
    /// sayfasının veri satırları yazılır; diğer sayfalar, sütun genişlikleri ve veri doğrulamaları korunur.
    /// </summary>
    byte[] IrsaliyeKalemleriExcel(GridIrsaliyeExcelVerisi veri);

    /// <summary>Sefer raporu (TC'siz): kalemlerin teslim durumu, geri alınanlar ayrı bölümde.</summary>
    byte[] SeferRaporuPdf(GridSeferBelgesi belge, DateTime olusturmaTarihi);

    /// <summary>Dönem raporu PDF: özet kutuları, araç ve şoför özeti, sefer tablosu.</summary>
    byte[] DonemPdf(GridSeferDonemRaporu rapor);

    /// <summary>Dönem raporu Excel: Seferler, Projeler, Araçlar, Şoförler, Kalemler sayfaları.</summary>
    byte[] DonemExcel(GridSeferDonemRaporu rapor);
}


/// <summary>
/// Ürün listelerinin sefer bilgisi: satırların aktif partisinin etkin kayıtları (tek sorgu, verilen satırlarla sınırlı).
/// Durum değiştirmez; kayıt tablosu yoksa boş döner (liste bozulmaz).
/// </summary>
public interface IGridSatirSeferOkuyucu
{
    /// <summary>Kaydı olmayan satır sözlükte yoktur.</summary>
    Task<IReadOnlyDictionary<int, IReadOnlyList<GridSatirSeferi>>> SatirSeferleriAsync(
        IReadOnlyCollection<int> cekiSatiriIdler, CancellationToken cancellationToken);

    /// <summary>
    /// Satırların irsaliyesiz (sefersiz, geri alınmamış) sevk kayıtları: kimlik ve miktar, kimlik sırasıyla (Grid Sahası; tek
    /// sorgu); kaydı olmayan satır sözlükte yoktur. Kayıt tablosu yoksa boş.
    /// </summary>
    Task<IReadOnlyDictionary<int, IReadOnlyList<GridIrsaliyesizKayit>>> IrsaliyesizKayitlarAsync(
        IReadOnlyCollection<int> cekiSatiriIdler, CancellationToken cancellationToken);

    /// <summary>Kapsamdaki irsaliyesiz sevk kayıtlarının sayısı (Grid Sahası özet kartı, Y-21); kayıt tablosu yoksa 0.</summary>
    Task<int> IrsaliyesizSevkSayisiAsync(ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken);
}

/// <summary>
/// Satır silme yolu için: silinecek satırların sevk kayıtlarını aynı kaydetmede kapatır (hiç teslim alınmamış kısım
/// Geri Alındı, kısmen alınmış Eksik Teslim). Silmeden sonra uzlaştırma satırı bulamayacağı için kapanış silmeyle aynı
/// transaction'dadır. Kayıt tablosu yoksa hiçbir şey yapmaz.
/// </summary>
public interface IGridSevkKaydiKapatici
{
    /// <summary>Kayıtları izlenen nesne olarak değiştirir; çağıranın <c>SaveChanges</c>'i yazar.</summary>
    Task SatirKayitlariniKapatAsync(IReadOnlyCollection<int> cekiSatiriIdler, CancellationToken cancellationToken);
}
