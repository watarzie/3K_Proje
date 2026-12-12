using System.Linq.Expressions;
using _3K.Core.Constants;
using _3K.Core.Entities;

namespace _3K.Core.Models;

/// <summary>
/// Dashboard'da onay kaydı süzgecinin tek kaynağı: Finans ve Ambalaj verisi dashboard'da hiçbir biçimde görünmez (kart,
/// sayı, liste, onay kaydı). Bu modüllere ait onay işlem kodları ve referans tipleri burada listelenir; kayıt ikisinden
/// birine uyarsa dashboard'dan çıkarılır. Bugün Ambalaj'ın onaya bağlanan işlemi yoktur; eklenirse buraya yazılır
/// (<c>DashboardOnayKuraliTests</c> adında "FINANS"/"AMBALAJ" geçen yeni sabiti listede ister).
/// </summary>
public static class DashboardOnayKurali
{
    private static readonly List<string> haricIslemKodlari = [OnayIslemKodlari.FinansPoIsOnayi];
    private static readonly List<string> haricReferansTipleri = [OnayReferansTipleri.FinansPoOnayTalebi];

    /// <summary>Dashboard'da gösterilmeyen onay işlem kodları (Finans/Ambalaj).</summary>
    public static IReadOnlyList<string> HaricIslemKodlari => haricIslemKodlari;

    /// <summary>Dashboard'da gösterilmeyen onay referans tipleri (Finans/Ambalaj).</summary>
    public static IReadOnlyList<string> HaricReferansTipleri => haricReferansTipleri;

    /// <summary>Onay kaydı dashboard'da görünebilir mi (bellekteki karar; <see cref="GorunurIfadesi"/> ile eşdeğer).</summary>
    public static bool Gorunur(string? islemKodu, string? referansTipi) =>
        !(islemKodu != null && haricIslemKodlari.Contains(islemKodu)) &&
        !(referansTipi != null && haricReferansTipleri.Contains(referansTipi));

    /// <summary>Aynı kararın sorguya çevrilebilen karşılığı.</summary>
    public static Expression<Func<OnayBekleyenIslem, bool>> GorunurIfadesi { get; } = islem =>
        !haricIslemKodlari.Contains(islem.IslemKodu) &&
        (islem.ReferansTipi == null || !haricReferansTipleri.Contains(islem.ReferansTipi));
}
