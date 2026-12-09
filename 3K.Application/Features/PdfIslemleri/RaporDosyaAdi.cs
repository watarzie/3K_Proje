using _3K.Application.Common;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.PdfIslemleri;

/// <summary>Rapor indirmelerinde kullanıcıya önerilen dosya adlarını ve rapor projesini tek yerde çözer.</summary>
internal static class RaporDosyaAdi
{
    public static readonly Result<DosyaIcerigi> ProjeBulunamadi =
        Result<DosyaIcerigi>.Failure("Proje bulunamadı.", 404);

    public static string Tarih() => TurkeyTime.Now.ToString("yyyyMMdd");

    public static string TarihSaat() => TurkeyTime.Now.ToString("yyyyMMdd_HHmmss");

    /// <summary>Talep formu Excel adının uzantı dahil üst sınırı; çok projeli seçimde ad bu sınırda kısaltılır.</summary>
    public const int TalepFormuAdiUstSiniri = 100;

    private const int TalepFormuProjeNoUstSiniri = 30;

    /// <summary>
    /// Talep formu Excel adı: <c>Talep_Formu_&lt;proje no'lar&gt;_&lt;zaman&gt;.xlsx</c>. Proje numaraları seçim sırasıyla
    /// <c>_</c> ile eklenir; ad <see cref="TalepFormuAdiUstSiniri"/> karakteri aşacaksa sığan ilk projeler yazılır ve
    /// kalanların sayısı <c>_ve_N_proje_daha</c> ekiyle belirtilir. Proje numarasındaki harf, rakam, <c>-</c> ve
    /// <c>.</c> dışındaki karakterler <c>-</c> olur; tek numara en çok 30 karakterdir, bu yüzden ilk proje hep sığar.
    /// Tam liste Excel'in "Projeler" satırında ve "Proje No" sütunundadır.
    /// </summary>
    public static string TalepFormuExcelAdi(IReadOnlyList<string> projeNolari, string zaman)
    {
        const string onEk = "Talep_Formu_";
        var sonEk = $"_{zaman}.xlsx";
        var nolar = projeNolari.Select(TalepFormuProjeNosu).Where(no => no.Length > 0).ToList();
        if (nolar.Count == 0)
            return $"Talep_Formu{sonEk}";

        var butce = TalepFormuAdiUstSiniri - onEk.Length - sonEk.Length;
        var govde = string.Join("_", nolar);
        if (govde.Length > butce)
        {
            for (var adet = nolar.Count - 1; adet >= 1; adet--)
            {
                govde = $"{string.Join("_", nolar.Take(adet))}_ve_{nolar.Count - adet}_proje_daha";
                if (govde.Length <= butce)
                    break;
            }
        }

        return $"{onEk}{govde}{sonEk}";
    }

    private static string TalepFormuProjeNosu(string? projeNo)
    {
        var temiz = new string((projeNo ?? string.Empty).Trim()
                .Select(karakter => char.IsLetterOrDigit(karakter) || karakter is '-' or '.'
                    ? karakter
                    : '-')
                .ToArray())
            .Trim('-', '.');
        return temiz.Length > TalepFormuProjeNoUstSiniri ? temiz[..TalepFormuProjeNoUstSiniri].TrimEnd('-', '.') : temiz;
    }

    public static async Task<Proje?> ProjeBulAsync(IUnitOfWork unitOfWork, int projeId, CancellationToken cancellationToken)
    {
        var proje = await unitOfWork.GetRepository<Proje>().GetByIdAsync(projeId);
        cancellationToken.ThrowIfCancellationRequested();
        return proje;
    }

    public static bool YedekMi(Proje proje) => proje.ProjeTipiId == (int)ProjeTipi.Yedek;

    /// <summary>Saha/Yedek sandık raporu adı projenin gerçek tipine göre seçilir.</summary>
    public static string SahaRaporAdi(Proje proje) => YedekMi(proje) ? "YedekRaporu" : "SahaRaporu";

    /// <summary>Saha projesinde eksik raporu sevk sonrası eksikleri gösterir.</summary>
    public static string EksikRaporAdi(int projeTipiId) =>
        projeTipiId == (int)ProjeTipi.Saha ? "SevkSonrasiEksikRaporu" : "EksikRaporu";
}
