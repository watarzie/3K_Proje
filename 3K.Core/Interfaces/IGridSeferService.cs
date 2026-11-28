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

    /// <summary>Yüklenmekte olan seferler, en yeni önce, en çok <see cref="GridSeferKurali.AcikSeferEnFazla"/>.</summary>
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
    /// aynı olmalıdır (değilse 409). Geri alınmaz.
    /// </summary>
    Task<GridSeferDetayi> YolaCiktiAsync(
        int id, uint version, int kalemSayisi, decimal toplamMiktar, IReadOnlyCollection<int> gorunurProjeTipleri,
        CancellationToken cancellationToken);

    /// <summary>Yalnız Yükleniyor iken ve etkin kaydı yokken; gerekçe 5–500 karakter.</summary>
    Task<GridSeferDetayi> IptalAsync(
        int id, string gerekce, uint version, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken);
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
