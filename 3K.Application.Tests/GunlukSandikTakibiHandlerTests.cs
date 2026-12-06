using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Günlük Sandık Takibi handler'ları (bellek, C-22/R-10): istekler tek izni (gunluk-sandik-takibi R) bildirir; kriter
/// (gün, proje), liste, sayfa ve görünürlük kapsamı servise aynen aktarılır; rapor biçimi ve dosya adı; salt okunur kalite
/// detayı. Sorguların kendisi PostgreSQL ile <see cref="GunlukSandikTakibiPostgresTests"/>'te sınanır.
/// </summary>
public sealed class GunlukSandikTakibiHandlerTests
{
    private static readonly DateTime Gun = new(2026, 12, 1);

    [Fact]
    public void Istekler_YalnizGunlukSandikTakibiROkumaIzniBildirir()
    {
        IRequiresMenuPermission[] istekler =
        [
            new GunlukSandikTakibiOzetQuery(), new GunlukSandikTakibiListeQuery(), new GunlukSandikTakibiRaporQuery(),
            new GetGunlukSandikKaliteDetayiQuery()
        ];
        Assert.All(istekler, i =>
        {
            Assert.IsAssignableFrom<ISecuredRequest>(i);
            Assert.Equal((YetkiKodlari.Sandik.GunlukSandikTakibi, YetkiTipi.R), (i.RequiredMenuKod, i.RequiredYetkiTipi));
        });
        Assert.Equal("gunluk-sandik-takibi", YetkiKodlari.Sandik.GunlukSandikTakibi);
        Assert.Equal(GunlukSandikListesi.Kapanan, new GunlukSandikTakibiListeQuery().Liste);
    }

    [Fact]
    public async Task Ozet_GunProjeVeKapsamServiseAktarilir()
    {
        var k = new Kurgu(SabitGorunurluk.Mudur(7));

        var sonuc = await k.Handler.Handle(new GunlukSandikTakibiOzetQuery { Tarih = Gun.AddHours(15), ProjeId = 4 }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Same(k.Servis.Ozet, sonuc.Value);
        Assert.Equal(new GunlukSandikKriteri(Gun, 4), k.Servis.SonKriter);
        Assert.Equal((false, (int?)7), (k.Servis.SonKapsam!.TumProjeler, k.Servis.SonKapsam.MudurKullaniciId));
        Assert.Equal(1, k.Gorunurluk.Cagri);
    }

    [Fact]
    public async Task Ozet_TarihBossaBugun()
    {
        var k = new Kurgu(SabitGorunurluk.Tumu);

        await k.Handler.Handle(new GunlukSandikTakibiOzetQuery(), default);

        Assert.Equal(new GunlukSandikKriteri(TurkeyTime.Now.Date, null), k.Servis.SonKriter);
    }

    [Fact]
    public async Task Liste_ListeSayfaVeBoyutAktarilir()
    {
        var k = new Kurgu(SabitGorunurluk.Tumu);

        var sonuc = await k.Handler.Handle(new GunlukSandikTakibiListeQuery
        {
            Tarih = Gun, Liste = GunlukSandikListesi.Bekleyen, Sayfa = 3, Boyut = 50
        }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((GunlukSandikListesi.Bekleyen, (int?)3, (int?)50), (k.Servis.SonListe, k.Servis.SonSayfa, k.Servis.SonBoyut));
        Assert.Equal(new GunlukSandikKriteri(Gun, null), k.Servis.SonKriter);
    }

    [Theory]
    [InlineData("excel", 4, "GunlukSandikTakibi_20261201_PA-9.xlsx", DosyaIcerigi.ExcelTuru)]
    [InlineData("XLSX", 4, "GunlukSandikTakibi_20261201_PA-9.xlsx", DosyaIcerigi.ExcelTuru)]
    [InlineData("pdf", null, "GunlukSandikTakibi_20261201.pdf", DosyaIcerigi.PdfTuru)]
    public async Task Rapor_BicimVeDosyaAdi(string format, int? projeId, string ad, string tur)
    {
        var k = new Kurgu(SabitGorunurluk.Tumu);

        var sonuc = await k.Handler.Handle(new GunlukSandikTakibiRaporQuery { Tarih = Gun, ProjeId = projeId, Format = format }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((ad, tur), (sonuc.Value!.DosyaAdi, sonuc.Value.IcerikTuru));
        Assert.Equal(tur == DosyaIcerigi.PdfTuru ? "pdf" : "excel", k.Servis.SonRapor);
        Assert.Equal(new GunlukSandikKriteri(Gun, projeId), k.Servis.SonKriter);
    }

    [Fact]
    public async Task Rapor_GecersizBicim400ProjeYoksa404ServisCagrilmaz()
    {
        var k = new Kurgu(SabitGorunurluk.Tumu);

        var bicim = await k.Handler.Handle(new GunlukSandikTakibiRaporQuery { Format = "csv" }, default);
        var proje = await k.Handler.Handle(new GunlukSandikTakibiRaporQuery { ProjeId = 99, Format = "pdf" }, default);

        Assert.Equal((400, "Rapor biçimi pdf veya excel olmalıdır."), (bicim.StatusCode, bicim.Error!.Message));
        Assert.Equal(404, proje.StatusCode);
        Assert.Null(k.Servis.SonRapor);
    }

    [Fact]
    public async Task KaliteDetayi_SandikYoksa404VarsaMaddeler()
    {
        var k = new Kurgu(SabitGorunurluk.Tumu);
        k.Uow.Repo<Sandik>().Rows.Add(new Sandik
        {
            Id = 5, ProjeId = 4, SandikNo = "12", DurumId = (int)SandikDurum.Kapandi, KapanmaTarihi = Gun
        });
        KaliteMaddeTestDestegi.TanimlariEkle(k.Uow);

        var yok = await k.Handler.Handle(new GetGunlukSandikKaliteDetayiQuery { SandikId = 6 }, default);
        var mevcut = await k.Handler.Handle(new GetGunlukSandikKaliteDetayiQuery { SandikId = 5 }, default);

        Assert.Equal(404, yok.StatusCode);
        Assert.True(mevcut.IsSuccess, mevcut.Error?.Message);
        Assert.Equal((5, "12", false, (SandikKaliteDurumu?)SandikKaliteDurumu.OnayBekliyor, 0, 5),
            (mevcut.Value!.SandikId, mevcut.Value.SandikNo, mevcut.Value.GecerliOnayVar, mevcut.Value.KaliteDurumu,
                mevcut.Value.UygunSayisi, mevcut.Value.ToplamMadde));
    }

    private sealed class Kurgu
    {
        public OrtakMemoryUow Uow { get; } = new();
        public SahteServis Servis { get; } = new();
        public SabitGorunurluk Gorunurluk { get; }
        public GunlukSandikTakibiQueryHandlers Handler { get; }

        public Kurgu(SabitGorunurluk gorunurluk)
        {
            Gorunurluk = gorunurluk;
            Uow.Repo<Proje>().Rows.Add(new Proje { Id = 4, ProjeNo = "PA/9", Musteri = "Müşteri" });
            Handler = new GunlukSandikTakibiQueryHandlers(Servis, gorunurluk, Uow, new BellekOkuma());
        }
    }

    private sealed class SahteServis : IGunlukSandikTakibiService
    {
        public GunlukSandikOzeti Ozet { get; } = new() { KapananSayisi = 3 };
        public GunlukSandikKriteri? SonKriter { get; private set; }
        public ProjeGorunurlukKapsami? SonKapsam { get; private set; }
        public GunlukSandikListesi? SonListe { get; private set; }
        public int? SonSayfa { get; private set; }
        public int? SonBoyut { get; private set; }
        public string? SonRapor { get; private set; }

        public Task<GunlukSandikOzeti> OzetAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken)
        {
            (SonKriter, SonKapsam) = (kriter, kapsam);
            return Task.FromResult(Ozet);
        }

        public Task<SayfaliSonuc<GunlukSandikSatiri>> SandiklarAsync(GunlukSandikKriteri kriter, GunlukSandikListesi liste,
            ProjeGorunurlukKapsami kapsam, int? sayfa, int? boyut, CancellationToken cancellationToken)
        {
            (SonKriter, SonKapsam, SonListe, SonSayfa, SonBoyut) = (kriter, kapsam, liste, sayfa, boyut);
            return Task.FromResult(new SayfaliSonuc<GunlukSandikSatiri> { Items = [], PageNumber = 1, PageSize = 25, TotalCount = 0 });
        }

        public Task<byte[]> PdfOlusturAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken)
        {
            (SonKriter, SonKapsam, SonRapor) = (kriter, kapsam, "pdf");
            return Task.FromResult(new byte[] { 1 });
        }

        public Task<byte[]> ExcelOlusturAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken)
        {
            (SonKriter, SonKapsam, SonRapor) = (kriter, kapsam, "excel");
            return Task.FromResult(new byte[] { 2 });
        }
    }

    private sealed class BellekOkuma : IReadQueryExecutor
    {
        public IQueryable<T> AsNoTracking<T>(IQueryable<T> query) where T : class => query;
        public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.Count());
        public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.ToList());
    }
}
