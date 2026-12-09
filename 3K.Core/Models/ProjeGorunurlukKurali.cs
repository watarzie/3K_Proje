using System.Linq.Expressions;
using _3K.Core.Constants;
using _3K.Core.Entities;

namespace _3K.Core.Models;

/// <summary>
/// Kullanıcının görebildiği projelerin kapsamı (Madde 2, Y-18): ya bütün projeler (<c>proje-tum-projeler</c> R) ya da
/// müdürü kullanıcının kendisi olan projeler (<c>Projeler.ProjeMuduruKullaniciId</c>). Müdürsüz proje yalnız bütün projeleri
/// gören kapsama görünür.
/// </summary>
public sealed class ProjeGorunurlukKapsami
{
    private ProjeGorunurlukKapsami(bool tumProjeler, int? mudurKullaniciId)
    {
        TumProjeler = tumProjeler;
        MudurKullaniciId = mudurKullaniciId;
    }

    /// <summary>Kullanıcı bütün projeleri görür; proje müdürüne bakılmaz.</summary>
    public bool TumProjeler { get; }

    /// <summary>
    /// Kapsamı sınırlı kullanıcının kendisi: yalnız müdürü bu kullanıcı olan projeler görünür (yalnız
    /// <see cref="TumProjeler"/> false iken anlamlıdır). Boşsa hiçbir proje görünmez (oturumsuz çağrı).
    /// </summary>
    public int? MudurKullaniciId { get; }

    /// <summary>
    /// Bütün projeleri gören kapsam. Oturumsuz arka plan işinin açık sistem kapsamı da budur: iş bunu kendisi verir,
    /// görünürlük servisi oturumsuz çağrıda boş kapsam döndürür.
    /// </summary>
    public static ProjeGorunurlukKapsami Tumu { get; } = new(true, null);

    /// <summary>Hiçbir projeyi görmeyen kapsam (kimliği belirsiz çağrı; kapalı başarısız).</summary>
    public static ProjeGorunurlukKapsami Hicbiri { get; } = new(false, null);

    /// <summary>Yalnız müdürü <paramref name="kullaniciId"/> olan projeleri gören kapsam.</summary>
    public static ProjeGorunurlukKapsami Mudur(int kullaniciId) => new(false, kullaniciId);
}

/// <summary>
/// Proje görünürlüğü kuralının tek kaynağı (Madde 2, Y-18). <see cref="Gorur"/> bellekteki karar, ifadeler aynı kararın
/// sorguya çevrilebilen karşılığıdır (EF bağımlılığı yoktur); eşdeğerlikleri testle sabitlenir. Kimlikle gelen tekil
/// uçların görünürlük kapısı (Faz 5, Y-21) <see cref="Gorur"/>'u, projeler arası liste süzgeci (Faz 6) ifadeleri kullanır.
/// </summary>
public static class ProjeGorunurlukKurali
{
    /// <summary>
    /// Görünürlük reddinin tek mesajı (403). Proje yetkisi reddiyle aynı metindir: var olmayan ve görünmeyen kayıt aynı
    /// yanıtı alır, kullanıcı başkasının projesinin varlığını yanıttan çıkaramaz (Y-21).
    /// </summary>
    public const string RetMesaji = "Kayıt bulunamadı veya bu işlem için yetkiniz bulunmuyor.";

    /// <summary>
    /// Kapsamı sınırlı kullanıcının çeki yüklemesi kapsam dışı bir projeye iniyorsa ya da çekideki müdür adı kendisine
    /// eşleşmiyorsa (403). Tek metindir: "proje var ama görünmüyor" ile "çekideki müdür başkası" ayrılmaz, böylece ret proje
    /// numarasının varlığını sızdırmaz.
    /// </summary>
    public const string CekiKapsamDisiMesaji =
        "Bu çeki yetki kapsamınız dışındaki bir projeye ya da proje müdürüne ait; çekiyi bütün projeleri gören bir kullanıcı yüklemelidir.";

    /// <summary>
    /// Yedek çeki yüklemesi bütün projeleri gören kullanıcıya açıktır (403): yedek proje müdürsüzdür (S-28), kapsamı
    /// sınırlı kullanıcı ne var olan yedek projeyi ne de yükleyeceği projeyi görebilir.
    /// </summary>
    public const string YedekCekiKapsamMesaji =
        "Yedek çeki yüklemesi bütün projeleri görme izni gerektirir; yedek projeler proje müdürüne bağlanmaz.";

    /// <summary>
    /// Proje görünürlüğüne bağlı olmayan onay işlemi mi? Kapsam dışı modüllerin (Finans; kullanıcı kararı 05.12.2026)
    /// onay kayıtları projeye bağlı olsa da görünürlük kapısına ve onay kuyruğu süzgecine girmez: Finans PO iş onayı
    /// Finans sekme izniyle yönetilir, proje müdürü kapsamı onaylayıcıyı sınırlamaz.
    /// </summary>
    public static bool OnayKapsamDisi(string? islemKodu) =>
        string.Equals(islemKodu, OnayIslemKodlari.FinansPoIsOnayi, StringComparison.Ordinal);

    /// <summary>Müdürü <paramref name="projeMuduruKullaniciId"/> olan proje bu kapsamda görünür mü?</summary>
    public static bool Gorur(ProjeGorunurlukKapsami kapsam, int? projeMuduruKullaniciId)
    {
        ArgumentNullException.ThrowIfNull(kapsam);
        return kapsam.TumProjeler ||
               (projeMuduruKullaniciId.HasValue && kapsam.MudurKullaniciId == projeMuduruKullaniciId.Value);
    }

    /// <summary>Projeler için sorgu ifadesi.</summary>
    public static Expression<Func<Proje, bool>> ProjeIfadesi(ProjeGorunurlukKapsami kapsam)
    {
        ArgumentNullException.ThrowIfNull(kapsam);
        if (kapsam.TumProjeler)
            return p => true;

        // Kimlik sorguya null olmayan parametre olarak gider (IX_Projeler_ProjeMuduruKullaniciId kullanılır; nullable
        // parametrenin "ikisi de NULL" telafisi oluşmaz). Kimliksiz kapsam hiçbir satır döndürmez.
        if (kapsam.MudurKullaniciId is not int kullaniciId)
            return p => false;
        return p => p.ProjeMuduruKullaniciId == kullaniciId;
    }

    /// <summary>Sandıklar için sorgu ifadesi (sandığın projesinin müdürü).</summary>
    public static Expression<Func<Sandik, bool>> SandikIfadesi(ProjeGorunurlukKapsami kapsam)
    {
        ArgumentNullException.ThrowIfNull(kapsam);
        if (kapsam.TumProjeler)
            return s => true;

        if (kapsam.MudurKullaniciId is not int kullaniciId)
            return s => false;
        return s => s.Proje.ProjeMuduruKullaniciId == kullaniciId;
    }

    /// <summary>Çeki satırları için sorgu ifadesi (satırın çekisinin projesinin müdürü).</summary>
    public static Expression<Func<CekiSatiri, bool>> CekiSatiriIfadesi(ProjeGorunurlukKapsami kapsam)
    {
        ArgumentNullException.ThrowIfNull(kapsam);
        if (kapsam.TumProjeler)
            return cs => true;

        if (kapsam.MudurKullaniciId is not int kullaniciId)
            return cs => false;
        return cs => cs.Ceki.Proje.ProjeMuduruKullaniciId == kullaniciId;
    }

    // ── Liste süzgeci (Faz 6, Y-21) ──────────────────────────────────────────────────────────────────────────────────
    // Projeler arası listelerin tek süzgeci. Bütün projeleri gören kapsamda sorgu AYNEN döner (ek koşul, ek sorgu yok;
    // davranış birebir korunur). Sınırlı kapsamda koşul sayfalamadan ve Count'tan önce, veritabanında uygulanır.

    /// <summary>Projeleri kapsamla süzer (<see cref="ProjeIfadesi"/>).</summary>
    public static IQueryable<Proje> Gorunenler(this IQueryable<Proje> sorgu, ProjeGorunurlukKapsami kapsam) =>
        kapsam.TumProjeler ? sorgu : sorgu.Where(ProjeIfadesi(kapsam));

    /// <summary>Sandıkları projelerinin görünürlüğüyle süzer (<see cref="SandikIfadesi"/>).</summary>
    public static IQueryable<Sandik> Gorunenler(this IQueryable<Sandik> sorgu, ProjeGorunurlukKapsami kapsam) =>
        kapsam.TumProjeler ? sorgu : sorgu.Where(SandikIfadesi(kapsam));

    /// <summary>Çeki satırlarını projelerinin görünürlüğüyle süzer (<see cref="CekiSatiriIfadesi"/>).</summary>
    public static IQueryable<CekiSatiri> Gorunenler(this IQueryable<CekiSatiri> sorgu, ProjeGorunurlukKapsami kapsam) =>
        kapsam.TumProjeler ? sorgu : sorgu.Where(CekiSatiriIfadesi(kapsam));

    /// <summary>
    /// Projeye gezinimi olan herhangi bir kaydı projesinin görünürlüğüyle süzer; koşul <see cref="ProjeIfadesi"/>'nin
    /// gezinime uygulanmış hâlidir (ayrı ifade yazılmaz). <paramref name="projesizGorunur"/> true ise projesi olmayan kayıt
    /// (gezinim null) da görünür: proje görünürlüğü konusu olmayan kayıtlar (ör. projesiz onay kaydı) gizlenmez.
    /// </summary>
    public static IQueryable<T> ProjesiGorunenler<T>(
        this IQueryable<T> sorgu,
        ProjeGorunurlukKapsami kapsam,
        Expression<Func<T, Proje?>> proje,
        bool projesizGorunur = false)
    {
        ArgumentNullException.ThrowIfNull(kapsam);
        return kapsam.TumProjeler ? sorgu : sorgu.Where(KayitIfadesi(kapsam, proje, projesizGorunur));
    }

    /// <summary>
    /// <see cref="ProjesiGorunenler{T}"/>'in koşulu: kaydın projesi kapsamda mı. Bellek içi karar <see cref="Gorur"/> ile
    /// eşdeğerdir (testle sabitlenir).
    /// </summary>
    public static Expression<Func<T, bool>> KayitIfadesi<T>(
        ProjeGorunurlukKapsami kapsam,
        Expression<Func<T, Proje?>> proje,
        bool projesizGorunur = false)
    {
        ArgumentNullException.ThrowIfNull(kapsam);
        ArgumentNullException.ThrowIfNull(proje);
        if (kapsam.TumProjeler)
            return _ => true;

        var projeKosulu = ProjeIfadesi(kapsam);
        var gezinim = proje.Body;
        // ProjeIfadesi'nin parametresi kaydın proje gezinimiyle değiştirilir: tek kural, her kayıt türüne aynı koşul.
        var govde = new ParametreDegistirici(projeKosulu.Parameters[0], gezinim).Visit(projeKosulu.Body)!;
        if (projesizGorunur)
            govde = Expression.OrElse(Expression.Equal(gezinim, Expression.Constant(null, typeof(Proje))), govde);
        return Expression.Lambda<Func<T, bool>>(govde, proje.Parameters[0]);
    }

    /// <summary>
    /// <paramref name="kosul"/> VE kaydın projesi kapsamda (<see cref="KayitIfadesi{T}"/>). Bütün projeleri gören kapsamda
    /// koşul aynen döner. Başka bir görünürlük koşuluyla (ör. proje tipi) tek ifade gerektiğinde kullanılır.
    /// </summary>
    public static Expression<Func<T, bool>> VeProjesiGorunur<T>(
        Expression<Func<T, bool>> kosul,
        ProjeGorunurlukKapsami kapsam,
        Expression<Func<T, Proje?>> proje)
    {
        ArgumentNullException.ThrowIfNull(kosul);
        if (kapsam.TumProjeler)
            return kosul;

        var kayit = KayitIfadesi(kapsam, proje);
        var govde = new ParametreDegistirici(kosul.Parameters[0], kayit.Parameters[0]).Visit(kosul.Body)!;
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(govde, kayit.Body), kayit.Parameters[0]);
    }

    /// <summary>
    /// Onay kuyruğu süzgeci: projesiz kayıt, kapsam dışı modülün onayı (<see cref="OnayKapsamDisi"/>) ve projesi kapsamda
    /// olan kayıt görünür. Bütün projeleri gören kapsamda sorgu aynen döner.
    /// </summary>
    public static IQueryable<OnayBekleyenIslem> GorunenOnaylar(
        this IQueryable<OnayBekleyenIslem> sorgu, ProjeGorunurlukKapsami kapsam)
    {
        ArgumentNullException.ThrowIfNull(kapsam);
        return kapsam.TumProjeler ? sorgu : sorgu.Where(OnayIfadesi(kapsam));
    }

    /// <summary><see cref="GorunenOnaylar"/>'ın koşulu.</summary>
    public static Expression<Func<OnayBekleyenIslem, bool>> OnayIfadesi(ProjeGorunurlukKapsami kapsam)
    {
        ArgumentNullException.ThrowIfNull(kapsam);
        if (kapsam.TumProjeler)
            return _ => true;

        var kayit = KayitIfadesi<OnayBekleyenIslem>(kapsam, islem => islem.Proje, projesizGorunur: true);
        Expression<Func<OnayBekleyenIslem, bool>> kapsamDisi = islem => islem.IslemKodu == OnayIslemKodlari.FinansPoIsOnayi;
        var govde = new ParametreDegistirici(kapsamDisi.Parameters[0], kayit.Parameters[0]).Visit(kapsamDisi.Body)!;
        return Expression.Lambda<Func<OnayBekleyenIslem, bool>>(Expression.OrElse(govde, kayit.Body), kayit.Parameters[0]);
    }

    /// <summary>
    /// Onay geçmişi süzgeci: <paramref name="kendi"/> (kullanıcının kendi talebi ya da verdiği karar) her zaman görünür;
    /// <paramref name="bekleyen"/> (onay yetkisiyle görülen bekleyen kayıt) yalnız onay kuyruğuyla aynı koşulda
    /// (<see cref="OnayIfadesi"/>) görünür. Bütün projeleri gören kapsamda koşul eklenmez.
    /// </summary>
    public static Expression<Func<OnayBekleyenIslem, bool>> OnayGecmisiIfadesi(
        ProjeGorunurlukKapsami kapsam,
        Expression<Func<OnayBekleyenIslem, bool>>? kendi,
        Expression<Func<OnayBekleyenIslem, bool>> bekleyen)
    {
        ArgumentNullException.ThrowIfNull(kapsam);
        ArgumentNullException.ThrowIfNull(bekleyen);
        var parametre = bekleyen.Parameters[0];
        Expression govde = bekleyen.Body;
        if (!kapsam.TumProjeler)
        {
            var gorunur = OnayIfadesi(kapsam);
            govde = Expression.AndAlso(govde,
                new ParametreDegistirici(gorunur.Parameters[0], parametre).Visit(gorunur.Body)!);
        }
        if (kendi != null)
            govde = Expression.OrElse(new ParametreDegistirici(kendi.Parameters[0], parametre).Visit(kendi.Body)!, govde);
        return Expression.Lambda<Func<OnayBekleyenIslem, bool>>(govde, parametre);
    }

    /// <summary>İfadenin değili (aynı parametre); "görünmeyen kayıt sayısı" gibi sorgular için.</summary>
    public static Expression<Func<T, bool>> Degil<T>(Expression<Func<T, bool>> kosul)
    {
        ArgumentNullException.ThrowIfNull(kosul);
        return Expression.Lambda<Func<T, bool>>(Expression.Not(kosul.Body), kosul.Parameters);
    }

    private sealed class ParametreDegistirici(ParameterExpression eski, Expression yeni) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == eski ? yeni : node;
    }
}
