using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>Çekideki adın kullanıcıyla eşleşme sonucu (<see cref="ProjeMuduruEslesmeKurali"/>).</summary>
public enum ProjeMuduruEslesmeSonucu
{
    /// <summary>Ad tek bir kullanıcıyı gösteriyor.</summary>
    Eslesti,

    /// <summary>Geçerli ad yok (boş, harfsiz, 150 karakteri aşıyor ya da karışık alfabeli).</summary>
    AdYok,

    /// <summary>Ad ne hatırlanan bir yazılışla ne de bir kullanıcının <c>AdSoyad</c>'ıyla eşleşiyor.</summary>
    KullaniciBulunamadi,

    /// <summary>Ad birden çok kullanıcının <c>AdSoyad</c>'ıyla aynı anahtara iniyor.</summary>
    BirdenCokKullanici
}

/// <summary>Eşleşmede aday olan sistem kullanıcısı (kimlik ve <c>AdSoyad</c>).</summary>
public sealed record ProjeMuduruKullanicisi(int Id, string AdSoyad);

/// <summary>Bir adın eşleşmesi: sonuç, adın görünen biçimi ve anahtarı, eşleştiyse kullanıcı ve eşleşme türü.</summary>
public sealed record ProjeMuduruEslesmesi(
    ProjeMuduruEslesmeSonucu Sonuc,
    string? GorunenAd,
    string? Anahtar,
    int? KullaniciId = null,
    string? KullaniciAdSoyad = null,
    ProjeMuduruEslesmeTuru? Tur = null);

/// <summary>
/// Çekideki proje müdürü adını sistem kullanıcısına eşleyen kuralın tek kaynağı (Madde 2, K-065, Y-20). Çeki yüklemesi,
/// geçmiş doldurma ve revizyon önizleme bilgisi aynı örneği kullanır; örneği Infrastructure'daki
/// <c>IProjeMuduruService.EslesmeKuraliAsync</c> veritabanından kurar.
/// <list type="number">
/// <item>Ad <see cref="ProjeMuduruAdKurali.Anahtar"/> ile anahtara iner; anahtar yoksa ad yok sayılır.</item>
/// <item>Anahtar hatırlanan bir yazılışta varsa (elle atamada kaydedilir) o kullanıcı.</item>
/// <item>Yoksa anahtar tek bir kullanıcının <c>AdSoyad</c> anahtarıyla aynıysa o kullanıcı.</item>
/// <item>Birden çok kullanıcı aynı anahtarı taşıyorsa atanmaz; hiç yoksa atanmaz. Kullanıcı oluşturulmaz.</item>
/// </list>
/// Kullanıcıların silinme ya da pasiflik alanı yoktur (silme fiziksel; yazılış ve proje bağı FK ile temizlenir): aday
/// küme veritabanındaki bütün kullanıcılardır. Kullanıcı sayısı küçük olduğundan (rol başına birkaç kişi) <c>AdSoyad</c>
/// anahtarı bellekte hesaplanır; anahtar Türkçe karakter ve Unicode normalleştirmesi istediğinden SQL'e çevrilmez.
/// </summary>
public sealed class ProjeMuduruEslesmeKurali
{
    private readonly IReadOnlyDictionary<string, ProjeMuduruKullanicisi> _yazilislar;
    private readonly IReadOnlyDictionary<string, ProjeMuduruKullanicisi[]> _adSoyadlar;

    /// <param name="yazilislar">Hatırlanan yazılışlar (anahtar → kullanıcı kimliği).</param>
    /// <param name="kullanicilar">Aday kullanıcılar.</param>
    public ProjeMuduruEslesmeKurali(
        IEnumerable<KeyValuePair<string, int>> yazilislar,
        IEnumerable<ProjeMuduruKullanicisi> kullanicilar)
    {
        ArgumentNullException.ThrowIfNull(yazilislar);
        ArgumentNullException.ThrowIfNull(kullanicilar);

        var liste = kullanicilar.ToList();
        var kimlikle = liste.GroupBy(k => k.Id).ToDictionary(g => g.Key, g => g.First());
        // Kullanıcısı aday kümede olmayan yazılış yok sayılır (FK CASCADE ile oluşmaz; savunma amaçlı).
        _yazilislar = yazilislar
            .Where(y => kimlikle.ContainsKey(y.Value))
            .ToDictionary(y => y.Key, y => kimlikle[y.Value], StringComparer.Ordinal);
        _adSoyadlar = liste
            .Select(k => (Anahtar: ProjeMuduruAdKurali.Anahtar(k.AdSoyad), Kullanici: k))
            .Where(x => x.Anahtar is not null)
            .GroupBy(x => x.Anahtar!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Kullanici).ToArray(), StringComparer.Ordinal);
    }

    /// <summary>Adı kurala göre eşler (sınıf özeti).</summary>
    public ProjeMuduruEslesmesi Eslestir(string? hamAd)
    {
        var gorunen = ProjeMuduruAdKurali.GorunenAd(hamAd);
        var anahtar = ProjeMuduruAdKurali.Anahtar(hamAd);
        if (gorunen is null || anahtar is null)
            return new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.AdYok, null, null);

        if (_yazilislar.TryGetValue(anahtar, out var hatirlanan))
        {
            return new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.Eslesti, gorunen, anahtar,
                hatirlanan.Id, hatirlanan.AdSoyad, ProjeMuduruEslesmeTuru.HatirlananYazilis);
        }

        if (!_adSoyadlar.TryGetValue(anahtar, out var adaylar))
            return new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.KullaniciBulunamadi, gorunen, anahtar);
        if (adaylar.Length > 1)
            return new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.BirdenCokKullanici, gorunen, anahtar);

        return new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.Eslesti, gorunen, anahtar,
            adaylar[0].Id, adaylar[0].AdSoyad, ProjeMuduruEslesmeTuru.AdSoyad);
    }

    /// <summary>
    /// Revizyon önizlemesi bilgisi (K-066): çekideki ad projenin atanmış müdüründen farklı mı? Ad bir kullanıcıyla
    /// eşleşiyorsa kullanıcılar karşılaştırılır; eşleşmiyorsa (ya da çekide ad yoksa) çekideki ad atanmış kullanıcının
    /// <c>AdSoyad</c>'ıyla anahtara göre karşılaştırılır. İkisi de boşsa fark yoktur.
    /// </summary>
    public static bool Farkli(ProjeMuduruEslesmesi cekidekiEslesme, int? atanmisKullaniciId, string? atanmisAdSoyad)
    {
        ArgumentNullException.ThrowIfNull(cekidekiEslesme);
        return cekidekiEslesme.Sonuc == ProjeMuduruEslesmeSonucu.Eslesti
            ? cekidekiEslesme.KullaniciId != atanmisKullaniciId
            : !ProjeMuduruAdKurali.AyniKisi(cekidekiEslesme.GorunenAd, atanmisAdSoyad);
    }
}
