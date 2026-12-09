using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.GridNakliye;
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// GN-43, gerçek PostgreSQL şemasıyla: irsaliyesiz sevk kaydının bir kısmı irsaliyeye girer; gönderilmeyen kısmın sevki geri
/// alınır (kayıt seçilen miktara, aktif parti sevki gönderilmeyen kadar iner) ve Grid'de bekler. Grid durumu, Grid'e gelen,
/// istenen, tahsis ve konulan değişmez; kalan sonraki irsaliyeye girer. Retlerde (kaydı aşan miktar, 3K işlemi) hiçbir şey
/// yazılmaz; tamamı seçilince bugünkü bağlama aynen sürer. Grid'e 5 gelip 3'ü irsaliyeyle gidince, 3K işledikten sonra
/// kalan 2'nin ikinci irsaliyeyle gitmesi Grid'in Tam Geldi, Eksik Geldi ve Trafo Sevk durumlarında ayrı ayrı sınanır.
/// Veriler uydurmadır; uygulama veritabanı kullanılmaz.
/// </summary>
public sealed partial class GridSeferleriPostgresTests
{
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KismiKayit_GonderilmeyenGeriAlinir_SayaclarKorunur_BelgeMiktari_KalanSonrakiIrsaliyeye_TekrarAnahtari()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            Basarili(await GridDurumAsync(options, satir, GridDurum.TamGeldi));
            // Grid ürünler ekranından 5 sevk edildi (irsaliyesiz kayıt), araca yalnız 3'ü sığdı.
            Basarili(await TekilSevkAsync(options, satir, 5m));
            var kayit = Assert.Single(await KayitlarAsync(options, satir.SatirId));
            Assert.Equal([new GridIrsaliyesizKayit(kayit.Id, 5m)], (await GridSahaSatiriAsync(options, satir)).IrsaliyesizKayitlar);
            var once = await SayaclarAsync(options, satir.SatirId);
            var hareketOnce = await HareketlerAsync(options, satir.SatirId);
            var miktarlarOnce = await MiktarlarAsync(options, satir);

            // Ret: kaydı aşan miktar (409, kayıt bazında engel) ve geçersiz miktar (400). Hiçbir şey yazılmaz.
            var fazla = await KismiIrsaliyeAsync(options, aracId, soforId, [], [new(kayit.Id, 6m)]);
            Assert.Equal((409, GridIrsaliyeKurali.EngelMesaji), (fazla.StatusCode, fazla.Error!.Message));
            Assert.Equal([((int?)kayit.Id, GridIrsaliyeKurali.KayitMiktarFazlaMesaji(5m))],
                Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(fazla.Error.Issues).Select(e => (e.KayitId, e.Mesaj)));
            var gecersiz = await KismiIrsaliyeAsync(options, aracId, soforId, [], [new(kayit.Id, 1.00001m)]);
            Assert.Equal((400, GridIrsaliyeKurali.KayitMiktarMesaji), (gecersiz.StatusCode, gecersiz.Error!.Message));
            Assert.Equal(once, await SayaclarAsync(options, satir.SatirId));
            Assert.Equal(hareketOnce, await HareketlerAsync(options, satir.SatirId));
            Assert.Equal([(5m, (int?)null)], (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Miktar, k.GridSeferiId)));
            Assert.Equal(0, await SeferSayisiAsync(options));

            // Kısmi: 3 irsaliyeye girer; gönderilmeyen 2'nin sevki geri alınır (aktif parti 5 → 3), kayıt 3'e iner.
            var anahtar = Guid.NewGuid();
            var sonuc = await KismiIrsaliyeAsync(options, aracId, soforId, [], [new(kayit.Id, 3m)], anahtar);
            Basarili(sonuc);
            var sefer = sonuc.Value!;
            Assert.Equal((1, 3m), (sefer.KalemSayisi, sefer.ToplamMiktar));
            Assert.Equal([(kayit.Id, 3m, (int?)sefer.Id, GridSevkKaydiDurum.Yolda, 1)],
                (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Id, k.Miktar, k.GridSeferiId, k.Durum, k.PartiNo)));
            var sonra = await SayaclarAsync(options, satir.SatirId);
            Assert.Equal(once with { GridSevkMiktari = 3m }, sonra);
            Assert.Equal((10m, (int)GridDurum.TamGeldi, (int)GridSevkDurum.SevkEdildi), (sonra.GridGelen, sonra.GridDurumu, sonra.GridSevkDurumu));
            Assert.Equal(miktarlarOnce, await MiktarlarAsync(options, satir));
            // Geri alma tekil sevkin mutlak düzeltmesidir: hareket geçmişine yazılır (önceki hareketler korunur).
            var hareketSonra = await HareketlerAsync(options, satir.SatirId);
            Assert.True(hareketSonra.Count > hareketOnce.Count);
            Assert.Equal(hareketOnce, hareketSonra.Take(hareketOnce.Count));

            // Grid'de bekleyen 7 (10 − yolda 3); irsaliyesiz kayıt kalmaz.
            var saha = await GridSahaSatiriAsync(options, satir);
            Assert.Equal((7m, (string?)null, 0m), (saha.IrsaliyeyeGirebilirMiktar, saha.IrsaliyeEngeli, saha.IrsaliyesizYoldaMiktar));
            Assert.Empty(saha.IrsaliyesizKayitlar);
            Assert.Empty(saha.IrsaliyesizKayitIdler);

            // Detay, belge (PDF hücreleri) ve Excel kaydın yeni miktarını gösterir.
            Assert.Equal([3m], (await DetayAsync(options, sefer.Id)).Kayitlar.Select(k => k.Miktar));
            await using (var db = new AppDbContext(options))
            {
                var belge = await RaporServisi(db, NullLogger<GridSeferRaporService>.Instance).IrsaliyeAsync(sefer.Id, ProjeGorunurlukKapsami.Tumu, Ct);
                var belgeKalemi = Assert.Single(belge.Kalemler);
                Assert.Equal(3m, belgeKalemi.Miktar);
                Assert.Contains(GridSeferBelgeKurali.Sayi(3m), belgeKalemi.IrsaliyeHucreleri(1));
                var handler = new GridSeferRaporQueryHandlers(RaporServisi(db, NullLogger<GridSeferRaporService>.Instance),
                    new GridSeferRaporDosyaService(), OrtakRoller.TumIzinler(), Kullanici, SabitGorunurluk.Tumu);
                var excel = (await handler.Handle(new GridIrsaliyeExcelQuery { Id = sefer.Id }, Ct)).Value!;
                Assert.Equal([3m], ExcelMiktarlari(excel.Icerik));
            }

            // Tekrar anahtarı: aynı gövde aynı seferi döndürür, ikinci kez geri almaz; miktar farklıysa 409.
            var tekrar = await KismiIrsaliyeAsync(options, aracId, soforId, [], [new(kayit.Id, 3m)], anahtar);
            Assert.Equal((true, sefer.Id), (tekrar.IsSuccess, tekrar.Value!.Id));
            Assert.Equal(sonra, await SayaclarAsync(options, satir.SatirId));
            Assert.Equal(1, await SeferSayisiAsync(options));
            var farkli = await KismiIrsaliyeAsync(options, aracId, soforId, [], [new(kayit.Id, 2m)], anahtar);
            Assert.Equal((409, GridIrsaliyeKurali.TekrarFarkliMesaji), (farkli.StatusCode, farkli.Error!.Message));

            // Kalan 2 ikinci irsaliyeye kalem olarak girer: aynı partiye ek, mutlak 3 + 2 = 5.
            var ikinci = await IrsaliyeIdAsync(options, aracId, soforId, (satir, 2m));
            Assert.Equal([(3m, (int?)sefer.Id, 1), (2m, ikinci, 1)],
                (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Miktar, k.GridSeferiId, k.PartiNo)));
            Assert.Equal(once with { GridSevkMiktari = 5m }, await SayaclarAsync(options, satir.SatirId));
            Assert.Equal(miktarlarOnce, await MiktarlarAsync(options, satir));
        });
    }

    /// <summary>
    /// Tamamı seçilen kayıt bugünkü gibi bağlanır (sayaç ve hareket değişmez); aynı satırın kalemi ve kaydın bir kısmı
    /// aynı istekte birlikte uygulanır; mevcut irsaliyeye ek ucu da kısmi seçimi kabul eder.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KismiKayit_TamamiBugunkuGibi_KalemleBirlikte_IrsaliyeyeEk()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var tamami = await SatirAsync(options, ProjeA, 1);
            var birlikte = await SatirAsync(options, ProjeA, 2);
            var ilk = await SatirAsync(options, ProjeB, 3);
            var ek = await SatirAsync(options, ProjeB, 4);
            foreach (var s in new[] { tamami, birlikte, ilk, ek })
                Basarili(await GridDurumAsync(options, s, GridDurum.TamGeldi));
            Basarili(await TekilSevkAsync(options, tamami, 5m));
            Basarili(await TekilSevkAsync(options, birlikte, 5m));
            var tamamiKaydi = Assert.Single(await KayitlarAsync(options, tamami.SatirId)).Id;
            var birlikteKaydi = Assert.Single(await KayitlarAsync(options, birlikte.SatirId)).Id;
            var tamamiOnce = await SayaclarAsync(options, tamami.SatirId);
            var tamamiHareket = await HareketlerAsync(options, tamami.SatirId);
            var birlikteOnce = await SayaclarAsync(options, birlikte.SatirId);

            // Tamamı (5/5): bağlanır, sayaç ve hareket değişmez. Aynı satır: kalem 2 (aynı partiye ek, 5 + 2) ve kaydın 3'ü
            // (gönderilmeyen 2 geri alınır): yolda 3 + 2 = 5.
            var sonuc = await KismiIrsaliyeAsync(options, aracId, soforId, [(birlikte, 2m)], [new(tamamiKaydi, 5m), new(birlikteKaydi, 3m)]);
            Basarili(sonuc);
            var sefer = sonuc.Value!.Id;
            Assert.Equal([(5m, (int?)sefer)], (await KayitlarAsync(options, tamami.SatirId)).Select(k => (k.Miktar, k.GridSeferiId)));
            Assert.Equal(tamamiOnce, await SayaclarAsync(options, tamami.SatirId));
            Assert.Equal(tamamiHareket, await HareketlerAsync(options, tamami.SatirId));
            var birlikteKayitlari = await KayitlarAsync(options, birlikte.SatirId);
            Assert.Equal([2m, 3m], birlikteKayitlari.Select(k => k.Miktar).Order());
            Assert.All(birlikteKayitlari, k => Assert.Equal((int?)sefer, k.GridSeferiId));
            Assert.Equal(birlikteOnce with { GridSevkMiktari = 5m }, await SayaclarAsync(options, birlikte.SatirId));

            // Mevcut irsaliyeye ek: kaydın 1'i (Rev. 1), gönderilmeyen 3 geri alınır.
            var ilkSefer = await IrsaliyeIdAsync(options, aracId, soforId, (ilk, 10m));
            Basarili(await TekilSevkAsync(options, ek, 4m));
            var ekKaydi = Assert.Single(await KayitlarAsync(options, ek.SatirId)).Id;
            var ekOnce = await SayaclarAsync(options, ek.SatirId);
            var detay = await DetayAsync(options, ilkSefer);
            var ekSonuc = await KismiEkleAsync(options, ilkSefer, detay.Version, [new(ekKaydi, 1m)]);
            Basarili(ekSonuc);
            Assert.Equal(1, ekSonuc.Value!.IrsaliyeRevizyonNo);
            Assert.Equal([(1m, (int?)ilkSefer, (int?)1)],
                (await KayitlarAsync(options, ek.SatirId)).Select(k => (k.Miktar, k.GridSeferiId, k.EklendigiRevizyonNo)));
            Assert.Equal(ekOnce with { GridSevkMiktari = 1m }, await SayaclarAsync(options, ek.SatirId));
        });
    }

    /// <summary>
    /// 3K işlem yaptıktan sonra açılan devam partisinin kaydının bir kısmı geri alınamaz (G-036): 409 ve anlaşılır mesaj,
    /// hiçbir şey yazılmaz; kaydın tamamı yine bağlanabilir.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KismiKayit_3KIslemindenSonraDevamPartisi_Reddedilir_VeriDegismez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            await IrsaliyeIdAsync(options, aracId, soforId, (satir, 6m));
            Basarili(await UcKAsync(options, satir, UcKDurum.TamGeldi, null));
            // Parçalı devam: kalan 4 Grid ürünler ekranından irsaliyesiz sevk edildi.
            Basarili(await TekilSevkAsync(options, satir, 4m));
            var devamKaydi = (await KayitlarAsync(options, satir.SatirId))[^1];
            Assert.Equal((2, GridSevkPartiTuru.ParcaliDevam, (int?)null), (devamKaydi.PartiNo, devamKaydi.PartiTuru, devamKaydi.GridSeferiId));
            var once = await SayaclarAsync(options, satir.SatirId);
            var hareketOnce = await HareketlerAsync(options, satir.SatirId);
            var kayitlarOnce = (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Id, k.Miktar, k.GridSeferiId, k.Durum)).ToList();
            var seferOnce = await SeferSayisiAsync(options);

            var red = await KismiIrsaliyeAsync(options, aracId, soforId, [], [new(devamKaydi.Id, 2m)]);
            Assert.Equal((409, GridIrsaliyeKurali.EngelMesaji), (red.StatusCode, red.Error!.Message));
            Assert.Equal([((int?)devamKaydi.Id, GridIrsaliyeKurali.KismiUcKIslemMesaji)],
                Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(red.Error.Issues).Select(e => (e.KayitId, e.Mesaj)));
            Assert.Equal(once, await SayaclarAsync(options, satir.SatirId));
            Assert.Equal(hareketOnce, await HareketlerAsync(options, satir.SatirId));
            Assert.Equal(kayitlarOnce, (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Id, k.Miktar, k.GridSeferiId, k.Durum)));
            Assert.Equal(seferOnce, await SeferSayisiAsync(options));

            // Tamamı seçilirse bugünkü gibi bağlanır.
            var tamami = await KismiIrsaliyeAsync(options, aracId, soforId, [], [new(devamKaydi.Id, 4m)]);
            Basarili(tamami);
            Assert.Equal((4m, (int?)tamami.Value!.Id), ((await KayitlarAsync(options, satir.SatirId))[^1].Miktar, (await KayitlarAsync(options, satir.SatirId))[^1].GridSeferiId));
            Assert.Equal(once, await SayaclarAsync(options, satir.SatirId));
        });
    }

    // Grid'e 5 gelir → kaydın 3'ü irsaliyeyle gider → 3K 3'ü işler (Tam Geldi) → Grid'de bekleyen 2 ikinci irsaliyeyle gider.
    // Beklenen her Grid durumunda aynıdır: kalan 2 parçalı devam partisiyle irsaliyeye girer; Grid durumu ve Grid'e gelen
    // değişmez.

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public Task Postgres_KismiKayit_BesUcIki_GridTamGeldi() => BesUcIkiAsync(GridDurum.TamGeldi);

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public Task Postgres_KismiKayit_BesUcIki_GridEksikGeldi() => BesUcIkiAsync(GridDurum.EksikGeldi);

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public Task Postgres_KismiKayit_BesUcIki_GridTrafoSevk() => BesUcIkiAsync(GridDurum.TrafoSevk);

    private static async Task BesUcIkiAsync(GridDurum grid)
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            // Tam Geldi'de Grid'e gelen istenendir: istenen ve tahsis 5. Eksik Geldi: istenen 10, gelen 5. Trafo Sevk:
            // istenen 10, Grid'e gelen 5, Trafo payı 3.
            decimal? gridGelen = grid == GridDurum.TamGeldi ? null : 5m;
            decimal? trafo = grid == GridDurum.TrafoSevk ? 3m : null;
            if (grid == GridDurum.TamGeldi)
            {
                await using var db = new AppDbContext(options);
                await db.CekiSatirlari.Where(s => s.Id == satir.SatirId).ExecuteUpdateAsync(x => x.SetProperty(s => s.IstenenAdet, 5m));
                await db.SandikIcerikleri.Where(i => i.Id == satir.IcerikId).ExecuteUpdateAsync(x => x.SetProperty(i => i.TahsisMiktari, 5m));
            }
            Basarili(await TekilSevkAsync(options, satir, 5m, durum: grid, gridGelen: gridGelen, trafo: trafo));
            // Trafo Sevk sandığı kapatır (G-030); ürün sandığa konmaya devam eder.
            await SandigiAcAsync(options, satir);
            var kayit = Assert.Single(await KayitlarAsync(options, satir.SatirId));
            var miktarlar = await MiktarlarAsync(options, satir);

            var ilk = await KismiIrsaliyeAsync(options, aracId, soforId, [], [new(kayit.Id, 3m)]);
            Basarili(ilk);
            var ilkSayaclar = await SayaclarAsync(options, satir.SatirId);
            Assert.Equal((3m, 5m, (int)grid), (ilkSayaclar.GridSevkMiktari, ilkSayaclar.GridGelen, ilkSayaclar.GridDurumu));

            Basarili(await UcKAsync(options, satir, UcKDurum.TamGeldi, null));
            await SandigiAcAsync(options, satir);
            var saha = await GridSahaSatiriAsync(options, satir);
            Assert.Equal((2m, (string?)null), (saha.IrsaliyeyeGirebilirMiktar, saha.IrsaliyeEngeli));

            var ikinci = await IrsaliyeAsync(options, aracId, soforId, [(satir, 2m)]);
            Assert.True(ikinci.IsSuccess,
                ikinci.Error?.Message + " " + string.Join(" | ", (ikinci.Error?.Issues as IEnumerable<GridIrsaliyeEngeli> ?? []).Select(e => e.Mesaj)));
            Assert.Equal([(1, 3m, (int?)ilk.Value!.Id, true), (2, 2m, ikinci.Value!.Id, false)],
                (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.GridSeferiId, k.PartiKapandi)));
            Assert.Equal(GridSevkPartiTuru.ParcaliDevam, (await KayitlarAsync(options, satir.SatirId))[^1].PartiTuru);
            var son = await SayaclarAsync(options, satir.SatirId);
            Assert.Equal((2m, 5m, (int)grid, (int)GridSevkDurum.SevkEdildi), (son.GridSevkMiktari, son.GridGelen, son.GridDurumu, son.GridSevkDurumu));
            Assert.Equal(miktarlar.Istenen, (await MiktarlarAsync(options, satir)).Istenen);
            Assert.Equal(miktarlar.Tahsis, (await MiktarlarAsync(options, satir)).Tahsis);
        });
    }

    // ===================== Yardımcılar (GN-43) =====================

    /// <summary>Miktarlı kayıt seçimiyle irsaliye (komutun kendisi).</summary>
    private static async Task<Result<GridSeferDetayi>> KismiIrsaliyeAsync(
        DbContextOptions<AppDbContext> options, int aracId, int soforId, IEnumerable<(SatirBilgisi Satir, decimal Miktar)> kalemler,
        IEnumerable<GridIrsaliyeKayitSecimi> kayitlar, Guid? anahtar = null)
    {
        await using var k = new IrsaliyeKapsami(options);
        return await k.Handler.Handle(new GridIrsaliyeOlusturCommand
        {
            IslemAnahtari = anahtar ?? Guid.NewGuid(), AracId = aracId, SoforId = soforId,
            Kalemler = kalemler.Select(x => new GridIrsaliyeKalemi(x.Satir.SatirId, x.Miktar)).ToList(),
            Kayitlar = kayitlar.ToList()
        }, Ct);
    }

    /// <summary>Miktarlı kayıt seçimiyle mevcut irsaliyeye ek (komutun kendisi).</summary>
    private static async Task<Result<GridSeferDetayi>> KismiEkleAsync(
        DbContextOptions<AppDbContext> options, int seferId, uint version, IEnumerable<GridIrsaliyeKayitSecimi> kayitlar)
    {
        await using var k = new IrsaliyeKapsami(options);
        return await k.Handler.Handle(new GridIrsaliyeyeEkleCommand
        {
            Id = seferId, Version = version, IslemAnahtari = Guid.NewGuid(), Kayitlar = kayitlar.ToList()
        }, Ct);
    }

    /// <summary>Grid Sahası "Tümü" kapsamında satırın kendisi.</summary>
    private static async Task<_3K.Application.Features.GridIslemleri.DTOs.GridSahaUrunDto> GridSahaSatiriAsync(
        DbContextOptions<AppDbContext> options, SatirBilgisi satir)
    {
        await using var oku = new AppDbContext(options);
        var handler = new GetGridSahaUrunleriQueryHandler(new UnitOfWork(oku, NullLogger<UnitOfWork>.Instance),
            new EntityFrameworkReadQueryExecutor(), new Lookup(), new OrtakSaha(), new GridHareketOkuyucu(oku),
            new GridSatirSeferOkuyucu(oku, NullLogger<GridSatirSeferOkuyucu>.Instance), SabitGorunurluk.Tumu);
        var sonuc = (await handler.Handle(new GetGridSahaUrunleriQuery { Kapsam = GridSahaKapsami.Tumu, PageSize = 100 }, Ct)).Value!;
        return Assert.Single(sonuc.Liste.Items, x => x.CekiSatiriId == satir.SatirId);
    }

    /// <summary>İrsaliyenin değiştirmemesi gereken planlama ve fiziksel miktarlar: istenen, tahsis, konulan.</summary>
    private static async Task<(decimal Istenen, decimal Tahsis, decimal Konulan)> MiktarlarAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir)
    {
        await using var db = new AppDbContext(options);
        var istenen = await db.CekiSatirlari.AsNoTracking().Where(s => s.Id == satir.SatirId).Select(s => s.IstenenAdet).SingleAsync();
        var icerik = await db.SandikIcerikleri.AsNoTracking().SingleAsync(i => i.Id == satir.IcerikId);
        return (istenen, icerik.TahsisMiktari, icerik.KonulanAdet);
    }

    private static async Task SandigiAcAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir)
    {
        await using var db = new AppDbContext(options);
        await db.Sandiklar.Where(s => s.Id == satir.SandikId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.DurumId, (int)SandikDurum.Hazirlaniyor));
    }

    /// <summary>İrsaliye Excel'inin MİKTAR sütunu (KALEMLER sayfası, 2. satırdan).</summary>
    private static List<decimal> ExcelMiktarlari(byte[] icerik)
    {
        using var kitap = new XLWorkbook(new MemoryStream(icerik));
        var sayfa = kitap.Worksheet(GridSeferRaporDosyaService.IrsaliyeKalemSayfasi);
        var son = sayfa.LastRowUsed()!.RowNumber();
        return Enumerable.Range(2, son - 1).Select(r => sayfa.Cell(r, 3).GetValue<decimal>()).ToList();
    }
}
