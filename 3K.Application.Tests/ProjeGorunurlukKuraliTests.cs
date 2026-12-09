using System.Linq.Expressions;
using _3K.Core.Entities;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Proje görünürlüğü kuralı (Madde 2, Y-18): bellekteki karar (<see cref="ProjeGorunurlukKurali.Gorur"/>) ile proje,
/// sandık ve çeki satırı sorgu ifadeleri her kapsam ve müdür (kullanıcı) durumu için aynı sonucu verir. Müdürsüz proje
/// yalnız bütün projeleri gören kapsama görünür; sınırlı kapsam yalnız müdürü kendisi olan projeleri görür.
/// </summary>
public sealed class ProjeGorunurlukKuraliTests
{
    private static readonly ProjeGorunurlukKapsami[] Kapsamlar =
    [
        ProjeGorunurlukKapsami.Tumu,
        ProjeGorunurlukKapsami.Hicbiri,
        ProjeGorunurlukKapsami.Mudur(3),
        ProjeGorunurlukKapsami.Mudur(5)
    ];

    private static readonly int?[] Mudurler = [null, 1, 3, 5];

    [Fact]
    public void Gorur_TumProjelerHerProjeyi_MudurKapsamiYalnizKendiProjelerini()
    {
        Assert.True(ProjeGorunurlukKurali.Gorur(ProjeGorunurlukKapsami.Tumu, null));
        Assert.True(ProjeGorunurlukKurali.Gorur(ProjeGorunurlukKapsami.Tumu, 8));
        Assert.False(ProjeGorunurlukKurali.Gorur(ProjeGorunurlukKapsami.Hicbiri, 8));
        Assert.False(ProjeGorunurlukKurali.Gorur(ProjeGorunurlukKapsami.Hicbiri, null));
        Assert.False(ProjeGorunurlukKurali.Gorur(ProjeGorunurlukKapsami.Mudur(3), null));
        Assert.False(ProjeGorunurlukKurali.Gorur(ProjeGorunurlukKapsami.Mudur(3), 5));
        Assert.True(ProjeGorunurlukKurali.Gorur(ProjeGorunurlukKapsami.Mudur(5), 5));
    }

    [Fact]
    public void Kapsamlar_KullaniciyaBagli()
    {
        Assert.Equal((false, (int?)7), (ProjeGorunurlukKapsami.Mudur(7).TumProjeler, ProjeGorunurlukKapsami.Mudur(7).MudurKullaniciId));
        Assert.Equal((false, (int?)null), (ProjeGorunurlukKapsami.Hicbiri.TumProjeler, ProjeGorunurlukKapsami.Hicbiri.MudurKullaniciId));
        Assert.True(ProjeGorunurlukKapsami.Tumu.TumProjeler);
    }

    [Fact]
    public void Ifadeler_GorurIleEsdeger()
    {
        foreach (var kapsam in Kapsamlar)
        {
            var proje = ProjeGorunurlukKurali.ProjeIfadesi(kapsam).Compile();
            var sandik = ProjeGorunurlukKurali.SandikIfadesi(kapsam).Compile();
            var satir = ProjeGorunurlukKurali.CekiSatiriIfadesi(kapsam).Compile();
            foreach (var mudur in Mudurler)
            {
                var beklenen = ProjeGorunurlukKurali.Gorur(kapsam, mudur);
                var p = new Proje { ProjeNo = "PA-DENEME", ProjeMuduruKullaniciId = mudur };
                Assert.Equal(beklenen, proje(p));
                Assert.Equal(beklenen, sandik(new Sandik { Proje = p }));
                Assert.Equal(beklenen, satir(new CekiSatiri { Ceki = new Ceki { Proje = p } }));
            }
        }
    }

    [Fact]
    public void ListeSuzgeci_TumProjelerdeSorguAynenDoner()
    {
        // Faz 6: bütün projeleri gören kullanıcıda ek koşul yok (davranış birebir; sorgu nesnesi aynı).
        var projeler = new[] { new Proje { ProjeNo = "PA-1" } }.AsQueryable();
        var onaylar = new[] { new OnayBekleyenIslem() }.AsQueryable();
        Assert.Same(projeler, projeler.Gorunenler(ProjeGorunurlukKapsami.Tumu));
        Assert.Same(onaylar, onaylar.ProjesiGorunenler(ProjeGorunurlukKapsami.Tumu, o => o.Proje, projesizGorunur: true));
        Expression<Func<GridSevkKaydi, bool>> kosul = k => k.Miktar > 0;
        Assert.Same(kosul, ProjeGorunurlukKurali.VeProjesiGorunur(kosul, ProjeGorunurlukKapsami.Tumu, k => k.Proje));
    }

    [Fact]
    public void KayitIfadesi_GezinimUzerindenGorurIleEsdeger_ProjesizKayitSecenegeBagli()
    {
        foreach (var kapsam in Kapsamlar)
        {
            var kayit = ProjeGorunurlukKurali.KayitIfadesi<OnayBekleyenIslem>(kapsam, o => o.Proje).Compile();
            var projesizDahil = ProjeGorunurlukKurali.KayitIfadesi<OnayBekleyenIslem>(kapsam, o => o.Proje, projesizGorunur: true).Compile();
            foreach (var mudur in Mudurler)
            {
                var o = new OnayBekleyenIslem { Proje = new Proje { ProjeNo = "PA-DENEME", ProjeMuduruKullaniciId = mudur } };
                Assert.Equal(ProjeGorunurlukKurali.Gorur(kapsam, mudur), kayit(o));
                Assert.Equal(ProjeGorunurlukKurali.Gorur(kapsam, mudur), projesizDahil(o));
            }
            // Projesiz kayıt: yalnız seçenek açıksa (ya da kapsam bütün projelerse) görünür.
            Assert.True(projesizDahil(new OnayBekleyenIslem()));
            if (kapsam.TumProjeler)
                Assert.True(kayit(new OnayBekleyenIslem()));
        }
    }

    [Fact]
    public void OnayIfadesi_KapsamDisiModulOnayiHerZamanGorunur_DigerleriKayitIfadesiyleAyni()
    {
        // Finans PO iş onayı kapsam dışı modüldür (kapı da onu denetlemez); öteki onaylar projesiz görünür kayıt kuralıdır.
        Assert.True(ProjeGorunurlukKurali.OnayKapsamDisi(_3K.Core.Constants.OnayIslemKodlari.FinansPoIsOnayi));
        Assert.False(ProjeGorunurlukKurali.OnayKapsamDisi("SANDIK_KILIDI_AC"));
        Assert.False(ProjeGorunurlukKurali.OnayKapsamDisi(null));
        foreach (var kapsam in Kapsamlar)
        {
            var onay = ProjeGorunurlukKurali.OnayIfadesi(kapsam).Compile();
            var kayit = ProjeGorunurlukKurali.KayitIfadesi<OnayBekleyenIslem>(kapsam, o => o.Proje, projesizGorunur: true).Compile();
            foreach (var mudur in Mudurler)
            {
                var proje = new Proje { ProjeNo = "PA-DENEME", ProjeMuduruKullaniciId = mudur };
                var finans = new OnayBekleyenIslem { IslemKodu = _3K.Core.Constants.OnayIslemKodlari.FinansPoIsOnayi, Proje = proje };
                var diger = new OnayBekleyenIslem { IslemKodu = "SANDIK_KILIDI_AC", Proje = proje };
                Assert.True(onay(finans));
                Assert.Equal(kayit(diger), onay(diger));
            }
            Assert.True(onay(new OnayBekleyenIslem { IslemKodu = "SANDIK_KILIDI_AC" }));
        }
    }

    [Fact]
    public void VeProjesiGorunurVeDegil_IkiKosuluBirlikteVeTersiniVerir()
    {
        Expression<Func<GridSevkKaydi, bool>> tipKosulu = k => k.ProjeTipiId == 1;
        var kapsam = ProjeGorunurlukKapsami.Mudur(3);
        var gorunur = ProjeGorunurlukKurali.VeProjesiGorunur(tipKosulu, kapsam, k => k.Proje);
        var gorunurDerli = gorunur.Compile();
        var gizliDerli = ProjeGorunurlukKurali.Degil(gorunur).Compile();
        foreach (var tip in new[] { 1, 2 })
        foreach (var mudur in Mudurler)
        {
            var k = new GridSevkKaydi { ProjeTipiId = tip, Proje = new Proje { ProjeNo = "PA-DENEME", ProjeMuduruKullaniciId = mudur } };
            var beklenen = tip == 1 && ProjeGorunurlukKurali.Gorur(kapsam, mudur);
            Assert.Equal(beklenen, gorunurDerli(k));
            Assert.Equal(!beklenen, gizliDerli(k));
        }
    }
}
