using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>
/// Grid seferleri: sayfalı liste, açık sefer seçenekleri, sefer penceresinin araç/şoför seçenekleri, detay, açma,
/// düzenleme, yola çıkarma ve iptal. Sefer komutları ekranın okuduğu sürümle (xmin) yapılır; uyuşmazlık 409. Sefer
/// silinmez, onaya bağlanmaz. <paramref name="gorunurProjeTipleri"/> kullanıcının Grid R'si olan proje tipleridir:
/// detaydaki kayıtlar ve listedeki proje no araması bu tiplerle sınırlıdır, özet sayılar araç yükünün tamamıdır.
/// </summary>
public interface IGridSeferService
{
    /// <summary>En yeni önce, veritabanında süzülmüş ve sayfalanmış seferler.</summary>
    Task<SayfaliSonuc<GridSeferOzeti>> ListeleAsync(
        GridSeferFiltresi filtre, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken);

    /// <summary>
    /// Sevk penceresinin seçenekleri: önce yüklenmekte olan seferler (en yeni önce, en çok
    /// <see cref="GridSeferKurali.AcikSeferEnFazla"/>), sonra çıkışı ek süresi (<see cref="GridIrsaliyeKurali.EkSuresiGun"/>
    /// gün) içindeki yola çıkmış seferler (en yeni çıkış önce, en çok <see cref="GridIrsaliyeKurali.AcikYoldaSeferEnFazla"/>).
    /// </summary>
    Task<IReadOnlyList<GridSeferSecenegi>> AcikSeferlerAsync(CancellationToken cancellationToken);

    /// <summary>Aktif araçlar (plakaya göre) ve aktif, kimliği kayıtlı şoförler (ada göre).</summary>
    Task<GridSeferSecenekleri> SeceneklerAsync(CancellationToken cancellationToken);

    /// <summary>Sefer yoksa 404.</summary>
    Task<GridSeferDetayi> DetayAsync(int id, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken);

    /// <summary>Araç aktif, şoför aktif ve kimliği kayıtlı olmalıdır (değilse 400); sefer Yükleniyor başlar.</summary>
    Task<GridSeferDetayi> OlusturAsync(
        int aracId, int soforId, string? aciklama, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken);

    /// <summary>
    /// Yalnız Yükleniyor iken. Araç ya da şoför değiştiyse yenisi aktif (şoför kimlikli) olmalı ve kopyalar yenilenir;
    /// değişmediyse aktiflik denetlenmez. Sürüm uyuşmazlığı ya da durum 409.
    /// </summary>
    Task<GridSeferDetayi> GuncelleAsync(
        int id, int aracId, int soforId, string? aciklama, uint version, IReadOnlyCollection<int> gorunurProjeTipleri,
        CancellationToken cancellationToken);

    /// <summary>
    /// Yalnız Yükleniyor iken ve en az bir Yolda kaydı varsa; ekranda görülen kalem sayısı ve toplam miktar seferinkiyle
    /// aynı olmalıdır (değilse 409). İrsaliye numarası ve tarihi bu anda verilir (aynı anda verilen numara çakışırsa 409).
    /// Geri alınmaz.
    /// </summary>
    Task<GridSeferDetayi> YolaCiktiAsync(
        int id, uint version, int kalemSayisi, decimal toplamMiktar, IReadOnlyCollection<int> gorunurProjeTipleri,
        CancellationToken cancellationToken);

    /// <summary>Yalnız Yükleniyor iken ve etkin kaydı yokken; gerekçe 5–500 karakter.</summary>
    Task<GridSeferDetayi> IptalAsync(
        int id, string gerekce, uint version, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken);

    /// <summary>
    /// Sefere bağlanabilecek sevk kayıtları: sefersiz, geri alınmamış, yalnız görünür proje tiplerinden; en yeni sevk önce,
    /// sayfalı. Arama proje no, barkod ve ürün açıklamasındadır. Sefer yoksa 404.
    /// </summary>
    Task<SayfaliSonuc<GridSevkKaydiModeli>> BaglanabilirKayitlarAsync(
        int id, string? arama, int? sayfa, int? boyut, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken);

    /// <summary>
    /// Sefersiz kayıtları sefere bağlar (hepsi ya da hiçbiri). Sefer Yükleniyor ya da ek süresi içinde Yolda olmalıdır
    /// (değilse 409); kayıtlar sefersiz, geri alınmamış ve görünür tipte olmalıdır (görünmeyen ya da olmayan 400, bağlı ya
    /// da geri alınmış 409); en çok <see cref="GridIrsaliyeKurali.BaglamaEnFazla"/> kayıt. Yalnız sefer bağı ve ek izi
    /// yazılır; yola çıkmış sefere bağlanan kayıt irsaliyeye sonradan eklenmiş sayılır ve revizyon bir artar. Sürüm 409.
    /// </summary>
    Task<GridSeferDetayi> KayitBaglaAsync(
        int id, IReadOnlyCollection<int> kayitIdler, uint version, IReadOnlyCollection<int> gorunurProjeTipleri,
        CancellationToken cancellationToken);
}

/// <summary>
/// Grid sefer belgelerinin verisi: irsaliye (şoförün tam TC kimlik numarasıyla; yalnız yola çıkmış sefer), sefer raporu
/// (TC'siz, her durumda, görünürlük kuralıyla) ve dönem raporu (liste süzgeçleriyle). Okumalar durum değiştirmez.
/// </summary>
public interface IGridSeferRaporService
{
    /// <summary>
    /// Yalnız Yolda sefer (değilse 409, yoksa 404). Kalemler aracın bütün etkin yüküdür (proje tipi sınırı uygulanmaz);
    /// kesimden sonra geri alınan kalemler ayrı bölümdedir. Tek salt okunur REPEATABLE READ anlık görüntüsünden okunur.
    /// TC kimlik numarası yalnız burada çözülür; her çağrı numarasız uyarı logu yazar.
    /// </summary>
    Task<GridSeferBelgesi> IrsaliyeAsync(int id, CancellationToken cancellationToken);

    /// <summary>Her durumda; kalemler yalnız görünür tiplerden, görünmeyen etkin kayıtların yalnız sayısı. Sefer yoksa 404.</summary>
    Task<GridSeferBelgesi> SeferRaporuAsync(int id, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken);

    /// <summary>
    /// Liste süzgeçleriyle seçilen seferler (en yeni önce), en çok <see cref="GridIrsaliyeKurali.RaporEnFazlaSefer"/>
    /// (aşarsa 400); hiç sefer yoksa 404. Sefer sayıları araç yükünün tamamıdır. Kalemler yalnız
    /// <paramref name="kalemleriOku"/> ise (Excel) ve yalnız görünür tiplerden okunur, en çok
    /// <see cref="GridIrsaliyeKurali.RaporEnFazlaKalem"/>.
    /// </summary>
    Task<GridSeferDonemRaporu> DonemRaporuAsync(
        GridSeferFiltresi filtre, IReadOnlyCollection<int> gorunurProjeTipleri, bool kalemleriOku, CancellationToken cancellationToken);
}

/// <summary>Grid sefer belgelerinin dosyaları (QuestPDF / ClosedXML).</summary>
public interface IGridSeferRaporDosyaService
{
    /// <summary>A4 dikey "SEVK İRSALİYESİ": şoförün TC kimlik numarasıyla.</summary>
    byte[] IrsaliyePdf(GridSeferBelgesi belge, DateTime olusturmaTarihi);

    /// <summary>Sefer raporu (TC'siz): kalemlerin teslim durumu, geri alınanlar ayrı bölümde.</summary>
    byte[] SeferRaporuPdf(GridSeferBelgesi belge, DateTime olusturmaTarihi);

    /// <summary>Dönem raporu PDF: özet kutuları, araç ve şoför özeti, sefer tablosu.</summary>
    byte[] DonemPdf(GridSeferDonemRaporu rapor);

    /// <summary>Dönem raporu Excel: Seferler, Araçlar, Şoförler, Kalemler sayfaları.</summary>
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
