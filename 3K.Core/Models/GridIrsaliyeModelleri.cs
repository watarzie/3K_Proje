using _3K.Core.Common;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>Satırın yolda irsaliyesiz bir sevk kaydı (<see cref="GridIrsaliyeKurali.IrsaliyesizKayitIfadesi"/>): kimlik ve miktar (Grid Sahası).</summary>
public sealed record GridIrsaliyesizKayit(int KayitId, decimal Miktar);

/// <summary>İrsaliyeye yeni sevkle girecek kalem: çeki satırı ve bu irsaliyede gidecek (eklenen) miktar.</summary>
public sealed record GridIrsaliyeKalemi(int CekiSatiriId, decimal Miktar);

/// <summary>
/// İrsaliyeye bağlanacak irsaliyesiz sevk kaydı ve bu irsaliyede gidecek miktar. Miktar kaydın miktarına eşitse kayıt
/// bugünkü gibi olduğu gibi bağlanır; azsa gönderilmeyen kısmın sevki geri alınır ve Grid'de bekler: kaydın miktarı seçilen
/// miktara, satırın aktif sevk partisi gönderilmeyen miktar kadar iner (GN-43). Miktarsız eski seçim (<c>kayitIdler</c>)
/// kaydın tamamıdır.
/// </summary>
public sealed record GridIrsaliyeKayitSecimi(int KayitId, decimal Miktar);

/// <summary>
/// İrsaliye isteğinde satır ya da kayıt bazında engel (hata gövdesinin <c>issues</c> listesi): hangi çeki satırı ya da
/// hangi irsaliyesiz sevk kaydı neden giremiyor. İkisinden biri doludur.
/// </summary>
public sealed class GridIrsaliyeEngeli
{
    public int? CekiSatiriId { get; init; }
    public int? KayitId { get; init; }
    public string Mesaj { get; init; } = string.Empty;
}

/// <summary>
/// "Mevcut irsaliyeye ekle" penceresinin seçeneği: çıkışı ek süresi içindeki yola çıkmış sefer. Eklenirse irsaliye
/// numarası değişmez, revizyon bir artar.
/// </summary>
public sealed class GridSeferEklenebilir
{
    public int Id { get; init; }
    public string SeferNo { get; init; } = string.Empty;
    public string IrsaliyeNo { get; init; } = string.Empty;
    public int IrsaliyeRevizyonNo { get; init; }

    /// <summary>Gösterim biçiminde plaka ("34 ABC 123").</summary>
    public string AracPlaka { get; init; } = string.Empty;

    public string SoforAdSoyad { get; init; } = string.Empty;
    public DateTime CikisTarihi { get; init; }

    /// <summary>Eşzamanlılık sürümü (xmin); ek isteğinde aynen geri gönderilir.</summary>
    public uint Version { get; init; }
}

/// <summary>İrsaliye Excel'ine girecek bir etkin sevk kaydı (sıralama ve birleştirme bilgileriyle).</summary>
public sealed record GridIrsaliyeExcelKaydi(
    int KayitId, int? CekiSatiriId, string ProjeNo, string SandikNo, int? SiraNo, string UrunAciklama, int BirimId, decimal Miktar);

/// <summary>İrsaliye Excel'inin ("İrsaliye Kalem Ekleme" şablonu, KALEMLER sayfası) bir satırı.</summary>
public sealed record GridIrsaliyeExcelSatiri(int SiraNo, string Mal, decimal Miktar, string BirimKodu, bool BirimBilinen);

/// <summary>
/// İrsaliye Excel'inin kuralları (Grid Nakliye Faz 5): kullanıcının "İrsaliye Kalem Ekleme" şablonu birebir korunur, yalnız
/// KALEMLER sayfasının veri satırları yazılır. MAL = "{ProjeNo} {ürün adı}" (ürün adı çeki açıklamasının Türkçe satırı),
/// MİKTAR = aynı çeki satırının kapsamdaki etkin kayıt miktarlarının toplamı, BİRİM KODU birimden tek eşlemeyle, BİRİM FİYAT
/// 0. Barkod yazılmaz. Sıra: proje no, sandık no (doğal sıra), satır sıra no.
/// </summary>
public static class GridIrsaliyeExcelKurali
{
    /// <summary>Bilinmeyen birimde yazılan kod (adet); çağıran uyarı loglar, istek reddedilmez.</summary>
    public const string VarsayilanBirimKodu = "C62";

    public const decimal BirimFiyat = 0m;

    /// <summary>Şablonun sütun başlıkları (A1:E1); değişmez.</summary>
    public static readonly IReadOnlyList<string> Basliklar = ["SIRA NO", "MAL", "MİKTAR", "BİRİM KODU", "BİRİM FİYAT"];

    private static readonly IReadOnlyDictionary<Birim, string> Kodlar = new Dictionary<Birim, string>
    {
        [Birim.Adet] = "C62",
        [Birim.Set] = "SET",
        [Birim.Metre] = "MTR",
        [Birim.Kg] = "KGM",
        [Birim.Litre] = "LTR",
        [Birim.Takim] = "11",
        [Birim.Paket] = "PA",
        [Birim.Ton] = "26",
        [Birim.Metrekare] = "MTK",
        [Birim.Metrekup] = "MTQ"
    };

    /// <summary>Birimin irsaliye kodu; bilinmeyen birimde <see cref="VarsayilanBirimKodu"/> ve <c>Bilinen = false</c>.</summary>
    public static (string Kod, bool Bilinen) BirimKodu(int birimId) =>
        Kodlar.TryGetValue((Birim)birimId, out var kod) ? (kod, true) : (VarsayilanBirimKodu, false);

    /// <summary>MAL hücresi: "{ProjeNo} {çeki açıklamasının Türkçe satırı}" (ör. "PA519-12 DEPO").</summary>
    public static string Mal(string projeNo, string? urunAciklama)
    {
        var urun = BarkodEtiketKurali.AciklamaAyir(urunAciklama).Tanim;
        var proje = (projeNo ?? string.Empty).Trim();
        return string.IsNullOrEmpty(urun) ? proje : $"{proje} {urun}";
    }

    /// <summary>
    /// Kayıtlardan Excel satırları: aynı çeki satırının kayıtları tek satırda toplanır (satırı silinmiş kayıt ayrı satırdır);
    /// sıra proje no, doğal sandık no, satır sıra no, kayıt kimliği; sıra no 1'den.
    /// </summary>
    public static IReadOnlyList<GridIrsaliyeExcelSatiri> Satirlar(IEnumerable<GridIrsaliyeExcelKaydi> kayitlar)
    {
        ArgumentNullException.ThrowIfNull(kayitlar);
        return kayitlar
            .GroupBy(k => k.CekiSatiriId ?? -k.KayitId)
            .Select(g => (Ilk: g.OrderBy(k => k.KayitId).First(), Miktar: g.Sum(k => k.Miktar)))
            .OrderBy(x => x.Ilk.ProjeNo, StringComparer.Ordinal)
            .ThenBy(x => x.Ilk.SandikNo, SandikNumarasiComparer.Instance)
            .ThenBy(x => x.Ilk.SiraNo ?? int.MaxValue)
            .ThenBy(x => x.Ilk.KayitId)
            .Select((x, i) =>
            {
                var (kod, bilinen) = BirimKodu(x.Ilk.BirimId);
                return new GridIrsaliyeExcelSatiri(i + 1, Mal(x.Ilk.ProjeNo, x.Ilk.UrunAciklama), x.Miktar, kod, bilinen);
            })
            .ToList();
    }

    /// <summary>
    /// Dosya adı: <c>Irsaliye_Kalemleri_{IrsaliyeNo}[_Rev{N}]_{yyyyMMdd_HHmmss}.xlsx</c>; revizyon yalnız "Rev. N ekleri"
    /// Excel'inde yazılır.
    /// </summary>
    public static string DosyaAdi(string irsaliyeNo, int? revizyon, DateTime an) =>
        $"Irsaliye_Kalemleri_{irsaliyeNo}{(revizyon is { } r ? $"_Rev{r}" : string.Empty)}_{an:yyyyMMdd_HHmmss}.xlsx";
}
