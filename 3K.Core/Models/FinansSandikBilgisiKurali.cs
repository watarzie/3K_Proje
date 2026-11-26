namespace _3K.Core.Models;

/// <summary>
/// Tek seferlik (özel) işin isteğe bağlı sandık bilgisi: dış ölçü (boy × en × yükseklik, mm) ve sandıktaki gibi net ve
/// brüt ağırlık (kg). Bilgi amaçlıdır; tutar, m³ ve fiyatlandırma hesabına girmez (fiyat yine elle girilir). Ölçü raporda
/// "B × E × Y" olarak yazıldığı için ya üçü birlikte girilir ya hiçbiri; net ve brüt kg ölçüden ve birbirinden bağımsızdır
/// (sandıkta da brüt ≥ net denetimi yoktur). Girilen değer sıfırdan büyük olmalı ve kolonun ölçeğini aşmamalıdır (ölçü
/// numeric(18,4), ağırlık numeric(18,3)): aksi hâlde veritabanı sessizce yuvarlar ve ör. 0,0004 kg sıfır olarak saklanırdı.
/// </summary>
public static class FinansSandikBilgisiKurali
{
    /// <summary>Bir ölçünün üst sınırı (mm); yazım hatasını (ör. metre yerine fazladan sıfır) yakalar.</summary>
    public const decimal EnFazlaOlcuMm = 100_000m;

    /// <summary>Net ve brüt ağırlığın üst sınırı (kg).</summary>
    public const decimal EnFazlaKg = 1_000_000m;

    /// <summary>Ölçünün en çok ondalık basamağı (FinansIsKayitlari Boy/En/Yukseklik numeric(18,4)).</summary>
    public const int OlcuOndalikBasamak = 4;

    /// <summary>Ağırlığın en çok ondalık basamağı (FinansIsKayitlari NetKg/GrossKg numeric(18,3)).</summary>
    public const int KgOndalikBasamak = 3;

    public const string OlcuMesaji = "Sandık ölçüsü için boy, en ve yükseklik birlikte girilmeli ya da üçü de boş bırakılmalıdır; her biri 0'dan büyük, en fazla 100.000 mm ve en çok 4 ondalık basamaklı olabilir.";

    public const string AgirlikMesaji = "Net ve brüt kg boş bırakılabilir; girilirse 0'dan büyük, en fazla 1.000.000 kg ve en çok 3 ondalık basamaklı olmalıdır.";

    /// <summary>Üçü de boş ya da üçü de (0, <see cref="EnFazlaOlcuMm"/>] aralığında ve en çok <see cref="OlcuOndalikBasamak"/> basamaklı.</summary>
    public static bool GecerliOlcu(decimal? boy, decimal? en, decimal? yukseklik)
    {
        if (!boy.HasValue && !en.HasValue && !yukseklik.HasValue)
            return true;
        return Gecerli(boy, EnFazlaOlcuMm, OlcuOndalikBasamak) &&
               Gecerli(en, EnFazlaOlcuMm, OlcuOndalikBasamak) &&
               Gecerli(yukseklik, EnFazlaOlcuMm, OlcuOndalikBasamak);
    }

    /// <summary>Net ve brüt kg ayrı ayrı: boş ya da (0, <see cref="EnFazlaKg"/>] aralığında ve en çok <see cref="KgOndalikBasamak"/> basamaklı.</summary>
    public static bool GecerliAgirlik(decimal? netKg, decimal? grossKg) => GecerliKg(netKg) && GecerliKg(grossKg);

    private static bool GecerliKg(decimal? kg) => !kg.HasValue || Gecerli(kg, EnFazlaKg, KgOndalikBasamak);

    private static bool Gecerli(decimal? deger, decimal enFazla, int basamak) =>
        deger is > 0 && deger <= enFazla && decimal.Round(deger.Value, basamak) == deger.Value;
}
