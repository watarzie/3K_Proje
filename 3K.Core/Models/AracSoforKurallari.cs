using System.Globalization;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>Araç ve şoför tanımlarının ortak kuralları: açıklama sınırı, metin okuma ve eşzamanlı değişiklik mesajı.</summary>
public static class NakliyeTanimKurali
{
    public const int AciklamaEnFazla = 500;
    public const int AramaEnFazla = 100;

    public static readonly string AciklamaMesaji = $"Açıklama en fazla {AciklamaEnFazla} karakter olabilir.";
    public static readonly string AramaMesaji = $"Arama en fazla {AramaEnFazla} karakter olabilir.";
    public const string KayitDegistiMesaji = "Kayıt başka bir kullanıcı tarafından değiştirildi; sayfayı yenileyip tekrar deneyin.";
    public const string SurumEksikMesaji = "Kaydın sürüm bilgisi eksik; sayfayı yenileyin.";
    public const string AktifZorunluMesaji = "Aktif / pasif bilgisi zorunludur.";

    /// <summary>Baştaki ve sondaki boşluk atılır; boş metin "yok" sayılır.</summary>
    public static string? MetinNormalize(string? deger)
    {
        var metin = deger?.Trim();
        return string.IsNullOrEmpty(metin) ? null : metin;
    }

    /// <summary>İsteğe bağlı metin: boş olabilir; doluysa kırpılmış hâli sınırı aşmaz.</summary>
    public static bool IstegeBagliMetinGecerli(string? deger, int enFazla) => (MetinNormalize(deger)?.Length ?? 0) <= enFazla;
}

/// <summary>
/// Şirket aracı tanımının kuralları. Plaka <see cref="PlakaNormalize"/> ile normalize edilir ("34 abc 123" ve
/// "34-ABC-123" aynı araçtır; Türkçe ı, İ ve i de I sayılır); aynı normalize plakayla ikinci araç açılmaz. Sevkiyatın
/// kullandığı <see cref="AracPlakaKurali"/> değişmez: araç kartı onun üstüne daha sıkı kural koyar.
/// </summary>
public static class AracKurali
{
    public const int MarkaModelEnFazla = 100;

    /// <summary>Azami yükün üst sınırı (kg); yazım hatasını (fazladan sıfır) yakalar.</summary>
    public const decimal AzamiYukEnFazlaKg = 1_000_000m;

    /// <summary>Azami yükün en çok ondalık basamağı (Araclar.AzamiYukKg numeric(18,4)).</summary>
    public const int AzamiYukOndalikBasamak = 4;

    public static readonly string PlakaMesaji =
        $"Araç plakası zorunludur; yalnız harf (A–Z) ve rakam içerebilir (boşluk ve tire serbest) ve en fazla {AracPlakaKurali.EnFazlaUzunluk} karakter olabilir.";
    public const string AracTipiMesaji = "Araç tipi geçersiz.";
    public static readonly string MarkaModelMesaji = $"Marka / model en fazla {MarkaModelEnFazla} karakter olabilir.";

    /// <summary>Sınırlar sabitlerden yazılır (Türkçe binlik ayracıyla); sabit değişince mesaj eskimez.</summary>
    public static readonly string AzamiYukMesaji =
        $"Azami yük boş bırakılabilir; girilirse 0'dan büyük, en fazla {AzamiYukEnFazlaKg.ToString("N0", CultureInfo.GetCultureInfo("tr-TR"))} kg ve en çok {AzamiYukOndalikBasamak} ondalık basamaklı olmalıdır.";

    public const string PlakaZatenVarMesaji = "Bu plakayla kayıtlı bir araç var.";
    public const string BulunamadiMesaji = "Araç bulunamadı.";

    /// <summary>
    /// Araç kartının saklanan ve karşılaştırılan plakası. Türkçe klavyeyle yazılan ı, İ ve i önce I yapılır (kültürden
    /// bağımsız büyük harfe çevirme ı ve İ harflerini olduğu gibi bırakır): "34 abı 123", "34 ABİ 123" ve "34 abi 123"
    /// aynı araçtır. Sonra <see cref="AracPlakaKurali.Normalize"/> boşluk ve tireyi atar, büyük harfe çevirir.
    /// </summary>
    public static string? PlakaNormalize(string? plaka) =>
        AracPlakaKurali.Normalize(plaka?.Replace('ı', 'I').Replace('İ', 'I').Replace('i', 'I'));

    /// <summary>
    /// Plaka normalize edilebilmeli, girilen metin sınırı aşmamalı (normalize sessizce kesmesin) ve normalize hâli yalnız
    /// ASCII A–Z ve 0–9 karakterlerinden oluşmalıdır: noktalama, başka alfabenin benzer harfi (Kiril А) ya da Arap-Hint
    /// rakamı aynı aracın ikinci kez açılmasına yol açmaz.
    /// </summary>
    public static bool PlakaGecerli(string? plaka) =>
        PlakaNormalize(plaka) is { } normal &&
        plaka!.Trim().Length <= AracPlakaKurali.EnFazlaUzunluk &&
        normal.All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9'));

    public static bool AracTipiGecerli(AracTipi tip) => Enum.IsDefined(tip);

    public static bool MarkaModelGecerli(string? deger) => NakliyeTanimKurali.IstegeBagliMetinGecerli(deger, MarkaModelEnFazla);

    /// <summary>Boş ya da (0, <see cref="AzamiYukEnFazlaKg"/>] aralığında ve kolonun ölçeğini aşmayan değer (veritabanı sessizce yuvarlamasın).</summary>
    public static bool AzamiYukGecerli(decimal? kg) =>
        !kg.HasValue || (kg > 0 && kg <= AzamiYukEnFazlaKg && decimal.Round(kg.Value, AzamiYukOndalikBasamak) == kg.Value);
}

/// <summary>
/// Şoför tanımının kuralları. TC kimlik numarası <see cref="TcKimlikNoKurali"/> ile doğrulanır; yalnız şifreli saklanır
/// ve yalnız pasif şoförde silinebilir.
/// </summary>
public static class SoforKurali
{
    public const int AdSoyadEnAz = 3;
    public const int AdSoyadEnFazla = 150;

    public static readonly string AdSoyadMesaji = $"Ad soyad zorunludur; {AdSoyadEnAz}–{AdSoyadEnFazla} karakter olmalıdır.";
    public const string KimlikZatenVarMesaji = "Bu TC kimlik numarasıyla kayıtlı bir şoför var.";
    public const string KimlikSilAktifMesaji = "Kimlik bilgisi yalnız pasif şoförde silinebilir; önce şoförü pasife alın.";
    public const string BulunamadiMesaji = "Şoför bulunamadı.";
    public const string AktifEtmekIcinKimlikMesaji = "Şoförü aktif etmek için TC kimlik numarası girilmelidir.";

    /// <summary>
    /// Kimliği silinmiş (kimliksiz) şoför TC kimlik numarası girilmeden aktif edilemez. Kimliği kayıtlı şoförde boş numara
    /// "değişmesin" demektir (GN-08); pasif kalan kimliksiz şoför de boş numarayla güncellenebilir.
    /// </summary>
    public static bool AktifEtmeKimligiGecerli(bool aktif, bool kimlikKayitli, string? yeniTcKimlikNo) =>
        !aktif || kimlikKayitli || TcKimlikNoKurali.Normalize(yeniTcKimlikNo) != null;

    /// <summary>Ad soyad kırpılmış hâliyle ölçülür.</summary>
    public static bool AdSoyadGecerli(string? deger) =>
        NakliyeTanimKurali.MetinNormalize(deger) is { Length: >= AdSoyadEnAz and <= AdSoyadEnFazla };
}
