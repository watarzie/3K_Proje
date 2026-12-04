using System.Linq.Expressions;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Common;

/// <summary>
/// 3K Sahası listelerinin sorgu yapı taşları. <see cref="UcKMevcutIfadesi"/>, <see cref="CekiSatiri.KumulatifToplam"/>
/// (K-001), <see cref="SandikDisiIfadesi"/> ise <see cref="UcKSahaKurali.SandikDisiMiktar"/> kuralının SQL karşılığıdır
/// (süzgeç, sıralama ve projeksiyonda veritabanında hesaplanır); eşdeğerlik
/// <c>UcKSahaTests.SqlIfadeleri_RastgeleSatirlardaSafKuralaEsittir</c> ile sabitlenir. <c>KarsilananMiktar</c> kullanılmaz:
/// stok/proje/tedarikçi karşılamasını ikinci kez sayar.
/// </summary>
public static class UcKSorgulari
{
    // Statik ifadeler bildirim sırasıyla kurulur ve birbirine bağlıdır (mevcut → konan → sandık dışı → pozitif); sırayı değiştirme.
    /// <summary>3K'daki miktar: GelenMiktar + StokKarsilanan + ProjeKarsilanan + TedarikciKarsilanan − ProjeGonderilen.</summary>
    public static readonly Expression<Func<CekiSatiri, decimal>> UcKMevcutIfadesi = cs =>
        cs.GelenMiktar + cs.StokKarsilanan + cs.ProjeKarsilanan + cs.TedarikciKarsilanan - cs.ProjeGonderilen;

    /// <summary>
    /// Sandığa konan miktar: sevk edilmemiş (ya da sevkiyat düzeltmesi açık) sandıklardaki içeriklerin konulan adedi
    /// toplamı. Sandık bağı çeki satırı kimliğiyledir; çeki satırına bağlı olmayan elle içerik buraya girmez.
    /// </summary>
    public static readonly Expression<Func<CekiSatiri, decimal>> SandigaKonanIfadesi = cs =>
        cs.SandikIcerikleri
            .Where(si => si.Sandik.DurumId != (int)SandikDurum.Sevkedildi || si.Sandik.SevkiyatDuzeltmeAcikMi)
            .Sum(si => si.KonulanAdet);

    /// <summary>Sandık dışında kalan miktar: 3K'daki − sandığa konan, en az 0 (<see cref="UcKSahaKurali.SandikDisiMiktar"/>).</summary>
    public static readonly Expression<Func<CekiSatiri, decimal>> SandikDisiIfadesi = SandikDisiIfadesiniKur();

    /// <summary>3K'daki miktarı pozitif satırlar (3K Sahası kapsamı; sevk kilidi ayrıca uygulanır).</summary>
    public static readonly Expression<Func<CekiSatiri, bool>> MevcutPozitifIfadesi = PozitifKur(UcKMevcutIfadesi);

    /// <summary>Sandık dışında miktarı kalan satırlar ("sandik-disi" kapsamı).</summary>
    public static readonly Expression<Func<CekiSatiri, bool>> SandikDisiPozitifIfadesi = PozitifKur(SandikDisiIfadesi);

    /// <summary>
    /// Projeksiyona 3K'daki, sandığa konan ve sandık dışındaki miktarları ekler: seçici satırı ve üç ifadenin değerini
    /// (bu sırayla) alır.
    /// </summary>
    public static Expression<Func<CekiSatiri, T>> MiktarlarIle<T>(Expression<Func<CekiSatiri, decimal, decimal, decimal, T>> secici)
    {
        var satir = secici.Parameters[0];
        var govde = new ParametreDegistirici(secici.Parameters[1], Uygula(UcKMevcutIfadesi, satir)).Visit(secici.Body);
        govde = new ParametreDegistirici(secici.Parameters[2], Uygula(SandigaKonanIfadesi, satir)).Visit(govde);
        govde = new ParametreDegistirici(secici.Parameters[3], Uygula(SandikDisiIfadesi, satir)).Visit(govde);
        return Expression.Lambda<Func<CekiSatiri, T>>(govde, satir);
    }

    private static Expression Uygula(Expression<Func<CekiSatiri, decimal>> ifade, ParameterExpression satir) =>
        new ParametreDegistirici(ifade.Parameters[0], satir).Visit(ifade.Body);

    private static Expression<Func<CekiSatiri, decimal>> SandikDisiIfadesiniKur()
    {
        var satir = Expression.Parameter(typeof(CekiSatiri), "cs");
        var fark = Expression.Subtract(Uygula(UcKMevcutIfadesi, satir), Uygula(SandigaKonanIfadesi, satir));
        var sifir = Expression.Constant(0m);
        return Expression.Lambda<Func<CekiSatiri, decimal>>(
            Expression.Condition(Expression.GreaterThan(fark, sifir), fark, sifir), satir);
    }

    private static Expression<Func<CekiSatiri, bool>> PozitifKur(Expression<Func<CekiSatiri, decimal>> ifade) =>
        Expression.Lambda<Func<CekiSatiri, bool>>(Expression.GreaterThan(ifade.Body, Expression.Constant(0m)), ifade.Parameters[0]);

    private sealed class ParametreDegistirici(ParameterExpression eski, Expression yeni) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == eski ? yeni : base.VisitParameter(node);
    }
}
