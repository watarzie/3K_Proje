using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Behaviors;
using _3K.Application.Common;
using _3K.Application.Features.AuthIslemleri.Commands;
using _3K.Application.Features.DashboardIslemleri.Queries;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K.Application.Features.PdfIslemleri.Queries;
using _3K.Application.Features.ProjeIslemleri.Commands;
using _3K.Application.Features.ProjeIslemleri.Queries;
using _3K.Application.Features.ProjeMuduruIslemleri.Commands;
using _3K.Application.Features.ProjeMuduruIslemleri.Queries;
using _3K.Application.Features.RolIslemleri.Commands;
using _3K.Application.Features.RolIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.UcKIslemleri.Commands;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;

namespace _3K.Application.Tests;

public class ServerAuthorizationRegressionTests
{
    [Fact]
    public void ButunKorumaliOperasyonlar_SunucudaTanimlidir()
    {
        var secured = typeof(ISecuredRequest).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface && typeof(IBaseRequest).IsAssignableFrom(t))
            .OrderBy(t => t.FullName).ToArray();
        Assert.NotEmpty(secured);
        var missing = secured.Where(t =>
        {
            var request = Activator.CreateInstance(t)!;
            return !RequestMenuPermissionResolver.HasServerDefinition(request) &&
                !MenuAuthorizationExceptions.IsPublic(request) &&
                !MenuAuthorizationExceptions.IsOwnAuthenticatedData(request) &&
                !MenuAuthorizationExceptions.IsServerInternal(request);
        });
        Assert.Empty(missing.Select(t => t.FullName));
    }

    [Theory]
    [InlineData("grid-modulu", YetkiTipi.W, false)]
    [InlineData("stok", YetkiTipi.W, false)]
    [InlineData("rol-yonetimi", YetkiTipi.R, false)]
    [InlineData("rol-yonetimi", YetkiTipi.W, true)]
    [InlineData("kullanicilar", YetkiTipi.W, false)]
    public async Task RolCrud_SahteHeaderBaskaModulYazmaYetkisiniTasiyamaz(string grantedMenu, YetkiTipi permission, bool allowed)
    {
        var fixture = new Fixture(grantedMenu, permission, header: grantedMenu);
        Assert.Equal(allowed, (await fixture.Run(new RolSilCommand { Id = 4 })).IsSuccess);
        Assert.Equal(allowed, (await fixture.Run(new RolOlusturCommand())).IsSuccess);
        Assert.Equal(allowed, (await fixture.Run(new RolGuncelleCommand())).IsSuccess);
        Assert.All(fixture.Roles.Calls, x =>
        {
            Assert.Equal("rol-yonetimi", x.Menu);
            Assert.Equal(YetkiTipi.W, x.Yetki);
        });
    }

    [Fact]
    public async Task TanimlanmamisKorumaliIstek_HeaderYetkisiOlsaBileKapaliKalir()
    {
        var fixture = new Fixture("grid-modulu", YetkiTipi.W);
        var result = await fixture.Run(new UnknownCommand());
        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
        Assert.Equal(0, fixture.Executed);
        Assert.Empty(fixture.Roles.Calls);
    }

    [Fact]
    public async Task SecuredIsaretiUnutulanYeniOperasyon_KendiligindenPublicOlmaz()
    {
        var fixture = new Fixture("grid-modulu", YetkiTipi.W);
        Assert.Equal(403, (await fixture.Run(new UnmarkedCommand())).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Theory]
    [InlineData("uck-saha-gorunumu", YetkiTipi.R, true)]
    [InlineData("uck-saha-gorunumu", YetkiTipi.W, true)]
    [InlineData("3k-modulu", YetkiTipi.W, false)]
    [InlineData("grid-saha-gorunumu", YetkiTipi.R, false)]
    [InlineData("sandik-yonetimi", YetkiTipi.W, false)]
    public async Task UcKSahasi_YalnizKendiOkumaIzniyleAcilir_ModulVeGridSahasiIzniYetmez(string menu, YetkiTipi seviye, bool izinli)
    {
        // Proje bağlamı yoktur: başlık (X-Menu-Kod) ve proje tipi izni yerine geçmez.
        var fixture = new Fixture(menu, seviye, header: "uck-saha-gorunumu");
        fixture.Seed(ProjeTipi.Normal);
        var urunler = await fixture.Run(new GetUcKSahaUrunleriQuery { ProjeId = 10 });
        var karsilama = await fixture.Run(new GetUcKKarsilamaGecmisiQuery { ProjeId = 10 });

        Assert.Equal((izinli, izinli), (urunler.IsSuccess, karsilama.IsSuccess));
        if (!izinli)
            Assert.Equal((403, 403), (urunler.StatusCode, karsilama.StatusCode));
        Assert.Equal(izinli ? 2 : 0, fixture.Executed);
        Assert.All(fixture.Roles.Calls, x => Assert.Equal(("uck-saha-gorunumu", YetkiTipi.R), (x.Menu, x.Yetki)));
    }

    [Fact]
    public async Task NullTopluSecim_ValidatorOncesinde500Uretmez()
    {
        var fixture = new Fixture("3k-modulu", YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);
        Assert.Equal(403, (await fixture.Run(new UcKTopluTamGeldiCommand { ProjeId = 10, Secimler = null! })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new UcKTopluTamGeldiCommand { ProjeId = 10, Secimler = [null!] })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Theory]
    [InlineData(ProjeTipi.Normal, "grid-modulu")]
    [InlineData(ProjeTipi.Saha, "saha-grid-modulu")]
    [InlineData(ProjeTipi.Yedek, "yedek-grid-modulu")]
    public async Task GridGercekProjeTipininYetkisiyleCalisir(ProjeTipi type, string expectedMenu)
    {
        var fixture = new Fixture(expectedMenu, YetkiTipi.W, header: "rol-yonetimi");
        fixture.Seed(type);
        var result = await fixture.Run(new GridDurumGuncelleCommand { ProjeId = 10, CekiSatiriId = 30 });
        Assert.True(result.IsSuccess);
        Assert.Equal([(expectedMenu, YetkiTipi.W)], fixture.Roles.Calls);
    }

    /// <summary>
    /// Grid sefer irsaliyesi şoförün tam TC kimlik numarasını içerir: sefer ekranı R'si (hatta W'si) tek başına yetmez,
    /// irsaliye izni tek başına da yetmez; ikisi birlikte gerekir. Reddedilen istekte handler çalışmaz (403).
    /// </summary>
    [Theory]
    [InlineData("grid-seferleri", YetkiTipi.W, null, false)]
    [InlineData("grid-sefer-irsaliye", YetkiTipi.R, null, false)]
    [InlineData("grid-seferleri", YetkiTipi.R, "grid-sefer-irsaliye", true)]
    public async Task GridSeferIrsaliyesi_SeferEkraniVeIrsaliyeIzniBirlikteGerekir(string menu, YetkiTipi tip, string? ekMenu, bool izinli)
    {
        var fixture = new Fixture(menu, tip, ekMenu: ekMenu);
        var sonuc = await fixture.Run(new GridSeferIrsaliyeQuery { Id = 1 });
        Assert.Equal((izinli, izinli ? 200 : 403, izinli ? 1 : 0), (sonuc.IsSuccess, sonuc.IsSuccess ? 200 : sonuc.StatusCode, fixture.Executed));
    }

    [Theory]
    [InlineData(ProjeTipi.Saha)]
    [InlineData(ProjeTipi.Yedek)]
    public async Task NormalGridYetkisi_SahaYedekSatiriDegistiremez(ProjeTipi type)
    {
        var fixture = new Fixture("grid-modulu", YetkiTipi.W);
        fixture.Seed(type);
        Assert.Equal(403, (await fixture.Run(new GridDurumGuncelleCommand { ProjeId = 10, CekiSatiriId = 30 })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    /// <summary>
    /// Projeden karşılama kaynak listesi hedef projenin 3K yazma iznine bağlıdır; karşılamayı
    /// kaydeden komut da yalnız bunu ister. Kaynak projenin Grid izni sorulmaz.
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, "3k-modulu")]
    [InlineData(ProjeTipi.Saha, "saha-3k-modulu")]
    [InlineData(ProjeTipi.Yedek, "yedek-3k-modulu")]
    public async Task ProjedenKarsilamaKaynaklari_HedefProjenin3KYazmaIzniyleAcilir_GridIzniSorulmaz(ProjeTipi type, string expectedMenu)
    {
        var fixture = new Fixture(expectedMenu, YetkiTipi.W);
        fixture.Seed(type);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });
        var result = await fixture.Run(new GetProjedenKarsilamaKaynaklariQuery { HedefProjeId = 10, KaynakProjeId = 11 });
        Assert.True(result.IsSuccess);
        Assert.Equal([(expectedMenu, YetkiTipi.W)], fixture.Roles.Calls);
    }

    [Theory]
    [InlineData("3k-modulu", YetkiTipi.R)]
    [InlineData("grid-modulu", YetkiTipi.W)]
    public async Task ProjedenKarsilamaKaynaklari_3KYazmaIzniOlmadanAcilmaz(string grantedMenu, YetkiTipi permission)
    {
        var fixture = new Fixture(grantedMenu, permission);
        fixture.Seed(ProjeTipi.Normal);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });
        var result = await fixture.Run(new GetProjedenKarsilamaKaynaklariQuery { HedefProjeId = 10, KaynakProjeId = 11 });
        Assert.Equal(403, result.StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Fact]
    public async Task ProjedenKarsilamaKaynaklari_OlmayanHedefProjeIleAcilmaz()
    {
        var fixture = new Fixture("3k-modulu", YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);
        var result = await fixture.Run(new GetProjedenKarsilamaKaynaklariQuery { HedefProjeId = 99, KaynakProjeId = 10 });
        Assert.Equal(403, result.StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BaskaProjeninSatiriVeyaSandigi_GovdedeYetkiliProjeYazilarakAcilemez(bool crate)
    {
        var fixture = new Fixture("grid-modulu", YetkiTipi.W);
        fixture.Seed(ProjeTipi.Saha);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });
        var result = crate
            ? await fixture.Run(new GetGridUrunlerQuery { ProjeId = 11, SandikId = 40 })
            : await fixture.Run(new GridDurumGuncelleCommand { ProjeId = 11, CekiSatiriId = 30 });
        Assert.Equal(403, result.StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Theory]
    [InlineData("saha-sandiklar")]
    [InlineData("saha-3k-modulu")]
    public async Task OrtakSandikOperasyonu_IzinliEkranlardanHerhangiBiriniKabulEder(string menu)
    {
        var fixture = new Fixture(menu, YetkiTipi.W);
        fixture.Seed(ProjeTipi.Saha);
        Assert.True((await fixture.Run(new SandikOzellikGuncelleCommand { SandikId = 40 })).IsSuccess);
        Assert.True((await fixture.Run(new GetSandikIcerikQuery { SandikId = 40 })).IsSuccess);
    }

    /// <summary>
    /// U-249: ürün bilgisi Grid ve 3K ekranlarında aynı alandır; gerçek proje tipinin Sandıklar, 3K veya Grid
    /// yazma izinlerinden biri yeter. Grid yazma izni sandık yazmanın geri kalanını açmaz.
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, "grid-modulu")]
    [InlineData(ProjeTipi.Normal, "3k-modulu")]
    [InlineData(ProjeTipi.Normal, "sandik-yonetimi")]
    [InlineData(ProjeTipi.Saha, "saha-grid-modulu")]
    [InlineData(ProjeTipi.Saha, "saha-3k-modulu")]
    [InlineData(ProjeTipi.Yedek, "yedek-grid-modulu")]
    [InlineData(ProjeTipi.Yedek, "yedek-3k-modulu")]
    public async Task UrunBilgisi_GercekProjeTipininSandikGridVeya3KYazmaIzniyleKaydedilir(ProjeTipi type, string menu)
    {
        var fixture = new Fixture(menu, YetkiTipi.W);
        fixture.Seed(type);
        var result = await fixture.Run(new SandikIcerikBilgisiGuncelleCommand { ProjeId = 10, SandikId = 40, SandikIcerikId = 50 });
        Assert.True(result.IsSuccess);
        Assert.Equal(1, fixture.Executed);
    }

    [Theory]
    [InlineData(ProjeTipi.Normal, "grid-modulu", YetkiTipi.R)]
    [InlineData(ProjeTipi.Saha, "grid-modulu", YetkiTipi.W)]
    [InlineData(ProjeTipi.Yedek, "saha-grid-modulu", YetkiTipi.W)]
    [InlineData(ProjeTipi.Normal, "stok", YetkiTipi.W)]
    public async Task UrunBilgisi_OkumaVeyaBaskaTipinGridIzniyleKaydedilemez(ProjeTipi type, string menu, YetkiTipi permission)
    {
        var fixture = new Fixture(menu, permission);
        fixture.Seed(type);
        var result = await fixture.Run(new SandikIcerikBilgisiGuncelleCommand { ProjeId = 10, SandikId = 40, SandikIcerikId = 50 });
        Assert.Equal(403, result.StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    /// <summary>
    /// Aynı pencerede açıklama da düzenleniyorsa ekranın kendi yazma izni gerekir: Grid açıklaması Grid W,
    /// 3K açıklaması 3K W. Sandıklar W yalnız ürün bilgisini açar.
    /// </summary>
    [Theory]
    [InlineData(UrunAciklamaAlani.Grid, "grid-modulu", true)]
    [InlineData(UrunAciklamaAlani.Grid, "3k-modulu", false)]
    [InlineData(UrunAciklamaAlani.Grid, "sandik-yonetimi", false)]
    [InlineData(UrunAciklamaAlani.UcK, "3k-modulu", true)]
    [InlineData(UrunAciklamaAlani.UcK, "grid-modulu", false)]
    [InlineData(UrunAciklamaAlani.UcK, "sandik-yonetimi", false)]
    public async Task UrunAciklamasi_EkraninKendiYazmaIzniniIster(UrunAciklamaAlani alan, string menu, bool izinli)
    {
        var fixture = new Fixture(menu, YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);
        var result = await fixture.Run(new SandikIcerikBilgisiGuncelleCommand
        {
            ProjeId = 10, SandikId = 40, SandikIcerikId = 50, AciklamaAlani = alan, Aciklama = "not"
        });
        Assert.Equal(izinli ? 1 : 0, fixture.Executed);
        if (!izinli) Assert.Equal(403, result.StatusCode);
    }

    [Fact]
    public async Task GridYazmaIzni_UrunBilgisiDisindakiSandikYazmasiniAcamaz()
    {
        var fixture = new Fixture("grid-modulu", YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);
        Assert.Equal(403, (await fixture.Run(new SandikOzellikGuncelleCommand { SandikId = 40 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new UrunGuncelleCommand { ProjeId = 10, SandikId = 40, SandikIcerikId = 50 })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Fact]
    public async Task UrunBilgisi_GovdedekiProjeBaskaProjeninSandikIceriginiYetkilendiremez()
    {
        var fixture = new Fixture("grid-modulu", YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });
        var result = await fixture.Run(new SandikIcerikBilgisiGuncelleCommand { ProjeId = 11, SandikId = 40, SandikIcerikId = 50 });
        Assert.Equal(403, result.StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Fact]
    public async Task OrtakSandik_YalnizOkumaYazmaIsleminiAcamaz()
    {
        var fixture = new Fixture("saha-sandiklar", YetkiTipi.R);
        fixture.Seed(ProjeTipi.Saha);
        Assert.True((await fixture.Run(new GetSandikIcerikQuery { SandikId = 40 })).IsSuccess);
        Assert.Equal(403, (await fixture.Run(new SandikOzellikGuncelleCommand { SandikId = 40 })).StatusCode);
    }

    [Fact]
    public async Task CokluProjeIcerigi_HerGercekProjeIcinYetkiIster()
    {
        var fixture = new Fixture("sandik-yonetimi", YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Saha });
        fixture.Uow.Repo<Sandik>().Rows.Add(new() { Id = 41, ProjeId = 11 });
        Assert.Equal(403, (await fixture.Run(new CratesCommand([40, 41]))).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Fact]
    public async Task SahaEksikKaynakSecimi_NormalKaynakSatiriniHedefProjeyeZorlamaz()
    {
        var fixture = new Fixture("saha-sandiklar", YetkiTipi.W);
        fixture.Seed(ProjeTipi.Saha);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });
        fixture.Uow.Repo<Ceki>().Rows.Add(new() { Id = 21, ProjeId = 11 });
        fixture.Uow.Repo<CekiSatiri>().Rows.Add(new() { Id = 31, CekiId = 21 });
        Assert.True((await fixture.Run(new SahaYedekMalzemeEkleCommand { ProjeId = 10, SandikId = 40, CekiSatiriId = 31 })).IsSuccess);
    }

    [Theory]
    [InlineData(ProjeTipi.Normal, "eksik-raporu")]
    [InlineData(ProjeTipi.Saha, "saha-sevk-sonrasi-eksik-raporu")]
    [InlineData(ProjeTipi.Yedek, "yedek-eksik-raporu")]
    public async Task EksikRaporu_GercekProjeTipininRaporMenusunuIster(ProjeTipi type, string menu)
    {
        var fixture = new Fixture(menu, YetkiTipi.R);
        fixture.Seed(type);
        Assert.True((await fixture.Run(new GetEksikUrunlerPdfQuery { ProjeId = 10 })).IsSuccess);
        Assert.True((await fixture.Run(new GetEksikUrunlerExcelQuery { ProjeId = 10 })).IsSuccess);
        Assert.All(fixture.Roles.Calls, x => Assert.Equal((menu, YetkiTipi.R), x));
    }

    [Theory]
    [InlineData(ProjeTipi.Normal, "saha-sevk-sonrasi-eksik-raporu")]
    [InlineData(ProjeTipi.Saha, "eksik-raporu")]
    [InlineData(ProjeTipi.Yedek, "eksik-raporu")]
    public async Task EksikRaporu_BaskaTipinRaporIzniGercekProjeyiAcamaz(ProjeTipi actual, string grantedMenu)
    {
        var fixture = new Fixture(grantedMenu, YetkiTipi.R);
        fixture.Seed(actual);
        Assert.Equal(403, (await fixture.Run(new GetEksikUrunlerPdfQuery { ProjeId = 10 })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Fact]
    public async Task TopluEksikRaporu_HerProjeGercekTipineGoreYetkilendirilir()
    {
        var fixture = new Fixture("eksik-raporu", YetkiTipi.R);
        fixture.Seed(ProjeTipi.Normal);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });
        Assert.True((await fixture.Run(new GetTopluEksikUrunlerRaporuQuery { ProjeIds = [10, 11] })).IsSuccess);

        // Kapsam Normal bildirilse de ikinci projenin gerçek tipi Saha ise istek bütünüyle reddedilir.
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 12, ProjeTipiId = (int)ProjeTipi.Saha });
        Assert.Equal(403, (await fixture.Run(new GetTopluEksikUrunlerRaporuQuery { ProjeIds = [10, 12] })).StatusCode);
        Assert.Equal(1, fixture.Executed);
    }

    /// <summary>G4: toplu talep formu her projenin gerçek tipindeki Grid okuma iznini ister; eksik raporu izni yetmez.</summary>
    [Fact]
    public async Task TopluTalepFormu_HerProjeGercekTipininGridIzniniIster()
    {
        var fixture = new Fixture("grid-modulu", YetkiTipi.R);
        fixture.Seed(ProjeTipi.Normal);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });
        Assert.True((await fixture.Run(new GetTopluTalepFormuQuery { ProjeIds = [10, 11] })).IsSuccess);

        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 12, ProjeTipiId = (int)ProjeTipi.Saha });
        Assert.Equal(403, (await fixture.Run(new GetTopluTalepFormuQuery { ProjeIds = [10, 12] })).StatusCode);
        Assert.Equal(1, fixture.Executed);

        var eksikRaporuIzni = new Fixture("eksik-raporu", YetkiTipi.R);
        eksikRaporuIzni.Seed(ProjeTipi.Normal);
        Assert.Equal(403, (await eksikRaporuIzni.Run(new GetTopluTalepFormuQuery { ProjeIds = [10] })).StatusCode);
        Assert.True((await fixture.Run(new GetTopluTalepFormuQuery { ProjeIds = [] })).IsSuccess);
    }

    [Fact]
    public async Task TopluEksikRaporu_GecersizSecimKapsamIzniyleValidatoraUlasir()
    {
        var fixture = new Fixture("eksik-raporu", YetkiTipi.R);
        Assert.True((await fixture.Run(new GetTopluEksikUrunlerRaporuQuery { ProjeIds = [] })).IsSuccess);
        Assert.Equal(403, (await fixture.Run(new GetTopluEksikUrunlerRaporuQuery
        { ProjeIds = [], ProjeTipi = ProjeTipi.Saha })).StatusCode);
    }

    /// <summary>
    /// Sevk sonrası düzeltme: sevkiyat kaydı korunarak kilit açma (sandık/proje), proje tipinin izniyle birlikte ayrı
    /// sevk-sonrasi-duzeltme W iznini ister. Sevkiyat geri alınarak açma eskisi gibidir.
    /// </summary>
    [Theory]
    [InlineData("sandik", false, 403)]
    [InlineData("sandik", true, 0)]
    [InlineData("proje", false, 403)]
    [InlineData("proje", true, 0)]
    public async Task SevkSonrasiDuzeltme_AyriDuzeltmeIzniIster(string istek, bool duzeltmeIzni, int beklenen)
    {
        var tipIzni = istek == "proje" ? YetkiKodlari.Proje.SevkEdilen : YetkiKodlari.Sandik.Yonetimi;
        var fixture = new Fixture(tipIzni, YetkiTipi.W,
            ekMenu: duzeltmeIzni ? YetkiKodlari.Sandik.SevkSonrasiDuzeltme : null);
        fixture.Seed(ProjeTipi.Normal);
        var korunarak = (int)SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc;
        Result sonuc = istek == "sandik"
            ? await fixture.Run(new SandikKilidiAcCommand { ProjeId = 10, SandikId = 40, KilitAcmaTipiId = korunarak })
            : await fixture.Run(new ProjeKilidiAcCommand { ProjeId = 10, KilitAcmaTipiId = korunarak });

        if (beklenen == 0) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        else Assert.Equal(beklenen, sonuc.StatusCode);
    }

    [Theory]
    [InlineData("sandik-yonetimi", true)]
    [InlineData("3k-modulu", true)]
    [InlineData("grid-modulu", false)]
    public async Task TopluDuzeltmeTamamlama_ProjeninSandikYazmaIzniniIster(string menu, bool izinli)
    {
        var fixture = new Fixture(menu, YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);

        var sonuc = await fixture.Run(new SandikSevkiyatDuzeltmeTopluTamamlaCommand { ProjeId = 10 });

        if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        else Assert.Equal(403, sonuc.StatusCode);
    }

    [Fact]
    public async Task SevkiyatGeriAlinarakAcma_DuzeltmeIzniIstemez()
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.Yonetimi, YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);

        Assert.True((await fixture.Run(new SandikKilidiAcCommand { ProjeId = 10, SandikId = 40 })).IsSuccess);
        Assert.True((await fixture.Run(new SandikEkleCommand { ProjeId = 10 })).IsSuccess);
        Assert.DoesNotContain(fixture.Roles.Calls, c => c.Menu == YetkiKodlari.Sandik.SevkSonrasiDuzeltme);
    }

    /// <summary>
    /// Sandık kalite onayı (tekil, toplu, kaldırma): sandığın gerçek proje tipinin 3K/sandık okuma izni ve ayrı
    /// sandik-kalite-onayi W birlikte gerekir. Tipin R'si yeter; kalite onayı R yetmez; başka tipin izni ya da yalnız kalite izni açmaz.
    /// Proje tipi istemciden değil kayıttan okunur; izin her istekte rolden sorulur (Admin dahil bypass yok).
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.Yonetimi, YetkiTipi.W, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.R, YetkiTipi.R, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, null, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.KaliteOnayi, YetkiTipi.W, null, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.UcKModulu, YetkiTipi.W, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.Sandiklar, YetkiTipi.W, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Saha.Sandiklar, YetkiTipi.W, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.R, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.UcKModulu, YetkiTipi.R, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.Sandiklar, YetkiTipi.R, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.Sandiklar, YetkiTipi.R, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.UcKModulu, YetkiTipi.R, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, YetkiTipi.R, false)]
    public async Task SandikKaliteOnayi_TipinOkumaIzniVeKaliteOnayiIzniBirlikteGerekir(
        ProjeTipi tip, string menu, YetkiTipi seviye, YetkiTipi? kaliteSeviyesi, bool izinli)
    {
        var fixture = new Fixture(menu, seviye, ekMenu: kaliteSeviyesi.HasValue ? YetkiKodlari.Sandik.KaliteOnayi : null,
            ekSeviye: kaliteSeviyesi);
        fixture.Seed(tip);

        var sonuclar = new[]
        {
            await fixture.Run(new SandikKaliteOnaylaCommand { SandikId = 40 }),
            await fixture.Run(new TopluSandikKaliteOnaylaCommand { ProjeId = 10, SandikIds = [40] }),
            await fixture.Run(new SandikKaliteOnayiKaldirCommand { SandikId = 40, Gerekce = "Kapak hasarlı" }),
            // Kontrol maddesi işaretleme (C-20) onay verir ya da kaldırır: aynı iki izin.
            await fixture.Run(new SandikKaliteMaddesiIsaretleCommand { SandikId = 40, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.Uygun })
        };

        Assert.All(sonuclar, s =>
        {
            if (izinli) Assert.True(s.IsSuccess, s.Error?.Message);
            else Assert.Equal(403, s.StatusCode);
        });
        Assert.Equal(izinli ? 4 : 0, fixture.Executed);
        if (izinli)
            Assert.Contains(fixture.Roles.Calls, c => c == (YetkiKodlari.Sandik.KaliteOnayi, YetkiTipi.W));
    }

    /// <summary>
    /// Sandık kalite onayı geçmişi yalnız okumadır: sandığın gerçek proje tipinin 3K/sandık R'si yeter, sandik-kalite-onayi
    /// istenmez. Yalnız kalite onayı W, Grid izni ya da başka tipin izni açmaz. Proje tipi kayıttan okunur.
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.Yonetimi, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.UcKModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.Sandiklar, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.Sandiklar, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.UcKModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.KaliteOnayi, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Saha.Sandiklar, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Saha.UcKModulu, YetkiTipi.W, false)]
    public async Task SandikKaliteOnayGecmisi_TipinOkumaIzniYeterKaliteIzniIstenmez(
        ProjeTipi tip, string menu, YetkiTipi seviye, bool izinli)
    {
        var fixture = new Fixture(menu, seviye);
        fixture.Seed(tip);

        // Kontrol maddeleri listesi (C-20) de yalnız okumadır: geçmişle aynı izin.
        var sonuclar = new[]
        {
            await fixture.Run(new GetSandikKaliteOnayGecmisiQuery { SandikId = 40 }),
            await fixture.Run(new GetSandikKaliteKontrolQuery { SandikId = 40 })
        };

        Assert.All(sonuclar, sonuc =>
        {
            if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            else Assert.Equal(403, sonuc.StatusCode);
        });
        Assert.Equal(izinli ? 2 : 0, fixture.Executed);
        Assert.DoesNotContain(fixture.Roles.Calls, c => c.Menu == YetkiKodlari.Sandik.KaliteOnayi);
    }

    /// <summary>
    /// Günlük Sandık Takibi (C-22): özet, liste, rapor ve salt okunur kalite detayı yalnız gunluk-sandik-takibi R ister
    /// (proje tipinden bağımsız; tipin 3K R'si ya da kalite onayı izni istenmez). Kalite onayı W ya da 3K W bu ekranı açmaz;
    /// yeni izin de kalite penceresini (GET kalite-kontrol) ve madde işaretlemeyi açmaz.
    /// </summary>
    [Theory]
    [InlineData(YetkiKodlari.Sandik.GunlukSandikTakibi, YetkiTipi.R, true)]
    [InlineData(YetkiKodlari.Sandik.GunlukSandikTakibi, YetkiTipi.W, true)]
    [InlineData(YetkiKodlari.Sandik.KaliteOnayi, YetkiTipi.W, false)]
    [InlineData(YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, false)]
    [InlineData(YetkiKodlari.Sandik.Yonetimi, YetkiTipi.W, false)]
    public async Task GunlukSandikTakibi_YalnizKendiIzniyleAcilir(string menu, YetkiTipi seviye, bool izinli)
    {
        var fixture = new Fixture(menu, seviye);
        fixture.Seed(ProjeTipi.Saha);

        var sonuclar = new[]
        {
            await fixture.Run(new GunlukSandikTakibiOzetQuery()),
            await fixture.Run(new GunlukSandikTakibiListeQuery { ProjeId = 10, Liste = GunlukSandikListesi.Bekleyen }),
            await fixture.Run(new GunlukSandikTakibiRaporQuery { Format = "pdf" }),
            await fixture.Run(new GetGunlukSandikKaliteDetayiQuery { SandikId = 40 })
        };

        Assert.All(sonuclar, s =>
        {
            if (izinli) Assert.True(s.IsSuccess, s.Error?.Message);
            else Assert.Equal(403, s.StatusCode);
        });
        Assert.Equal(izinli ? 4 : 0, fixture.Executed);
        Assert.All(fixture.Roles.Calls, c => Assert.Equal(YetkiKodlari.Sandik.GunlukSandikTakibi, c.Menu));
    }

    /// <summary>
    /// Günlük Sandık Takibi'nin proje süzgeci ortak proje lookup'ını çağırır: ekran izni (R) lookup'ı açar; izinsiz kullanıcı
    /// 403 alır. Lookup yalnız seçim için asgari proje bilgisi döner, operasyon izni vermez.
    /// </summary>
    [Theory]
    [InlineData(YetkiKodlari.Sandik.GunlukSandikTakibi, YetkiTipi.R, true)]
    [InlineData(YetkiKodlari.Sandik.KaliteOnayi, YetkiTipi.W, false)]
    public async Task GunlukSandikTakibiIzni_ProjeLookupunuAcar(string menu, YetkiTipi seviye, bool izinli)
    {
        var fixture = new Fixture(menu, seviye);
        fixture.Seed(ProjeTipi.Normal);

        var sonuc = await fixture.Run(new ProjeDropdownQuery());

        if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        else Assert.Equal(403, sonuc.StatusCode);
        Assert.Equal(izinli ? 1 : 0, fixture.Executed);
    }

    [Fact]
    public async Task GunlukSandikTakibiIzni_KalitePenceresiniVeIsaretlemeyiAcmaz()
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.GunlukSandikTakibi, YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);

        Assert.Equal(403, (await fixture.Run(new GetSandikKaliteKontrolQuery { SandikId = 40 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new SandikKaliteMaddesiIsaretleCommand
        {
            SandikId = 40, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.UygunDegil, UygunsuzlukAciklamasi = "Mühür eksik"
        })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Fact]
    public async Task SandikKaliteOnayGecmisi_OlmayanSandik403()
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, ekMenu: YetkiKodlari.Sandik.KaliteOnayi);
        fixture.Seed(ProjeTipi.Normal);

        Assert.Equal(403, (await fixture.Run(new GetSandikKaliteOnayGecmisiQuery { SandikId = 999 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GetSandikKaliteOnayGecmisiQuery { SandikId = 0 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GetSandikKaliteKontrolQuery { SandikId = 999 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new SandikKaliteMaddesiIsaretleCommand { SandikId = 999, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.Uygun })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Fact]
    public async Task TopluSandikKaliteOnayi_GovdedekiProjeBaskaProjeninSandiginiYetkilendiremez()
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, ekMenu: YetkiKodlari.Sandik.KaliteOnayi);
        fixture.Seed(ProjeTipi.Normal);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });

        var sonuc = await fixture.Run(new TopluSandikKaliteOnaylaCommand { ProjeId = 11, SandikIds = [40] });

        Assert.Equal(403, sonuc.StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    /// <summary>
    /// Grid'den sandık kapatma (C-18): sandığın gerçek proje tipinin Grid okuma izni ve ayrı grid-sandik-kapat W birlikte
    /// gerekir. Tipin Grid R'si yeter; grid-sandik-kapat R yetmez; yalnız kapatma izni, 3K/sandık izni ya da başka tipin Grid
    /// izni açmaz. Uygunluk sorgusu yalnız tipin Grid okuma iznini ister. Proje tipi kayıttan okunur.
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.R, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiTipi.R, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, null, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridSandikKapat, YetkiTipi.W, null, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.Yonetimi, YetkiTipi.W, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.GridModulu, YetkiTipi.R, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.GridModulu, YetkiTipi.R, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Saha.GridModulu, YetkiTipi.W, YetkiTipi.W, false)]
    public async Task GridSandikKapat_TipinGridOkumaIzniVeKapatmaIzniBirlikteGerekir(
        ProjeTipi tip, string menu, YetkiTipi seviye, YetkiTipi? kapatmaSeviyesi, bool izinli)
    {
        var fixture = new Fixture(menu, seviye, ekMenu: kapatmaSeviyesi.HasValue ? YetkiKodlari.Sandik.GridSandikKapat : null,
            ekSeviye: kapatmaSeviyesi);
        fixture.Seed(tip);

        var sonuc = await fixture.Run(new GridSandikKapatCommand { ProjeId = 10, SandikId = 40 });

        if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        else Assert.Equal(403, sonuc.StatusCode);
        Assert.Equal(izinli ? 1 : 0, fixture.Executed);
        if (izinli)
            Assert.Contains(fixture.Roles.Calls, c => c == (YetkiKodlari.Sandik.GridSandikKapat, YetkiTipi.W));
    }

    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridSandikKapat, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, false)]
    public async Task GridSandikKapanisDurumu_YalnizTipinGridOkumaIzniniIster(
        ProjeTipi tip, string menu, YetkiTipi seviye, bool izinli)
    {
        var fixture = new Fixture(menu, seviye);
        fixture.Seed(tip);

        var sonuc = await fixture.Run(new GetGridSandikKapanisDurumuQuery { ProjeId = 10, SandikId = 40 });

        if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        else Assert.Equal(403, sonuc.StatusCode);
        Assert.DoesNotContain(fixture.Roles.Calls, c => c.Menu == YetkiKodlari.Sandik.GridSandikKapat);
    }

    /// <summary>
    /// Sandık görünümünün toplu kapanış uygunluğu (G-116): tekil uygunluk sorgusuyla aynı politika — projenin gerçek tipinin
    /// Grid okuma izni yeter; yalnız 3K izni, yalnız grid-sandik-kapat W ya da başka tipin Grid izni açmaz. Proje tipi
    /// kayıttan okunur; olmayan proje 403'tür.
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridSandikKapat, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Saha.GridModulu, YetkiTipi.W, false)]
    public async Task GridSandikKapanisDurumlari_TipinGridOkumaIzniYeter(ProjeTipi tip, string menu, YetkiTipi seviye, bool izinli)
    {
        var fixture = new Fixture(menu, seviye);
        fixture.Seed(tip);

        var sonuc = await fixture.Run(new GetGridSandikKapanisDurumlariQuery { ProjeId = 10 });

        if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        else Assert.Equal(403, sonuc.StatusCode);
        Assert.Equal(izinli ? 1 : 0, fixture.Executed);
        Assert.DoesNotContain(fixture.Roles.Calls, c => c.Menu == YetkiKodlari.Sandik.GridSandikKapat);
    }

    [Fact]
    public async Task GridSandikKapanisDurumlari_OlmayanProje403()
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.GridModulu, YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);

        Assert.Equal(403, (await fixture.Run(new GetGridSandikKapanisDurumlariQuery { ProjeId = 999 })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    /// <summary>
    /// Proje sandık listesi (<c>GET api/sandik/{projeId}/sandiklar</c>; Grid sandık görünümü kartları da bunu okur, G-116):
    /// sandık okuma politikasında (CrateRead) projenin gerçek tipinin Grid okuma izni tek başına yeter; başka tipin Grid izni
    /// açmaz. Proje tipi kayıttan okunur.
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Saha.GridModulu, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Saha.GridModulu, YetkiTipi.W, false)]
    public async Task ProjeSandiklari_TipinGridOkumaIzniYeter_BaskaTipinGridIzni403(
        ProjeTipi tip, string menu, YetkiTipi seviye, bool izinli)
    {
        var fixture = new Fixture(menu, seviye);
        fixture.Seed(tip);

        var sonuc = await fixture.Run(new GetProjeSandiklariQuery { ProjeId = 10 });

        if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        else Assert.Equal(403, sonuc.StatusCode);
        Assert.Equal(izinli ? 1 : 0, fixture.Executed);
    }

    [Fact]
    public async Task GridSandikKapat_GovdedekiProjeBaskaProjeninSandiginiYetkilendiremez()
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, ekMenu: YetkiKodlari.Sandik.GridSandikKapat);
        fixture.Seed(ProjeTipi.Normal);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });

        Assert.Equal(403, (await fixture.Run(new GridSandikKapatCommand { ProjeId = 11, SandikId = 40 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GetGridSandikKapanisDurumuQuery { ProjeId = 11, SandikId = 40 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GridSandikKapatCommand { ProjeId = 10, SandikId = 999 })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    /// <summary>
    /// Grid'den kalite onayı (C-23): madde sonucu, onay ve onay kaldırma sandığın gerçek proje tipinin Grid okuma izni ile
    /// grid-sandik-kalite-onayi W'yi birlikte ister. Yalnız Grid izni, yalnız yeni izin, 3K kalite izni (sandik-kalite-onayi)
    /// ya da başka tipin Grid izni açmaz. Proje tipi kayıttan okunur.
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.R, YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.GridModulu, YetkiTipi.R, YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.GridModulu, YetkiTipi.R, YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.W, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, null, null, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.R, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.W, null, null, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiKodlari.Sandik.KaliteOnayi, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiKodlari.Sandik.GridSandikKapat, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.W, false)]
    public async Task GridSandikKalite_KomutlarTipinGridOkumaIzniVeGridKaliteIzniniBirlikteIster(
        ProjeTipi tip, string menu, YetkiTipi seviye, string? ekMenu, YetkiTipi? ekSeviye, bool izinli)
    {
        var fixture = new Fixture(menu, seviye, ekMenu: ekMenu, ekSeviye: ekSeviye);
        fixture.Seed(tip);

        var sonuclar = new[]
        {
            await fixture.Run(new GridSandikKaliteMaddesiIsaretleCommand
                { ProjeId = 10, SandikId = 40, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.Uygun }),
            await fixture.Run(new GridSandikKaliteOnaylaCommand { ProjeId = 10, SandikId = 40 }),
            await fixture.Run(new GridSandikKaliteOnayiKaldirCommand { ProjeId = 10, SandikId = 40, Gerekce = "Kapak hasarlı" })
        };

        Assert.All(sonuclar, s =>
        {
            if (izinli) Assert.True(s.IsSuccess, s.Error?.Message);
            else Assert.Equal(403, s.StatusCode);
        });
        Assert.Equal(izinli ? 3 : 0, fixture.Executed);
        if (izinli)
        {
            Assert.Contains(fixture.Roles.Calls, c => c == (YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.W));
            // 3K kalite izni Grid uçlarında sorulmaz.
            Assert.DoesNotContain(fixture.Roles.Calls, c => c.Menu == YetkiKodlari.Sandik.KaliteOnayi);
        }
    }

    /// <summary>
    /// Grid kalite penceresi verisi ve geçmişi (C-23) yalnız sandığın gerçek proje tipinin Grid okuma iznini ister;
    /// grid-sandik-kalite-onayi istenmez. Yalnız yeni izin, 3K izni ya da başka tipin Grid izni açmaz.
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.GridModulu, YetkiTipi.R, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridSandikKaliteOnayi, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, false)]
    public async Task GridSandikKalite_SorgularYalnizTipinGridOkumaIzniniIster(
        ProjeTipi tip, string menu, YetkiTipi seviye, bool izinli)
    {
        var fixture = new Fixture(menu, seviye);
        fixture.Seed(tip);

        var sonuclar = new[]
        {
            await fixture.Run(new GetGridSandikKaliteKontrolQuery { ProjeId = 10, SandikId = 40 }),
            await fixture.Run(new GetGridSandikKaliteOnayGecmisiQuery { ProjeId = 10, SandikId = 40 })
        };

        Assert.All(sonuclar, s =>
        {
            if (izinli) Assert.True(s.IsSuccess, s.Error?.Message);
            else Assert.Equal(403, s.StatusCode);
        });
        Assert.Equal(izinli ? 2 : 0, fixture.Executed);
        Assert.DoesNotContain(fixture.Roles.Calls, c => c.Menu == YetkiKodlari.Sandik.GridSandikKaliteOnayi);
    }

    /// <summary>
    /// 3K kalite uçlarının izni değişmez (C-23): Grid izni ile Grid kalite izni birlikte de 3K kalite komutlarını ve
    /// pencere verisini açmaz.
    /// </summary>
    [Fact]
    public async Task GridSandikKaliteIzni_3KKaliteUclariniAcmaz()
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.GridModulu, YetkiTipi.W,
            ekMenu: YetkiKodlari.Sandik.GridSandikKaliteOnayi, ekSeviye: YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);

        var sonuclar = new[]
        {
            await fixture.Run(new SandikKaliteOnaylaCommand { SandikId = 40 }),
            await fixture.Run(new TopluSandikKaliteOnaylaCommand { ProjeId = 10, SandikIds = [40] }),
            await fixture.Run(new SandikKaliteOnayiKaldirCommand { SandikId = 40, Gerekce = "Kapak hasarlı" }),
            await fixture.Run(new SandikKaliteMaddesiIsaretleCommand { SandikId = 40, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.Uygun }),
            await fixture.Run(new GetSandikKaliteKontrolQuery { SandikId = 40 }),
            await fixture.Run(new GetSandikKaliteOnayGecmisiQuery { SandikId = 40 })
        };

        Assert.All(sonuclar, s => Assert.Equal(403, s.StatusCode));
        Assert.Equal(0, fixture.Executed);
    }

    [Fact]
    public async Task GridSandikKalite_RotadakiProjeBaskaProjeninSandiginiYetkilendiremez()
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.GridModulu, YetkiTipi.W,
            ekMenu: YetkiKodlari.Sandik.GridSandikKaliteOnayi, ekSeviye: YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);
        fixture.Uow.Repo<Proje>().Rows.Add(new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal });

        Assert.Equal(403, (await fixture.Run(new GridSandikKaliteOnaylaCommand { ProjeId = 11, SandikId = 40 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GridSandikKaliteOnayiKaldirCommand { ProjeId = 11, SandikId = 40, Gerekce = "x" })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GridSandikKaliteMaddesiIsaretleCommand { ProjeId = 11, SandikId = 40, MaddeTanimId = 1 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GetGridSandikKaliteKontrolQuery { ProjeId = 11, SandikId = 40 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GetGridSandikKaliteOnayGecmisiQuery { ProjeId = 11, SandikId = 40 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GridSandikKaliteOnaylaCommand { ProjeId = 10, SandikId = 999 })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    /// <summary>
    /// Sandık malzeme kullanımı (C-19): listeyi görmek ve proje malzeme raporu sandığın/projenin gerçek tipinin 3K/sandık
    /// okuma izni ile sandik-malzeme-kullanimi R'yi birlikte ister; kaydetme aynı tip iznini ve malzeme W'sini ister. Yalnız
    /// malzeme izni, Grid izni ya da başka tipin izni açmaz. Proje tipi kayıttan okunur.
    /// </summary>
    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.R, YetkiTipi.R, true, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.Yonetimi, YetkiTipi.R, YetkiTipi.W, true, true)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, null, false, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.MalzemeKullanimi, YetkiTipi.W, null, false, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Sandik.GridModulu, YetkiTipi.W, YetkiTipi.W, false, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.UcKModulu, YetkiTipi.R, YetkiTipi.W, true, true)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.Sandiklar, YetkiTipi.R, YetkiTipi.R, true, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, YetkiTipi.W, false, false)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Yedek.Sandiklar, YetkiTipi.R, YetkiTipi.W, true, true)]
    [InlineData(ProjeTipi.Yedek, YetkiKodlari.Saha.Sandiklar, YetkiTipi.W, YetkiTipi.W, false, false)]
    public async Task SandikMalzeme_TipinOkumaIzniVeMalzemeIzniBirlikteGerekir(
        ProjeTipi tip, string menu, YetkiTipi seviye, YetkiTipi? malzemeSeviyesi, bool gorur, bool yazar)
    {
        var fixture = new Fixture(menu, seviye, ekMenu: malzemeSeviyesi.HasValue ? YetkiKodlari.Sandik.MalzemeKullanimi : null,
            ekSeviye: malzemeSeviyesi);
        fixture.Seed(tip);

        var okumalar = new[]
        {
            await fixture.Run(new GetSandikMalzemeleriQuery { SandikId = 40 }),
            await fixture.Run(new GetSandikMalzemeRaporuQuery { ProjeId = 10, Format = "pdf" })
        };
        var kaydet = await fixture.Run(new SandikMalzemeleriKaydetCommand { SandikId = 40, Surum = "X" });

        Assert.All(okumalar, s =>
        {
            if (gorur) Assert.True(s.IsSuccess, s.Error?.Message);
            else Assert.Equal(403, s.StatusCode);
        });
        if (yazar) Assert.True(kaydet.IsSuccess, kaydet.Error?.Message);
        else Assert.Equal(403, kaydet.StatusCode);
        Assert.Equal((gorur ? 2 : 0) + (yazar ? 1 : 0), fixture.Executed);
        if (yazar)
            Assert.Contains(fixture.Roles.Calls, c => c == (YetkiKodlari.Sandik.MalzemeKullanimi, YetkiTipi.W));
    }

    [Fact]
    public async Task SandikMalzeme_OlmayanSandikVeProje403()
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.UcKModulu, YetkiTipi.W, ekMenu: YetkiKodlari.Sandik.MalzemeKullanimi);
        fixture.Seed(ProjeTipi.Normal);

        Assert.Equal(403, (await fixture.Run(new GetSandikMalzemeleriQuery { SandikId = 999 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new SandikMalzemeleriKaydetCommand { SandikId = 999, Surum = "X" })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new GetSandikMalzemeRaporuQuery { ProjeId = 999, Format = "excel" })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Theory]
    [InlineData(YetkiTipi.W, true)]
    [InlineData(YetkiTipi.R, false)]
    public async Task SandikMalzemeAdlari_MalzemeYazmaIzniIster(YetkiTipi seviye, bool izinli)
    {
        var fixture = new Fixture(YetkiKodlari.Sandik.MalzemeKullanimi, seviye);

        var sonuc = await fixture.Run(new GetSandikMalzemeAdlariQuery { Arama = "çivi" });

        if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        else Assert.Equal(403, sonuc.StatusCode);
    }

    /// <summary>
    /// Kalite kontrol maddesi tanımları (C-20): ekleme, düzenleme, kaldırma ve sıralama yalnız sandik-kalite-maddeleri W ile;
    /// R yetmez, kalite onayı W'si (sandik-kalite-onayi) de açmaz. Proje/sandık kaydı taşımaz, proje tipi okunmaz.
    /// </summary>
    [Theory]
    [InlineData(YetkiKodlari.Sandik.KaliteMaddeleri, YetkiTipi.W, true)]
    [InlineData(YetkiKodlari.Sandik.KaliteMaddeleri, YetkiTipi.R, false)]
    [InlineData(YetkiKodlari.Sandik.KaliteOnayi, YetkiTipi.W, false)]
    public async Task KaliteMaddeTanimlari_YonetimYalnizMaddeYonetimiYazmaIzniyle(string kod, YetkiTipi seviye, bool izinli)
    {
        object[] komutlar =
        [
            new KaliteMaddeTanimiEkleCommand { Baslik = "Nem" },
            new KaliteMaddeTanimiGuncelleCommand { Id = 1, Baslik = "Nem" },
            new KaliteMaddeTanimiKaldirCommand { Id = 1 },
            new KaliteMaddeTanimlariSiralaCommand { TanimIdleri = [1] }
        ];
        foreach (var komut in komutlar)
        {
            var fixture = new Fixture(kod, seviye);
            var sonuc = await fixture.Run(komut);
            if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            else Assert.Equal(403, sonuc.StatusCode);
        }
    }

    /// <summary>Tanım listesini madde yönetimi ya da kalite onayı izninin R'si okur (biri yeter); başka izin açmaz.</summary>
    [Theory]
    [InlineData(YetkiKodlari.Sandik.KaliteMaddeleri, true)]
    [InlineData(YetkiKodlari.Sandik.KaliteOnayi, true)]
    [InlineData(YetkiKodlari.Sandik.UcKModulu, false)]
    public async Task KaliteMaddeTanimlari_OkumaMaddeYonetimiYaDaKaliteOnayiOkumasiyla(string kod, bool izinli)
    {
        var fixture = new Fixture(kod, YetkiTipi.R);

        var sonuc = await fixture.Run(new GetKaliteMaddeTanimlariQuery());

        if (izinli) Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        else Assert.Equal(403, sonuc.StatusCode);
    }

    [Fact]
    public async Task OnayBaglami_YalnizOnayOperasyonunuYurutur_RolGuncellemeyiAtlatamaz()
    {
        var fixture = new Fixture("islem-onay-merkezi", YetkiTipi.W);
        using var execution = fixture.Approval.BeginApprovedExecution();
        Assert.True((await fixture.Run(new ProjeKilidiAcCommand { ProjeId = 10 })).IsSuccess);
        Assert.Equal(403, (await fixture.Run(new RolSilCommand { Id = 4 })).StatusCode);
    }

    [Fact]
    public async Task PublicLogin_MenuYetkisiGerektirmez()
    {
        var fixture = new Fixture("", YetkiTipi.N, authenticated: false);
        Assert.True((await fixture.Run(new LoginCommand())).IsSuccess);
        Assert.Empty(fixture.Roles.Calls);
    }

    [Fact]
    public async Task KendiMenuOkumasi_RolYonetimiIzniIstemez_AncakDbdekiKendiRolunuKullanir()
    {
        var uow = new OrtakMemoryUow();
        uow.Repo<Kullanici>().Rows.Add(new() { Id = 7, RolId = 8 });
        uow.Repo<Rol>().Rows.AddRange([new() { Id = 1, Ad = "Admin" }, new() { Id = 8, Ad = "Okuyucu" }]);
        var roles = new Roles("", YetkiTipi.N);
        var result = await new GetKullaniciMenuQueryHandler(new OrtakUser(7), uow, roles)
            .Handle(new GetKullaniciMenuQuery(), default);
        Assert.True(result.IsSuccess);
        Assert.Equal([8], roles.OkunanRoller);
        Assert.Empty(roles.Calls);
        var denied = await new GetKullaniciMenuQueryHandler(new OrtakUser(7, false), uow, roles)
            .Handle(new GetKullaniciMenuQuery(), default);
        Assert.Equal(401, denied.StatusCode);
    }

    [Theory]
    [InlineData(7, 2, true)]
    [InlineData(8, 2, false)]
    [InlineData(7, 3, false)]
    public async Task TamTasimaSonrasiSilinenKaynak_YalnizAyniKullanicininAyniIstekTekrarinaIzinVerir(int user, decimal amount, bool expected)
    {
        var fixture = new Fixture("sandik-yonetimi", YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);
        fixture.Uow.Repo<SandikIcerik>().Rows.Clear();
        var key = Guid.NewGuid();
        fixture.Uow.Repo<SandikUrunTransferi>().Rows.Add(new()
        {
            Id = 1, ProjeId = 10, KaynakSandikIcerikId = 50, HedefSandikId = 40,
            Miktar = 2, IslemAnahtari = key, KullaniciId = user
        });
        var result = await fixture.Run(new SandikUrunTasiCommand
        { ProjeId = 10, KaynakSandikIcerikId = 50, HedefSandikId = 40, TasinanAdet = amount, IslemAnahtari = key });
        Assert.Equal(expected, result.IsSuccess);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcikAnyAllSemantigi_SaglanmayanKosuluSessizceDusurmez(bool any)
    {
        var fixture = new Fixture("ikinci", YetkiTipi.W);
        Assert.Equal(any, (await fixture.Run(new MultipleCommand(any))).IsSuccess);
    }

    [Fact]
    public async Task KayitIliskisiSorgusu_PostgreSqlSqlineCevrilebilir_BaglantiAcmaz()
    {
        using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Database=authorization_translation_only;Username=unused;Password=unused")
            .Options);
        using var uow = new UnitOfWork(context, NullLogger<UnitOfWork>.Instance);
        var executor = new SqlInspectionExecutor();
        var resolver = new RequestMenuPermissionResolver(uow, executor);
        await resolver.ResolveAsync(new GridDurumGuncelleCommand { ProjeId = 10, CekiSatiriId = 30 }, default);
        Assert.Single(executor.Sql);
        Assert.Contains("JOIN", executor.Sql[0]);
        Assert.Contains("CekiSatirlari", executor.Sql[0]);
    }

    // ===== Proje müdürü = kullanıcı (Madde 2, Y-19) =====

    [Theory]
    // Atama adayları (kullanıcı listesi): atamayla aynı ilke; atama izni (proje-mudurleri W) ve bütün projeleri görme R
    // birlikte (AND). Biri eksikse 403, handler çalışmaz.
    [InlineData(YetkiTipi.W, YetkiTipi.R, true)]
    [InlineData(YetkiTipi.R, YetkiTipi.R, false)]
    [InlineData(YetkiTipi.W, YetkiTipi.N, false)]
    [InlineData(YetkiTipi.N, YetkiTipi.W, false)]
    public async Task ProjeMuduruAdaylari_AtamaYazmaVeTumProjelerOkumaBirlikteGerekir(
        YetkiTipi atama, YetkiTipi tumProjeler, bool izinli)
    {
        var fixture = new Fixture(YetkiKodlari.Proje.ProjeMudurleri, atama,
            ekMenu: YetkiKodlari.Proje.TumProjeler, ekSeviye: tumProjeler);
        var sonuc = await fixture.Run(new ProjeMuduruAdaylariQuery { Arama = "dene" });
        Assert.Equal(izinli, sonuc.IsSuccess);
        if (!izinli)
            Assert.Equal(403, sonuc.StatusCode);
        Assert.Equal(izinli ? 1 : 0, fixture.Executed);
    }

    [Fact]
    public async Task ProjeMuduruAdaylari_KullanicilarIzniYerineGecmez()
    {
        // Kullanıcı yönetimi W olan ama atama izni olmayan rol aday listesini (kullanıcıları) bu uçtan okuyamaz.
        var fixture = new Fixture(YetkiKodlari.Kullanicilar, YetkiTipi.W,
            ekMenu: YetkiKodlari.Proje.TumProjeler, ekSeviye: YetkiTipi.R);
        var sonuc = await fixture.Run(new ProjeMuduruAdaylariQuery());
        Assert.Equal((false, 403, 0), (sonuc.IsSuccess, sonuc.StatusCode, fixture.Executed));
    }

    [Theory]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Proje.AktifProjeler, YetkiTipi.W, true)]
    // Atama izninin R'si yetmez: atama W ister.
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Proje.AktifProjeler, YetkiTipi.R, false)]
    [InlineData(ProjeTipi.Normal, YetkiKodlari.Proje.AktifProjeler, null, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Proje.AktifProjeler, YetkiTipi.W, false)]
    [InlineData(ProjeTipi.Saha, YetkiKodlari.Saha.Yonetimi, YetkiTipi.W, true)]
    public async Task ProjeMuduruAta_TipinProjeOkumaIzniVeAtamaYazmaIzniBirlikteGerekir(
        ProjeTipi tip, string projeMenusu, YetkiTipi? atama, bool izinli)
    {
        // Proje tipi veritabanından okunur; atama izni (proje-mudurleri W) ve bütün projeleri görme (R) ayrıca AND'lenir.
        // Bu teoride bütün projeleri görme izni hep vardır; yokluğu ProjeMuduruAta_TumProjelerOlmadan403'te.
        var fixture = new Fixture(projeMenusu, YetkiTipi.R, header: YetkiKodlari.Proje.ProjeMudurleri,
            ekMenu: atama.HasValue ? YetkiKodlari.Proje.ProjeMudurleri : null, ekSeviye: atama,
            ucuncuMenu: YetkiKodlari.Proje.TumProjeler, ucuncuSeviye: YetkiTipi.R);
        fixture.Seed(tip);
        var sonuc = await fixture.Run(new ProjeMuduruAtaCommand { ProjeId = 10, KullaniciId = 9 });
        Assert.Equal(izinli, sonuc.IsSuccess);
        if (!izinli)
            Assert.Equal(403, sonuc.StatusCode);
    }

    [Fact]
    public async Task ProjeMuduruAta_TumProjelerOlmadan403()
    {
        // Proje okuma ve atama yazma izni var, bütün projeleri görme yok: müdür bağı görünürlük dağıtır (Y-18). Kapsamı
        // sınırlı kullanıcı kendini başka projeye atayarak görünürlüğünü genişletemez; bu yüzden ayrıca "kendini atama"
        // kısıtı yoktur (atayabilen zaten bütün projeleri görür).
        var fixture = new Fixture(YetkiKodlari.Proje.AktifProjeler, YetkiTipi.W,
            ekMenu: YetkiKodlari.Proje.ProjeMudurleri, ekSeviye: YetkiTipi.W);
        fixture.Seed(ProjeTipi.Normal);
        var sonuc = await fixture.Run(new ProjeMuduruAtaCommand { ProjeId = 10, KullaniciId = 1 });
        Assert.Equal((false, 403, 0), (sonuc.IsSuccess, sonuc.StatusCode, fixture.Executed));
    }

    [Fact]
    public async Task ProjeMuduruAta_OlmayanProje403_AtamaIzniTekBasinaYetmez()
    {
        var fixture = new Fixture(YetkiKodlari.Proje.AktifProjeler, YetkiTipi.W,
            ekMenu: YetkiKodlari.Proje.ProjeMudurleri, ekSeviye: YetkiTipi.W,
            ucuncuMenu: YetkiKodlari.Proje.TumProjeler, ucuncuSeviye: YetkiTipi.R);
        fixture.Seed(ProjeTipi.Normal);
        Assert.Equal(403, (await fixture.Run(new ProjeMuduruAtaCommand { ProjeId = 999, KullaniciId = 1 })).StatusCode);
        Assert.Equal(403, (await fixture.Run(new ProjeMuduruAtaCommand { ProjeId = 0 })).StatusCode);

        var yalnizAtama = new Fixture(YetkiKodlari.Proje.ProjeMudurleri, YetkiTipi.W);
        yalnizAtama.Seed(ProjeTipi.Normal);
        Assert.Equal(403, (await yalnizAtama.Run(new ProjeMuduruAtaCommand { ProjeId = 10 })).StatusCode);
        Assert.Equal(0, fixture.Executed + yalnizAtama.Executed);
    }

    [Theory]
    [InlineData(null, null, YetkiKodlari.Proje.AktifProjeler, true)]
    [InlineData(null, null, YetkiKodlari.Proje.ProjeMudurleri, false)]
    [InlineData(null, true, YetkiKodlari.Proje.SevkEdilen, true)]
    [InlineData(null, true, YetkiKodlari.Proje.AktifProjeler, false)]
    [InlineData((int)ProjeTipi.Saha, null, YetkiKodlari.Saha.Yonetimi, true)]
    public async Task ProjeMuduruSecenekleri_ProjeListesiyleAyniPolitika(int? tip, bool? sevkEdilen, string menu, bool izinli)
    {
        var fixture = new Fixture(menu, YetkiTipi.R);
        var secenek = await fixture.Run(new ProjeMuduruSecenekleriQuery { ProjeTipiId = tip, IsSevkEdilen = sevkEdilen });
        var liste = await fixture.Run(new _3K.Application.Features.ProjeIslemleri.Queries.ProjeListeleQuery
        {
            ProjeTipiId = tip, IsSevkEdilen = sevkEdilen
        });
        Assert.Equal((izinli, izinli), (secenek.IsSuccess, liste.IsSuccess));
    }

    [Theory]
    // Geçmiş doldurma (Y-20): atama izni W ve bütün projeleri görme R birlikte (AND). Biri eksikse 403, handler çalışmaz.
    [InlineData(YetkiTipi.W, YetkiTipi.R, true)]
    [InlineData(YetkiTipi.R, YetkiTipi.R, false)]
    [InlineData(YetkiTipi.W, YetkiTipi.N, false)]
    [InlineData(YetkiTipi.N, YetkiTipi.W, false)]
    public async Task ProjeMuduruGecmisDoldurma_AtamaYazmaVeTumProjelerOkumaBirlikteGerekir(
        YetkiTipi atama, YetkiTipi tumProjeler, bool izinli)
    {
        await Dene(new ProjeMuduruGecmisDoldurmaOnizleQuery());
        await Dene(new ProjeMuduruGecmisDoldurCommand { PlanOzeti = new string('a', 64) });

        async Task Dene<T>(T istek) where T : notnull
        {
            var fixture = new Fixture(YetkiKodlari.Proje.ProjeMudurleri, atama,
                ekMenu: YetkiKodlari.Proje.TumProjeler, ekSeviye: tumProjeler);
            var sonuc = await fixture.Run(istek);
            Assert.Equal(izinli, sonuc.IsSuccess);
            if (!izinli)
                Assert.Equal(403, sonuc.StatusCode);
            Assert.Equal(izinli ? 1 : 0, fixture.Executed);
        }
    }

    [Fact]
    public async Task ProjeMuduruOkumaVeGecmisDoldurmaUclari_IzinEksikse403_HandlerCalismaz()
    {
        // Adaylar: bütün projeleri görme tek başına yetmez (atama W de gerekir).
        var adaylar = new Fixture(YetkiKodlari.Proje.TumProjeler, YetkiTipi.R);
        Assert.Equal(403, (await adaylar.Run(new ProjeMuduruAdaylariQuery())).StatusCode);

        // Seçenekler: proje listesi politikası; atama izninin W'si yerine geçmez.
        var secenek = new Fixture(YetkiKodlari.Proje.ProjeMudurleri, YetkiTipi.W);
        Assert.Equal(403, (await secenek.Run(new ProjeMuduruSecenekleriQuery())).StatusCode);

        // Geçmiş doldurma: atama W tek başına yetmez (bütün projeleri görme R de gerekir).
        var gecmis = new Fixture(YetkiKodlari.Proje.ProjeMudurleri, YetkiTipi.W);
        Assert.Equal(403, (await gecmis.Run(new ProjeMuduruGecmisDoldurmaOnizleQuery())).StatusCode);
        Assert.Equal(403, (await gecmis.Run(new ProjeMuduruGecmisDoldurCommand { PlanOzeti = new string('a', 64) })).StatusCode);
        Assert.Equal(0, adaylar.Executed + secenek.Executed + gecmis.Executed);
    }

    [Fact]
    public async Task ProjeMuduruGecmisDoldurma_KullanicilarVeAktifProjelerIzniYetmez()
    {
        var fixture = new Fixture(YetkiKodlari.Kullanicilar, YetkiTipi.W,
            ekMenu: YetkiKodlari.Proje.AktifProjeler, ekSeviye: YetkiTipi.W);
        Assert.Equal(403, (await fixture.Run(new ProjeMuduruGecmisDoldurmaOnizleQuery())).StatusCode);
        Assert.Equal(403, (await fixture.Run(new ProjeMuduruGecmisDoldurCommand { PlanOzeti = new string('a', 64) })).StatusCode);
        Assert.Equal(0, fixture.Executed);
    }

    [Fact]
    public async Task DashboardGenelBakis_DashboardOkumaIzniIster_BolumIzinleriTekBasinaYetmez()
    {
        // Bölüm izinleri (proje tipi, onay merkezi, hareket geçmişi) handler içinde süzer; ucun kendisi dashboard R ister.
        Assert.True(RequestMenuPermissionResolver.HasServerDefinition(new DashboardGenelBakisQuery()));
        var izinli = new Fixture(YetkiKodlari.Dashboard, YetkiTipi.R);
        Assert.True((await izinli.Run(new DashboardGenelBakisQuery())).IsSuccess);
        Assert.All(izinli.Roles.Calls, c => Assert.Equal((YetkiKodlari.Dashboard, YetkiTipi.R), c));

        var bolumIzinleri = new Fixture(YetkiKodlari.Onay.Merkezi, YetkiTipi.W, ekMenu: YetkiKodlari.Proje.AktifProjeler,
            ucuncuMenu: YetkiKodlari.HareketGecmisi);
        Assert.Equal(403, (await bolumIzinleri.Run(new DashboardGenelBakisQuery())).StatusCode);
        Assert.Equal((1, 0), (izinli.Executed, bolumIzinleri.Executed));
    }

    [Fact]
    public async Task DashboardOzet_DashboardYaDaDepoDurumuOkumaIzniYeter_DigerDashboardUclariDepoDurumuyleAcilmaz()
    {
        // Depo Durumu ekranı özet kartlarını api/dashboard/ozet'ten okur; ekran izni olan rol kartları boş görmemeli.
        foreach (var menu in new[] { YetkiKodlari.Dashboard, YetkiKodlari.DepoDurumu })
            Assert.True((await new Fixture(menu, YetkiTipi.R).Run(new DashboardOzetQuery())).IsSuccess, menu);

        // Genişletme yalnız özet ucudur: depo-durumu izni dashboard'un öteki uçlarını açmaz.
        var depoDurumu = new Fixture(YetkiKodlari.DepoDurumu, YetkiTipi.R);
        Assert.Equal(403, (await depoDurumu.Run(new DashboardProjelerQuery())).StatusCode);
        Assert.Equal(403, (await depoDurumu.Run(new DashboardGenelBakisQuery())).StatusCode);

        var ilgisiz = new Fixture(YetkiKodlari.Stok.Kok, YetkiTipi.R);
        Assert.Equal(403, (await ilgisiz.Run(new DashboardOzetQuery())).StatusCode);
        Assert.Equal((0, 0), (depoDurumu.Executed, ilgisiz.Executed));
    }

    [Fact]
    public async Task ProjeBaglamliPolitika_YetersizIzinReddi_KayitYokVeGorunmezReddiyleAyniMesaj()
    {
        // Proje tipinin izni olmayan kullanıcı: var olan projede yetersiz izin reddi, olmayan kayıt reddi ve görünürlük
        // kapısının reddi aynı metindir (proje tipi/varlığı yanıttan çıkarılamaz, Y-21).
        var fixture = new Fixture(YetkiKodlari.Stok.Kok, YetkiTipi.R);
        fixture.Seed(ProjeTipi.Normal);
        var yetersiz = await fixture.Run(new _3K.Application.Features.SandikIslemleri.Queries.GetSandikIcerikQuery { SandikId = 40 });
        var olmayan = await fixture.Run(new _3K.Application.Features.SandikIslemleri.Queries.GetSandikIcerikQuery { SandikId = 999 });
        Assert.Equal((403, _3K.Core.Models.ProjeGorunurlukKurali.RetMesaji), (yetersiz.StatusCode, yetersiz.Error!.Message));
        Assert.Equal((yetersiz.StatusCode, yetersiz.Error.Message), (olmayan.StatusCode, olmayan.Error!.Message));
        // Proje bağı olmayan sabit politikada mesaj ayrıdır (gizlenecek kayıt yok).
        var sabit = await new Fixture(YetkiKodlari.Dashboard, YetkiTipi.R)
            .Run(new _3K.Application.Features.StokIslemleri.Queries.StokListeleQuery());
        Assert.Equal((403, "Bu işlem için gerekli yetkileriniz bulunmuyor."), (sabit.StatusCode, sabit.Error!.Message));
        Assert.Equal(0, fixture.Executed);
    }

    private sealed class Fixture
    {
        public OrtakMemoryUow Uow { get; } = new();
        public Roles Roles { get; }
        public ApprovalExecutionContext Approval { get; } = new();
        private readonly CurrentUserService _user;
        public int Executed { get; private set; }
        public Fixture(string menu, YetkiTipi permission, string? header = "grid-modulu", bool authenticated = true,
            string? ekMenu = null, YetkiTipi? ekSeviye = null, string? ucuncuMenu = null, YetkiTipi? ucuncuSeviye = null)
        {
            Roles = new(menu, permission, ekMenu, ekSeviye ?? permission, ucuncuMenu, ucuncuSeviye ?? permission);
            var context = new DefaultHttpContext();
            context.Request.Headers["X-Menu-Kod"] = header;
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "7")], authenticated ? "test" : null));
            _user = new CurrentUserService(new HttpContextAccessor { HttpContext = context });
        }
        public void Seed(ProjeTipi type)
        {
            Uow.Repo<Proje>().Rows.Add(new() { Id = 10, ProjeTipiId = (int)type });
            Uow.Repo<Ceki>().Rows.Add(new() { Id = 20, ProjeId = 10 });
            Uow.Repo<CekiSatiri>().Rows.Add(new() { Id = 30, CekiId = 20 });
            Uow.Repo<Sandik>().Rows.Add(new() { Id = 40, ProjeId = 10 });
            Uow.Repo<SandikIcerik>().Rows.Add(new() { Id = 50, SandikId = 40, CekiSatiriId = 30 });
        }
        public async Task<Result> Run<T>(T request) where T : notnull
        {
            // Yetki behavior'ı handler'a geçişten önce çalışır; response tipi bu testte ortak Result'tur.
            return await new AuthorizationBehavior<T, Result>(_user, Roles,
                new RequestMenuPermissionResolver(Uow, new ReadExecutor(), _user), Approval)
                .Handle(request, () => { Executed++; return Task.FromResult(Result.Success()); }, default);
        }
    }

    private sealed record UnknownCommand : IRequest<Result>, ISecuredRequest;
    private sealed record UnmarkedCommand : IRequest<Result>;
    private sealed record CratesCommand(IReadOnlyCollection<int> PermissionSandikIds)
        : IRequest<Result>, ISecuredRequest, IRequiresSandikMenuPermission
    {
        public ProjectMenuOperation PermissionOperation => ProjectMenuOperation.CrateWrite;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
    }
    private sealed record MultipleCommand(bool Any) : IRequest<Result>, ISecuredRequest, IRequiresMenuPermissions
    {
        public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions => [new("ilk", YetkiTipi.R), new("ikinci", YetkiTipi.W)];
        public MenuPermissionMatch PermissionMatch => Any ? MenuPermissionMatch.Any : MenuPermissionMatch.All;
    }
    private sealed class Roles(string grantedMenu, YetkiTipi granted, string? ekMenu = null, YetkiTipi? ekGranted = null,
        string? ucuncuMenu = null, YetkiTipi? ucuncuGranted = null) : IRolService
    {
        public List<(string Menu, YetkiTipi Yetki)> Calls { get; } = [];
        public List<int> OkunanRoller { get; } = [];
        public Task<bool> HasUserPermissionAsync(int user, string menu, YetkiTipi required, CancellationToken ct = default)
        {
            Calls.Add((menu, required));
            // Ek menü (ör. ayrı işlem izni) kendi seviyesini taşıyabilir; verilmezse ana izinle aynıdır.
            return Task.FromResult((menu == grantedMenu && granted >= required) ||
                (menu == ekMenu && (ekGranted ?? granted) >= required) ||
                (menu == ucuncuMenu && (ucuncuGranted ?? granted) >= required));
        }
        public Task<List<MenuTanimi>> GetMenuAgaciAsync(CancellationToken ct = default) => Task.FromResult(new List<MenuTanimi>());
        public Task<List<RolYetki>> GetRolYetkileriAsync(int rolId, CancellationToken ct = default)
        { OkunanRoller.Add(rolId); return Task.FromResult(new List<RolYetki>()); }
        public Task YetkileriGuncelleAsync(int rolId, List<RolYetki> yetkiler, CancellationToken ct = default) => throw new NotSupportedException();
    }
    private class ReadExecutor : IReadQueryExecutor
    {
        public IQueryable<T> AsNoTracking<T>(IQueryable<T> query) where T : class => query;
        public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.Count());
        public virtual Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.ToList());
    }
    private sealed class SqlInspectionExecutor : ReadExecutor
    {
        public List<string> Sql { get; } = [];
        public override Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default)
        { Sql.Add(query.ToQueryString()); return Task.FromResult(new List<T>()); }
    }
}
