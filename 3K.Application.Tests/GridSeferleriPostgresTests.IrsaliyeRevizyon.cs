using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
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
/// Grid Nakliye Faz 3 denetim sonrası kararları, gerçek PostgreSQL ile: kesilmiş irsaliye her içerik değişikliğinde
/// (azalış, Gelmedi, Grid sıfırlama, satır ve proje silme) uzlaştırma/kapatma başına bir revizyon alır; teslim dağıtımı
/// revizyon değildir; irsaliyede "kesildikten sonra geri alınan kalemler" bölümü. 501 satırlık tek uzlaştırmada revizyon
/// tam +1. Aynı kaydın iki sefere eşzamanlı bağlanmasında yalnız biri kazanır. Eşzamanlı yola çıkışta numara çakışması
/// belirleyici olarak 409 ve mesajıyla döner. Veriler uydurmadır.
/// </summary>
public sealed partial class GridSeferleriPostgresTests
{
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_YoldaIrsaliye_AzalisGeriAlmaSilme_RevizyonArtar_TeslimArtirmaz_GeriAlinanlarBolumu()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var sefer = await SeferAcAsync(options, aracId, soforId);
            var s1 = await SatirAsync(options, ProjeA, 1);
            var s2 = await SatirAsync(options, ProjeA, 2);
            var s3 = await SatirAsync(options, ProjeA, 3);
            var s4 = await SatirAsync(options, ProjeA, 4);
            Basarili(await TekilSevkAsync(options, s1, 10m, sefer));
            foreach (var satir in new[] { s2, s3, s4 })
                Basarili(await TekilSevkAsync(options, satir, 5m, sefer));
            Assert.Equal(0, (await YolaCikarAsync(options, sefer)).IrsaliyeRevizyonNo);

            // 10 → 6 mutlak düzeltme (sevk dışı satır; sefer seçilmeden): kalem azalır, revizyon 1, numarasız bilgi logu.
            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();
            Basarili(await TekilSevkAsync(options, s1, 6m, null, logger: logger));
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

            // İrsaliye modeli: gövdede yalnız s1 (6, teslim alındı); geri alınanlar bölümünde s2, s3, s4 (son miktarlarıyla).
            await using (var db = new AppDbContext(options))
            {
                var belge = await RaporServisi(db, NullLogger<GridSeferRaporService>.Instance).IrsaliyeAsync(sefer, Ct);
                Assert.Equal(4, belge.IrsaliyeRevizyonNo);
                var kalem = Assert.Single(belge.Kalemler);
                Assert.Equal((s1.SatirId, 6m), (kalem.CekiSatiriId!.Value, kalem.Miktar));
                Assert.Equal(["B-2", "B-3", "B-4"], belge.GeriAlinanlar.Select(k => k.BarkodNo));
                Assert.All(belge.GeriAlinanlar, k => Assert.Equal((5m, GridSevkKaydiDurum.GeriAlindi), (k.Miktar, k.Durum)));
            }

            // Proje silme (toplu kapatma) yola çıkmış başka seferin irsaliyesini de revize eder.
            var ikinci = await SeferAcAsync(options, aracId, soforId);
            Basarili(await TekilSevkAsync(options, await SatirAsync(options, ProjeB, 1), 10m, ikinci));
            await YolaCikarAsync(options, ikinci);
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
                var revize = await SeferServisi(db).DetayAsync(ikinci, TumTipler, Ct);
                Assert.Equal((1, 0), (revize.IrsaliyeRevizyonNo, revize.KalemSayisi));
                var belge = await RaporServisi(db, NullLogger<GridSeferRaporService>.Instance).IrsaliyeAsync(ikinci, Ct);
                Assert.Equal(("PA-501", 10m), (Assert.Single(belge.GeriAlinanlar).ProjeNo, belge.GeriAlinanlar[0].Miktar));
            }
        });
    }

    /// <summary>
    /// Kesimden önce geri alınmış kayıt (aynı partide azalış), partisi kesimden sonra kapanınca (Gelmedi) yazılsa da
    /// irsaliyenin "geri alınan kalemler" bölümüne girmez; kesimden sonra geri alınan kayıt girer. Seçim geri alma anına
    /// (<c>GeriAlinmaTarihi</c>) bakar, son yazım anına değil.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KesimOncesiGeriAlinan_PartisiKesimSonrasiKapansaDa_GeriAlinanlarBolumundeYok()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var sefer = await SeferAcAsync(options, aracId, soforId);
            var satir = await SatirAsync(options, ProjeA, 1);
            // Aynı parti: 6 (A) + 4 (B) = 10, sonra 4'e düzeltme → B geri alınır (kesimden önce), A 4'e iner.
            Basarili(await TekilSevkAsync(options, satir, 6m, sefer));
            Basarili(await TekilSevkAsync(options, satir, 10m, sefer));
            Basarili(await TekilSevkAsync(options, satir, 4m, null));
            var once = await KayitlarAsync(options, satir.SatirId);
            Assert.Equal([(4m, GridSevkKaydiDurum.Yolda), (4m, GridSevkKaydiDurum.GeriAlindi)], once.Select(k => (k.Miktar, k.Durum)));
            var bGeriAlinma = once[1].GeriAlinmaTarihi;
            Assert.NotNull(bGeriAlinma);
            Assert.Null(once[0].GeriAlinmaTarihi);
            var cikis = await YolaCikarAsync(options, sefer);

            // Kesimden sonra Gelmedi: parti temizlenir, A geri alınır; B'nin yalnız parti kapanışı yazılır (geri alma anı aynı).
            Basarili(await GridDurumAsync(options, satir, GridDurum.Gelmedi));
            var sonra = await KayitlarAsync(options, satir.SatirId);
            Assert.All(sonra, k => Assert.Equal((GridSevkKaydiDurum.GeriAlindi, true), (k.Durum, k.PartiKapandi)));
            Assert.Equal(bGeriAlinma, sonra[1].GeriAlinmaTarihi);
            Assert.True(sonra[1].UpdatedDate > cikis.IrsaliyeTarihi);
            Assert.True(sonra[0].GeriAlinmaTarihi > cikis.IrsaliyeTarihi);

            await using var db = new AppDbContext(options);
            var belge = await RaporServisi(db, NullLogger<GridSeferRaporService>.Instance).IrsaliyeAsync(sefer, Ct);
            Assert.Empty(belge.Kalemler);
            Assert.Equal([(once[0].Id, 4m)], belge.GeriAlinanlar.Select(k => (k.KayitId, k.Miktar)));
            Assert.Equal(1, belge.IrsaliyeRevizyonNo);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_BesYuzBirSatirTekUzlastirma_YoldaSefereEk_RevizyonTamBirArtar()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var sefer = await SeferAcAsync(options, aracId, soforId);
            Basarili(await TekilSevkAsync(options, await SatirAsync(options, ProjeA, 1), 10m, sefer));
            await YolaCikarAsync(options, sefer);

            // 501 satır (iki parça: 500 + 1) aynı yola çıkmış sefere tek uzlaştırmada eklenir.
            var satirlar = Enumerable.Range(0, GridSevkKaydiUzlastirici.ParcaBoyutu + 1).Select(i => new CekiSatiri
            {
                CekiId = ProjeA, SiraNo = 1000 + i, BarkodNo = $"T-{i}", Aciklama = "Ürün", IstenenAdet = 1, BirimId = (int)Birim.Adet,
                GridSevkMiktari = 1m
            }).ToList();
            await using (var db = new AppDbContext(options))
            {
                db.CekiSatirlari.AddRange(satirlar);
                await db.SaveChangesAsync();
            }
            var bekliyor = (int)UcKDurum.Bekliyor;
            var ipucu = GridSevkIpucu.Yakala(new(null, null, null, bekliyor, 0m), new(1m, null, null, bekliyor, 0m), GridSevkPartiTuru.IlkSevk, sefer);
            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();
            await GridSevkKaydiUzlastirici.UzlastirAsync(await BaglantiAsync(options), satirlar.ToDictionary(s => s.Id, _ => ipucu), Kullanici, logger, Ct);

            var detay = await DetayAsync(options, sefer);
            Assert.Equal((1, 502), (detay.IrsaliyeRevizyonNo, detay.KalemSayisi));
            Assert.Equal(501, detay.Kayitlar.Count(k => k.IrsaliyeSonrasiEklendi));
            // Revizyon logu yalnız ilk parçada (tek artış).
            Assert.Single(logger.Kayitlar, k => k.Seviye == LogLevel.Information);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_AyniKayitIkiSefereEsZamanliBaglanir_BiriKazanir_Oteki409()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            for (var tur = 0; tur < 5; tur++)
            {
                var satir = await SatirAsync(options, ProjeA, 100 + tur);
                Basarili(await TekilSevkAsync(options, satir, 10m, null));
                var kayit = (await KayitlarAsync(options, satir.SatirId)).Single().Id;
                var seferler = new[] { await SeferAcAsync(options, aracId, soforId), await SeferAcAsync(options, aracId, soforId) };
                var surumler = new List<uint>();
                foreach (var s in seferler)
                    surumler.Add((await DetayAsync(options, s)).Version);

                var sonuclar = await Task.WhenAll(seferler.Select(async (s, i) =>
                {
                    await using var db = new AppDbContext(options);
                    try
                    {
                        await SeferServisi(db).KayitBaglaAsync(s, [kayit], surumler[i], TumTipler, Ct);
                        return (Sefer: s, Kod: (int?)null, Mesaj: (string?)null);
                    }
                    catch (IsKuraliException ex)
                    {
                        return (Sefer: s, Kod: (int?)ex.StatusCode, Mesaj: ex.Message);
                    }
                }));
                var kazanan = Assert.Single(sonuclar, x => x.Kod is null);
                var kaybeden = Assert.Single(sonuclar, x => x.Kod is not null);
                Assert.Equal((409, GridIrsaliyeKurali.BaglanmisKayitMesaji), (kaybeden.Kod!.Value, kaybeden.Mesaj));
                Assert.Equal((int?)kazanan.Sefer, (await KayitlarAsync(options, satir.SatirId)).Single().GridSeferiId);
            }
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_EsZamanliYolaCikis_NumaraCakismasiBelirleyici409_SeferYukleniyorKalir_TekrarBasarili()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var yil = TurkeyTime.Now.Year;
            var tutan = await SeferAcAsync(options, aracId, soforId);
            var sefer = await SeferAcAsync(options, aracId, soforId);
            Basarili(await TekilSevkAsync(options, await SatirAsync(options, ProjeA, 1), 10m, sefer));
            var detay = await DetayAsync(options, sefer);

            // Başka bir işlem ilk numarayı yazmış ama henüz commit etmemiş: yola çıkış aynı numarayı okur, benzersiz indekste
            // bekler; öteki commit edince 409 ve numara çakışması mesajı alır, sefer yüklenmeye devam eder.
            await using var tutucu = new NpgsqlConnection(await BaglantiAsync(options));
            await tutucu.OpenAsync();
            await using var tx = await tutucu.BeginTransactionAsync();
            await using (var komut = new NpgsqlCommand(
                             """UPDATE "GridSeferleri" SET "Durum" = 2, "CikisTarihi" = now(), "IrsaliyeNo" = @no, "IrsaliyeTarihi" = now() WHERE "Id" = @id""",
                             tutucu, tx))
            {
                komut.Parameters.AddWithValue("no", GridIrsaliyeKurali.IrsaliyeNo(yil, 1));
                komut.Parameters.AddWithValue("id", tutan);
                await komut.ExecuteNonQueryAsync();
            }

            var cikis = Task.Run(async () =>
            {
                await using var db = new AppDbContext(options);
                return await SeferServisi(db).YolaCiktiAsync(sefer, detay.Version, detay.KalemSayisi, detay.ToplamMiktar, TumTipler, Ct);
            });
            await KilitBeklenenAsync(options);
            await tx.CommitAsync();

            var hata = await Assert.ThrowsAsync<IsKuraliException>(() => cikis);
            Assert.Equal((409, GridIrsaliyeKurali.IrsaliyeNoCakismasiMesaji), Hata(hata));
            var kalan = await DetayAsync(options, sefer);
            Assert.Equal((GridSeferDurum.Yukleniyor, (string?)null), (kalan.Durum, kalan.IrsaliyeNo));

            // Tekrar denemede sıradaki numara verilir.
            Assert.Equal(GridIrsaliyeKurali.IrsaliyeNo(yil, 2), (await YolaCikarAsync(options, sefer)).IrsaliyeNo);
        });
    }

    /// <summary>Test veritabanında kilit bekleyen bir oturum görünene kadar bekler (en çok 10 sn).</summary>
    private static async Task KilitBeklenenAsync(Microsoft.EntityFrameworkCore.DbContextOptions<AppDbContext> options)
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
        Assert.Fail("Yola çıkış numara kilidinde beklemeye girmedi.");
    }
}
