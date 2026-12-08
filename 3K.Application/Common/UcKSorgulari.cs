using System.Linq.Expressions;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Common;

/// <summary>
/// 3K Sahası listelerinin sorgu yapı taşları. <see cref="UcKMevcutIfadesi"/>, <see cref="CekiSatiri.KumulatifToplam"/>
/// (K-001); <see cref="SahadakiIfadesi"/>, <see cref="SandikDisiIfadesi"/> ve <see cref="SahadaGorunurIfadesi"/> ise
/// <see cref="UcKSahaKurali"/>'nın SQL karşılığıdır (süzgeç, sıralama ve projeksiyonda veritabanında hesaplanır); eşdeğerlik
/// <c>UcKSahaTests.SqlIfadeleri_RastgeleSatirlardaSafKuralaEsittir</c> ile sabitlenir. <c>KarsilananMiktar</c> kullanılmaz:
/// stok/proje/tedarikçi karşılamasını ikinci kez sayar. Yalnız 3K Sahası ekranı kullanır; Kapandı sandık dışlaması 3K ana
/// ürün listesine, iş listesine ve Grid ekranlarına uygulanmaz.
/// </summary>
public static class UcKSorgulari
{
    // Statik ifadeler bildirim sırasıyla kurulur ve birbirine bağlıdır (mevcut → kapalı → sahadaki → konan → sandık dışı →
    // görünür → pozitif); sırayı değiştirme.
    /// <summary>3K'daki miktar: GelenMiktar + StokKarsilanan + ProjeKarsilanan + TedarikciKarsilanan − ProjeGonderilen.</summary>
    public static readonly Expression<Func<CekiSatiri, decimal>> UcKMevcutIfadesi = cs =>
        cs.GelenMiktar + cs.StokKarsilanan + cs.ProjeKarsilanan + cs.TedarikciKarsilanan - cs.ProjeGonderilen;

    /// <summary>
    /// Kapandı sandıklara konan miktar (U-257): içeriklerin konulan adedi toplamı. Sandık bağı çeki satırı kimliğiyledir.
    /// </summary>
    public static readonly Expression<Func<CekiSatiri, decimal>> KapaliSandiktakiIfadesi = cs =>
        cs.SandikIcerikleri
            .Where(si => si.Sandik.DurumId == (int)SandikDurum.Kapandi)
            .Sum(si => si.KonulanAdet);

    /// <summary>3K Sahası'ndaki miktar: 3K'daki − Kapandı sandıklara konan, en az 0 (<see cref="UcKSahaKurali.SahadakiMiktar"/>).</summary>
    public static readonly Expression<Func<CekiSatiri, decimal>> SahadakiIfadesi = FarkIfadesiniKur(UcKMevcutIfadesi, KapaliSandiktakiIfadesi);

    /// <summary>
    /// Sandığa konan miktar: açık (Boş, Hazırlanıyor) sandıklarla sevkiyat düzeltmesi açık sevkli sandıklardaki içeriklerin
    /// konulan adedi toplamı. Kapandı sandığa konan 3K Sahası'ndan düşüldüğü için buraya girmez (U-257); sevk edilmiş
    /// (düzeltmesi kapalı) sandık bugünkü gibi girmez. Çeki satırına bağlı olmayan elle içerik buraya girmez.
    /// </summary>
    public static readonly Expression<Func<CekiSatiri, decimal>> SandigaKonanIfadesi = cs =>
        cs.SandikIcerikleri
            .Where(si => si.Sandik.DurumId != (int)SandikDurum.Kapandi &&
                         (si.Sandik.DurumId != (int)SandikDurum.Sevkedildi || si.Sandik.SevkiyatDuzeltmeAcikMi))
            .Sum(si => si.KonulanAdet);

    /// <summary>Sandık dışında kalan miktar: 3K Sahası'ndaki − sandığa konan, en az 0 (<see cref="UcKSahaKurali.SandikDisiMiktar"/>).</summary>
    public static readonly Expression<Func<CekiSatiri, decimal>> SandikDisiIfadesi = FarkIfadesiniKur(SahadakiIfadesi, SandigaKonanIfadesi);

    /// <summary>
    /// 3K Sahası kapsamı (sevk kilidi ayrıca uygulanır; <see cref="UcKSahaKurali.Gorunur"/>): Sahadaki miktarı pozitif ve
    /// tahsissizse sandık numarası (<c>FiiliSandikNo</c>, boşsa <c>CekideGecenSandikNo</c>) projenin Kapandı bir sandığına
    /// eşleşmeyen satır.
    /// </summary>
    public static readonly Expression<Func<CekiSatiri, bool>> SahadaGorunurIfadesi = GorunurKur();

    /// <summary>Sandık dışında miktarı kalan satırlar ("sandik-disi" kapsamı).</summary>
    public static readonly Expression<Func<CekiSatiri, bool>> SandikDisiPozitifIfadesi = PozitifKur(SandikDisiIfadesi);

    /// <summary>
    /// Projeksiyona 3K Sahası'ndaki, sandığa konan, sandık dışındaki ve Kapandı sandıklardaki miktarları ekler: seçici satırı
    /// ve dört ifadenin değerini (bu sırayla) alır.
    /// </summary>
    public static Expression<Func<CekiSatiri, T>> MiktarlarIle<T>(Expression<Func<CekiSatiri, decimal, decimal, decimal, decimal, T>> secici)
    {
        var satir = secici.Parameters[0];
        var govde = new ParametreDegistirici(secici.Parameters[1], Uygula(SahadakiIfadesi, satir)).Visit(secici.Body);
        govde = new ParametreDegistirici(secici.Parameters[2], Uygula(SandigaKonanIfadesi, satir)).Visit(govde);
        govde = new ParametreDegistirici(secici.Parameters[3], Uygula(SandikDisiIfadesi, satir)).Visit(govde);
        govde = new ParametreDegistirici(secici.Parameters[4], Uygula(KapaliSandiktakiIfadesi, satir)).Visit(govde);
        return Expression.Lambda<Func<CekiSatiri, T>>(govde, satir);
    }

    private static Expression Uygula<TSonuc>(Expression<Func<CekiSatiri, TSonuc>> ifade, ParameterExpression satir) =>
        new ParametreDegistirici(ifade.Parameters[0], satir).Visit(ifade.Body);

    /// <summary><c>max(sol − sağ, 0)</c>.</summary>
    private static Expression<Func<CekiSatiri, decimal>> FarkIfadesiniKur(
        Expression<Func<CekiSatiri, decimal>> sol, Expression<Func<CekiSatiri, decimal>> sag)
    {
        var satir = Expression.Parameter(typeof(CekiSatiri), "cs");
        var fark = Expression.Subtract(Uygula(sol, satir), Uygula(sag, satir));
        var sifir = Expression.Constant(0m);
        return Expression.Lambda<Func<CekiSatiri, decimal>>(
            Expression.Condition(Expression.GreaterThan(fark, sifir), fark, sifir), satir);
    }

    private static Expression<Func<CekiSatiri, bool>> GorunurKur()
    {
        // Tahsissiz satırın sandığı numarasıyla bulunur (Grid sevk kilidindeki eşlemeyle aynı: GridSorgulari.SevkKilidiDisinda).
        Expression<Func<CekiSatiri, bool>> tahsissizKapali = cs =>
            !cs.SandikIcerikleri.Any() &&
            cs.Ceki.Proje.Sandiklar.Any(s =>
                s.DurumId == (int)SandikDurum.Kapandi &&
                s.SandikNo == (string.IsNullOrWhiteSpace(cs.FiiliSandikNo) ? cs.CekideGecenSandikNo : cs.FiiliSandikNo));
        var satir = Expression.Parameter(typeof(CekiSatiri), "cs");
        return Expression.Lambda<Func<CekiSatiri, bool>>(
            Expression.AndAlso(
                Expression.GreaterThan(Uygula(SahadakiIfadesi, satir), Expression.Constant(0m)),
                Expression.Not(Uygula(tahsissizKapali, satir))),
            satir);
    }

    private static Expression<Func<CekiSatiri, bool>> PozitifKur(Expression<Func<CekiSatiri, decimal>> ifade) =>
        Expression.Lambda<Func<CekiSatiri, bool>>(Expression.GreaterThan(ifade.Body, Expression.Constant(0m)), ifade.Parameters[0]);

    private sealed class ParametreDegistirici(ParameterExpression eski, Expression yeni) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == eski ? yeni : base.VisitParameter(node);
    }
}
