using System.Reflection;
using MediatR;
using Microsoft.EntityFrameworkCore;
using _3K.Application.Behaviors;
using _3K.Application.Common;
using _3K.Application.Features.AmbalajIslemleri;
using _3K.Application.Features.AmbalajIslemleri.Commands;
using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Application.Features.AmbalajIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Services;

namespace _3K.Application.Tests;

/// <summary>
/// Ambalaj yetkisi Finans gibi sekme düzeyindedir: her Ambalaj isteği ait olduğu sekme kümesinden herhangi birinin
/// iznini (sorgu R, işlem W) ister. Alan maskesi ve durum görünürlüğü izni yoktur; sekmeyi gören ölçü, m³, sarf ve
/// kaynak bilgisini görür. Kayda bağlı kritik işlemler ayrıca <see cref="YetkiKodlari.Ambalaj.KritikIslem"/> W ister.
/// </summary>
public sealed class AmbalajSekmeYetkileriTests
{
    private const int Kok = 46, UretimId = 5281, OzelSandikId = 5282, IcSandikId = 5283, RaporlarId = 5284, KritikId = 5285;
    private const string Uretim = YetkiKodlari.Ambalaj.SekmeUretim, OzelSandik = YetkiKodlari.Ambalaj.SekmeOzelSandik,
        IcSandik = YetkiKodlari.Ambalaj.SekmeIcSandik, Raporlar = YetkiKodlari.Ambalaj.SekmeRaporlar,
        Kritik = YetkiKodlari.Ambalaj.KritikIslem, Modul = YetkiKodlari.Ambalaj.Listele;

    // Ortak kümeler bilerek açık yazılır: AmbalajSekmeleri'ndeki bir değişiklik bu tabloyu da değiştirmeyi gerektirir.
    private static readonly string[] UretimVeOzel = [Uretim, OzelSandik];
    private static readonly string[] IcSandikTipleri = [IcSandik, Uretim, OzelSandik];
    private static readonly string[] IcSandikTipiYazma = [IcSandik, Uretim];
    private static readonly string[] OzelSandikRaporu = [Raporlar, OzelSandik];
    private static readonly string[] GerceklesenRapor = [Raporlar, Uretim, OzelSandik];

    /// <summary>Bütün Ambalaj istekleri → sekme kümesi ve izin tipi (Özel sandık finans işlemi ayrı testtedir).</summary>
    public static TheoryData<Type, string[], YetkiTipi> IstekSekmeleri => new()
    {
        // Üretim sekmesi: proje listesi, plan, form ve yaşam döngüsü
        { typeof(GetAmbalajPlanlamaProjeleriQuery), [Uretim], YetkiTipi.R },
        { typeof(GetAmbalajPlanlamaPlanQuery), [Uretim], YetkiTipi.R },
        { typeof(GetAmbalajFormSurumleriQuery), [Uretim], YetkiTipi.R },
        { typeof(GetAmbalajFormSurumuDosyasiQuery), [Uretim], YetkiTipi.R },
        { typeof(GetAmbalajUretimFormuDosyasiQuery), [Uretim], YetkiTipi.R },
        { typeof(AmbalajPlanKaydetCommand), [Uretim], YetkiTipi.W },
        { typeof(AmbalajKarariKaydetCommand), [Uretim], YetkiTipi.W },
        { typeof(AmbalajPlanKalemKaydetCommand), [Uretim], YetkiTipi.W },
        { typeof(AmbalajPlanKalemSilCommand), [Uretim], YetkiTipi.W },
        { typeof(AmbalajUretimDurumuGuncelleCommand), [Uretim], YetkiTipi.W },
        { typeof(AmbalajProjeUretimDurumuCommand), [Uretim], YetkiTipi.W },
        { typeof(AmbalajProjeUretimiGeriAlCommand), [Uretim], YetkiTipi.W },
        { typeof(AmbalajTamamlananOlculeriGuncelleCommand), [Uretim], YetkiTipi.W },
        { typeof(AmbalajFormOlusturCommand), [Uretim], YetkiTipi.W },
        { typeof(AmbalajGerceklesmeDuzeltCommand), [Uretim], YetkiTipi.W },
        // Üretim planı ve özel sandık formunun ortak kullandıkları
        { typeof(GetAmbalajKayitGecmisiQuery), UretimVeOzel, YetkiTipi.R },
        { typeof(GetAmbalajTalepEdenKullanicilarQuery), UretimVeOzel, YetkiTipi.R },
        { typeof(GetAmbalajIlaveSandikAdaylariQuery), UretimVeOzel, YetkiTipi.R },
        { typeof(GetAmbalajProjeSandikSecenekleriQuery), UretimVeOzel, YetkiTipi.R },
        // Özel Sandıklar sekmesi
        { typeof(GetAmbalajBagimsizSandiklarQuery), [OzelSandik], YetkiTipi.R },
        { typeof(AmbalajBagimsizSandikKaydetCommand), [OzelSandik], YetkiTipi.W },
        { typeof(AmbalajBagimsizSandikSilCommand), [OzelSandik], YetkiTipi.W },
        // İç Sandık Tipleri sekmesi; liste plan ve özel sandık formunda seçenek olarak da okunur. Tip yazma plan
        // penceresindeki "Tip kaydet"/sil ile de yapılır (eski tek kayıt düzenleme/silme kodu ikisini birlikte açıyordu).
        { typeof(GetAmbalajIcSandikSablonlariQuery), IcSandikTipleri, YetkiTipi.R },
        { typeof(AmbalajIcSandikSablonuEkleCommand), IcSandikTipiYazma, YetkiTipi.W },
        { typeof(AmbalajIcSandikSablonuGuncelleCommand), IcSandikTipiYazma, YetkiTipi.W },
        { typeof(AmbalajIcSandikSablonuDurumCommand), IcSandikTipiYazma, YetkiTipi.W },
        { typeof(AmbalajIcSandikSablonuSilCommand), IcSandikTipiYazma, YetkiTipi.W },
        // Raporlar sekmesi; özel sandık raporu Özel Sandıklar'da, gerçekleşen rapor plan ve özel sandık içindeki
        // yaşam döngüsü bileşeninde de gösterilir.
        { typeof(GetAmbalajRaporDosyasiQuery), OzelSandikRaporu, YetkiTipi.R },
        { typeof(GetAmbalajGerceklesenRaporQuery), GerceklesenRapor, YetkiTipi.R },
        { typeof(GetAmbalajGerceklesenRaporDosyasiQuery), GerceklesenRapor, YetkiTipi.R },
    };

    /// <summary>Her Ambalaj isteği sekme kümesindeki her sekme için tek gereksinim üretir; herhangi biri yeter (Any).</summary>
    [Theory]
    [MemberData(nameof(IstekSekmeleri))]
    public void AmbalajIstegi_SekmeKumesindenHerhangiBirininIzniniIster(Type istekTipi, string[] sekmeler, YetkiTipi tip)
    {
        var istek = Activator.CreateInstance(istekTipi)!;
        Assert.IsAssignableFrom<ISecuredRequest>(istek);
        var tekli = Assert.IsAssignableFrom<IRequiresMenuPermission>(istek);
        var coklu = Assert.IsAssignableFrom<IRequiresMenuPermissions>(istek);
        Assert.Equal(sekmeler[0], tekli.RequiredMenuKod);
        Assert.Equal(tip, tekli.RequiredYetkiTipi);
        Assert.Equal(MenuPermissionMatch.Any, coklu.PermissionMatch);
        Assert.Equal(sekmeler.Select(kod => new MenuPermissionRequirement(kod, tip)), coklu.RequiredMenuPermissions);
    }

    /// <summary>Yeni bir Ambalaj isteği eklendiğinde sekme eşlemesi tabloya yazılmadan test geçmez.</summary>
    [Fact]
    public void TumAmbalajIstekleri_SekmeTablosundadir()
    {
        var tablo = IstekSekmeleri.Select(x => (Type)x[0]).Append(typeof(AmbalajOzelSandikFinansCommand)).ToList();
        var istekler = typeof(AmbalajCommand).Assembly.GetTypes()
            .Where(x => !x.IsAbstract && x.Namespace?.StartsWith("_3K.Application.Features.AmbalajIslemleri", StringComparison.Ordinal) == true &&
                        typeof(ISecuredRequest).IsAssignableFrom(x))
            .ToList();
        Assert.Equal(tablo.Count, tablo.Distinct().Count());
        Assert.Empty(istekler.Except(tablo).Select(x => x.Name));
        Assert.Empty(tablo.Except(istekler).Select(x => x.Name));
        // Ambalaj istekleri yalnız sekme ve kritik işlem kodlarını ister; eski işlem/alan kodu kalmaz.
        var kodlar = new HashSet<string>([Uretim, OzelSandik, IcSandik, Raporlar, Kritik]);
        foreach (var tip in istekler)
        {
            var istek = Activator.CreateInstance(tip)!;
            Assert.All(((IRequiresMenuPermissions)istek).RequiredMenuPermissions, x => Assert.Contains(x.MenuKod, kodlar));
        }
    }

    [Fact]
    public void YetkiKodlari_AmbalajdaYalnizKokBesSekmeVeKritikIslemVardir()
    {
        var kodlar = typeof(YetkiKodlari.Ambalaj).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).Order(StringComparer.Ordinal);
        Assert.Equal(new[] { Modul, Kritik, IcSandik, OzelSandik, Raporlar, Uretim }.Order(StringComparer.Ordinal), kodlar);
        Assert.Equal(UretimVeOzel, AmbalajSekmeleri.UretimVeOzelSandik);
        Assert.Equal(IcSandikTipleri, AmbalajSekmeleri.IcSandikTipleri);
        Assert.Equal(IcSandikTipiYazma, AmbalajSekmeleri.IcSandikTipiYazma);
        Assert.Equal(OzelSandikRaporu, AmbalajSekmeleri.OzelSandikRaporu);
        Assert.Equal(GerceklesenRapor, AmbalajSekmeleri.GerceklesenRapor);
    }

    /// <summary>Proje sandığının formu Üretim, özel sandığınki Üretim ya da Özel Sandıklar sekmesinden indirilir.</summary>
    [Theory]
    [InlineData(false, new[] { Uretim })]
    [InlineData(true, new[] { Uretim, OzelSandik })]
    public void UretimFormuDosyasi_OzelSandikFormuIkiSekmedenIndirilir(bool bagimsiz, string[] sekmeler)
    {
        var istek = new GetAmbalajUretimFormuDosyasiQuery { ProjeId = 1, BagimsizKayitMi = bagimsiz };
        Assert.Equal(sekmeler.Select(MenuPermissionRequirement.Read), istek.RequiredMenuPermissions);
    }

    /// <summary>
    /// Özel sandığı finansa aktarmak Özel Sandıklar W ister; finanstan geri almak (durumu geri almak) ayrıca kritik işlem
    /// iznini ister. İkisi birlikte aranır (All).
    /// </summary>
    [Fact]
    public void OzelSandikFinans_AktarimSekmeYazmasi_GeriAlmaAyricaKritikIslemIster()
    {
        var aktar = new AmbalajOzelSandikFinansCommand { SandikId = 1, Aktar = true };
        var geriAl = new AmbalajOzelSandikFinansCommand { SandikId = 1, Aktar = false };
        Assert.Equal(MenuPermissionMatch.All, ((IRequiresMenuPermissions)aktar).PermissionMatch);
        Assert.Equal(new[] { MenuPermissionRequirement.Write(OzelSandik) }, aktar.RequiredMenuPermissions);
        Assert.Equal(new[] { MenuPermissionRequirement.Write(OzelSandik), MenuPermissionRequirement.Write(Kritik) },
            geriAl.RequiredMenuPermissions);
    }

    /// <summary>
    /// Gerçek yetki değerlendiricisiyle: sekmenin R izni sorguyu açar, işlemi açmaz (403); W izni ikisini de açar; başka
    /// sekmenin sorgusu ve işlemi açılmaz; kök (ambalaj-uretim-listesi) sekmenin tavanıdır.
    /// </summary>
    [Theory]
    [InlineData(Uretim, typeof(GetAmbalajPlanlamaPlanQuery), typeof(AmbalajPlanKalemKaydetCommand), typeof(GetAmbalajBagimsizSandiklarQuery))]
    [InlineData(OzelSandik, typeof(GetAmbalajBagimsizSandiklarQuery), typeof(AmbalajBagimsizSandikKaydetCommand), typeof(GetAmbalajPlanlamaPlanQuery))]
    [InlineData(IcSandik, typeof(GetAmbalajIcSandikSablonlariQuery), typeof(AmbalajIcSandikSablonuEkleCommand), typeof(GetAmbalajRaporDosyasiQuery))]
    public async Task SekmeOkumasi_SorguyuAcarIslemiAcmaz_SekmeYazmasiIslemiAcar(
        string sekme, Type sorguTipi, Type islemTipi, Type baskaSekmeSorgusuTipi)
    {
        var sorgu = Activator.CreateInstance(sorguTipi)!;
        var islem = Activator.CreateInstance(islemTipi)!;
        var baskaSorgu = Activator.CreateInstance(baskaSekmeSorgusuTipi)!;

        var okuma = Roller(YetkiTipi.W, (sekme, YetkiTipi.R));
        Assert.True(await GecerMiAsync(sorgu, okuma));
        Assert.False(await GecerMiAsync(islem, okuma));

        var yazma = Roller(YetkiTipi.W, (sekme, YetkiTipi.W));
        Assert.True(await GecerMiAsync(sorgu, yazma));
        Assert.True(await GecerMiAsync(islem, yazma));
        Assert.False(await GecerMiAsync(baskaSorgu, yazma));

        // Kök R iken sekmenin W kaydı etkin R'dir: sorgu açılır, işlem 403.
        var tavanli = Roller(YetkiTipi.R, (sekme, YetkiTipi.W));
        Assert.True(await GecerMiAsync(sorgu, tavanli));
        Assert.False(await GecerMiAsync(islem, tavanli));

        Assert.False(await GecerMiAsync(sorgu, Roller(YetkiTipi.W)));
    }

    /// <summary>
    /// Raporlar sekmesi yalnız raporları açar. Gerçekleşen rapor plan ve özel sandık içindeki yaşam döngüsü
    /// bileşeninde de gösterildiği için Üretim ya da Özel Sandıklar R'si de açar; özel sandık raporu Üretim'den
    /// açılmaz; İç Sandık sekmesi raporları açmaz.
    /// </summary>
    [Fact]
    public async Task Raporlar_AyriSekmedir_GerceklesenRaporYasamDongusundeDeAcilir()
    {
        var gerceklesen = new GetAmbalajGerceklesenRaporQuery();
        var ozelRapor = new GetAmbalajRaporDosyasiQuery();
        Assert.True(await GecerMiAsync(gerceklesen, Roller(YetkiTipi.W, (Raporlar, YetkiTipi.R))));
        Assert.True(await GecerMiAsync(gerceklesen, Roller(YetkiTipi.W, (Uretim, YetkiTipi.R))));
        Assert.True(await GecerMiAsync(gerceklesen, Roller(YetkiTipi.W, (OzelSandik, YetkiTipi.R))));
        Assert.False(await GecerMiAsync(gerceklesen, Roller(YetkiTipi.W, (IcSandik, YetkiTipi.W))));
        Assert.True(await GecerMiAsync(ozelRapor, Roller(YetkiTipi.W, (OzelSandik, YetkiTipi.R))));
        Assert.False(await GecerMiAsync(ozelRapor, Roller(YetkiTipi.W, (Uretim, YetkiTipi.W))));
        Assert.False(await GecerMiAsync(new GetAmbalajPlanlamaProjeleriQuery(), Roller(YetkiTipi.W, (Raporlar, YetkiTipi.W))));
    }

    /// <summary>İç sandık tipi Üretim W ile de yazılır (plan penceresi "Tip kaydet"); Özel Sandıklar W yazamaz.</summary>
    [Fact]
    public async Task IcSandikTipiYazma_UretimSekmesindenDeYapilir()
    {
        var ekle = new AmbalajIcSandikSablonuEkleCommand();
        var sil = new AmbalajIcSandikSablonuSilCommand();
        Assert.True(await GecerMiAsync(ekle, Roller(YetkiTipi.W, (Uretim, YetkiTipi.W))));
        Assert.True(await GecerMiAsync(sil, Roller(YetkiTipi.W, (Uretim, YetkiTipi.W))));
        Assert.False(await GecerMiAsync(ekle, Roller(YetkiTipi.W, (Uretim, YetkiTipi.R))));
        Assert.False(await GecerMiAsync(ekle, Roller(YetkiTipi.W, (OzelSandik, YetkiTipi.W))));
    }

    /// <summary>Özel sandık finanstan geri alma, Özel Sandıklar W ile kritik işlem W'nin ikisini birlikte ister.</summary>
    [Fact]
    public async Task OzelSandikFinansGeriAlma_KritikIslemIzniOlmadan403()
    {
        var geriAl = new AmbalajOzelSandikFinansCommand { SandikId = 1, Aktar = false };
        var aktar = new AmbalajOzelSandikFinansCommand { SandikId = 1, Aktar = true };
        var yalnizSekme = Roller(YetkiTipi.W, (OzelSandik, YetkiTipi.W));
        Assert.True(await GecerMiAsync(aktar, yalnizSekme));
        Assert.False(await GecerMiAsync(geriAl, yalnizSekme));
        Assert.False(await GecerMiAsync(geriAl, Roller(YetkiTipi.W, (Kritik, YetkiTipi.W))));
        Assert.True(await GecerMiAsync(geriAl, Roller(YetkiTipi.W, (OzelSandik, YetkiTipi.W), (Kritik, YetkiTipi.W))));
    }

    /// <summary>Alan maskesi kalktı: sekmeyi gören ölçüyü, m³'ü, sarfı ve kaynak bilgisini olduğu gibi alır.</summary>
    [Fact]
    public void SekmeyiGoren_OlcuM3SarfVeKaynagiMaskesizAlir()
    {
        var kayit = new AmbalajUretimKaydi
        {
            Id = 1, SandikNo = "7", SandikCinsi = AmbalajSandikCinsi.AhsapKapali, Adet = 2, Boy = 1200, En = 1000, Yukseklik = 900,
            AmbalajaDahil = true, UretimeAlindi = true, KaynakKayitId = 44, KaynakModul = AmbalajKaynakModulu.Sandik,
            HesaplananBirimM3 = 1.5m, HesaplananToplamM3 = 3m, SarfOrani = 20, SarfM3 = 0.6m, ToplamM3 = 3.6m
        };

        var dto = AmbalajUretimYardimcilari.DtoOlustur(kayit);
        Assert.Equal((1200m, 1000m, 900m), (dto.Boy, dto.En, dto.Yukseklik));
        Assert.Equal((3m, 0.6m, 20m, 3.6m), (dto.NetM3, dto.SarfM3, dto.SarfOrani, dto.ToplamM3));
        Assert.Equal(44, dto.KaynakKayitId);

        var kalem = AmbalajPlanlamaYardimcisi.KalemDtoOlustur(kayit);
        Assert.Equal((1200m, 1000m, 900m), (kalem.Boy, kalem.En, kalem.Yukseklik));
        Assert.NotNull(kalem.HacimM3);

        var gerceklesme = AmbalajGerceklesenRaporQueryHandler.Dto(new AmbalajUretimGerceklesmesi
        {
            SandikCinsi = AmbalajSandikCinsi.AhsapKapali, Adet = 2, NetM3 = 3m, SarfM3 = 0.6m
        });
        Assert.Equal((3m, 0.6m, 3.6m), (gerceklesme.NetM3, gerceklesme.SarfM3, gerceklesme.SarfDahilM3));
    }

    /// <summary>Yalnız maske için var olan görünürlük bayrakları sözleşmeden kaldırıldı; ön yüz bunları beklememeli.</summary>
    [Theory]
    [InlineData(typeof(AmbalajUretimKaydiDto), "OlcuBilgisiGorunurMu")]
    [InlineData(typeof(AmbalajUretimKaydiDto), "M3BilgisiGorunurMu")]
    [InlineData(typeof(AmbalajUretimKaydiDto), "SarfBilgisiGorunurMu")]
    [InlineData(typeof(AmbalajUretimKaydiDto), "KaynakBilgisiGorunurMu")]
    [InlineData(typeof(AmbalajGerceklesenRaporDto), "M3Gorunur")]
    [InlineData(typeof(AmbalajGerceklesenRaporDto), "SarfGorunur")]
    [InlineData(typeof(AmbalajUretimFormuKalemiModel), "OlcuGorunur")]
    public void MaskeBayraklari_SozlesmedeYoktur(Type tip, string alan) => Assert.Null(tip.GetProperty(alan));

    [Fact]
    public void OzelSandikRaporu_NullToplamlarSahteSifiraDonusmez()
    {
        var result = AmbalajRaporVerisi.OzetOlustur([new()
        {
            Adet = 4, AmbalajaDahil = true, UretimeAlindi = true, NetM3 = null, SarfM3 = null, ToplamM3 = null
        }]);
        Assert.Null(result.NetM3);
        Assert.Null(result.SarfM3);
        Assert.Null(result.ToplamM3);
        Assert.Equal(4, result.ToplamSandikAdedi);
    }

    /// <summary>
    /// Kayıt geçmişi Üretim ya da Özel Sandıklar R'siyle açılır ama kayıt yalnız ait olduğu sekmenin R'si varsa döner:
    /// yalnız Özel Sandıklar R'si olan plan kaydının geçmişini göremez (404, varlığı da sızmaz), özel sandığınkini görür;
    /// yalnız Üretim R'si olan tersini.
    /// </summary>
    [Fact]
    public async Task KayitGecmisi_YalnizAitOlduguSekmeninR_siyleDoner()
    {
        var uow = new OrtakMemoryUow();
        uow.Repo<AmbalajUretimKaydi>().Rows.AddRange([
            new() { Id = 1, ProjeId = 1, SandikNo = "1", Tur = AmbalajSandikTuru.Ilave },
            new() { Id = 2, ProjeId = 1, SandikNo = "2", Tur = AmbalajSandikTuru.Ilave, BagimsizKayitMi = true }
        ]);
        async Task<int> DurumAsync(int kayitId, RolService roller) =>
            (await new GetAmbalajKayitGecmisiQueryHandler(uow, roller, new OrtakUser())
                .Handle(new GetAmbalajKayitGecmisiQuery { KayitId = kayitId }, default)) is { IsSuccess: true } ? 200 : 404;

        var yalnizOzel = Roller(YetkiTipi.W, (OzelSandik, YetkiTipi.R));
        Assert.Equal(404, await DurumAsync(1, yalnizOzel));
        Assert.Equal(200, await DurumAsync(2, yalnizOzel));
        var yalnizUretim = Roller(YetkiTipi.W, (Uretim, YetkiTipi.R));
        Assert.Equal(200, await DurumAsync(1, yalnizUretim));
        Assert.Equal(404, await DurumAsync(2, yalnizUretim));
        var ikisi = Roller(YetkiTipi.W, (Uretim, YetkiTipi.R), (OzelSandik, YetkiTipi.R));
        Assert.Equal(200, await DurumAsync(1, ikisi));
        Assert.Equal(200, await DurumAsync(2, ikisi));
        // Raporlar R'si geçmişi açmaz (istek de açılmaz; handler doğrudan çağrılsa da kayıt dönmez).
        Assert.Equal(404, await DurumAsync(1, Roller(YetkiTipi.W, (Raporlar, YetkiTipi.R))));
    }

    /// <summary>
    /// Özel sandık raporu Özel Sandıklar sekmesinden de açılır: Raporlar R'si olmayan yalnız özel sandıkları görür, aynı
    /// türdeki (İlave) plan kalemi rapora girmez; Raporlar R'si olan ikisini de görür.
    /// </summary>
    [Fact]
    public async Task OzelSandikRaporu_RaporlarR_siYoksaYalnizOzelSandiklar()
    {
        var uow = new OrtakMemoryUow();
        uow.Repo<AmbalajUretimKaydi>().Rows.AddRange([
            new() { Id = 1, ProjeId = 1, SandikNo = "1", Adet = 1, Tur = AmbalajSandikTuru.Ilave },
            new() { Id = 2, ProjeId = 1, SandikNo = "2", Adet = 1, Tur = AmbalajSandikTuru.Ilave, BagimsizKayitMi = true }
        ]);
        async Task<List<int>> SatirlarAsync(RolService roller)
        {
            var dosyalar = new RaporYakalayici();
            var sonuc = await new GetAmbalajRaporDosyasiQueryHandler(uow, dosyalar, roller, new OrtakUser())
                .Handle(new GetAmbalajRaporDosyasiQuery { Tur = AmbalajSandikTuru.Ilave }, default);
            Assert.True(sonuc.IsSuccess);
            return dosyalar.Satirlar!.Select(x => x.KayitId).ToList();
        }

        Assert.Equal([2], await SatirlarAsync(Roller(YetkiTipi.W, (OzelSandik, YetkiTipi.R))));
        Assert.Equal([2], await SatirlarAsync(Roller(YetkiTipi.W, (OzelSandik, YetkiTipi.W), (Uretim, YetkiTipi.W))));
        Assert.Equal([1, 2], await SatirlarAsync(Roller(YetkiTipi.W, (Raporlar, YetkiTipi.R))));
    }

    /// <summary>
    /// Gerçekleşen rapor yaşam döngüsü bileşeninde Üretim ya da Özel Sandıklar R'siyle de açılır: Raporlar R'si olmayan
    /// yalnız R'si olan sekmenin kayıt türünü görür (Üretim → proje kaydı, Özel Sandıklar → özel sandık); toplam ve dosya
    /// aynı süzgeçle kurulur. Raporlar R'si ya da iki sekmenin R'si hepsini açar.
    /// </summary>
    [Fact]
    public async Task GerceklesenRapor_RaporlarR_siYoksaSekmeninKayitTuruyleSuzulur()
    {
        var uow = new OrtakMemoryUow();
        uow.Repo<AmbalajUretimKaydi>().Rows.AddRange([
            new() { Id = 1, ProjeId = 1, SandikNo = "1", Adet = 3, Tur = AmbalajSandikTuru.Ilave },
            new() { Id = 2, ProjeId = 1, SandikNo = "2", Adet = 5, Tur = AmbalajSandikTuru.Ilave, BagimsizKayitMi = true }
        ]);
        uow.Repo<AmbalajUretimGerceklesmesi>().Rows.AddRange([
            new() { Id = 10, AmbalajUretimKaydiId = 1, Surum = 1, GerceklesmeTarihi = new(2026, 9, 5), ProjeNo = "P", SandikNo = "1", Adet = 3 },
            new() { Id = 11, AmbalajUretimKaydiId = 2, Surum = 1, GerceklesmeTarihi = new(2026, 9, 6), ProjeNo = "P", SandikNo = "2", Adet = 5 }
        ]);
        // Rapor kayıtları / toplam adet / dosya satırları tek metinde: liste eşitliği değerle karşılaştırılsın.
        async Task<string> RaporAsync(RolService roller)
        {
            var dosyalar = new RaporYakalayici();
            var handler = new AmbalajGerceklesenRaporQueryHandler(uow, dosyalar, roller, new OrtakUser());
            var rapor = (await handler.Handle(
                new GetAmbalajGerceklesenRaporQuery { Baslangic = new(2026, 9, 1), Bitis = new(2026, 9, 30) }, default)).Value!;
            var dosya = await handler.Handle(
                new GetAmbalajGerceklesenRaporDosyasiQuery { Baslangic = new(2026, 9, 1), Bitis = new(2026, 9, 30), Format = "xlsx" }, default);
            Assert.True(dosya.IsSuccess);
            return $"{string.Join(',', rapor.Kayitlar.Select(x => x.KayitId))} / {rapor.Toplam.Adet} / {string.Join(',', dosyalar.Satirlar!.Select(x => x.KayitId))}";
        }

        Assert.Equal("1 / 3 / 1", await RaporAsync(Roller(YetkiTipi.W, (Uretim, YetkiTipi.R))));
        Assert.Equal("2 / 5 / 2", await RaporAsync(Roller(YetkiTipi.W, (OzelSandik, YetkiTipi.R))));
        Assert.Equal("1,2 / 8 / 1,2", await RaporAsync(Roller(YetkiTipi.W, (Raporlar, YetkiTipi.R))));
        Assert.Equal("1,2 / 8 / 1,2", await RaporAsync(Roller(YetkiTipi.W, (Uretim, YetkiTipi.R), (OzelSandik, YetkiTipi.R))));
    }

    /// <summary>
    /// Gerçek <see cref="RolService"/>: kök 46 → beş sekme düğümü (5281–5285), canlı Id'lerle; rol kökte verilen
    /// seviyede, verilen kodlarda verilen seviyededir.
    /// </summary>
    private static RolService Roller(YetkiTipi kok, params (string Kod, YetkiTipi Seviye)[] izinler)
    {
        var menuler = new List<MenuTanimi>
        {
            new() { Id = Kok, Kod = Modul },
            new() { Id = UretimId, Kod = Uretim, ParentId = Kok },
            new() { Id = OzelSandikId, Kod = OzelSandik, ParentId = Kok },
            new() { Id = IcSandikId, Kod = IcSandik, ParentId = Kok },
            new() { Id = RaporlarId, Kod = Raporlar, ParentId = Kok },
            new() { Id = KritikId, Kod = Kritik, ParentId = Kok }
        };
        var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().Options);
        context.Kullanicilar = new OrtakMemorySet<Kullanici>([new() { Id = 7, RolId = 1 }]);
        context.MenuTanimlari = new OrtakMemorySet<MenuTanimi>(menuler);
        context.RolYetkileri = new OrtakMemorySet<RolYetki>(
        [
            new() { RolId = 1, MenuTanimiId = Kok, YetkiTipiId = (int)kok },
            .. izinler.Select(x => new RolYetki { RolId = 1, MenuTanimiId = menuler.Single(m => m.Kod == x.Kod).Id, YetkiTipiId = (int)x.Seviye })
        ]);
        return new RolService(context);
    }

    /// <summary>İsteği gerçek <see cref="AuthorizationBehavior{TRequest, TResponse}"/>'dan geçirir; reddedilirse 403 bekler.</summary>
    private static async Task<bool> GecerMiAsync(object istek, RolService roller)
    {
        var yanit = istek.GetType().GetInterfaces()
            .Single(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IRequest<>)).GetGenericArguments()[0];
        var yontem = typeof(AmbalajSekmeYetkileriTests).GetMethod(nameof(DavranistanGecerMiAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(istek.GetType(), yanit);
        return await (Task<bool>)yontem.Invoke(null, [istek, roller])!;
    }

    private static async Task<bool> DavranistanGecerMiAsync<TRequest, TResponse>(TRequest istek, RolService roller) where TRequest : notnull
    {
        var gecti = false;
        var sonuc = await new AuthorizationBehavior<TRequest, TResponse>(new OrtakUser(), roller).Handle(istek, () =>
        {
            gecti = true;
            return Task.FromResult(default(TResponse)!);
        }, CancellationToken.None);
        if (!gecti) Assert.Equal(403, Assert.IsAssignableFrom<Result>(sonuc).StatusCode);
        return gecti;
    }

    /// <summary>Rapor dosyasına yazılan satırları yakalar.</summary>
    private sealed class RaporYakalayici : IAmbalajRaporDosyaService
    {
        public IReadOnlyList<AmbalajRaporSatiri>? Satirlar { get; private set; }
        public byte[] ExcelOlustur(IReadOnlyList<AmbalajRaporSatiri> satirlar, AmbalajRaporOzeti ozet) { Satirlar = satirlar; return [1]; }
        public byte[] PdfOlustur(IReadOnlyList<AmbalajRaporSatiri> satirlar, AmbalajRaporOzeti ozet) { Satirlar = satirlar; return [2]; }
        public byte[] UretimFormuExcelOlustur(AmbalajUretimFormuModel form) => throw new NotSupportedException();
        public byte[] UretimFormuPdfOlustur(AmbalajUretimFormuModel form) => throw new NotSupportedException();
    }
}
