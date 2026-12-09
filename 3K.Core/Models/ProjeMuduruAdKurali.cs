using System.Globalization;
using System.Text;

namespace _3K.Core.Models;

/// <summary>
/// Proje müdürü adının görünen biçimi ve eşleme anahtarı. Çekideki hücre farklı yazılabilir (": Ad", çift boşluk, satır
/// sonu, tam genişlikli harf, görünmez karakter, Türkçe karakterli ya da karaktersiz, nokta/tire/eğik çizgi/parantez);
/// aynı kişinin bütün yazımları aynı anahtara iner. Anahtar, adın sistem kullanıcısıyla eşleşmesinde kullanılır
/// (<see cref="ProjeMuduruEslesmeKurali"/>: hatırlanan yazılış ve kullanıcının <c>AdSoyad</c>'ı aynı anahtara indirilir).
/// <para>
/// Anahtar, çeki okuyucusunun etiket karşılaştırmasıyla (<c>CekiExcelOkuyucu.NormalizeExcelText</c>: tr-TR büyük harf,
/// aksan atılır) aynı temeldedir ve ondan daha sıkıdır: NFKC, görünmez (Cf) karakter temizliği ve harf/rakam dışı her
/// işaretin boşluğa çevrilmesi yalnız addadır. İki fonksiyonun çıktısı birbiriyle karşılaştırılmaz (okuyucu etiketi, bu
/// sınıf değeri işler); bu yüzden çelişmezler ve okuyucunun davranışı değişmez.
/// </para>
/// </summary>
public static class ProjeMuduruAdKurali
{
    /// <summary>Görünen adın ve anahtarın en fazla uzunluğu (veritabanı kolonuyla aynı).</summary>
    public const int EnFazlaUzunluk = 150;

    private static readonly CultureInfo Turkce = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Hücre metnini görünen ada çevirir: önce NFKC (tam genişlikli "Ａ" → "A"), sonra görünmez biçim karakterleri (Cf:
    /// sıfır genişlikli boşluk/birleştirici, BOM, yumuşak tire, yön işaretleri) atılır; her türlü boşluk (NBSP, sekme,
    /// satır sonu) tek boşluğa iner, baştaki ':' işaretleri (aralarındaki boşluklarla) atılır, kırpılır. Harf içermeyen,
    /// <see cref="EnFazlaUzunluk"/>'tan uzun ya da birden çok alfabeyle yazılmış metin ad sayılmaz (boş döner): uzun hücre ad
    /// değil not olabilir; Latin ve Kiril/Yunan harfleri karışık ad, aynı görünen iki adın farklı kişiye eşlenmesine
    /// (görünürlükte karışıklığa) yol açar. Kesip ya da düzeltip yanlış kişiye atamak yerine proje müdürsüz kalır.
    /// </summary>
    public static string? GorunenAd(string? ham)
    {
        if (string.IsNullOrWhiteSpace(ham))
            return null;

        var metin = BosluklariTekle(BicimKarakterleriniAt(ham.Normalize(NormalizationForm.FormKC)));
        while (metin.StartsWith(':'))
            metin = metin[1..].TrimStart();

        if (metin.Length == 0 || metin.Length > EnFazlaUzunluk || !metin.EnumerateRunes().Any(Rune.IsLetter) || KarisikAlfabe(metin))
            return null;

        return metin;
    }

    /// <summary>
    /// Eşleme anahtarı: görünen ad tr-TR büyük harfe çevrilir, aksanlar (birleşen işaretler) atılır, harf ve rakam dışındaki
    /// her işaret (boşluk, nokta, tire, kesme, eğik çizgi, parantez…) boşluk olur, boşluklar teklenir: "Ad/Soyad" ile
    /// "Ad Soyad", "Deneme(Proje)" ile "Deneme (Proje)" aynı anahtardır. Geçerli ad değilse boş döner.
    /// </summary>
    public static string? Anahtar(string? ham)
    {
        var ad = GorunenAd(ham);
        if (ad is null)
            return null;

        var ayristirilmis = ad.ToUpper(Turkce).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(ayristirilmis.Length);
        foreach (var karakter in ayristirilmis)
        {
            var kategori = CharUnicodeInfo.GetUnicodeCategory(karakter);
            if (kategori is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
                continue;
            // Değiştirici harf (ör. U+02BC kesme) harf kategorisindedir ama addaki görevi ayırıcıdır.
            builder.Append(char.IsLetterOrDigit(karakter) && kategori != UnicodeCategory.ModifierLetter ? karakter : ' ');
        }

        var anahtar = BosluklariTekle(builder.ToString().Normalize(NormalizationForm.FormC));
        return anahtar.Length == 0 || anahtar.Length > EnFazlaUzunluk ? null : anahtar;
    }

    /// <summary>
    /// İki yazım aynı kişiyi mi gösteriyor (eşleme anahtarına göre)? İkisi de geçerli ad değilse aynı sayılır (ikisi de
    /// "müdür yok"); yalnız biri geçerliyse farklıdır.
    /// </summary>
    public static bool AyniKisi(string? birinci, string? ikinci) =>
        string.Equals(Anahtar(birinci), Anahtar(ikinci), StringComparison.Ordinal);

    /// <summary>Görünmez biçim karakterleri (Unicode Cf) ad değildir; kopyala-yapıştırla gelir ve anahtarı bölerdi.</summary>
    private static string BicimKarakterleriniAt(string metin)
    {
        if (!metin.Any(k => CharUnicodeInfo.GetUnicodeCategory(k) == UnicodeCategory.Format))
            return metin;
        var builder = new StringBuilder(metin.Length);
        foreach (var karakter in metin)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(karakter) != UnicodeCategory.Format)
                builder.Append(karakter);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Addaki harfler birden çok alfabeden mi (ör. Latin "A" ile Kiril "А" aynı adda)? Rakamlar, işaretler, birleşen
    /// işaretler ve değiştirici harfler (ör. U+02BC kesme) alfabesizdir. Latin, Yunan, Kiril, Ermeni, İbrani, Arap, Gürcü,
    /// Hangıl ve Çin-Japon (Han, Hiragana, Katakana birlikte) ayrı alfabe sayılır; bunların dışındaki harfler tek bir
    /// "diğer" grubudur (iki farklı "diğer" alfabenin karışımı yakalanmaz — çekide görülmeyen sınır durumu).
    /// </summary>
    private static bool KarisikAlfabe(string metin)
    {
        Alfabe? ilk = null;
        foreach (var rune in metin.EnumerateRunes())
        {
            if (!Rune.IsLetter(rune) || Rune.GetUnicodeCategory(rune) == UnicodeCategory.ModifierLetter)
                continue;
            var alfabe = AlfabeBul(rune.Value);
            if (ilk is null)
                ilk = alfabe;
            else if (ilk != alfabe)
                return true;
        }

        return false;
    }

    private enum Alfabe { Latin, Yunan, Kiril, Ermeni, Ibrani, Arap, Gurcu, Hangil, CinJapon, Diger }

    private static Alfabe AlfabeBul(int k) => k switch
    {
        <= 0x024F or (>= 0x0250 and <= 0x02AF) or (>= 0x1D00 and <= 0x1DBF) or (>= 0x1E00 and <= 0x1EFF)
            or (>= 0x2C60 and <= 0x2C7F) or (>= 0xA720 and <= 0xA7FF) or (>= 0xAB30 and <= 0xAB6F)
            or (>= 0xFF21 and <= 0xFF5A) => Alfabe.Latin,
        (>= 0x0370 and <= 0x03FF) or (>= 0x1F00 and <= 0x1FFF) => Alfabe.Yunan,
        (>= 0x0400 and <= 0x052F) or (>= 0x1C80 and <= 0x1C8F) or (>= 0x2DE0 and <= 0x2DFF)
            or (>= 0xA640 and <= 0xA69F) => Alfabe.Kiril,
        >= 0x0530 and <= 0x058F => Alfabe.Ermeni,
        (>= 0x0590 and <= 0x05FF) or (>= 0xFB1D and <= 0xFB4F) => Alfabe.Ibrani,
        (>= 0x0600 and <= 0x06FF) or (>= 0x0750 and <= 0x077F) or (>= 0x08A0 and <= 0x08FF)
            or (>= 0xFB50 and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF) => Alfabe.Arap,
        (>= 0x10A0 and <= 0x10FF) or (>= 0x1C90 and <= 0x1CBF) or (>= 0x2D00 and <= 0x2D2F) => Alfabe.Gurcu,
        (>= 0x1100 and <= 0x11FF) or (>= 0x3130 and <= 0x318F) or (>= 0xAC00 and <= 0xD7AF) => Alfabe.Hangil,
        (>= 0x3040 and <= 0x30FF) or (>= 0x31F0 and <= 0x31FF) or (>= 0x3400 and <= 0x4DBF)
            or (>= 0x4E00 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF) or (>= 0xFF66 and <= 0xFF9F)
            or (>= 0x20000 and <= 0x3134F) => Alfabe.CinJapon,
        _ => Alfabe.Diger
    };

    private static string BosluklariTekle(string metin)
    {
        var builder = new StringBuilder(metin.Length);
        var oncekiBosluk = false;
        foreach (var karakter in metin)
        {
            if (char.IsWhiteSpace(karakter) || char.IsControl(karakter))
            {
                oncekiBosluk = builder.Length > 0;
                continue;
            }

            if (oncekiBosluk)
                builder.Append(' ');
            builder.Append(karakter);
            oncekiBosluk = false;
        }

        return builder.ToString();
    }
}
