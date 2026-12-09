namespace _3K.Core.Models;

/// <summary>
/// TC kimlik numarası kuralı: 11 ASCII rakam, ilk hane 0 değil, 10. ve 11. haneler denetim hanesidir. Kişisel veridir;
/// numaranın kendisi hiçbir mesaja, loga ya da yanıta yazılmaz. Ekranda yalnız <see cref="Maske"/> gösterilir.
/// </summary>
public static class TcKimlikNoKurali
{
    public const int Uzunluk = 11;

    /// <summary>Maskede görünen hane sayısı (son iki hane).</summary>
    public const int GorunenHane = 2;

    public const string GecersizMesaji = "TC kimlik numarası geçersiz: 11 haneli olmalı ve denetim haneleri tutmalıdır.";
    public const string ZorunluMesaji = "TC kimlik numarası zorunludur.";

    /// <summary>Baştaki ve sondaki boşluk atılır; boş değer "yok" sayılır. Aradaki boşluk atılmaz (numara geçersiz olur).</summary>
    public static string? Normalize(string? deger) => NakliyeTanimKurali.MetinNormalize(deger);

    /// <summary>
    /// 10. hane = ((1, 3, 5, 7 ve 9. hanelerin toplamı) × 7 − (2, 4, 6 ve 8. hanelerin toplamı)) mod 10;
    /// 11. hane = ilk 10 hanenin toplamı mod 10.
    /// </summary>
    public static bool Gecerli(string? deger)
    {
        var metin = Normalize(deger);
        if (metin is not { Length: Uzunluk } || metin[0] == '0')
            return false;

        Span<int> haneler = stackalloc int[Uzunluk];
        for (var i = 0; i < Uzunluk; i++)
        {
            // char.IsDigit Arap-Hint rakamlarını da kabul eder; yalnız ASCII 0-9 geçerlidir.
            if (metin[i] is < '0' or > '9')
                return false;
            haneler[i] = metin[i] - '0';
        }

        var tekler = haneler[0] + haneler[2] + haneler[4] + haneler[6] + haneler[8];
        var ciftler = haneler[1] + haneler[3] + haneler[5] + haneler[7];
        // Fark negatif olabilir (ör. 7 − 36); C# kalanı negatif verdiği için pozitife çekilir.
        var onuncu = ((tekler * 7 - ciftler) % 10 + 10) % 10;
        if (haneler[9] != onuncu)
            return false;

        var ilkOn = tekler + ciftler + haneler[9];
        return haneler[10] == ilkOn % 10;
    }

    /// <summary>Geçerli numaranın son iki hanesi; numara geçersizse <c>null</c>.</summary>
    public static string? SonIki(string? deger) =>
        Gecerli(deger) ? Normalize(deger)![^GorunenHane..] : null;

    /// <summary>
    /// Maskeli gösterim: dokuz yıldız ve son iki hane ("*********46"). Son iki hane yoksa ya da iki ASCII rakam değilse
    /// <c>null</c> (kimlik kayıtlı değil).
    /// </summary>
    public static string? Maske(string? sonIki) =>
        sonIki is { Length: GorunenHane } && sonIki.All(c => c is >= '0' and <= '9')
            ? new string('*', Uzunluk - GorunenHane) + sonIki
            : null;
}
