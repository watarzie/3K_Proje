using System.Globalization;
using _3K.Core.Entities;

namespace _3K.Core.Models;

/// <summary>
/// Projenin müdürü değişikliğinin hareket geçmişi kaydı (Madde 2, K-065, Y-19). Çeki yüklemesi, elle atama ve geçmiş
/// doldurma aynı metni yazar; değer kullanıcının adı soyadıdır. İşlem tipi yoktur
/// (<see cref="HareketGecmisi.IslemTipiId"/> boş): projenin öteki genel değişiklikleri (sevk tarihi, fotoğraf bağlantısı)
/// gibi; yeni lookup değeri gerekmez.
/// </summary>
public static class ProjeMuduruHareketi
{
    public const string AtandiIslemi = "Proje Müdürü Atandı";
    public const string KaldirildiIslemi = "Proje Müdürü Kaldırıldı";

    /// <summary>
    /// "Proje müdürü atandı: kullanıcı #Id; kaynak." <paramref name="kaynak"/> açıklamanın sonuna eklenir ("çeki
    /// yüklemesi", "elle", "geçmiş doldurma (ana çeki)").
    /// </summary>
    public static HareketGecmisi Atandi(
        Proje proje, int mudurKullaniciId, string mudurAdSoyad, string? eskiAdSoyad, int aktorKullaniciId, string kaynak) => new()
    {
        ProjeId = proje.Id,
        ReferansTipi = "Proje",
        ReferansId = proje.Id.ToString(CultureInfo.InvariantCulture),
        ReferansMetni = proje.ProjeNo,
        Islem = AtandiIslemi,
        IslemTipiId = null,
        KullaniciId = aktorKullaniciId,
        EskiDeger = eskiAdSoyad ?? "Yok",
        YeniDeger = mudurAdSoyad,
        Aciklama = $"Proje müdürü atandı: kullanıcı #{mudurKullaniciId.ToString(CultureInfo.InvariantCulture)}; {kaynak}."
    };

    public const string YazilisTasindiIslemi = "Proje Müdürü Yazılışı Taşındı";

    /// <summary>
    /// Elle atamada hatırlanan yazılış başka bir kullanıcıdan alındı (Y-19): sonraki çekilerde bu yazılış artık yeni
    /// kullanıcıya eşleşir. Eski/yeni değer kullanıcıların adı soyadıdır; açıklama yazılışı ve iki kullanıcı kimliğini taşır.
    /// </summary>
    public static HareketGecmisi YazilisTasindi(Proje proje, string yazilis, int eskiKullaniciId, string? eskiAdSoyad,
        int yeniKullaniciId, string yeniAdSoyad, int aktorKullaniciId) => new()
    {
        ProjeId = proje.Id,
        ReferansTipi = "Proje",
        ReferansId = proje.Id.ToString(CultureInfo.InvariantCulture),
        ReferansMetni = proje.ProjeNo,
        Islem = YazilisTasindiIslemi,
        IslemTipiId = null,
        KullaniciId = aktorKullaniciId,
        EskiDeger = eskiAdSoyad ?? "Yok",
        YeniDeger = yeniAdSoyad,
        Aciklama = $"Hatırlanan yazılış \"{yazilis}\" kullanıcı #{eskiKullaniciId.ToString(CultureInfo.InvariantCulture)} " +
                   $"yerine #{yeniKullaniciId.ToString(CultureInfo.InvariantCulture)} kullanıcısına bağlandı; elle."
    };

    /// <summary>Projenin müdürü elle kaldırıldı (ham ad izi korunur).</summary>
    public static HareketGecmisi Kaldirildi(Proje proje, string? eskiAdSoyad, int aktorKullaniciId) => new()
    {
        ProjeId = proje.Id,
        ReferansTipi = "Proje",
        ReferansId = proje.Id.ToString(CultureInfo.InvariantCulture),
        ReferansMetni = proje.ProjeNo,
        Islem = KaldirildiIslemi,
        IslemTipiId = null,
        KullaniciId = aktorKullaniciId,
        EskiDeger = eskiAdSoyad ?? "Yok",
        YeniDeger = "Yok",
        Aciklama = "Proje müdürü kaldırıldı; elle."
    };
}
