using System.Globalization;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>
/// Tek seferin belgesi: irsaliye PDF'i (şoförün TC kimlik numarasıyla) ve sefer raporu (TC'siz) aynı modelden yazılır.
/// Metinler (<see cref="GridSeferBelgeKalemi.IrsaliyeHucreleri"/>, <see cref="GridSeferBelgeKurali"/>) PDF'e olduğu gibi
/// basılır; böylece içerik PDF açılmadan sınanabilir.
/// </summary>
public sealed class GridSeferBelgesi
{
    public int SeferId { get; init; }
    public string SeferNo { get; init; } = string.Empty;
    public GridSeferDurum Durum { get; init; }
    public string? IrsaliyeNo { get; init; }
    public DateTime? IrsaliyeTarihi { get; init; }
    public int IrsaliyeRevizyonNo { get; init; }

    /// <summary>Gösterim biçiminde plaka ("34 ABC 123").</summary>
    public string AracPlaka { get; init; } = string.Empty;

    public string SoforAdSoyad { get; init; } = string.Empty;

    /// <summary>
    /// Yalnız irsaliyede dolar: çözülmüş tam numara, kimlik silinmişse <see cref="GridIrsaliyeKurali.KimlikKayitliDegil"/>,
    /// çözülemezse <see cref="GridIrsaliyeKurali.KimlikOkunamadi"/>. Sefer raporunda <c>null</c>'dır ve yazılmaz.
    /// </summary>
    public string? SoforTcKimlikNo { get; init; }

    public DateTime OlusturmaTarihi { get; init; }
    public DateTime? CikisTarihi { get; init; }
    public string? Aciklama { get; init; }
    public string? Olusturan { get; init; }
    public string? Cikaran { get; init; }

    /// <summary>Etkin (geri alınmamış) kalemler, proje proje.</summary>
    public IReadOnlyList<GridSeferBelgeProjesi> Projeler { get; init; } = [];

    /// <summary>
    /// Geri alınmış kayıtlar. Sefer raporunda bütün geri alınanlar; irsaliyede yalnız irsaliye kesildikten sonra geri
    /// alınanlar (<c>GeriAlinmaTarihi &gt; IrsaliyeTarihi</c>, GN-33).
    /// </summary>
    public IReadOnlyList<GridSeferBelgeKalemi> GeriAlinanlar { get; init; } = [];

    /// <summary>Kullanıcının Grid R'si olmayan proje tiplerindeki etkin kayıt sayısı (yalnız sefer raporu; irsaliyede 0).</summary>
    public int GizliKalemSayisi { get; init; }

    public IEnumerable<GridSeferBelgeKalemi> Kalemler => Projeler.SelectMany(p => p.Kalemler);

    /// <summary>Genel toplam: birim başına kalem sayısı ve miktar.</summary>
    public IReadOnlyList<GridBirimToplami> Toplamlar => GridSeferBelgeKurali.BirimToplamlari(Kalemler);
}

/// <summary>Belgede bir proje: proje no, müşteri ve kalemleri (doğal sandık no sırasıyla).</summary>
public sealed record GridSeferBelgeProjesi(string ProjeNo, string Musteri, IReadOnlyList<GridSeferBelgeKalemi> Kalemler)
{
    public IReadOnlyList<GridBirimToplami> Toplamlar => GridSeferBelgeKurali.BirimToplamlari(Kalemler);
}

/// <summary>Belgede bir sevk kaydı. Satırı silinmişse <see cref="CekiSatiriId"/> boştur; kopyalar kalır.</summary>
public sealed record GridSeferBelgeKalemi(
    int KayitId,
    int? CekiSatiriId,
    string ProjeNo,
    string BarkodNo,
    string UrunAciklama,
    string SandikNo,
    int PartiNo,
    decimal Miktar,
    string Birim,
    decimal TeslimAlinanMiktar,
    GridSevkKaydiDurum Durum,
    bool IrsaliyeSonrasiEklendi,
    DateTime? SefereEklenmeTarihi,
    DateTime SevkTarihi,
    string? SevkEden,
    int? EklendigiRevizyonNo = null)
{
    /// <summary>İrsaliye satırı: sıra, barkod, ürün açıklaması (TR satırı), sandık no, miktar, birim.</summary>
    public string[] IrsaliyeHucreleri(int sira) =>
    [
        sira.ToString(CultureInfo.InvariantCulture), GridSeferBelgeKurali.Metin(BarkodNo),
        GridSeferBelgeKurali.UrunTrSatiri(UrunAciklama), GridSeferBelgeKurali.Metin(SandikNo),
        GridSeferBelgeKurali.Sayi(Miktar), GridSeferBelgeKurali.Metin(Birim)
    ];

    /// <summary>Sefer raporu satırı: irsaliye hücreleri + teslim alınan, durum etiketi, sevk eden, sevk tarihi.</summary>
    public string[] RaporHucreleri(int sira) =>
    [
        .. IrsaliyeHucreleri(sira), GridSeferBelgeKurali.Sayi(TeslimAlinanMiktar), GridSeferEtiketleri.KayitDurumu(Durum),
        GridSeferBelgeKurali.Metin(SevkEden), GridSeferBelgeKurali.Tarih(SevkTarihi)
    ];

    /// <summary>Sonradan eklenen kalemin işareti ("Sonradan eklendi 28.11.2026 14:05"); değilse <c>null</c>.</summary>
    public string? EkIsareti => IrsaliyeSonrasiEklendi
        ? GridSeferBelgeKurali.EkIsareti(SefereEklenmeTarihi ?? SevkTarihi)
        : null;
}

/// <summary>Birim başına toplam: kalem sayısı (farklı çeki satırı) ve miktar.</summary>
public sealed record GridBirimToplami(string Birim, int KalemSayisi, decimal Miktar);

/// <summary>Sefer belgelerinin ortak metinleri ve toplam kuralı (PDF ile aynı).</summary>
public static class GridSeferBelgeKurali
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Birim başına toplam. Kalem sayısı sefer özetiyle aynıdır: farklı çeki satırı; satırı silinmiş kayıt ayrı kalem.
    /// </summary>
    public static IReadOnlyList<GridBirimToplami> BirimToplamlari(IEnumerable<GridSeferBelgeKalemi> kalemler) => kalemler
        .GroupBy(k => k.Birim, StringComparer.Ordinal)
        .Select(g => new GridBirimToplami(g.Key, g.Select(k => k.CekiSatiriId ?? -k.KayitId).Distinct().Count(), g.Sum(k => k.Miktar)))
        .OrderBy(t => t.Birim, StringComparer.Ordinal)
        .ToList();

    /// <summary>"3 kalem · 10 Adet, 2,5 Metre"; boşsa "0 kalem".</summary>
    public static string ToplamMetni(IReadOnlyList<GridBirimToplami> toplamlar) =>
        toplamlar.Count == 0
            ? "0 kalem"
            : $"{toplamlar.Sum(t => t.KalemSayisi).ToString("#,##0", Tr)} kalem · " +
              string.Join(", ", toplamlar.Select(t => $"{Sayi(t.Miktar)} {Metin(t.Birim)}"));

    public static string EkIsareti(DateTime tarih) => $"Sonradan eklendi {Tarih(tarih)}";

    public static string RevizyonMetni(int revizyonNo) => revizyonNo > 0 ? $"Rev. {revizyonNo}" : string.Empty;

    /// <summary>Çeki açıklaması "Türkçe\n\İngilizce" biçimindedir; belgeye Türkçe (ilk) satır yazılır.</summary>
    public static string UrunTrSatiri(string? aciklama) => Metin(BarkodEtiketKurali.AciklamaAyir(aciklama).Tanim);

    /// <summary>Dönem raporu başlığındaki süzgeç özeti, ör. "01.11.2026 – 28.11.2026 · Durum: Yolda · Arama: PA-500".</summary>
    public static string SuzgecAciklamasi(GridSeferFiltresi filtre)
    {
        ArgumentNullException.ThrowIfNull(filtre);
        var parcalar = new List<string>
        {
            (filtre.Baslangic, filtre.Bitis) switch
            {
                (DateTime b, DateTime s) => $"{Gun(b)} – {Gun(s)}",
                (DateTime b, null) => $"{Gun(b)} ve sonrası",
                (null, DateTime s) => $"{Gun(s)} ve öncesi",
                _ => "Tüm tarihler"
            }
        };
        if (filtre.Durum is { } durum)
            parcalar.Add($"Durum: {GridSeferEtiketleri.Durum(durum)}");
        if (NakliyeTanimKurali.MetinNormalize(filtre.Arama) is { } arama)
            parcalar.Add($"Arama: {arama}");
        return string.Join(" · ", parcalar);
    }

    public static string Sayi(decimal deger) => deger.ToString("#,##0.####", Tr);
    public static string Sayi(int deger) => deger.ToString("#,##0", Tr);
    public static string Gun(DateTime tarih) => tarih.ToString("dd.MM.yyyy", Tr);
    public static string Tarih(DateTime tarih) => tarih.ToString("dd.MM.yyyy HH:mm", Tr);
    public static string Metin(string? metin) => string.IsNullOrWhiteSpace(metin) ? "-" : metin.Trim();
}

/// <summary>Sefer dönem raporu: liste süzgeçleriyle seçilen seferler (en çok <see cref="GridIrsaliyeKurali.RaporEnFazlaSefer"/>).</summary>
public sealed record GridSeferDonemRaporu(string SuzgecAciklamasi, DateTime OlusturmaTarihi, IReadOnlyList<GridSeferDonemSeferi> Seferler)
{
    /// <summary>
    /// Kalem dökümü <see cref="GridIrsaliyeKurali.RaporEnFazlaKalem"/>'de kesildi (Excel "Kalemler" sayfası ilk bu kadarını
    /// yazar). PDF kalem okumaz.
    /// </summary>
    public bool KalemlerKisaltildi { get; init; }

    public int KalemSayisi => Seferler.Sum(s => s.KalemSayisi);
    public decimal ToplamMiktar => Seferler.Sum(s => s.ToplamMiktar);
    public decimal TeslimAlinanMiktar => Seferler.Sum(s => s.TeslimAlinanMiktar);

    /// <summary>Kullanıcının göremediği proje tiplerindeki etkin kayıtlar: sefer toplamlarına dahildir, kalem dökümünde yoktur.</summary>
    public int GizliKalemSayisi => Seferler.Sum(s => s.GizliKalemSayisi);

    /// <summary>
    /// Proje başına özet (Excel "Projeler" sayfası): görünür etkin kalemlerden (kalem dökümüyle aynı küme ve sınır), proje
    /// no sırasıyla.
    /// </summary>
    public IReadOnlyList<GridSeferDonemProjesi> Projeler { get; init; } = [];

    /// <summary>Plaka başına özet (en çok seferden aza, sonra plaka).</summary>
    public IReadOnlyList<GridSeferDonemOzeti> AracOzetleri() => Ozet(s => s.AracPlaka);

    /// <summary>Şoför (ad soyad kopyası) başına özet.</summary>
    public IReadOnlyList<GridSeferDonemOzeti> SoforOzetleri() => Ozet(s => s.SoforAdSoyad);

    private List<GridSeferDonemOzeti> Ozet(Func<GridSeferDonemSeferi, string> anahtar) => Seferler
        .GroupBy(anahtar, StringComparer.Ordinal)
        .Select(g => new GridSeferDonemOzeti(
            g.Key, g.Count(), g.Sum(s => s.KalemSayisi), g.Sum(s => s.ToplamMiktar), g.Sum(s => s.TeslimAlinanMiktar),
            g.Min(s => s.OlusturmaTarihi), g.Max(s => s.OlusturmaTarihi)))
        .OrderByDescending(o => o.SeferSayisi)
        .ThenBy(o => o.Ad, StringComparer.Ordinal)
        .ToList();
}

/// <summary>Dönem raporunda bir sefer: özet sayılar araç yükünün tamamıdır; kalemler yalnız görünür proje tiplerinden.</summary>
public sealed record GridSeferDonemSeferi(
    int Id,
    string SeferNo,
    string? IrsaliyeNo,
    int IrsaliyeRevizyonNo,
    GridSeferDurum Durum,
    string AracPlaka,
    string SoforAdSoyad,
    DateTime OlusturmaTarihi,
    DateTime? CikisTarihi,
    int ProjeSayisi,
    int KalemSayisi,
    decimal ToplamMiktar,
    decimal TeslimAlinanMiktar,
    int YoldaKalemSayisi,
    int GizliKalemSayisi,
    IReadOnlyList<GridSeferBelgeKalemi> Kalemler);

/// <summary>
/// Dönem raporunda proje özeti: sefer (irsaliye) sayısı, kalem sayısı (farklı çeki satırı), toplam ve teslim alınan
/// miktar, ilk ve son sevk. Yalnız etkin (geri alınmamış) kalemler.
/// </summary>
public sealed record GridSeferDonemProjesi(
    string ProjeNo, string Musteri, int SeferSayisi, int KalemSayisi, decimal ToplamMiktar, decimal TeslimAlinanMiktar,
    DateTime IlkSevk, DateTime SonSevk)
{
    /// <summary>Proje özetleri: kalemler proje no'ya göre gruplanır (müşteri projeden; silinmişse "-").</summary>
    public static IReadOnlyList<GridSeferDonemProjesi> Hesapla(IEnumerable<(int SeferId, string Musteri, GridSeferBelgeKalemi Kalem)> kalemler)
    {
        ArgumentNullException.ThrowIfNull(kalemler);
        return kalemler
            .Where(x => x.Kalem.Durum != GridSevkKaydiDurum.GeriAlindi)
            .GroupBy(x => x.Kalem.ProjeNo, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new GridSeferDonemProjesi(
                g.Key,
                GridSeferBelgeKurali.Metin(g.Select(x => x.Musteri).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m))),
                g.Select(x => x.SeferId).Distinct().Count(),
                g.Select(x => x.Kalem.CekiSatiriId ?? -x.Kalem.KayitId).Distinct().Count(),
                g.Sum(x => x.Kalem.Miktar),
                g.Sum(x => x.Kalem.TeslimAlinanMiktar),
                g.Min(x => x.Kalem.SevkTarihi),
                g.Max(x => x.Kalem.SevkTarihi)))
            .ToList();
    }
}

/// <summary>Dönem raporunda araç ya da şoför özeti.</summary>
public sealed record GridSeferDonemOzeti(
    string Ad, int SeferSayisi, int KalemSayisi, decimal ToplamMiktar, decimal TeslimAlinanMiktar, DateTime IlkSefer, DateTime SonSefer);
