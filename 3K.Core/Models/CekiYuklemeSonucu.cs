using _3K.Core.Entities;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>Ana çeki yüklemesinin sonucu: yüklenen çeki ve projenin müdür ataması (Madde 2, K-065).</summary>
public sealed class CekiYuklemeSonucu
{
    /// <summary>
    /// Çekide geçerli müdür bulunamayınca (hücre boş, etiket yok, ad 150 karakteri aşıyor, harf içermiyor ya da karışık
    /// alfabeli) yükleme mesajına eklenen bilgi.
    /// </summary>
    public const string CekideMudurYokMesaji =
        "Çekide geçerli proje müdürü bulunamadı (boş ya da 150 karakteri aşıyor); proje müdürsüz yüklendi.";

    /// <summary>Çekideki ad hiçbir kullanıcıyla eşleşmeyince yükleme mesajına eklenen bilgi.</summary>
    public const string KullaniciBulunamadiMesaji =
        "Çekideki proje müdürü adı hiçbir kullanıcıyla eşleşmedi; proje müdürsüz yüklendi. Müdürü proje listesinden atayabilirsiniz.";

    /// <summary>Çekideki ad birden çok kullanıcıyla eşleşince yükleme mesajına eklenen bilgi.</summary>
    public const string BirdenCokKullaniciMesaji =
        "Çekideki proje müdürü adı birden çok kullanıcıyla eşleşti; proje müdürsüz yüklendi. Müdürü proje listesinden atayabilirsiniz.";

    public required Ceki Ceki { get; init; }

    /// <summary>Çekide okunan proje müdürü adı (görünen biçimiyle); çekide geçerli ad yoksa boş.</summary>
    public string? ProjeMuduruAdi { get; init; }

    /// <summary>Projenin müdürü olan kullanıcının adı soyadı (atandıysa ya da korunduysa); müdürsüz projede boş.</summary>
    public string? ProjeMuduruKullaniciAdSoyad { get; init; }

    public ProjeMuduruDurumu ProjeMuduruDurumu { get; init; }

    /// <summary>Durumun yükleme mesajına eklenecek açıklaması (2, 3, 5); diğer durumlarda boş.</summary>
    public static string? DurumMesaji(ProjeMuduruDurumu durum) => durum switch
    {
        ProjeMuduruDurumu.KullaniciBulunamadi => KullaniciBulunamadiMesaji,
        ProjeMuduruDurumu.CekideYok => CekideMudurYokMesaji,
        ProjeMuduruDurumu.BirdenCokKullanici => BirdenCokKullaniciMesaji,
        _ => null
    };
}
