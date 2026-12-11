using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using _3K.Application.Common;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.GridNakliye;

namespace _3K.Application.Tests;

/// <summary>
/// Kesilmiş irsaliyenin revizyonları ve eşzamanlılık, gerçek PostgreSQL ile: içerik değişikliği (azalış, Gelmedi, Grid
/// sıfırlama, satır ve proje silme) uzlaştırma/kapatma başına bir revizyon alır; teslim dağıtımı revizyon değildir;
/// irsaliyede "kesildikten sonra geri alınan kalemler" bölümü (irsaliyeyle aynı işlemde yazılan kayıtlar dahil). 501
/// satırlık tek uzlaştırmada revizyon tam +1. Aynı irsaliyesiz kaydı aynı anda bağlayan iki irsaliyeden yalnız biri kazanır;
/// eşzamanlı numara çakışması 409. Betik 44'ün Yükleniyor sefer geçişi. Veriler uydurmadır.
/// </summary>
public sealed partial class GridSeferleriPostgresTests
{
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_YoldaIrsaliye_AzalisGeriAlmaSilme_RevizyonArtar_TeslimArtirmaz_GeriAlinanlarBolumu()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var s1 = await SatirAsync(options, ProjeA, 1);
            var s2 = await SatirAsync(options, ProjeA, 2);
            var s3 = await SatirAsync(options, ProjeA, 3);
            var s4 = await SatirAsync(options, ProjeA, 4);
            var sefer = await IrsaliyeIdAsync(options, aracId, soforId, (s1, 10m), (s2, 5m), (s3, 5m), (s4, 5m));
            Assert.Equal(0, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);

            // 10 → 6 mutlak düzeltme (Grid ürünler ekranından, sefersiz): kalem azalır, revizyon 1, numarasız bilgi logu.
            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();
            Basarili(await TekilSevkAsync(options, s1, 6m, logger: logger));
            Assert.Equal(1, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);
            var bilgi = Assert.Single(logger.Kayitlar, k => k.Seviye == LogLevel.Information);
            Assert.Contains($"sefer {sefer}", bilgi.Mesaj);
            Assert.Contains("yeni revizyon 1", bilgi.Mesaj);

            // Gelmedi ve Grid sıfırlama: kayıt geri alınır, her biri bir revizyon.
            Basarili(await GridDurumAsync(options, s2, GridDurum.Gelmedi));
            Assert.Equal(2, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);
            Basarili(await GridSifirlaAsync(options, s3));
            Assert.Equal(3, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);

            // Teslim dağıtımı içerik değildir: 3K Tam Geldi revizyon değiştirmez.
            Basarili(await UcKAsync(options, s1, UcKDurum.TamGeldi, null));
            Assert.Equal(3, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);

            // Satır silme (kapatıcı) teslimsiz kaydı geri alır: revizyon 4.
            Basarili(await CekiSatirSilAsync(options, [s4.SatirId]));
            Assert.Equal(4, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);
            // İçerik revizyonları ek değildir: "Rev. N ekleri" listesi boş.
            Assert.Empty((await DetayAsync(options, sefer)).EkRevizyonlari);

            // İrsaliye modeli: gövdede yalnız s1 (6, teslim alındı); geri alınanlar bölümünde s2, s3, s4 (son miktarlarıyla).
            // Kayıtlar irsaliyeyle aynı işlemde yazıldığı için (revizyon 0) kesimde sayılır.
            await using (var db = new AppDbContext(options))
            {
                var belge = await RaporServisi(db, NullLogger<GridSeferRaporService>.Instance).IrsaliyeAsync(sefer, ProjeGorunurlukKapsami.Tumu, Ct);
                Assert.Equal(4, belge.IrsaliyeRevizyonNo);
                var kalem = Assert.Single(belge.Kalemler);
                Assert.Equal((s1.SatirId, 6m), (kalem.CekiSatiriId!.Value, kalem.Miktar));
                Assert.Equal(["B-2", "B-3", "B-4"], belge.GeriAlinanlar.Select(k => k.BarkodNo));
                Assert.All(belge.GeriAlinanlar, k => Assert.Equal((5m, GridSevkKaydiDurum.GeriAlindi), (k.Miktar, k.Durum)));
            }

            // Proje silme (toplu kapatma) başka bir irsaliyeyi de revize eder.
            var ikinci = await IrsaliyeIdAsync(options, aracId, soforId, (await SatirAsync(options, ProjeB, 1), 10m));
            var silmeLogu = new ToplayanLogger<ProjeSilmeService>();
            await using (var db = new AppDbContext(options))
            {
                var silme = new ProjeSilmeService(db, new SahaTamamlamaService(db), new SahaAktarimSilmeKorumaService(db),
                    new SessizBildirim(), silmeLogu, Kullanici);
                Assert.True(await silme.SilAsync(ProjeB, Ct));
            }
            // Revizyon izi silen kullanıcıyı yazar.
            Assert.Contains(silmeLogu.Kayitlar, k => k.Seviye == LogLevel.Information && k.Mesaj.Contains($"sefer {ikinci}") &&
                                                     k.Mesaj.Contains("kullanıcı 7"));
            await using (var db = new AppDbContext(options))
            {
                var revize = await SeferServisi(db).DetayAsync(ikinci, TumKalemler, Ct);
                Assert.Equal((1, 0), (revize.IrsaliyeRevizyonNo, revize.KalemSayisi));
                var belge = await RaporServisi(db, NullLogger<GridSeferRaporService>.Instance).IrsaliyeAsync(ikinci, ProjeGorunurlukKapsami.Tumu, Ct);
                Assert.Equal(("PA-501", 10m), (Assert.Single(belge.GeriAlinanlar).ProjeNo, belge.GeriAlinanlar[0].Miktar));
            }
        });
    }

    /// <summary>501 satırın (iki parça: 500 + 1) partisi aynı commit'te temizlenir: tek uzlaştırmada revizyon tam +1, tek bilgi logu.</summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_BesYuzBirSatirTekUzlastirma_IcerikRevizyonuTamBirArtar()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var sefer = await IrsaliyeIdAsync(options, aracId, soforId, (await SatirAsync(options, ProjeA, 1), 10m));

            var satirlar = Enumerable.Range(0, GridSevkKaydiUzlastirici.ParcaBoyutu + 1).Select(i => new CekiSatiri
            {
                CekiId = ProjeA, SiraNo = 1000 + i, BarkodNo = $"T-{i}", Aciklama = "Ürün", IstenenAdet = 1, BirimId = (int)Birim.Adet
            }).ToList();
            await using (var db = new AppDbContext(options))
            {
                db.CekiSatirlari.AddRange(satirlar);
                await db.SaveChangesAsync();
                // Satırlar aynı irsaliyede (parti 1, revizyon 0); sonra parti temizlenir (Gelmedi benzeri).
                db.GridSevkKayitlari.AddRange(satirlar.Select(s => new GridSevkKaydi
                {
                    GridSeferiId = sefer, CekiSatiriId = s.Id, ProjeId = ProjeA, ProjeNo = "PA-500", ProjeTipiId = (int)ProjeTipi.Normal,
                    BarkodNo = s.BarkodNo, UrunAciklama = "Ürün", SandikNo = "1", BirimId = (int)Birim.Adet, PartiNo = 1,
                    PartiTuru = GridSevkPartiTuru.IlkSevk, Miktar = 1m, Durum = GridSevkKaydiDurum.Yolda, SevkTarihi = TurkeyTime.Now,
                    EklendigiRevizyonNo = 0
                }));
                await db.SaveChangesAsync();
            }
            var bekliyor = (int)UcKDurum.Bekliyor;
            var ipucu = GridSevkIpucu.Degismedi(new(null, null, null, bekliyor, 0m));
            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();
            await GridSevkKaydiUzlastirici.UzlastirAsync(await BaglantiAsync(options), satirlar.ToDictionary(s => s.Id, _ => ipucu), Kullanici, logger, Ct);

            var detay = await DetayAsync(options, sefer);
            Assert.Equal((1, 1), (detay.IrsaliyeRevizyonNo, detay.KalemSayisi));
            Assert.Equal(501, detay.Kayitlar.Count(k => k.Durum == GridSevkKaydiDurum.GeriAlindi));
            // Revizyon logu yalnız ilk parçada (tek artış).
            Assert.Single(logger.Kayitlar, k => k.Seviye == LogLevel.Information);
        });
    }

    /// <summary>
    /// Aynı irsaliyesiz kaydı aynı anda bağlayan iki irsaliye: kayıt tablosu kilidiyle sıraya girer, biri kazanır, öteki 409
    /// (hiçbir şey yazmaz). Verilen irsaliye numaraları benzersizdir.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_EsZamanliIrsaliyeler_AyniKaydiBaglayanBiriKazanir_NumaralarBenzersiz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var numaralar = new List<string>();
            for (var tur = 0; tur < 5; tur++)
            {
                var satir = await SatirAsync(options, ProjeA, 100 + tur);
                Basarili(await TekilSevkAsync(options, satir, 10m));
                var kayit = (await KayitlarAsync(options, satir.SatirId)).Single().Id;

                var sonuclar = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
                {
                    try
                    {
                        var sonuc = await IrsaliyeAsync(options, aracId, soforId, [], [kayit]);
                        return (Kod: sonuc.IsSuccess ? (int?)null : sonuc.StatusCode, Sefer: sonuc.Value);
                    }
                    catch (IsKuraliException ex)
                    {
                        return (Kod: (int?)ex.StatusCode, Sefer: (GridSeferDetayi?)null);
                    }
                }));
                var kazanan = Assert.Single(sonuclar, x => x.Kod is null);
                Assert.Equal(409, Assert.Single(sonuclar, x => x.Kod is not null).Kod);
                Assert.Equal((int?)kazanan.Sefer!.Id, (await KayitlarAsync(options, satir.SatirId)).Single().GridSeferiId);
                numaralar.Add(kazanan.Sefer.IrsaliyeNo!);
            }
            Assert.Equal(5, numaralar.Distinct().Count());
            Assert.Equal(5, await SeferSayisiAsync(options));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_EsZamanliNumaraCakismasi_409_HicbirSeyYazilmaz_TekrarBasarili()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var yil = TurkeyTime.Now.Year;
            await using (var db = new AppDbContext(options))
                await EskiSeferlerEkleAsync(db, aracId, soforId, 1);
            var satir = await SatirAsync(options, ProjeA, 1);
            Basarili(await GridDurumAsync(options, satir, GridDurum.TamGeldi));
            var once = await SayaclarAsync(options, satir.SatirId);

            // Başka bir işlem ilk irsaliye numarasını yazmış ama commit etmemiş: irsaliye aynı numarayı okur, benzersiz indekste
            // bekler; öteki commit edince 409 alır ve hiçbir şey yazmaz.
            await using var tutucu = new NpgsqlConnection(await BaglantiAsync(options));
            await tutucu.OpenAsync();
            await using var tx = await tutucu.BeginTransactionAsync();
            await using (var komut = new NpgsqlCommand(
                             """UPDATE "GridSeferleri" SET "Durum" = 2, "CikisTarihi" = now(), "IrsaliyeNo" = @no, "IrsaliyeTarihi" = now() WHERE "SeferNo" = 'GS-1999-000001'""",
                             tutucu, tx))
            {
                komut.Parameters.AddWithValue("no", GridIrsaliyeKurali.IrsaliyeNo(yil, 1));
                await komut.ExecuteNonQueryAsync();
            }

            var irsaliye = Task.Run(async () =>
            {
                try
                {
                    var sonuc = await IrsaliyeAsync(options, aracId, soforId, [(satir, 10m)]);
                    return sonuc.IsSuccess ? (int?)null : sonuc.StatusCode;
                }
                catch (IsKuraliException ex)
                {
                    return ex.StatusCode;
                }
            });
            await KilitBeklenenAsync(options);
            await tx.CommitAsync();

            Assert.Equal(409, await irsaliye);
            Assert.Equal(once, await SayaclarAsync(options, satir.SatirId));
            Assert.Empty(await KayitlarAsync(options, satir.SatirId));
            Assert.Equal(1, await SeferSayisiAsync(options));

            // Tekrar denemede sıradaki numara verilir.
            var tekrar = await IrsaliyeAsync(options, aracId, soforId, [(satir, 10m)]);
            Assert.Equal(GridIrsaliyeKurali.IrsaliyeNo(yil, 2), tekrar.Value!.IrsaliyeNo);
        });
    }

    /// <summary>
    /// Betik 44'ün geçişi: etkin kaydı olan Yükleniyor sefer Yolda olur ve irsaliye numarası alır; kaydı olmayan ya da yalnız
    /// geri alınmış kaydı olan Yükleniyor sefer İptal olur; kesimde girmiş kayıtların eklendiği revizyonu 0, sonradan eklenmiş
    /// kaydınki boş kalır. Tekrar çalıştırma hiçbir şeyi değiştirmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik44_YukleniyorSeferGecisi_EklendigiRevizyon_TekrarDegistirmez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var yil = TurkeyTime.Now.Year;
            await using var db = new AppDbContext(options);
            // Faz 3 verisi: kısıt eski tanımla; sefer 1 Yolda (IRS-yil-1), 2 Yükleniyor + etkin kayıt, 3 Yükleniyor kayıtsız,
            // 4 Yükleniyor + yalnız geri alınmış kayıt.
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "GridSeferleri" DROP CONSTRAINT "CK_GridSeferleri_Irsaliye";""");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "GridSeferleri" ("SeferNo", "Durum", "AracId", "SoforId", "AracPlaka", "SoforAdSoyad", "CikisTarihi", "IrsaliyeNo", "IrsaliyeTarihi", "CreatedDate")
                VALUES ('GS-T-1', 2, {aracId}, {soforId}, '34ABC123', 'Deneme Şoför', now(), {GridIrsaliyeKurali.IrsaliyeNo(yil, 1)}, now(), now()),
                       ('GS-T-2', 1, {aracId}, {soforId}, '34ABC123', 'Deneme Şoför', NULL, NULL, NULL, now()),
                       ('GS-T-3', 1, {aracId}, {soforId}, '34ABC123', 'Deneme Şoför', NULL, NULL, NULL, now()),
                       ('GS-T-4', 1, {aracId}, {soforId}, '34ABC123', 'Deneme Şoför', NULL, NULL, NULL, now())
                """);
            var seferler = await db.GridSeferleri.AsNoTracking().ToDictionaryAsync(s => s.SeferNo, s => s.Id);
            async Task KayitAsync(string sefer, GridSevkKaydiDurum durum, bool sonradan) =>
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "GridSevkKayitlari" ("GridSeferiId", "ProjeNo", "ProjeTipiId", "BarkodNo", "UrunAciklama", "SandikNo", "BirimId",
                        "PartiNo", "PartiTuru", "Miktar", "TeslimAlinanMiktar", "Durum", "SevkTarihi", "CreatedDate", "IrsaliyeSonrasiEklendi", "SefereEklenmeTarihi")
                    VALUES ({seferler[sefer]}, 'PA-500', 1, 'B', 'Ürün', '1', 1, 1, 1, 5, 0, {(int)durum}, now(), now(), {sonradan}, {(sonradan ? (DateTime?)TurkeyTime.Now : null)})
                    """);
            await KayitAsync("GS-T-1", GridSevkKaydiDurum.Yolda, false);
            await KayitAsync("GS-T-1", GridSevkKaydiDurum.Yolda, true);
            await KayitAsync("GS-T-2", GridSevkKaydiDurum.Yolda, false);
            await KayitAsync("GS-T-4", GridSevkKaydiDurum.GeriAlindi, false);

            await CanliyaAlimBetikleriTests.CalistirAsync(db, "uygulandi/2026-12/20261203_01_Grid_Irsaliye_Sahadan.sql");
            async Task<List<(string, GridSeferDurum, string?, string?)>> DurumAsync() =>
                (await db.GridSeferleri.AsNoTracking().OrderBy(s => s.SeferNo).ToListAsync())
                .Select(s => (s.SeferNo, s.Durum, s.IrsaliyeNo, s.IptalGerekcesi)).ToList();
            var durum = await DurumAsync();
            Assert.Equal(
                [("GS-T-1", GridSeferDurum.Yolda, (string?)GridIrsaliyeKurali.IrsaliyeNo(yil, 1), (string?)null),
                 ("GS-T-2", GridSeferDurum.Yolda, GridIrsaliyeKurali.IrsaliyeNo(yil, 2), null),
                 ("GS-T-3", GridSeferDurum.Iptal, null, "Faz 5 geçişi: manuel sefer kaldırıldı"),
                 ("GS-T-4", GridSeferDurum.Iptal, null, "Faz 5 geçişi: manuel sefer kaldırıldı")],
                durum);
            async Task<List<(int, bool, int?)>> KayitDurumuAsync() =>
                (await db.GridSevkKayitlari.AsNoTracking().OrderBy(k => k.Id).ToListAsync())
                .Select(k => (k.GridSeferiId!.Value, k.IrsaliyeSonrasiEklendi, k.EklendigiRevizyonNo)).ToList();
            var kayitlar = await KayitDurumuAsync();
            Assert.Equal(
                [(seferler["GS-T-1"], false, (int?)0), (seferler["GS-T-1"], true, null), (seferler["GS-T-2"], false, 0), (seferler["GS-T-4"], false, null)],
                kayitlar);
            // Yeni kısıt: yolda sefer numarasız olamaz.
            await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"""UPDATE "GridSeferleri" SET "IrsaliyeNo" = NULL, "IrsaliyeTarihi" = NULL WHERE "Id" = {seferler["GS-T-1"]}"""));

            await CanliyaAlimBetikleriTests.CalistirAsync(db, "uygulandi/2026-12/20261203_01_Grid_Irsaliye_Sahadan.sql");
            Assert.Equal(durum, await DurumAsync());
            Assert.Equal(kayitlar, await KayitDurumuAsync());
        });
    }

    private static async Task<string> BaglantiAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        return db.Database.GetConnectionString()!;
    }

    /// <summary>Test veritabanında kilit bekleyen bir oturum görünene kadar bekler (en çok 10 sn).</summary>
    private static async Task KilitBeklenenAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        for (var i = 0; i < 100; i++)
        {
            var bekleyen = (await db.Database.SqlQueryRaw<int>(
                """SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'""")
                .ToListAsync()).Single();
            if (bekleyen > 0)
                return;
            await Task.Delay(100);
        }
        Assert.Fail("İrsaliye numara kilidinde beklemeye girmedi.");
    }
}
