using System.Globalization;
using System.Text.RegularExpressions;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>
/// 3K karşılama hareketinin açıklamasındaki "Karşılanan" eki (3K Sahası; bu sürüm canlıya alındıktan sonraki kayıtlar): tekil ve toplu
/// 3K karşılama hareketinin açıklamasının en sonuna o işlemle satırın 3K'daki miktarına eklenen adet
/// <c> | Karşılanan: {miktar}</c> biçiminde yazılır. Tam Geldi'de sandığa alınan sevk miktarı, Eksik Geldi / Projeden /
/// Stoktan'da girilen adet, Tedarikçiden'de stoğa giden fazla hariç karşılanan adet, Fazla Geldi'de normal teslim
/// (0 ise ek yazılmaz). Gelmedi ve Geri Gönderildi karşılama değildir, ek yazmaz. 3K Sahası'nın karşılama kayıtları ekleri
/// ayrıştırır; ek yoksa (eski kayıt) miktar bilinmez (null). Miktar noktalı yazılır; virgüllü yazım da okunur.
/// </summary>
public static partial class UcKKarsilamaAciklamaKurali
{
    private const string Etiket = "Karşılanan:";

    /// <summary>Hareket açıklamasının sonuna eklenen karşılanan adet eki.</summary>
    public static string KarsilananEki(decimal karsilananAdet) =>
        $" | {Etiket} {karsilananAdet.ToString("0.####", CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Karşılama tipinin eki: Gelmedi ve Geri Gönderildi'de (karşılama değildir) ve normal teslimi olmayan Fazla Geldi'de
    /// (yalnız stoğa giden fazla) boş; diğer tiplerde işlemdeki artış.
    /// </summary>
    public static string KarsilamaEki(int karsilamaTipiId, decimal karsilananAdet) => karsilamaTipiId switch
    {
        (int)UcKDurum.Gelmedi or (int)UcKDurum.GeriGonderildi => string.Empty,
        (int)UcKDurum.FazlaGeldi when karsilananAdet <= 0 => string.Empty,
        _ => KarsilananEki(karsilananAdet)
    };

    /// <summary>
    /// Açıklamanın sonundaki karşılanan adet ekini okur; ek yoksa veya sayı değilse null. Ek her zaman sona yazıldığı için
    /// yalnız sondaki eşleşme sayılır: kullanıcının notunda geçen "| Karşılanan: 999" gibi bir metin miktar sanılmaz.
    /// </summary>
    public static decimal? KarsilananMiktariniAyristir(string? aciklama)
    {
        if (string.IsNullOrWhiteSpace(aciklama)) return null;
        var eslesme = EkDeseni().Match(aciklama);
        if (!eslesme.Success) return null;
        var metin = eslesme.Groups["miktar"].Value.Replace(',', '.');
        return decimal.TryParse(metin, NumberStyles.Number, CultureInfo.InvariantCulture, out var miktar) ? miktar : null;
    }

    [GeneratedRegex(@"\|\s*Karşılanan:\s*(?<miktar>\d+(?:[.,]\d+)?)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex EkDeseni();
}
