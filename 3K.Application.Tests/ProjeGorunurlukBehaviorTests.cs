using _3K.Application.Behaviors;
using _3K.Application.Common;
using System.Text.Json;
using _3K.Application.Features.CekiIslemleri.Commands;
using _3K.Application.Features.DashboardIslemleri.Queries;
using _3K.Application.Features.FinansIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.OnayIslemleri.Commands;
using _3K.Application.Features.ProjeIslemleri.Commands;
using _3K.Application.Features.ProjeIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.SevkiyatIslemleri.Commands;
using _3K.Application.Features.UcKIslemleri.Commands;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Proje görünürlük kapısı (Madde 2, Y-21) birim testleri: kapsamı sınırlı kullanıcı (3) yalnız müdürü kendisi olan
/// projelerine kimlikle ulaşır; görünmeyen, müdürsüz, olmayan ya da gövde projesiyle uyuşmayan kayıt aynı 403'ü alır ve
/// handler çalışmaz. Bütün projeleri gören kullanıcıda kapı sorgu atmaz. Onaylı komutun yürütülmesi kapıdan muaf değildir.
/// Veri sentetiktir: proje 10 (müdür kullanıcı 3) ve 13 (saha, müdür 3) kapsamda; 11 (müdür 5) ve 12 (müdürsüz) kapsam dışı.
/// </summary>
public sealed class ProjeGorunurlukBehaviorTests
{
    [Fact]
    public async Task GorunenProje_HandleraUlasir()
    {
        var f = new Fixture();
        var sonuc = await f.Run(new GetSandikIcerikQuery { SandikId = 40 });
        Assert.True(sonuc.IsSuccess);
        Assert.Equal(1, f.Executed);
    }

    [Theory]
    [InlineData(41)]     // başka müdürün projesi
    [InlineData(42)]     // müdürsüz proje
    [InlineData(999)]    // olmayan sandık
    [InlineData(0)]      // geçersiz kimlik
    public async Task GorunmeyenMudursuzVeOlmayan_AyniYanit403_HandlerCalismaz(int sandikId)
    {
        var f = new Fixture();
        var sonuc = await f.Run(new GetSandikIcerikQuery { SandikId = sandikId });
        Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Equal(0, f.Executed);
    }

    [Fact]
    public async Task RetMesaji_ProjeYetkisiReddiyleAynidir()
    {
        // Görünürlük reddi ile proje izni reddi aynı metindir: kullanıcı ikisini ayırt edemez.
        Assert.Equal("Kayıt bulunamadı veya bu işlem için yetkiniz bulunmuyor.", ProjeGorunurlukKurali.RetMesaji);
        var f = new Fixture();
        var gorunmeyen = await f.Run(new GetProjeSandiklariQuery { ProjeId = 11 });
        var olmayan = await f.Run(new GetProjeSandiklariQuery { ProjeId = 9999 });
        Assert.Equal((gorunmeyen.StatusCode, gorunmeyen.Error!.Message), (olmayan.StatusCode, olmayan.Error!.Message));
    }

    [Fact]
    public async Task TumProjelerKapsami_HerSeyiGorur_SorguAtmaz()
    {
        var f = new Fixture(ProjeGorunurlukKapsami.Tumu);
        Assert.True((await f.Run(new GetSandikIcerikQuery { SandikId = 41 })).IsSuccess);
        Assert.True((await f.Run(new GetSandikIcerikQuery { SandikId = 42 })).IsSuccess);
        // Olmayan kayıt kapıya takılmaz; karar eskisi gibi handler'ındır (davranış değişmez).
        Assert.True((await f.Run(new GetSandikIcerikQuery { SandikId = 999 })).IsSuccess);
        Assert.Equal(3, f.Executed);
        Assert.Equal(0, f.Executor.Sorgu);
    }

    [Fact]
    public async Task HicbirProjeninMuduruOlmayanKullanici_HicbirProjeyiGormez()
    {
        // Admin dahil: kapsam rolün bütün projeler izninden gelir, rol adı ya da Admin kimliği bypass değildir.
        var f = new Fixture(ProjeGorunurlukKapsami.Mudur(99));
        Assert.Equal(403, (await f.Run(new GetSandikIcerikQuery { SandikId = 40 })).StatusCode);
        Assert.Equal(0, f.Executed);
    }

    [Fact]
    public async Task GovdeProjesiGorunur_AmaKimlikBaskaProjenin_403()
    {
        var f = new Fixture();
        // Gövdede kapsamdaki proje, satır kapsam dışı projenin: gövde başka projenin kaydını açamaz.
        var sonuc = await f.Run(new KaliteDurumGuncelleCommand_ { ProjeId = 10, Satirlar = [31] }.Komut());
        Assert.Equal(403, sonuc.StatusCode);
        Assert.Equal(0, f.Executed);
    }

    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public async Task ProjeBagiOlmayanUclar_KapidanGecer(int sandikId, bool izinli)
    {
        var f = new Fixture();
        var satir = izinli ? 30 : 31;
        Assert.Equal(izinli, (await f.Run(new SandikLokasyonGuncelleCommand { SandikIds = [sandikId], DepoLokasyonId = 1 })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new SahaSandikAktarimlariGeriAlCommand { SahaSandikId = sandikId })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new CekiSatiriAnaVeriGuncelleCommand { CekiSatiriId = satir })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new CekiSatirlariSilCommand { CekiSatiriIds = [satir] })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new SahaAktarimGeriAlCommand { SahaCekiSatiriId = satir })).IsSuccess);
        Assert.Equal(izinli ? 5 : 0, f.Executed);
    }

    [Fact]
    public async Task TopluIstek_BirKayitBileKapsamDisiyse403()
    {
        var f = new Fixture();
        Assert.Equal(403, (await f.Run(new SandikLokasyonGuncelleCommand { SandikIds = [40, 41], DepoLokasyonId = 1 })).StatusCode);
        Assert.Equal(403, (await f.Run(new CekiSatirlariSilCommand { CekiSatiriIds = [30, 31] })).StatusCode);
        Assert.Equal(0, f.Executed);
    }

    [Theory]
    [InlineData(60, true)]   // saha 13 ← kaynak 10: ikisi de kapsamda
    [InlineData(61, false)]  // saha 13 ← kaynak 11: kaynak kapsam dışı
    public async Task SahaAktarimiGeriAlma_SahaVeKaynakProjeBirlikteKapsamda(int aktarimId, bool izinli)
    {
        var f = new Fixture();
        Assert.Equal(izinli, (await f.Run(new SahaAktarimiGeriAlCommand { SahaAktarimId = aktarimId })).IsSuccess);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(11, false)]
    [InlineData(12, false)]
    public async Task ProjedenKarsilama_KaynakProjeDeKapsamdaOlmali(int kaynakProjeId, bool izinli)
    {
        var f = new Fixture();
        Assert.Equal(izinli, (await f.Run(new GetProjedenKarsilamaKaynaklariQuery
            { HedefProjeId = 13, KaynakProjeId = kaynakProjeId })).IsSuccess);
        var kaynakSatir = kaynakProjeId switch { 10 => 30, 11 => 31, _ => 32 };
        Assert.Equal(izinli, (await f.Run(new UcKDurumGuncelleCommand
        {
            ProjeId = 13, CekiSatiriId = 33, KarsilamaTipiId = (int)UcKDurum.ProjedenKarsilandi, KaynakCekiSatiriId = kaynakSatir
        })).IsSuccess);
    }

    [Theory]
    [InlineData(13, 10, true)]
    [InlineData(13, 11, false)]  // hedef saha kapsam dışı müdürün projesi
    public async Task SahadanSahayaVeMevcutSahayaEkleme_KaynakVeHedefKapsamda(int kaynak, int hedef, bool izinli)
    {
        var f = new Fixture();
        Assert.Equal(izinli, (await f.Run(new SahadanSahayaTasiCommand
            { KaynakSahaProjeId = kaynak, SahaCekiSatiriIds = [33], HedefSahaProjeId = hedef })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new OtomatikSahayaAktarCommand { ProjeId = 10, HedefSahaProjeId = hedef })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new SandiklardanSahaProjesiOlusturCommand
            { KaynakProjeId = 10, SandikIds = [40], HedefSahaProjeId = hedef })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new EksiklerdenSahaProjesiOlusturCommand
        {
            KaynakProjeId = 10, HedefSahaProjeId = hedef,
            Sandiklar = [new() { SandikNo = "1", Urunler = [new() { CekiSatiriId = 30, KaynakProjeId = 10, Miktar = 1 }] }]
        })).IsSuccess);
    }

    [Theory]
    [InlineData(70, true)]    // onay kaydının projesi kapsamda
    [InlineData(71, false)]   // kapsam dışı projenin onayı
    [InlineData(72, true)]    // projesiz onay kaydı kapıya takılmaz
    [InlineData(73, true)]    // Finans PO iş onayı kapsam dışı modül: projesi kapsam dışı olsa da kapıya girmez
    [InlineData(999, false)]  // olmayan onay
    public async Task OnayKarari_OnayKaydininProjesiKapsamdaOlmali(int onayId, bool izinli)
    {
        var f = new Fixture();
        Assert.Equal(izinli, (await f.Run(new IslemOnaylaCommand { OnayBekleyenIslemId = onayId })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new IslemReddetCommand { OnayBekleyenIslemId = onayId, RedAciklamasi = "x" })).IsSuccess);
    }

    [Fact]
    public async Task OnayliYurutme_SaklananKomutunProjesiOnaylayaninKapsamiylaYenidenDenetlenir()
    {
        // Yetki adımı onaylı yürütmede atlanır; kapı atlanmaz. Saklanan komut yürütme anında onaylayanın kapsamıyla çözülür:
        // gövde projesi görünse de satırı başka projeninse ya da proje kapsam dışıysa çalışmaz.
        var f = new Fixture();
        using var _ = f.Approval.BeginApprovedExecution();
        Assert.True((await f.Run(new UcKDurumGuncelleCommand { ProjeId = 10, CekiSatiriId = 30, KarsilamaTipiId = 1 })).IsSuccess);
        Assert.Equal(403, (await f.Run(new UcKDurumGuncelleCommand { ProjeId = 11, CekiSatiriId = 31, KarsilamaTipiId = 1 })).StatusCode);
        Assert.Equal(403, (await f.Run(new UcKDurumGuncelleCommand { ProjeId = 10, CekiSatiriId = 31, KarsilamaTipiId = 1 })).StatusCode);
        Assert.Equal(403, (await f.Run(new SandikKilidiAcCommand { ProjeId = 11, SandikId = 41 })).StatusCode);
        Assert.Equal(403, (await f.Run(new ProjeKilidiAcCommand { ProjeId = 12 })).StatusCode);
        // Sunucu içi onaylı uygulama komutları da (oturumlu yürütmede) projeyle denetlenir.
        Assert.Equal(403, (await f.Run(new CekiRevizyonOnayliUygulaCommand { TalepId = 1, ProjeId = 11 })).StatusCode);
        Assert.Equal(403, (await f.Run(new SandikLokasyonOnayliUygulaCommand { ProjeId = 10, Kalemler = [new() { SandikId = 41 }] })).StatusCode);
        Assert.True((await f.Run(new SandikLokasyonOnayliUygulaCommand { ProjeId = 10, Kalemler = [new() { SandikId = 40 }] })).IsSuccess);
        Assert.Equal(2, f.Executed);
    }

    [Fact]
    public async Task OturumsuzSunucuIciKomut_SistemAkisiKapiyaTakilmaz_KorumaliIstekReddedilir()
    {
        var f = new Fixture(oturumlu: false);
        Assert.True((await f.Run(new CekiRevizyonOnayliUygulaCommand { TalepId = 1, ProjeId = 11 })).IsSuccess);
        Assert.Equal(403, (await f.Run(new GetSandikIcerikQuery { SandikId = 40 })).StatusCode);
        Assert.Equal(0, f.Kapsam.Cagri);
    }

    [Fact]
    public async Task KapiDisiIstek_KimlikCozulmez()
    {
        // Liste ve bağımsız istekler kapıya girmez (sorgu süzgeci Faz 6; sınıflandırma testi).
        var f = new Fixture();
        Assert.True((await f.Run(new ProjeListeleQuery())).IsSuccess);
        // Kapsam kimliklerden önce okunur (bütün projeleri gören kullanıcıda gövde okunmaz); kimlik sorgusu atılmaz.
        Assert.Equal((1, 0), (f.Kapsam.Cagri, f.Executor.Sorgu));
    }

    [Theory]
    [InlineData(new[] { 33 }, 43, true)]   // kök kaynak 30 (proje 10) kapsamda
    [InlineData(new[] { 34 }, 44, false)]  // kök kaynak 31 (proje 11) kapsam dışı
    public async Task SahaGeriAlmaVeSahadanSahaya_KokKaynakProjeDeKapsamda(int[] satirlar, int sandik, bool izinli)
    {
        // Saha projesi (13) görünür; geri alma kök kaynak satırı başka projede geri yazar, taşıma kökü yeni sahaya bağlar.
        var f = new Fixture();
        Assert.Equal(izinli, (await f.Run(new SahaAktarimGeriAlCommand { SahaCekiSatiriId = satirlar[0] })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new SahaSandikAktarimlariGeriAlCommand { SahaSandikId = sandik })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new SahadanSahayaTasiCommand
            { KaynakSahaProjeId = 13, SahaCekiSatiriIds = [.. satirlar], HedefSahaProjeId = 13 })).IsSuccess);
        Assert.Equal(izinli, (await f.Run(new SahadanSahayaTasiCommand
            { KaynakSahaProjeId = 13, KaynakSandikId = sandik, HedefSahaProjeId = 13 })).IsSuccess);
        Assert.Equal(izinli ? 4 : 0, f.Executed);
    }

    [Fact]
    public async Task TopluSevk_GovdeProjeKimligiDeKapidadir()
    {
        // Sandık 40 görünür projenin (10); gövdedeki proje 11 kapsam dışı: yanıt onun proje numarasını taşıyamaz.
        var f = new Fixture();
        Assert.Equal(403, (await f.Run(new TopluSevkEtCommand { Projeler = [new() { ProjeId = 11, SandikIds = [40] }] })).StatusCode);
        Assert.True((await f.Run(new TopluSevkEtCommand { Projeler = [new() { ProjeId = 10, SandikIds = [40] }] })).IsSuccess);
        Assert.Equal(1, f.Executed);
    }

    /// <summary>
    /// Günlük Sandık Takibi (C-22): müdür kapsamlı kullanıcı başka projenin (ya da müdürsüz projenin, olmayan sandığın)
    /// kalite detayını isteyince aynı 403'ü alır ve handler çalışmaz; özet, liste ve rapor seçili proje kapısından geçer.
    /// </summary>
    [Fact]
    public async Task GunlukSandikTakibi_KaliteDetayiVeSeciliProjeKapidan()
    {
        var f = new Fixture();
        foreach (var sandikId in new[] { 41, 42, 999 })
            Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji),
                await f.RunDurum(new GetGunlukSandikKaliteDetayiQuery { SandikId = sandikId }));
        object[] SeciliProje(int? projeId) =>
        [
            new GunlukSandikTakibiOzetQuery { ProjeId = projeId }, new GunlukSandikTakibiListeQuery { ProjeId = projeId },
            new GunlukSandikTakibiRaporQuery { ProjeId = projeId }
        ];
        foreach (var istek in SeciliProje(11).Concat(SeciliProje(12)))
            Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), await f.RunDurum(istek));
        Assert.Equal(0, f.Executed);

        Assert.Equal((200, (string?)null), await f.RunDurum(new GetGunlukSandikKaliteDetayiQuery { SandikId = 40 }));
        foreach (var istek in SeciliProje(10).Concat(SeciliProje(null)))
            Assert.Equal((200, (string?)null), await f.RunDurum(istek));
        Assert.Equal(7, f.Executed);
    }

    [Fact]
    public async Task SeciliProjeliListeler_ProjeIdDoluysaKapidan_BossaSuzgectenGecer()
    {
        object[] Istekler(int? projeId) =>
        [
            new GetGridIsListesiQuery { ProjeId = projeId }, new GetGridMalKabulGecmisiQuery { ProjeId = projeId },
            new GetGridSahaUrunleriQuery { ProjeId = projeId }, new GetUcKIsListesiQuery { ProjeId = projeId },
            new GetUcKKarsilamaGecmisiQuery { ProjeId = projeId }, new GetUcKSahaUrunleriQuery { ProjeId = projeId },
            new DashboardSahayaAktarilanSandiklarQuery { ProjeId = projeId }
        ];
        var f = new Fixture();
        foreach (var istek in Istekler(11))
            Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), await f.RunDurum(istek));
        foreach (var istek in Istekler(9999))
            Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), await f.RunDurum(istek));
        Assert.Equal(0, f.Executed);
        foreach (var istek in Istekler(10).Concat(Istekler(null)))
            Assert.Equal((200, (string?)null), await f.RunDurum(istek));
        Assert.Equal(14, f.Executed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IrsaliyeNullKalem_KapiIstisnaAtmaz_DogrulayiciyaUlasir(bool tumProjeler)
    {
        // Bozuk gövde (kalemler: [null]) kapıda NRE/500 üretmez; yetki adımı sabit ekran iznini seçer, 400'ü doğrulayıcı verir.
        var f = new Fixture(tumProjeler ? ProjeGorunurlukKapsami.Tumu : null);
        Assert.True((await f.Run(new GridIrsaliyeOlusturCommand { Kalemler = [null!], KayitIdler = [] })).IsSuccess);
        Assert.True((await f.Run(new GridIrsaliyeyeEkleCommand { Id = 1, Kalemler = [null!], KayitIdler = [] })).IsSuccess);
        Assert.Null(ProjeBaglamCozucu.Kimlikler(new GridIrsaliyeOlusturCommand { Kalemler = [null!], KayitIdler = [] }));
        Assert.Equal(0, f.Executor.Sorgu);
    }

    [Theory]
    [InlineData(74)]  // saklanan komut kapsam dışı projenin satırına dokunur
    [InlineData(75)]  // saklanan komutun projesi kayıt projesinden farklı ve kapsam dışı
    [InlineData(76)]  // okunamayan gövde
    [InlineData(77)]  // onaylı komut olmayan tip
    public async Task Onaylama_KarardanOnceSaklananKomutunKimlikleriKapsamda_ReddetmeYalnizKayit(int onayId)
    {
        // Kayıt projesi (10) görünür: onaylama karar verilmeden 403 alır (komut kapsam dışına dokunur ya da okunamaz);
        // reddetme komutu yürütmez, yalnız kaydın projesine bakar.
        var f = new Fixture();
        Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), await f.RunDurum(new IslemOnaylaCommand { OnayBekleyenIslemId = onayId }));
        Assert.True((await f.Run(new IslemReddetCommand { OnayBekleyenIslemId = onayId, RedAciklamasi = "x" })).IsSuccess);
        Assert.Equal(1, f.Executed);
        // Bütün projeleri gören onaylayıcıda kapı karışmaz (yürütme yolu kendi denetimlerini yapar).
        var tumu = new Fixture(ProjeGorunurlukKapsami.Tumu);
        Assert.True((await tumu.Run(new IslemOnaylaCommand { OnayBekleyenIslemId = onayId })).IsSuccess);
    }

    [Fact]
    public async Task CozumOnbellegi_AyniKimliklerIkinciKezSorguAtmaz_RetSaklanmaz()
    {
        var f = new Fixture();
        var cozucu = new ProjeBaglamCozucu(f.Uow, f.Executor);
        var kimlik = new ProjeKimlikleri(10, SandikIdleri: [40]);
        Assert.NotNull(await cozucu.CozAsync(kimlik, default));
        var ilk = f.Executor.Sorgu;
        // Aynı kimlikler farklı sırayla/tekrarla: önbellekten.
        Assert.NotNull(await cozucu.CozAsync(new ProjeKimlikleri(10, SandikIdleri: [40, 40]), default));
        Assert.Equal(ilk, f.Executor.Sorgu);
        // Çözülemeyen sonuç saklanmaz.
        Assert.Null(await cozucu.CozAsync(new ProjeKimlikleri(SandikIdleri: [999]), default));
        var sonra = f.Executor.Sorgu;
        Assert.Null(await cozucu.CozAsync(new ProjeKimlikleri(SandikIdleri: [999]), default));
        Assert.True(f.Executor.Sorgu > sonra);
    }

    [Fact]
    public async Task YedekCekiYukleme_SinirliKullanici_DosyaOkunmadan403_TumProjelerYukler()
    {
        // Yedek proje müdürsüzdür (S-28): kapsamı sınırlı kullanıcı yükleyemez; ret dosya okunmadan döner.
        var import = new SayanYedekImport();
        var sinirli = await new YedekCekiYukleCommandHandler(import, new SessizYayinci(), SabitGorunurluk.Mudur(3))
            .Handle(new YedekCekiYukleCommand { ExcelDosya = Stream.Null, DosyaAdi = "yedek.xlsx", KullaniciId = 1 }, CancellationToken.None);
        Assert.Equal((403, ProjeGorunurlukKurali.YedekCekiKapsamMesaji, 0), (sinirli.StatusCode, sinirli.Error!.Message, import.Cagri));

        var tumu = await new YedekCekiYukleCommandHandler(import, new SessizYayinci(), SabitGorunurluk.Tumu)
            .Handle(new YedekCekiYukleCommand { ExcelDosya = Stream.Null, DosyaAdi = "yedek.xlsx", KullaniciId = 1 }, CancellationToken.None);
        Assert.Equal((true, 1), (tumu.IsSuccess, import.Cagri));
    }

    private sealed class SayanYedekImport : IYedekCekiImportService
    {
        public int Cagri { get; private set; }

        public Task<YedekCekiImportResult> ImportAsync(Stream excelDosya, string dosyaAdi, int kullaniciId, CancellationToken cancellationToken = default)
        {
            Cagri++;
            return Task.FromResult(new YedekCekiImportResult(1, 1, "YEDEK-1", 1, 1));
        }
    }

    private sealed class SessizYayinci : MediatR.IPublisher
    {
        public Task Publish(object notification, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : MediatR.INotification => Task.CompletedTask;
    }

    /// <summary>Gövde projesi ve satır kimlikleriyle kalite durumu komutu kurar (okunabilirlik için).</summary>
    private sealed class KaliteDurumGuncelleCommand_
    {
        public int ProjeId { get; init; }
        public List<int> Satirlar { get; init; } = [];
        public _3K.Application.Features.GridIslemleri.Commands.KaliteDurumGuncelleCommand Komut() =>
            new() { ProjeId = ProjeId, CekiSatiriIdler = Satirlar, KaliteDurumId = 1 };
    }

    private sealed class Fixture
    {
        public OrtakMemoryUow Uow { get; } = new();
        public SayanExecutor Executor { get; } = new();
        public SabitGorunurluk Kapsam { get; }
        public ApprovalExecutionContext Approval { get; } = new();
        public int Executed { get; private set; }
        private readonly TestKullanici _kullanici;

        public Fixture(ProjeGorunurlukKapsami? kapsam = null, bool oturumlu = true)
        {
            Kapsam = new SabitGorunurluk(kapsam ?? ProjeGorunurlukKapsami.Mudur(3));
            _kullanici = new TestKullanici(oturumlu);
            Uow.Repo<Proje>().Rows.AddRange([
                new() { Id = 10, ProjeTipiId = (int)ProjeTipi.Normal, ProjeMuduruKullaniciId = 3 },
                new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal, ProjeMuduruKullaniciId = 5 },
                new() { Id = 12, ProjeTipiId = (int)ProjeTipi.Normal },
                new() { Id = 13, ProjeTipiId = (int)ProjeTipi.Saha, ProjeMuduruKullaniciId = 3 }
            ]);
            Uow.Repo<Ceki>().Rows.AddRange([
                new() { Id = 20, ProjeId = 10 }, new() { Id = 21, ProjeId = 11 }, new() { Id = 22, ProjeId = 12 },
                new() { Id = 23, ProjeId = 13 }
            ]);
            Uow.Repo<CekiSatiri>().Rows.AddRange([
                new() { Id = 30, CekiId = 20 }, new() { Id = 31, CekiId = 21 }, new() { Id = 32, CekiId = 22 },
                new() { Id = 33, CekiId = 23, KaynakCekiSatiriId = 30 },
                // Saha satırı 34'ün kök kaynağı kapsam dışı projenin (11) satırı 31'dir.
                new() { Id = 34, CekiId = 23, KaynakCekiSatiriId = 31 }
            ]);
            Uow.Repo<Sandik>().Rows.AddRange([
                new() { Id = 40, ProjeId = 10 }, new() { Id = 41, ProjeId = 11 }, new() { Id = 42, ProjeId = 12 },
                new() { Id = 43, ProjeId = 13 }, new() { Id = 44, ProjeId = 13 }
            ]);
            Uow.Repo<SandikIcerik>().Rows.AddRange([
                new() { Id = 50, SandikId = 40, CekiSatiriId = 30 },
                new() { Id = 51, SandikId = 44, CekiSatiriId = 34 },  // saha sandığı 44 → kök proje 11
                new() { Id = 52, SandikId = 43, CekiSatiriId = 33 }   // saha sandığı 43 → kök proje 10
            ]);
            Uow.Repo<SahaAktarim>().Rows.AddRange([
                new() { Id = 60, SahaProjeId = 13, KaynakProjeId = 10 },
                new() { Id = 61, SahaProjeId = 13, KaynakProjeId = 11 }
            ]);
            Uow.Repo<OnayBekleyenIslem>().Rows.AddRange([
                Onay(70, 10, new ProjeKilidiAcCommand { ProjeId = 10 }),
                Onay(71, 11, new ProjeKilidiAcCommand { ProjeId = 11 }),
                // Projesiz kayıt; saklanan komutun proje bağlamı yok.
                Onay(72, null, new FinansPoOnayUygulaCommand { TalepId = 1 }, "DIGER_ISLEM"),
                // Finans PO iş onayı kapsam dışı modüldür: projesi kapsam dışı olsa da kapıya girmez.
                Onay(73, 11, new FinansPoOnayUygulaCommand { TalepId = 1, ProjeId = 11 }, OnayIslemKodlari.FinansPoIsOnayi),
                // Kayıt projesi görünür ama saklanan komut kapsam dışı projenin satırına dokunur.
                Onay(74, 10, new UcKDurumGuncelleCommand
                    { ProjeId = 10, CekiSatiriId = 30, KarsilamaTipiId = (int)UcKDurum.ProjedenKarsilandi, KaynakCekiSatiriId = 31 }),
                Onay(75, 10, new ProjeKilidiAcCommand { ProjeId = 11 }),
                // Okunamayan gövde ve onaylı komut olmayan tip.
                new() { Id = 76, ProjeId = 10, CommandType = typeof(ProjeKilidiAcCommand).AssemblyQualifiedName!, PayloadJson = "{bozuk" },
                new() { Id = 77, ProjeId = 10, CommandType = typeof(string).AssemblyQualifiedName!, PayloadJson = "\"x\"" }
            ]);
        }

        private static OnayBekleyenIslem Onay(int id, int? projeId, object komut, string islemKodu = "TEST_ISLEM") => new()
        {
            Id = id, ProjeId = projeId, IslemKodu = islemKodu,
            CommandType = komut.GetType().AssemblyQualifiedName!, PayloadJson = JsonSerializer.Serialize(komut, komut.GetType())
        };

        public async Task<Result> Run<T>(T request) where T : notnull
        {
            var behavior = new ProjeGorunurlukBehavior<T, Result>(_kullanici, Kapsam, new ProjeBaglamCozucu(Uow, Executor));
            return await behavior.Handle(request, () => { Executed++; return Task.FromResult(Result.Success()); }, default);
        }

        /// <summary>Tipi çalışma anında belli olan istek için (Run'ın genel tip parametresi gerçek istek tipi olur).</summary>
        public async Task<(int Kod, string? Mesaj)> RunDurum(object request)
        {
            var yontem = typeof(Fixture).GetMethod(nameof(Run))!.MakeGenericMethod(request.GetType());
            var sonuc = await (Task<Result>)yontem.Invoke(this, [request])!;
            return sonuc.IsSuccess ? (200, null) : (sonuc.StatusCode, sonuc.Error!.Message);
        }
    }

    private sealed class TestKullanici(bool oturumlu) : ICurrentUserService
    {
        public int? UserId => oturumlu ? 7 : null;
        public bool IsAuthenticated => oturumlu;
    }

    internal sealed class SayanExecutor : IReadQueryExecutor
    {
        public int Sorgu { get; private set; }
        public IQueryable<T> AsNoTracking<T>(IQueryable<T> query) where T : class => query;
        public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) { Sorgu++; return Task.FromResult(query.Count()); }
        public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default) { Sorgu++; return Task.FromResult(query.ToList()); }
    }
}
