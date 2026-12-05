using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>Geçmiş doldurma önizlemesinin bir proje satırı (Y-20).</summary>
public sealed class ProjeMuduruDoldurmaSatiri
{
    public int ProjeId { get; init; }
    public string ProjeNo { get; init; } = string.Empty;
    public int ProjeTipiId { get; init; }
    public ProjeMuduruDoldurmaDurumu Durum { get; init; }

    /// <summary>
    /// Adın okunduğu kaynak (atanacak, kullanıcı bulunamadı ve birden çok kullanıcı satırlarında); dosya başarısızlığında
    /// durumu belirleyen dosya kaynağı; zaten atanmış ve saha kaynağı olmayan satırda boş.
    /// </summary>
    public ProjeMuduruDoldurmaKaynagi? Kaynak { get; init; }

    /// <summary>
    /// Okunan adın görünen biçimi (<see cref="ProjeMuduruAdKurali.GorunenAd"/>): atanacak, kullanıcı bulunamadı ve birden
    /// çok kullanıcı satırlarında dolu (saha satırında kaynağın adı ya da müdürünün adı soyadı); diğerlerinde boş.
    /// </summary>
    public string? OkunanAd { get; init; }

    /// <summary>Atanacak satırda eşleşen kullanıcı, zaten atanmış satırda projenin müdürü; diğerlerinde boş.</summary>
    public int? KullaniciId { get; init; }

    public string? KullaniciAdSoyad { get; init; }

    /// <summary>Atanacak satırda adın kullanıcıyla nasıl eşleştiği; diğerlerinde boş.</summary>
    public ProjeMuduruEslesmeTuru? Eslesme { get; init; }
}

/// <summary>Önizlemenin bütün aday kümeden sayılan özeti (sayfadan bağımsız).</summary>
public sealed class ProjeMuduruDoldurmaOzeti
{
    /// <summary>Kapsamdaki bütün projeler (Normal ve Saha; Yedek hariç).</summary>
    public int ToplamProje { get; init; }

    public int Atanacak { get; init; }
    public int ZatenAtanmis { get; init; }
    public int DosyaYok { get; init; }
    public int SatirYok { get; init; }
    public int Okunamadi { get; init; }
    public int SahaKaynagiYok { get; init; }
    public int KullaniciBulunamadi { get; init; }
    public int BirdenCokKullanici { get; init; }
}

/// <summary>Geçmiş doldurma önizlemesi: özet, uygulamaya geri gönderilecek plan özeti ve sayfalı satırlar.</summary>
public sealed class ProjeMuduruDoldurmaOnizlemesi
{
    public ProjeMuduruDoldurmaOzeti Ozet { get; init; } = new();

    /// <summary>Atanacak satırların (proje, kullanıcı) listesinin SHA-256 özeti; uygulama isteği bunu geri gönderir.</summary>
    public string PlanOzeti { get; init; } = string.Empty;

    public SayfaliSonuc<ProjeMuduruDoldurmaSatiri> Satirlar { get; init; } = new();
}

/// <summary>Geçmiş doldurma uygulamasının sonucu.</summary>
public sealed class ProjeMuduruDoldurmaSonucu
{
    /// <summary>Bu çağrıda müdürü atanan proje sayısı (arada başka yoldan atanan proje sayılmaz).</summary>
    public int GuncellenenProje { get; init; }

    /// <summary>Bu çağrının sınırı yüzünden işlenmeyen atanacak proje sayısı; sıfırdan büyükse önizleme yeniden alınır.</summary>
    public int KalanAtanacak { get; init; }
}

/// <summary>Geçmiş projelere proje müdürü doldurmanın saf kuralları ve kullanıcı mesajları (Y-20).</summary>
public static class ProjeMuduruGecmisDoldurmaKurali
{
    /// <summary>Bir uygulama çağrısında en fazla güncellenen proje sayısı (varsayılan da budur).</summary>
    public const int EnFazlaProje = 200;

    /// <summary>Plan özetinin uzunluğu (SHA-256, küçük harf onaltılık).</summary>
    public const int PlanOzetiUzunlugu = 64;

    public const string OnizlemeGuncelDegilMesaji = "Önizleme güncel değil; önizlemeyi yeniden alın.";
    public const string PlanOzetiEksikMesaji = "Önizleme bilgisi eksik; önizlemeyi yeniden alın.";
    public static readonly string EnFazlaProjeMesaji = $"Bir çağrıda en az 1, en fazla {EnFazlaProje} proje güncellenebilir.";
    public const string DurumMesaji = "Geçersiz durum süzgeci.";

    /// <summary>Süreç genelinde aynı anda tek tarama/uygulama çalışır; ikinci istek beklemeden bu iletiyle 409 alır.</summary>
    public const string CalisiyorMesaji = "Geçmiş doldurma şu an başka bir istekte çalışıyor; biraz sonra tekrar deneyin.";

    /// <summary>
    /// Atanacak (proje, kullanıcı) çiftlerinin SHA-256 özeti. Sıra bağımsızdır (proje kimliğine, sonra kullanıcıya göre
    /// sıralanır). Önizleme ile uygulama arasında atanacak kümede ya da bir projenin eşleştiği kullanıcıda değişiklik olursa
    /// (yeni okunan ad, yeni hatırlanan yazılış, kullanıcının adının değişmesi) özet değişir.
    /// </summary>
    public static string PlanOzeti(IEnumerable<(int ProjeId, int KullaniciId)> atanacaklar)
    {
        var metin = string.Join("\n", atanacaklar
            .OrderBy(x => x.ProjeId)
            .ThenBy(x => x.KullaniciId)
            .Select(x => $"{x.ProjeId.ToString(CultureInfo.InvariantCulture)}|{x.KullaniciId.ToString(CultureInfo.InvariantCulture)}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metin))).ToLowerInvariant();
    }

    /// <summary>
    /// Hiçbir kaynak ad vermediğinde satırın durumu dosya sonuçlarından seçilir: okunamayan bir dosya (adı içeriyor
    /// olabilir, düzeltilebilir) önce gelir, sonra okunup müdürü bulunmayan dosya, en son dosya yokluğu. Hiç dosya kaynağı
    /// yoksa <see cref="ProjeMuduruDoldurmaDurumu.DosyaYok"/>.
    /// </summary>
    public static ProjeMuduruDoldurmaDurumu BasarisizDurum(IEnumerable<ProjeMuduruDoldurmaDurumu> dosyaSonuclari)
    {
        var sonuclar = dosyaSonuclari.ToHashSet();
        if (sonuclar.Contains(ProjeMuduruDoldurmaDurumu.Okunamadi))
            return ProjeMuduruDoldurmaDurumu.Okunamadi;
        if (sonuclar.Contains(ProjeMuduruDoldurmaDurumu.SatirYok))
            return ProjeMuduruDoldurmaDurumu.SatirYok;
        return ProjeMuduruDoldurmaDurumu.DosyaYok;
    }
}
