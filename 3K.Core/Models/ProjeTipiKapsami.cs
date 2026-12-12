using System.Linq.Expressions;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>
/// Kullanıcının okuyabildiği proje tiplerinin kümesi (dashboard bölümleri bu kümeyle süzülür). Hangi tipin görüneceğine
/// Application katmanı menü izinleriyle karar verir; bu sınıf yalnız kümeyi taşır ve sorguya çevrilebilir süzgeci üretir.
/// Bütün tipleri gören kümede sorgu aynen döner (ek koşul yok; davranış birebir korunur).
/// </summary>
public sealed class ProjeTipiKapsami
{
    private static readonly int[] HepsiDizisi = [(int)ProjeTipi.Normal, (int)ProjeTipi.Saha, (int)ProjeTipi.Yedek];

    // List<int>.Contains sorguya parametre olarak gider (dizi + C# 14 span dönüşümü ifade ağacında kullanılmaz).
    private readonly List<int> tipler;

    private ProjeTipiKapsami(IEnumerable<int> tipler)
    {
        this.tipler = tipler.Where(t => HepsiDizisi.Contains(t)).Distinct().Order().ToList();
    }

    /// <summary>Bilinen bütün proje tipleri (Normal, Saha, Yedek).</summary>
    public static IReadOnlyList<int> TumTipler => HepsiDizisi;

    /// <summary>Bütün tipleri gören küme.</summary>
    public static ProjeTipiKapsami Tumu { get; } = new(HepsiDizisi);

    /// <summary>Yalnız verilen tipleri gören küme (bilinmeyen tip kimliği yok sayılır).</summary>
    public static ProjeTipiKapsami Yalniz(IEnumerable<int> tipler) => new(tipler);

    /// <summary>Görünen tipler, artan sırada.</summary>
    public IReadOnlyList<int> Tipler => tipler;

    /// <summary>Bütün tipler görünür mü?</summary>
    public bool Hepsi => tipler.Count == HepsiDizisi.Length;

    /// <summary>Hiçbir tip görünmüyor mu?</summary>
    public bool Bos => tipler.Count == 0;

    /// <summary>Verilen proje tipi bu kümede görünür mü?</summary>
    public bool Gorur(int projeTipiId) => tipler.Contains(projeTipiId);

    /// <summary>
    /// Kayıtları <paramref name="projeTipi"/> ile seçilen proje tipine göre süzer. Bütün tipleri gören kümede sorgu aynen
    /// döner; boş kümede hiçbir kayıt dönmez.
    /// </summary>
    public IQueryable<T> Suz<T>(IQueryable<T> sorgu, Expression<Func<T, int>> projeTipi)
    {
        ArgumentNullException.ThrowIfNull(sorgu);
        ArgumentNullException.ThrowIfNull(projeTipi);
        if (Hepsi)
            return sorgu;

        var gorunen = tipler;
        Expression<Func<int, bool>> icinde = tip => gorunen.Contains(tip);
        var govde = new ParametreDegistirici(icinde.Parameters[0], projeTipi.Body).Visit(icinde.Body)!;
        return sorgu.Where(Expression.Lambda<Func<T, bool>>(govde, projeTipi.Parameters[0]));
    }

    private sealed class ParametreDegistirici(ParameterExpression eski, Expression yeni) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == eski ? yeni : node;
    }
}
