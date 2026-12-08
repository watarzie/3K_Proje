using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using _3K.Application.Common;
using _3K.Application.Features.AmbalajIslemleri;
using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Application.Features.AmbalajIslemleri.Commands;
using _3K.Application.Features.AmbalajIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Constants;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;

namespace _3K.Application.Tests;

public sealed class AmbalajUretimV2PostgresTests
{
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task PlanlamaOngorusu_SecimOncesi_SqlSayfalamaylaTutarlidir()
    {
        await WithDatabase(async options =>
        {
            await using var ctx = new AppDbContext(options);
            ctx.Projeler.AddRange(new Proje { Id = 11, ProjeNo = "TEST-11" },
                new Proje { Id = 12, ProjeNo = "TEST-12" });
            ctx.Sandiklar.AddRange(new Sandik { Id = 11, ProjeId = 11, SandikNo = "1", Ad = "Radyatör",
                Boy = 1800, En = 900, Yukseklik = 800 },
                new Sandik { Id = 12, ProjeId = 12, SandikNo = "1", Ad = "Radyatör",
                    Boy = 1800, En = 900, Yukseklik = 800 });
            ctx.Set<AmbalajUretimKaydi>().AddRange(
                new AmbalajUretimKaydi { Id = 11, ProjeId = 11, KaynakKayitId = 11,
                    Boy = 1800, En = 900, Yukseklik = 800,
                    HesaplananToplamM3 = 7m, M3Override = 2m, AmbalajaDahil = true, UretimeAlindi = false },
                new AmbalajUretimKaydi { Id = 12, ProjeId = 12, KaynakKayitId = 12,
                    Boy = 1800, En = 900, Yukseklik = 800,
                    HesaplananToplamM3 = 3m, AmbalajaDahil = true, UretimeAlindi = true,
                    UretimDurumu = AmbalajUretimDurumu.Tamamlandi });
            await ctx.SaveChangesAsync();
            ctx.ChangeTracker.Clear();
            using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
            var handler = new GetAmbalajPlanlamaProjeleriQueryHandler(uow, new EntityFrameworkReadQueryExecutor());
            var firstPage = await handler.Handle(new() { PageSize = 1, PageNumber = 1 }, default);
            var secondPage = await handler.Handle(new() { PageSize = 1, PageNumber = 2 }, default);
            Assert.True(firstPage.IsSuccess);
            Assert.Equal(5m, firstPage.Value!.FilteredSummary!.ToplamHacimM3);
            Assert.Equal(5m, secondPage.Value!.FilteredSummary!.ToplamHacimM3);
            Assert.Equal(2m, Assert.Single(secondPage.Value.Items).ProjeSandiklariHacimM3);
            Assert.Equal(0m, Assert.Single(secondPage.Value.Items).UretimHacimM3);
            Assert.Empty(ctx.ChangeTracker.Entries());
            Assert.Empty(await ctx.Set<AmbalajUretimFormuSurumu>().ToListAsync());
            Assert.Empty(await ctx.Set<AmbalajUretimHareketi>().ToListAsync());
        });
    }

    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task ProjeListesi_UretimDurumuFiltresi_BekleyenVeUretimdeProjeleriAyirir()
    {
        await WithDatabase(async options =>
        {
            await using var ctx = new AppDbContext(options);
            ctx.Projeler.AddRange(new Proje { Id = 31, ProjeNo = "BEKLEYEN" }, new Proje { Id = 32, ProjeNo = "URETIMDE" },
                new Proje { Id = 33, ProjeNo = "TAMAM" });
            AmbalajUretimKaydi Kayit(int id, int projeId, AmbalajUretimDurumu durum) => new()
            {
                Id = id, ProjeId = projeId, KaynakKayitId = id, SandikNo = id.ToString(), Boy = 1000, En = 800, Yukseklik = 600,
                AmbalajaDahil = true, UretimDurumu = durum
            };
            ctx.Set<AmbalajUretimKaydi>().AddRange(
                Kayit(311, 31, AmbalajUretimDurumu.Planlandi), Kayit(312, 31, AmbalajUretimDurumu.Planlandi),
                Kayit(321, 32, AmbalajUretimDurumu.Tamamlandi), Kayit(322, 32, AmbalajUretimDurumu.Planlandi),
                Kayit(331, 33, AmbalajUretimDurumu.Tamamlandi));
            await ctx.SaveChangesAsync();
            ctx.ChangeTracker.Clear();
            using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
            var handler = new GetAmbalajPlanlamaProjeleriQueryHandler(uow, new EntityFrameworkReadQueryExecutor());
            async Task<int[]> Projeler(int? durum) => (await handler.Handle(new() { Tamamlanan = false, UretimDurumu = durum }, default))
                .Value!.Items.Select(x => x.ProjeId).Order().ToArray();
            Assert.Equal(new[] { 31, 32 }, await Projeler(null));
            Assert.Equal(new[] { 31 }, await Projeler(1));
            Assert.Equal(new[] { 32 }, await Projeler(2));
        });
    }

    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task Form_AyniAnahtarParalelRetry_TekSurumVeTekDurumGecisi()
    {
        await WithDatabase(async options =>
        {
            var request = new AmbalajFormOlusturCommand { KayitIdleri = [1], IdempotencyAnahtari = Guid.NewGuid() };
            async Task<int> Create()
            {
                await using var ctx = new AppDbContext(options);
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var result = await Handler(ctx, uow).Handle(request, default);
                Assert.True(result.IsSuccess, result.Error?.Message);
                return result.Value!.Id;
            }
            var ids = await Task.WhenAll(Create(), Create());
            Assert.Equal(ids[0], ids[1]);
            await using var verify = new AppDbContext(options);
            Assert.Single(await verify.Set<AmbalajUretimFormuSurumu>().ToListAsync());
            Assert.Single(await verify.Set<AmbalajUretimFormuKaydi>().ToListAsync());
            Assert.Equal(AmbalajUretimDurumu.Uretimde, (await verify.Set<AmbalajUretimKaydi>().SingleAsync()).UretimDurumu);
            Assert.Single(await verify.Set<AmbalajUretimHareketi>().Where(x => x.AlanAdi == "UretimDurumu").ToListAsync());
            Assert.DoesNotContain("\"NetM3\":0", (await verify.Set<AmbalajUretimFormuSurumu>().SingleAsync()).SnapshotJson);
        });
    }

    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task Form_FinansHatasi_SnapshotSecimAuditAtomikRollback()
    {
        await WithDatabase(async options =>
        {
            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                await Assert.ThrowsAsync<InvalidOperationException>(() => Handler(ctx, uow, fail: true).Handle(
                    new() { KayitIdleri = [1], IdempotencyAnahtari = Guid.NewGuid() }, default));
            }
            await using var verify = new AppDbContext(options);
            var record = await verify.Set<AmbalajUretimKaydi>().SingleAsync();
            Assert.False(record.UretimeAlindi); Assert.False(record.KaynakSenkronizasyonuKilitliMi);
            Assert.Equal(AmbalajUretimDurumu.Planlandi, record.UretimDurumu);
            Assert.Empty(await verify.Set<AmbalajUretimFormuSurumu>().ToListAsync());
            Assert.Empty(await verify.Set<AmbalajUretimFormuKaydi>().ToListAsync());
            Assert.Empty(await verify.Set<AmbalajUretimHareketi>().ToListAsync());
        });
    }

    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task Form_XminEskiYazmayiReddeder_VeSnapshotBaglantisiFizikselSilmeyiEngeller()
    {
        await WithDatabase(async options =>
        {
            await using var oldContext = new AppDbContext(options);
            var old = await oldContext.Set<AmbalajUretimKaydi>().SingleAsync();
            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                Assert.True((await Handler(ctx, uow).Handle(new() { KayitIdleri = [1], IdempotencyAnahtari = Guid.NewGuid() }, default)).IsSuccess);
            }
            old.Adet = 99;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => oldContext.SaveChangesAsync());
            await using var deleteContext = new AppDbContext(options);
            deleteContext.Remove(await deleteContext.Set<AmbalajUretimKaydi>().SingleAsync());
            var exception = await Assert.ThrowsAsync<DbUpdateException>(() => deleteContext.SaveChangesAsync());
            Assert.Contains(((PostgresException)exception.InnerException!).SqlState,
                new[] { PostgresErrorCodes.ForeignKeyViolation, PostgresErrorCodes.RestrictViolation });
            await using var verify = new AppDbContext(options);
            Assert.Single(await verify.Set<AmbalajUretimFormuSurumu>().ToListAsync());
            Assert.Single(await verify.Set<AmbalajUretimKaydi>().ToListAsync());
        });
    }

    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task Form_PlanKaydedilmedenKaynakSandiklarla_KayitlariSenkronizeEderVeOlusturur()
    {
        // Sıfırlamadan sonra plan kaydedilmemiş proje: kayıtlar form isteğindeki senkronizasyonla oluşur ve aynı
        // DbContext tarafından izlenir; form bu kayıtları ikinci bir örnekle yeniden izlemeye çalışmamalıdır.
        await WithDatabase(async options =>
        {
            await using (var seed = new AppDbContext(options))
            {
                seed.Projeler.Add(new Proje { Id = 20, ProjeNo = "PA-20" });
                seed.Sandiklar.AddRange(
                    new Sandik { Id = 201, ProjeId = 20, SandikNo = "1", Ad = "Radyatör", Boy = 1800, En = 900, Yukseklik = 800 },
                    new Sandik { Id = 202, ProjeId = 20, SandikNo = "2", Ad = "Fan", Boy = 1200, En = 800, Yukseklik = 700 });
                await seed.SaveChangesAsync();
                // Ortak kurulum kaydı elle kimlik aldığı için kimlik dizisi ilerletilir; senkronizasyon yeni kayıt ekler.
                await seed.Database.ExecuteSqlRawAsync(
                    "SELECT setval(pg_get_serial_sequence('\"AmbalajUretimKayitlari\"', 'Id'), (SELECT MAX(\"Id\") FROM \"AmbalajUretimKayitlari\"))");
            }
            int formId;
            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var sync = new AmbalajKaynakSenkronizasyonService(uow, new Finans(false));
                var handler = new AmbalajFormOlusturCommandHandler(uow, new User(), new Finans(false), sync,
                    new AmbalajFormIslemKilidi(ctx));
                var result = await handler.Handle(new()
                {
                    ProjeId = 20, KaynakSandikIdleri = [202, 201], FinansTarihi = new DateTime(2026, 9, 30),
                    IdempotencyAnahtari = Guid.NewGuid()
                }, default);
                Assert.True(result.IsSuccess, result.Error?.Message);
                formId = result.Value!.Id;
            }
            await using var verify = new AppDbContext(options);
            var kayitlar = await verify.Set<AmbalajUretimKaydi>().Where(k => k.ProjeId == 20)
                .OrderBy(k => k.KaynakKayitId).ToListAsync();
            Assert.Equal([201, 202], kayitlar.Select(k => k.KaynakKayitId!.Value));
            Assert.All(kayitlar, k =>
            {
                Assert.Equal(AmbalajUretimDurumu.Uretimde, k.UretimDurumu);
                Assert.True(k.KaynakSenkronizasyonuKilitliMi);
                Assert.Equal(new DateTime(2026, 9, 30), k.FinansTarihi);
            });
            var formKayitlari = await verify.Set<AmbalajUretimFormuKaydi>().Where(x => x.FormSurumuId == formId)
                .Select(x => x.AmbalajUretimKaydiId).OrderBy(x => x).ToListAsync();
            Assert.Equal(kayitlar.Select(k => k.Id).Order(), formKayitlari);
        });
    }

    /// <summary>
    /// Canlı bildirim (PA727-03) gerçek SQL ile: hiç ambalaj kaydı olmayan projede çekiden gelen sandıklar ve sonradan
    /// elle eklenen sandık. Çeki satırı sorgusu (elle eklenen ürün satırı hariç) PostgreSQL'de çevrilir; proje listesi
    /// öngörüsü ve Özel Sandıklar aday listesi kayıt oluşturmadan elle ekleneni ilave/ambalaj dışı okur, senkron da
    /// kaydı İlave ve "Yapılmaz" oluşturur.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task Senkron_CekiDisindanEklenenSandigiIlaveVeAmbalajDisiOlusturur_OkumaTarafiAyniKuraliUygular()
    {
        await WithDatabase(async options =>
        {
            await using (var seed = new AppDbContext(options))
            {
                var proje = new Proje { Id = 40, ProjeNo = "PA-40" };
                var ceki = new Ceki { Proje = proje, OrijinalDosyaYolu = "sentetik.xlsx", YuklemeTarihi = new DateTime(2026, 9, 23, 12, 0, 0) };
                foreach (var no in new[] { "1", "2", "2" })
                    ceki.CekiSatirlari.Add(new CekiSatiri
                    {
                        SiraNo = ceki.CekiSatirlari.Count + 1, BarkodNo = $"B-{ceki.CekiSatirlari.Count}", Aciklama = "Çeki ürünü",
                        CekideGecenSandikNo = no, FiiliSandikNo = no, IstenenAdet = 1
                    });
                ceki.CekiSatirlari.Add(new CekiSatiri
                {
                    SiraNo = 9999, BarkodNo = "M-5", Aciklama = "Elle eklenen ürün", CekideGecenSandikNo = "5", FiiliSandikNo = "5",
                    IstenenAdet = 1, IsManuelEklenen = true
                });
                proje.Cekiler.Add(ceki);
                seed.Projeler.Add(proje);
                seed.Sandiklar.AddRange(
                    new Sandik { Id = 401, ProjeId = 40, SandikNo = "1", Ad = "Radyatör", Boy = 1800, En = 900, Yukseklik = 800 },
                    new Sandik { Id = 402, ProjeId = 40, SandikNo = "2", Ad = "Fan", Boy = 1200, En = 800, Yukseklik = 700 },
                    new Sandik { Id = 405, ProjeId = 40, SandikNo = "5", Ad = "deneme", Boy = 1000, En = 800, Yukseklik = 600 });
                await seed.SaveChangesAsync();
                await seed.Database.ExecuteSqlRawAsync(
                    "SELECT setval(pg_get_serial_sequence('\"AmbalajUretimKayitlari\"', 'Id'), (SELECT MAX(\"Id\") FROM \"AmbalajUretimKayitlari\"))");
            }
            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var liste = await new GetAmbalajPlanlamaProjeleriQueryHandler(uow,
                    new EntityFrameworkReadQueryExecutor()).Handle(new(), default);
                var adaylar = await new GetAmbalajIlaveSandikAdaylariQueryHandler(uow)
                    .Handle(new() { ProjeId = 40 }, default);

                Assert.True(liste.IsSuccess, liste.Error?.Message);
                var ozet = Assert.Single(liste.Value!.Items);
                Assert.Equal((2, 0), (ozet.ToplamSandikAdedi, ozet.IlaveSandikSayisi));
                Assert.Equal(2, liste.Value.FilteredSummary!.ToplamSandikAdedi);
                Assert.True(adaylar.IsSuccess, adaylar.Error?.Message);
                Assert.Equal(405, Assert.Single(adaylar.Value!).Id);
                Assert.Empty(await ctx.Set<AmbalajUretimKaydi>().Where(k => k.ProjeId == 40).ToListAsync());
            }
            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var sonuc = await new AmbalajKaynakSenkronizasyonService(uow, new Finans(false))
                    .SenkronizeEtAsync(40, new User(), default);
                Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            }
            await using var verify = new AppDbContext(options);
            var kayitlar = await verify.Set<AmbalajUretimKaydi>().Where(k => k.ProjeId == 40)
                .ToDictionaryAsync(k => k.KaynakKayitId!.Value);
            Assert.Equal((AmbalajSandikTuru.Ilave, false, false),
                (kayitlar[405].Tur, kayitlar[405].AmbalajaDahil, kayitlar[405].UretimeAlindi));
            Assert.All([kayitlar[401], kayitlar[402]], k =>
                Assert.Equal((AmbalajSandikTuru.Normal, true), (k.Tur, k.AmbalajaDahil)));
        });
    }

    /// <summary>
    /// Özel Sandıklar > İlave formu kaydı olmayan kaynakla gerçek transaction'da: çekiden gelen (ambalaja dahil) sandığın
    /// dönüşümü 400'dür ve komutun içindeki senkronun eklediği kayıtlar dahil hiçbir satır kalmaz; elle eklenen sandık
    /// senkronlanıp ambalaj dışı İlave kaydı olarak özel sandığa dönüşür ve plan çekmecesinde görünmez.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task OzelIlave_KayitsizKaynaktan_CekiSandigiReddedilirGeriAlinir_ElleEkleneDonusur()
    {
        await WithDatabase(async options =>
        {
            await using (var seed = new AppDbContext(options))
            {
                var proje = new Proje { Id = 50, ProjeNo = "PA-50" };
                var ceki = new Ceki { Proje = proje, OrijinalDosyaYolu = "sentetik.xlsx", YuklemeTarihi = new DateTime(2026, 9, 23, 12, 0, 0) };
                ceki.CekiSatirlari.Add(new CekiSatiri
                {
                    SiraNo = 1, BarkodNo = "B-1", Aciklama = "Çeki ürünü", CekideGecenSandikNo = "1", FiiliSandikNo = "1", IstenenAdet = 1
                });
                proje.Cekiler.Add(ceki);
                seed.Projeler.Add(proje);
                seed.Sandiklar.AddRange(
                    new Sandik { Id = 501, ProjeId = 50, SandikNo = "1", Ad = "Radyatör", Boy = 1800, En = 900, Yukseklik = 800 },
                    new Sandik { Id = 505, ProjeId = 50, SandikNo = "5", Ad = "deneme", Boy = 1000, En = 800, Yukseklik = 600 });
                await seed.SaveChangesAsync();
                await seed.Database.ExecuteSqlRawAsync(
                    "SELECT setval(pg_get_serial_sequence('\"AmbalajUretimKayitlari\"', 'Id'), (SELECT MAX(\"Id\") FROM \"AmbalajUretimKayitlari\"))");
            }
            AmbalajBagimsizSandikKaydetCommand Istek(int kaynakSandikId) => new()
            {
                ProjeId = 50, Tur = 2, SandikNo = "", KaynakSandikId = kaynakSandikId, Ad = "İlave", SandikTipi = "Ahşap Kapalı",
                Adet = 1, Boy = 1000, En = 800, Yukseklik = 600, TalimatVeren = "Planlama"
            };
            async Task<Result<AmbalajBagimsizSandikDto>> Gonder(int kaynakSandikId)
            {
                await using var ctx = new AppDbContext(options);
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var roller = OrtakRoller.TumIzinler();
                var finans = new Finans(false);
                return await new AmbalajBagimsizSandikKaydetCommandHandler(uow, new User(),
                        new AmbalajKaynakSenkronizasyonService(uow, finans), finans, new AmbalajKritikIslemDenetimi(uow, roller, new User()))
                    .Handle(Istek(kaynakSandikId), default);
            }

            var cekiSandigi = await Gonder(501);
            Assert.Equal(400, cekiSandigi.StatusCode);
            await using (var verify = new AppDbContext(options))
                Assert.Empty(await verify.Set<AmbalajUretimKaydi>().Where(k => k.ProjeId == 50).ToListAsync());

            var elle = await Gonder(505);
            Assert.True(elle.IsSuccess, elle.Error?.Message);
            await using (var verify = new AppDbContext(options))
            {
                var kayitlar = await verify.Set<AmbalajUretimKaydi>().Where(k => k.ProjeId == 50)
                    .ToDictionaryAsync(k => k.KaynakKayitId!.Value);
                Assert.Equal((true, AmbalajSandikTuru.Ilave, false),
                    (kayitlar[505].BagimsizKayitMi, kayitlar[505].Tur, kayitlar[505].UretimeAlindi));
                Assert.Equal((false, AmbalajSandikTuru.Normal, true),
                    (kayitlar[501].BagimsizKayitMi, kayitlar[501].Tur, kayitlar[501].AmbalajaDahil));
                using var uow = new UnitOfWork(verify, NullLogger<UnitOfWork>.Instance);
                var plan = await new GetAmbalajPlanlamaPlanQueryHandler(uow)
                    .Handle(new() { ProjeId = 50 }, default);
                Assert.Equal(501, Assert.Single(plan.Value!.Kalemler).KaynakSandikId);
            }
        });
    }

    /// <summary>
    /// Gerçek sıra: kaynak sandıkla ilk form → sandık ölçüsü güncellenir → kuyruk senkronu kilitli kaydı atlar →
    /// yeniden oluşturma kaydı, çam m³'ünü ve form snapshot'ını (izlenmeden okunan form hesabı dahil) yeni ölçüyle yazar.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task Form_SandikOlcusuGuncellenince_YenidenOlusturmaGuncelOlcuyleHesaplar()
    {
        await WithDatabase(async options =>
        {
            var kayitId = await OlcuGuncellenmisUretimKaydiAsync(options);
            var finans = new FinansKaydedici();
            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var handler = new AmbalajFormOlusturCommandHandler(uow, new User(), finans,
                    islemKilidi: new AmbalajFormIslemKilidi(ctx));
                var sonuc = await handler.Handle(new()
                {
                    ProjeId = 30, KayitIdleri = [kayitId], YenidenOlustur = true, IdempotencyAnahtari = Guid.NewGuid()
                }, default);
                Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            }

            var beklenen = AmbalajHesaplayici.M3OzetiHesapla(1308, 1108, 1120, 1, AmbalajHesaplayici.VarsayilanSarfOrani,
                ayakHesapBoyu: 1400);
            await using var verify = new AppDbContext(options);
            var kayit = await verify.Set<AmbalajUretimKaydi>().SingleAsync(k => k.Id == kayitId);
            Assert.Equal((1400m, 1200m, 1375m), (kayit.Boy, kayit.En, kayit.Yukseklik));
            Assert.Equal(beklenen.HesaplananToplamM3, kayit.HesaplananToplamM3);
            Assert.Equal(beklenen.SarfM3, kayit.SarfM3);
            Assert.Equal(AmbalajUretimDurumu.Uretimde, kayit.UretimDurumu);
            Assert.True(kayit.KaynakSenkronizasyonuKilitliMi);
            var formlar = await verify.Set<AmbalajUretimFormuSurumu>().Where(f => f.ProjeId == 30)
                .OrderBy(f => f.Surum).ToListAsync();
            Assert.Equal([1, 2], formlar.Select(f => f.Surum));
            var ilk = JsonSerializer.Deserialize<AmbalajUretimFormuModel>(formlar[0].SnapshotJson)!.Kalemler.Single();
            var son = JsonSerializer.Deserialize<AmbalajUretimFormuModel>(formlar[1].SnapshotJson)!.Kalemler.Single();
            Assert.Equal(new AmbalajOlculeri(1400, 1000, 1375), ilk.DisOlculer);
            Assert.Equal(new AmbalajOlculeri(1400, 1200, 1375), son.DisOlculer);
            Assert.Equal(beklenen.NetM3, son.NetM3);
            Assert.Equal(beklenen.SarfM3, son.SarfM3);
            // Yalnız gerçekten değişen ölçü geçmişe yazılır: numeric(18,4) kayıt ile ölçeksiz sandık değeri (1400.0000
            // ile 1400) aynı sayılır.
            var olcuHareketleri = await verify.Set<AmbalajUretimHareketi>()
                .Where(h => h.AmbalajUretimKaydiId == kayitId && h.Islem == "Kaynak sandık değişiklikleri üretim formuna alındı" &&
                            (h.AlanAdi == "Boy" || h.AlanAdi == "En" || h.AlanAdi == "Yukseklik"))
                .Select(h => new { h.AlanAdi, h.EskiDeger, h.YeniDeger }).ToListAsync();
            var olcuHareketi = Assert.Single(olcuHareketleri);
            Assert.Equal("En", olcuHareketi.AlanAdi);
            Assert.Equal(1000m, decimal.Parse(olcuHareketi.EskiDeger!, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(1200m, decimal.Parse(olcuHareketi.YeniDeger!, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(1200, finans.Modeller.Single().En);
        });
    }

    /// <summary>
    /// Tazeleme formdan önce yazılır; aynı işlemde sonraki adım (finans aktarımı) başarısız olursa tazelenen ölçü,
    /// m³, geçmiş ve form sürümü veritabanında geri alınır.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task Form_YenidenOlusturmaFinansHatasi_KaynakTazelemesiniGeriAlir()
    {
        await WithDatabase(async options =>
        {
            var kayitId = await OlcuGuncellenmisUretimKaydiAsync(options);
            AmbalajUretimKaydi once;
            int hareketSayisi;
            await using (var oncesi = new AppDbContext(options))
            {
                once = await oncesi.Set<AmbalajUretimKaydi>().AsNoTracking().SingleAsync(k => k.Id == kayitId);
                hareketSayisi = await oncesi.Set<AmbalajUretimHareketi>().CountAsync(h => h.AmbalajUretimKaydiId == kayitId);
            }
            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                await Assert.ThrowsAsync<InvalidOperationException>(() => Handler(ctx, uow, fail: true).Handle(new()
                {
                    ProjeId = 30, KayitIdleri = [kayitId], YenidenOlustur = true, IdempotencyAnahtari = Guid.NewGuid()
                }, default));
            }

            await using var verify = new AppDbContext(options);
            var kayit = await verify.Set<AmbalajUretimKaydi>().SingleAsync(k => k.Id == kayitId);
            Assert.Equal((once.Boy, once.En, once.Yukseklik), (kayit.Boy, kayit.En, kayit.Yukseklik));
            Assert.Equal(1000, kayit.En);
            Assert.Equal((once.HesaplananToplamM3, once.SarfM3, once.ToplamM3), (kayit.HesaplananToplamM3, kayit.SarfM3, kayit.ToplamM3));
            Assert.Equal(once.KaynakSonSenkronizasyonTarihi, kayit.KaynakSonSenkronizasyonTarihi);
            Assert.Single(await verify.Set<AmbalajUretimFormuSurumu>().Where(f => f.ProjeId == 30).ToListAsync());
            Assert.Equal(hareketSayisi, await verify.Set<AmbalajUretimHareketi>().CountAsync(h => h.AmbalajUretimKaydiId == kayitId));
        });
    }

    /// <summary>
    /// Proje 30'daki 3 numaralı Ahşap Kapalı sandığı (1400×1000×1375) kaynak senkronuyla ilk forma alır, ölçüsünü
    /// sandık özellik güncellemesiyle 1400×1200×1375 yapar ve kuyruk senkronunun kilitli kaydı atladığını doğrular.
    /// </summary>
    private static async Task<int> OlcuGuncellenmisUretimKaydiAsync(DbContextOptions<AppDbContext> options)
    {
        await using (var seed = new AppDbContext(options))
        {
            seed.Projeler.Add(new Proje { Id = 30, ProjeNo = "PA-30" });
            seed.Sandiklar.Add(new Sandik
            {
                Id = 301, ProjeId = 30, SandikNo = "3", Ad = "Radyatör", TipId = (int)SandikTipi.AhsapKapali,
                Boy = 1400, En = 1000, Yukseklik = 1375, NetKg = 260, GrossKg = 410
            });
            await seed.SaveChangesAsync();
            // Ortak kurulum kaydı elle kimlik aldığı için kimlik dizisi ilerletilir; senkronizasyon yeni kayıt ekler.
            await seed.Database.ExecuteSqlRawAsync(
                "SELECT setval(pg_get_serial_sequence('\"AmbalajUretimKayitlari\"', 'Id'), (SELECT MAX(\"Id\") FROM \"AmbalajUretimKayitlari\"))");
        }
        await using (var ctx = new AppDbContext(options))
        {
            using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
            var sync = new AmbalajKaynakSenkronizasyonService(uow, new Finans(false));
            var ilk = await new AmbalajFormOlusturCommandHandler(uow, new User(), new Finans(false), sync,
                new AmbalajFormIslemKilidi(ctx)).Handle(new()
            {
                ProjeId = 30, KaynakSandikIdleri = [301], IdempotencyAnahtari = Guid.NewGuid()
            }, default);
            Assert.True(ilk.IsSuccess, ilk.Error?.Message);
        }
        await using (var ctx = new AppDbContext(options))
        {
            using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
            var guncelle = await new SandikOzellikGuncelleCommandHandler(
                uow, new HareketService(uow, ctx), new AmbalajKaynakSenkronizasyonService(uow, new Finans(false)), new User()).Handle(new()
            {
                SandikId = 301, SandikIsmi = "Radyatör", TipId = (int)SandikTipi.AhsapKapali,
                Boy = 1400, En = 1200, Yukseklik = 1375, NetKg = 260, GrossKg = 410
            }, default);
            Assert.True(guncelle.IsSuccess, guncelle.Error?.Message);
        }
        await using (var ctx = new AppDbContext(options))
        {
            using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
            var kuyruk = await new AmbalajKaynakSenkronizasyonService(uow, new Finans(false))
                .SenkronizeEtAsync(30, new User(), default);
            Assert.True(kuyruk.IsSuccess, kuyruk.Error?.Message);
            Assert.Equal(1, kuyruk.Value!.Degismeyen);
        }
        await using var verify = new AppDbContext(options);
        var kayit = await verify.Set<AmbalajUretimKaydi>().SingleAsync(k => k.KaynakKayitId == 301);
        Assert.Equal(1000, kayit.En);
        Assert.True(kayit.KaynakSenkronizasyonuKilitliMi);
        return kayit.Id;
    }

    /// <summary>
    /// Finans aktarımı proje tamamlamayı iş kuralıyla reddederse (ör. üretim miktarı aktif siparişin altına düşer)
    /// bütün tamamlama geri alınır: kayıt durumu, tamamlanma tarihi, gerçekleşme ve hareket satırları yazılmaz.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task ProjeTamamlama_FinansReddindeHicbirKayitDegismez()
    {
        await WithDatabase(async options =>
        {
            await using (var seed = new AppDbContext(options))
            {
                seed.Projeler.Add(new Proje { Id = 40, ProjeNo = "PA-40" });
                seed.Set<AmbalajUretimKaydi>().Add(new AmbalajUretimKaydi
                {
                    Id = 41, ProjeId = 40, SandikNo = "1", Ad = "Radyatör", SandikCinsi = AmbalajSandikCinsi.AhsapKapali,
                    Adet = 1, Boy = 1800, En = 900, Yukseklik = 800, AmbalajaDahil = true
                });
                await seed.SaveChangesAsync();
            }
            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var form = await Handler(ctx, uow).Handle(new() { ProjeId = 40, KayitIdleri = [41], IdempotencyAnahtari = Guid.NewGuid() }, default);
                Assert.True(form.IsSuccess, form.Error?.Message);
            }
            int hareketSayisi;
            await using (var once = new AppDbContext(options))
                hareketSayisi = await once.Set<AmbalajUretimHareketi>().CountAsync(h => h.AmbalajUretimKaydiId == 41);

            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var handler = new AmbalajProjeUretimDurumuCommandHandler(uow, new User(), new FinansRed(), new Roles(),
                    new AmbalajKritikIslemDenetimi(uow, new Roles(), new User()));
                var hata = await Assert.ThrowsAsync<IsKuraliException>(
                    () => handler.Handle(new() { ProjeId = 40, Tamamla = true }, default));
                Assert.Equal(409, hata.StatusCode);
            }

            await using var verify = new AppDbContext(options);
            var kayit = await verify.Set<AmbalajUretimKaydi>().SingleAsync(k => k.Id == 41);
            Assert.Equal(AmbalajUretimDurumu.Uretimde, kayit.UretimDurumu);
            Assert.Null(kayit.TamamlanmaTarihi);
            Assert.Empty(await verify.Set<AmbalajUretimGerceklesmesi>().ToListAsync());
            Assert.Equal(hareketSayisi, await verify.Set<AmbalajUretimHareketi>().CountAsync(h => h.AmbalajUretimKaydiId == 41));
        });
    }

    /// <summary>
    /// A7 gerçek SQL ve gerçek finans aktarımıyla: proje bazında üretimi geri almak finans kalemini pasifleştirir
    /// (fiyat snapshot'ı durur), kaynak kilidini açar ve form sürümünü silmez; yeniden forma alınan kayıt üretime girer ve
    /// aynı finans kalemi yeniden aktifleşir. Kalemin iptal edilmiş PO geçmişi varsa geri alma 409 alır ve kayıt, finans
    /// kalemi ve hareket geçmişi değişmez.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task UretimiGeriAl_FinansKalemiPasiflesir_YenidenFormlaAktiflesir_PoGecmisindeHicbirSeyDegismez()
    {
        await WithDatabase(async options =>
        {
            await GeriAlmaProjesiKurAsync(options);
            var ilkForm = await GeriAlmaFormuAsync(options, yeniden: false);
            Assert.True(ilkForm.IsSuccess, ilkForm.Error?.Message);
            var (kayit, isKaydi) = await GeriAlmaDurumuAsync(options);
            Assert.True(isKaydi.KaynakAktif);
            var birimFiyat = isKaydi.BirimFiyatSnapshot;
            Assert.True(birimFiyat > 0);

            var geriAl = await ProjeUretiminiGeriAlAsync(options);

            Assert.True(geriAl.IsSuccess, geriAl.Error?.Message);
            (kayit, isKaydi) = await GeriAlmaDurumuAsync(options);
            Assert.Equal((AmbalajUretimDurumu.Planlandi, true, false), (kayit.UretimDurumu, kayit.UretimeAlindi, kayit.KaynakSenkronizasyonuKilitliMi));
            Assert.Null(kayit.UretimTarihi);
            Assert.Equal((false, true, birimFiyat), (isKaydi.KaynakAktif, isKaydi.IptalEdildi, isKaydi.BirimFiyatSnapshot));
            await using (var ara = new AppDbContext(options))
            {
                Assert.Single(await ara.Set<AmbalajUretimFormuSurumu>().ToListAsync());
                Assert.Single(await ara.Set<AmbalajUretimFormuKaydi>().Where(x => x.AmbalajUretimKaydiId == kayit.Id).ToListAsync());
            }

            var yenidenForm = await GeriAlmaFormuAsync(options, yeniden: true);

            Assert.True(yenidenForm.IsSuccess, yenidenForm.Error?.Message);
            Assert.Equal(2, yenidenForm.Value!.Surum);
            (kayit, isKaydi) = await GeriAlmaDurumuAsync(options);
            Assert.Equal((AmbalajUretimDurumu.Uretimde, true), (kayit.UretimDurumu, kayit.KaynakSenkronizasyonuKilitliMi));
            Assert.NotNull(kayit.UretimTarihi);
            Assert.Equal((true, false, birimFiyat), (isKaydi.KaynakAktif, isKaydi.IptalEdildi, isKaydi.BirimFiyatSnapshot));

            // İptal edilmiş PO geçmişi: geri alma 409, hiçbir şey değişmez.
            await IptalEdilmisPoEkleAsync(options, isKaydi.Id);
            int hareketSayisi;
            await using (var once = new AppDbContext(options))
                hareketSayisi = await once.Set<AmbalajUretimHareketi>().CountAsync(h => h.AmbalajUretimKaydiId == kayit.Id);

            var polu = await ProjeUretiminiGeriAlAsync(options);

            Assert.Equal(409, polu.StatusCode);
            Assert.Contains("PO/fatura geçmişi", polu.Error!.Message);
            (kayit, isKaydi) = await GeriAlmaDurumuAsync(options);
            Assert.Equal((AmbalajUretimDurumu.Uretimde, true), (kayit.UretimDurumu, kayit.KaynakSenkronizasyonuKilitliMi));
            Assert.NotNull(kayit.UretimTarihi);
            Assert.True(isKaydi.KaynakAktif);
            await using var verify = new AppDbContext(options);
            Assert.Equal(hareketSayisi, await verify.Set<AmbalajUretimHareketi>().CountAsync(h => h.AmbalajUretimKaydiId == kayit.Id));
        });
    }

    /// <summary>
    /// A8 gerçek SQL ve gerçek finans aktarımıyla: tamamlanan kaydın sandık ölçüsü değişince açık işlem kaydı tazeler;
    /// finans kaleminin m³'ü ve net tutarı yeni ölçüye göre güncellenir, birim fiyat snapshot'ı aynı kalır; gerçekleşmeye
    /// yeni sürüm yazılır, ilk sürüm durur; kayıt Tamamlandı ve kilitli kalır. Kalemin iptal edilmiş PO geçmişi varsa
    /// işlem 409 alır ve kayıt, gerçekleşme ve finans kalemi değişmez.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task TamamlananOlcuGuncelleme_FinansM3VeNetYeniOlcude_BirimFiyatAyni_GerceklesmeYeniSurum_Poluda409()
    {
        await WithDatabase(async options =>
        {
            await GeriAlmaProjesiKurAsync(options);
            Assert.True((await GeriAlmaFormuAsync(options, yeniden: false)).IsSuccess);
            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var finans = new FinansTestServisleri(ctx, new User()).UretimAktarim;
                var tamamla = await new AmbalajProjeUretimDurumuCommandHandler(uow, new User(), finans, new Roles(),
                    new AmbalajKritikIslemDenetimi(uow, new Roles(), new User())).Handle(new() { ProjeId = 80, Tamamla = true }, default);
                Assert.True(tamamla.IsSuccess, tamamla.Error?.Message);
            }
            var (kayit, isKaydi) = await GeriAlmaDurumuAsync(options);
            var (eskiM3, eskiNet, birimFiyat) = (isKaydi.ToplamM3, FinansTutarKurallari.IsNet(isKaydi), isKaydi.BirimFiyatSnapshot);
            await SandikEniniDegistirAsync(options, 1200);

            var sonuc = await TamamlananOlculeriGuncelleAsync(options);

            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            Assert.Equal(1, sonuc.Value!.GuncellenenKayit);
            (kayit, isKaydi) = await GeriAlmaDurumuAsync(options);
            Assert.Equal((1200m, AmbalajUretimDurumu.Tamamlandi, true), (kayit.En, kayit.UretimDurumu, kayit.KaynakSenkronizasyonuKilitliMi));
            Assert.Equal(kayit.HesaplananToplamM3, isKaydi.ToplamM3);
            Assert.NotEqual(eskiM3, isKaydi.ToplamM3);
            Assert.NotEqual(eskiNet, FinansTutarKurallari.IsNet(isKaydi));
            Assert.Equal((birimFiyat, true, 1200m), (isKaydi.BirimFiyatSnapshot, isKaydi.KaynakAktif, isKaydi.En!.Value));
            await using (var ara = new AppDbContext(options))
            {
                var surumler = await ara.Set<AmbalajUretimGerceklesmesi>().AsNoTracking()
                    .Where(g => g.AmbalajUretimKaydiId == kayit.Id).OrderBy(g => g.Surum).ToListAsync();
                Assert.Equal([1, 2], surumler.Select(g => g.Surum));
                Assert.Equal((1000m, 1200m), (surumler[0].En, surumler[1].En));
                Assert.Equal(surumler[0].Id, surumler[1].OncekiSurumId);
                Assert.Equal(kayit.HesaplananToplamM3, surumler[1].NetM3);
            }

            // İptal edilmiş PO geçmişi: yeni ölçü değişikliği 409, hiçbir şey değişmez.
            await IptalEdilmisPoEkleAsync(options, isKaydi.Id);
            await SandikEniniDegistirAsync(options, 1300);
            var oncekiM3 = isKaydi.ToplamM3;

            var polu = await TamamlananOlculeriGuncelleAsync(options);

            Assert.Equal(409, polu.StatusCode);
            Assert.Contains("Finans'ta", polu.Error!.Message);
            (kayit, isKaydi) = await GeriAlmaDurumuAsync(options);
            Assert.Equal((1200m, oncekiM3), (kayit.En, isKaydi.ToplamM3));
            await using var verify = new AppDbContext(options);
            Assert.Equal(2, await verify.Set<AmbalajUretimGerceklesmesi>().CountAsync(g => g.AmbalajUretimKaydiId == kayit.Id));
        });
    }

    /// <summary>Proje 80: 3 numaralı Ahşap Kapalı kaynak sandık (801) ve ana ambalaj m³ tarifesi (561 EUR).</summary>
    private static async Task GeriAlmaProjesiKurAsync(DbContextOptions<AppDbContext> options)
    {
        await using var seed = new AppDbContext(options);
        seed.Projeler.Add(new Proje { Id = 80, ProjeNo = "PA-80", Musteri = "Sentetik" });
        seed.Sandiklar.Add(new Sandik
        {
            Id = 801, ProjeId = 80, SandikNo = "3", Ad = "Radyatör", TipId = (int)SandikTipi.AhsapKapali,
            Boy = 1400, En = 1000, Yukseklik = 1375
        });
        await seed.SaveChangesAsync();
        await seed.Database.ExecuteSqlRawAsync(
            "SELECT setval(pg_get_serial_sequence('\"AmbalajUretimKayitlari\"', 'Id'), (SELECT MAX(\"Id\") FROM \"AmbalajUretimKayitlari\"))");
        seed.ChangeTracker.Clear();
        await new FinansTestServisleri(seed, new User()).Urun.UrunOlusturAsync(new("ANA-M3", "Ana ambalaj m³",
            FinansFiyatlandirmaBirimi.Metrekup, true, 0, [new(null, FinansIsTuru.AnaAmbalaj, null, null, null, null)], 561m, "EUR", 20,
            new DateTime(2026, 1, 1)), default);
    }

    private static async Task<Result<AmbalajFormSurumuDto>> GeriAlmaFormuAsync(DbContextOptions<AppDbContext> options, bool yeniden)
    {
        await using var ctx = new AppDbContext(options);
        using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
        return await IcSandikFormHandler(ctx, uow).Handle(new AmbalajFormOlusturCommand
        {
            ProjeId = 80, KaynakSandikIdleri = [801], YenidenOlustur = yeniden, IdempotencyAnahtari = Guid.NewGuid()
        }, default);
    }

    private static async Task<Result<AmbalajProjeUretimDurumuSonucDto>> ProjeUretiminiGeriAlAsync(DbContextOptions<AppDbContext> options)
    {
        await using var ctx = new AppDbContext(options);
        using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
        var finans = new FinansTestServisleri(ctx, new User()).UretimAktarim;
        MediatR.IRequestHandler<AmbalajProjeUretimiGeriAlCommand, Result<AmbalajProjeUretimDurumuSonucDto>> handler =
            new AmbalajProjeUretimDurumuCommandHandler(uow, new User(), finans, new Roles(),
                new AmbalajKritikIslemDenetimi(uow, new Roles(), new User()));
        return await handler.Handle(new AmbalajProjeUretimiGeriAlCommand { ProjeId = 80, Aciklama = "Sentetik geri alma" }, default);
    }

    private static async Task<Result<AmbalajTamamlananOlcuGuncellemeSonucDto>> TamamlananOlculeriGuncelleAsync(
        DbContextOptions<AppDbContext> options)
    {
        await using var ctx = new AppDbContext(options);
        using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
        var finans = new FinansTestServisleri(ctx, new User()).UretimAktarim;
        return await new AmbalajTamamlananOlculeriGuncelleCommandHandler(uow, new User(), finans, new Roles(),
                new AmbalajKritikIslemDenetimi(uow, new Roles(), new User()))
            .Handle(new AmbalajTamamlananOlculeriGuncelleCommand { ProjeId = 80, Gerekce = "Sentetik ölçü düzeltmesi" }, default);
    }

    /// <summary>801 numaralı kaynak sandığın kaydı ve NET finans kalemi (izlenmeyen, güncel).</summary>
    private static async Task<(AmbalajUretimKaydi Kayit, FinansIsKaydi IsKaydi)> GeriAlmaDurumuAsync(DbContextOptions<AppDbContext> options)
    {
        await using var ctx = new AppDbContext(options);
        var kayit = await ctx.Set<AmbalajUretimKaydi>().AsNoTracking().SingleAsync(k => k.KaynakKayitId == 801);
        var akis = kayit.IsAkisKimligi.ToString("D");
        var isKaydi = await ctx.Set<FinansIsKaydi>().AsNoTracking()
            .SingleAsync(f => f.KaynakKayitId == akis && f.KaynakBileseni == "NET");
        return (kayit, isKaydi);
    }

    private static async Task SandikEniniDegistirAsync(DbContextOptions<AppDbContext> options, decimal en)
    {
        await using var ctx = new AppDbContext(options);
        var sandik = await ctx.Sandiklar.SingleAsync(s => s.Id == 801);
        sandik.En = en;
        await ctx.SaveChangesAsync();
    }

    /// <summary>Finans kalemine iptal edilmiş bir PO kalemi bağlar (fiyat snapshot'ı tarihsel olarak kilitlenir).</summary>
    private static async Task IptalEdilmisPoEkleAsync(DbContextOptions<AppDbContext> options, int isKaydiId)
    {
        await using var ctx = new AppDbContext(options);
        var isKaydi = await ctx.Set<FinansIsKaydi>().SingleAsync(f => f.Id == isKaydiId);
        ctx.Add(new FinansSiparis
        {
            KayitNo = $"PO-T-{isKaydiId}", PoNumarasi = $"45000{isKaydiId:D5}", ParaBirimi = "EUR",
            SiparisTarihi = new DateTime(2026, 11, 1), IptalEdildi = true, IptalTarihi = new DateTime(2026, 11, 2),
            IptalAciklamasi = "Sentetik iptal",
            Kalemler =
            {
                new FinansSiparisKalemi
                {
                    FinansIsKaydiId = isKaydi.Id, Adet = 1, M3 = isKaydi.ToplamM3,
                    FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup, BirimFiyatSnapshot = isKaydi.BirimFiyatSnapshot,
                    ParaBirimiSnapshot = "EUR", KdvOraniSnapshot = 20
                }
            }
        });
        await ctx.SaveChangesAsync();
    }

    /// <summary>
    /// Üretim Planı penceresinden eklenen iç sandık gerçek SQL ve gerçek finans aktarımıyla (26.11.2026): Özel Sandıklar
    /// iç sandık kaydı finans kaydı açmaz; üst sandığın formu iç sandığı aynı işlemde aktarır ve İç Sandık Katlanır iş
    /// kaydı tipin adet tarifesiyle (adet × birim fiyat) fiyatlanır. Kaynağı bastırılmış ve seçilmeyen üst sandığın iç
    /// sandığı aktarılmaz. Özel Sandıklar'dan geri alınan iç sandık, form yeniden oluşturulunca yeniden aktarılmaz.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task IcSandik_FormlaTarifeyleAktarilir_BastirilmisVeGeriAlinmisYenidenAcilmaz()
    {
        await WithDatabase(async options =>
        {
            var finansTarihi = new DateTime(2026, 10, 15);
            int tipId;
            await using (var seed = new AppDbContext(options))
            {
                seed.Projeler.Add(new Proje { Id = 60, ProjeNo = "PA-60", Musteri = "Sentetik" });
                seed.Sandiklar.AddRange(
                    new Sandik { Id = 601, ProjeId = 60, SandikNo = "15", Ad = "Radyatör", TipId = (int)SandikTipi.AhsapKapali,
                        Boy = 1400, En = 1000, Yukseklik = 1375 },
                    new Sandik { Id = 602, ProjeId = 60, SandikNo = "16", Ad = "Fan", TipId = (int)SandikTipi.AhsapKapali,
                        Boy = 1400, En = 1000, Yukseklik = 1375 });
                var tip = new AmbalajIcSandikSablonu
                {
                    Ad = "QA iç A", SandikCinsi = AmbalajSandikCinsi.IcKatlanir, Boy = 800, En = 400, Yukseklik = 350
                };
                seed.Add(tip);
                await seed.SaveChangesAsync();
                tipId = tip.Id;
                await seed.Database.ExecuteSqlRawAsync(
                    "SELECT setval(pg_get_serial_sequence('\"AmbalajUretimKayitlari\"', 'Id'), (SELECT MAX(\"Id\") FROM \"AmbalajUretimKayitlari\"))");
                seed.ChangeTracker.Clear();
                await new FinansTestServisleri(seed, new User()).Urun.UrunOlusturAsync(new("ICA", "İç katlanır A",
                    FinansFiyatlandirmaBirimi.Adet, true, 0, [new(null, FinansIsTuru.IcSandik, null, null, tipId)], 120m, "EUR", 20,
                    new DateTime(2026, 1, 1)), default);
            }

            async Task<int> IcEkle(int ustSandikId, int adet)
            {
                await using var ctx = new AppDbContext(options);
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var finans = new FinansTestServisleri(ctx, new User()).UretimAktarim;
                var roller = OrtakRoller.TumIzinler();
                var sonuc = await new AmbalajBagimsizSandikKaydetCommandHandler(uow, new User(),
                        new AmbalajKaynakSenkronizasyonService(uow, finans), finans, new AmbalajKritikIslemDenetimi(uow, roller, new User()))
                    .Handle(new()
                    {
                        ProjeId = 60, Tur = 3, UstKaynakSandikId = ustSandikId, IcSandikSablonId = tipId, Ad = "QA iç A",
                        SandikTipi = IcSandikKatlanirKurali.SandikTipiAdi, Adet = adet, Boy = 800, En = 400, Yukseklik = 350,
                        TalimatVeren = "Usta"
                    }, default);
                Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
                return sonuc.Value!.Id;
            }
            async Task Form(bool yenidenOlustur)
            {
                await using var ctx = new AppDbContext(options);
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var finans = new FinansTestServisleri(ctx, new User()).UretimAktarim;
                var sonuc = await new AmbalajFormOlusturCommandHandler(uow, new User(), finans,
                    new AmbalajKaynakSenkronizasyonService(uow, finans), new AmbalajFormIslemKilidi(ctx)).Handle(new()
                {
                    ProjeId = 60, KaynakSandikIdleri = [601], YenidenOlustur = yenidenOlustur, FinansTarihi = finansTarihi,
                    IdempotencyAnahtari = Guid.NewGuid()
                }, default);
                Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            }

            var aktarilan = await IcEkle(601, 3);
            var bastirilan = await IcEkle(601, 2);
            var secilmeyen = await IcEkle(602, 1);
            Dictionary<int, string> akislar;
            await using (var ctx = new AppDbContext(options))
            {
                akislar = await ctx.Set<AmbalajUretimKaydi>().Where(k => k.BagimsizKayitMi)
                    .ToDictionaryAsync(k => k.Id, k => k.IsAkisKimligi.ToString("D"));
                Assert.Equal(["15.1", "15.2", "16.1"], await ctx.Set<AmbalajUretimKaydi>().Where(k => k.BagimsizKayitMi)
                    .OrderBy(k => k.Id).Select(k => k.SandikNo).ToListAsync());
                // Kaydetmek finans kaydı açmaz.
                Assert.Empty(await ctx.Set<FinansIsKaydi>().ToListAsync());
                ctx.Add(new FinansKaynakBastirma
                {
                    KaynakTuru = FinansKaynakTurleri.AmbalajUretim, KaynakKayitId = akislar[bastirilan], Aciklama = "Sentetik kalıcı silme"
                });
                await ctx.SaveChangesAsync();
            }

            await Form(yenidenOlustur: false);

            await using (var verify = new AppDbContext(options))
            {
                var kayitlar = await verify.Set<AmbalajUretimKaydi>().Where(k => k.BagimsizKayitMi).ToDictionaryAsync(k => k.Id);
                Assert.Equal((true, AmbalajUretimDurumu.Uretimde, (DateTime?)finansTarihi),
                    (kayitlar[aktarilan].UretimeAlindi, kayitlar[aktarilan].UretimDurumu, kayitlar[aktarilan].FinansTarihi));
                Assert.All([kayitlar[bastirilan], kayitlar[secilmeyen]], k =>
                    Assert.Equal((false, AmbalajUretimDurumu.Planlandi), (k.UretimeAlindi, k.UretimDurumu)));
                Assert.True(await verify.Set<AmbalajUretimHareketi>().AnyAsync(h => h.AmbalajUretimKaydiId == aktarilan &&
                    h.Islem == AmbalajOzelSandikFinansCommandHandler.AktarimIslemi &&
                    h.Aciklama == AmbalajFormOlusturCommandHandler.IcSandikAktarimAciklamasi));
                var formKayitlari = await verify.Set<AmbalajUretimFormuKaydi>().Select(x => x.AmbalajUretimKaydiId).ToListAsync();
                Assert.DoesNotContain(formKayitlari, id => kayitlar.ContainsKey(id));

                var isKaydi = await verify.Set<FinansIsKaydi>().AsNoTracking().SingleAsync(x => x.KaynakKayitId == akislar[aktarilan]);
                Assert.Equal((FinansIsTuru.IcSandik, true, 3m, (int?)tipId, "NET"),
                    (isKaydi.IsTuru, isKaydi.KaynakAktif, isKaydi.Adet, isKaydi.IcSandikSablonId, isKaydi.KaynakBileseni));
                var detay = (await new FinansTestServisleri(verify, new User()).IsKaydi.IsKaydiGetirAsync(isKaydi.Id, default))!;
                Assert.Equal((FinansFiyatlandirmaBirimi.Adet, 120m, 360m), (detay.FiyatlandirmaBirimi, detay.BirimFiyat, detay.NetTutar));
                Assert.Equal(finansTarihi, detay.FinansTarihi);
                Assert.False(await verify.Set<FinansIsKaydi>().AnyAsync(x =>
                    x.KaynakKayitId == akislar[bastirilan] || x.KaynakKayitId == akislar[secilmeyen]));
            }

            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var finans = new FinansTestServisleri(ctx, new User()).UretimAktarim;
                var roller = OrtakRoller.TumIzinler();
                var geriAl = await new AmbalajOzelSandikFinansCommandHandler(uow, new User(), roller, finans,
                    new AmbalajKritikIslemDenetimi(uow, roller, new User())).Handle(new() { SandikId = aktarilan, Aktar = false }, default);
                Assert.True(geriAl.IsSuccess, geriAl.Error?.Message);
            }

            await Form(yenidenOlustur: true);

            await using (var verify = new AppDbContext(options))
            {
                var kayit = await verify.Set<AmbalajUretimKaydi>().SingleAsync(k => k.Id == aktarilan);
                Assert.Equal((false, AmbalajUretimDurumu.Planlandi), (kayit.UretimeAlindi, kayit.UretimDurumu));
                var isKaydi = await verify.Set<FinansIsKaydi>().AsNoTracking().SingleAsync(x => x.KaynakKayitId == akislar[aktarilan]);
                Assert.False(isKaydi.KaynakAktif);
                Assert.Equal(2, await verify.Set<AmbalajUretimFormuSurumu>().CountAsync(f => f.ProjeId == 60));
                Assert.False(await verify.Set<FinansIsKaydi>().AnyAsync(x => x.KaynakKayitId == akislar[bastirilan]));
            }
        });
    }

    /// <summary>
    /// Eksik ölçülü iç sandıkla form gerçek transaction'da 409 ile reddedilir: formdan önce çalışan kaynak senkronu ve
    /// tazeleme (kaynak sandığın ölçüsü değişmiş) dahil ambalaj kaydı, form sürümü, hareket ve finans iş kaydı yazılmaz.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task IcSandik_EksikOlculuyleForm409_KaynakTazelemesiDahilHicbirSeyYazilmaz()
    {
        await WithDatabase(async options =>
        {
            var tipId = await IcSandikProjesiKurAsync(options);
            var icId = await IcSandikEkleAsync(options, tipId, 701, 2);
            await using (var ctx = new AppDbContext(options))
            {
                // Eski/bozuk veri: kayıt aktarım kuralını sağlamıyor (adet sıfırı veritabanı kısıtı zaten engeller).
                // Kaynak sandığın eni de değişti; form tazelerdi.
                var ic = await ctx.Set<AmbalajUretimKaydi>().SingleAsync(k => k.Id == icId);
                ic.Boy = 0;
                (await ctx.Sandiklar.SingleAsync(s => s.Id == 701)).En = 1200;
                await ctx.SaveChangesAsync();
            }
            async Task<(int Kayit, int Form, int FormKaydi, int Hareket, int Finans, AmbalajUretimKaydi Plan, AmbalajUretimKaydi Ic)> Durum()
            {
                await using var ctx = new AppDbContext(options);
                return (await ctx.Set<AmbalajUretimKaydi>().CountAsync(), await ctx.Set<AmbalajUretimFormuSurumu>().CountAsync(),
                    await ctx.Set<AmbalajUretimFormuKaydi>().CountAsync(), await ctx.Set<AmbalajUretimHareketi>().CountAsync(),
                    await ctx.Set<FinansIsKaydi>().CountAsync(),
                    await ctx.Set<AmbalajUretimKaydi>().AsNoTracking().SingleAsync(k => k.KaynakKayitId == 701 && !k.BagimsizKayitMi),
                    await ctx.Set<AmbalajUretimKaydi>().AsNoTracking().SingleAsync(k => k.Id == icId));
            }
            var oncesi = await Durum();
            Assert.Equal(1000, oncesi.Plan.En);

            await using (var ctx = new AppDbContext(options))
            {
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                var sonuc = await IcSandikFormHandler(ctx, uow).Handle(new()
                {
                    ProjeId = 70, KaynakSandikIdleri = [701], FinansTarihi = new DateTime(2026, 10, 15), IdempotencyAnahtari = Guid.NewGuid()
                }, default);
                Assert.Equal(409, sonuc.StatusCode);
                Assert.Equal("15.1 numaralı iç sandığın adedi veya ölçüleri eksik olduğu için üretim formu oluşturulamadı.",
                    sonuc.Error!.Message);
            }

            var sonrasi = await Durum();
            Assert.Equal((oncesi.Kayit, oncesi.Form, oncesi.FormKaydi, oncesi.Hareket, oncesi.Finans),
                (sonrasi.Kayit, sonrasi.Form, sonrasi.FormKaydi, sonrasi.Hareket, sonrasi.Finans));
            Assert.Equal(AmbalajUretimYardimcilari.Snapshot(oncesi.Plan), AmbalajUretimYardimcilari.Snapshot(sonrasi.Plan));
            Assert.Equal(oncesi.Plan.KaynakSonSenkronizasyonTarihi, sonrasi.Plan.KaynakSonSenkronizasyonTarihi);
            Assert.Equal(AmbalajUretimYardimcilari.Snapshot(oncesi.Ic), AmbalajUretimYardimcilari.Snapshot(sonrasi.Ic));
            Assert.Equal((false, 1000m), (sonrasi.Plan.KaynakSenkronizasyonuKilitliMi, sonrasi.Plan.En));
        });
    }

    /// <summary>
    /// Aynı iç sandığı üretim formu ve Özel Sandıklar "Finansa aktar" iki ayrı DbContext'te aktarmaya çalışır.
    /// (1) Aktar isteği kaydı formdan önce okumuş, form önce kaydetmiş: aktar isteği xmin çakışmasıyla reddedilir.
    /// (2) Aktar önce kaydetmiş: form iç sandığı aday saymaz. İki sırada da kaynak anahtarında tek iş kaydı ve tek
    /// aktarım hareketi kalır. Okuma anı, isteğin bağlamına kayıt önceden yüklenerek belirlenir; ikisinin aynı anda
    /// okuduğu durumda da ikinci yazan aynı xmin denetimine takılır.
    /// </summary>
    [PostgresRaporFact]
    [Trait("Category", "Postgres")]
    public async Task IcSandik_FormVeOzelAktarYarisi_IkinciYazanReddedilir_TekIsKaydiKalir()
    {
        await WithDatabase(async options =>
        {
            var tipId = await IcSandikProjesiKurAsync(options);
            var formOnce = await IcSandikEkleAsync(options, tipId, 701, 3);
            var aktarOnce = await IcSandikEkleAsync(options, tipId, 702, 1);

            async Task<Result<AmbalajFormSurumuDto>> Form(int sandikId)
            {
                await using var ctx = new AppDbContext(options);
                using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
                return await IcSandikFormHandler(ctx, uow).Handle(new()
                {
                    ProjeId = 70, KaynakSandikIdleri = [sandikId], IdempotencyAnahtari = Guid.NewGuid()
                }, default);
            }
            AmbalajOzelSandikFinansCommandHandler OzelAktar(AppDbContext ctx, IUnitOfWork uow)
            {
                var roller = OrtakRoller.TumIzinler();
                return new AmbalajOzelSandikFinansCommandHandler(uow, new User(), roller, new FinansTestServisleri(ctx, new User()).UretimAktarim,
                    new AmbalajKritikIslemDenetimi(uow, roller, new User()));
            }

            // (1) Aktar isteği kaydı okur → form iç sandığı aktarıp kaydeder → aktar isteği eski sürümle yazmaya çalışır.
            await using (var aktarCtx = new AppDbContext(options))
            {
                using var aktarUow = new UnitOfWork(aktarCtx, NullLogger<UnitOfWork>.Instance);
                var eski = await aktarCtx.Set<AmbalajUretimKaydi>().FindAsync(formOnce);
                Assert.False(eski!.UretimeAlindi);
                var form = await Form(701);
                Assert.True(form.IsSuccess, form.Error?.Message);
                await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
                    OzelAktar(aktarCtx, aktarUow).Handle(new() { SandikId = formOnce }, default));
            }

            // (2) Aktar önce kaydeder → form aynı iç sandığı yeniden aktarmaz.
            await using (var aktarCtx = new AppDbContext(options))
            {
                using var aktarUow = new UnitOfWork(aktarCtx, NullLogger<UnitOfWork>.Instance);
                var aktar = await OzelAktar(aktarCtx, aktarUow).Handle(new() { SandikId = aktarOnce }, default);
                Assert.True(aktar.IsSuccess, aktar.Error?.Message);
            }
            Assert.True((await Form(702)).IsSuccess);

            await using var verify = new AppDbContext(options);
            foreach (var (icId, beklenenAciklama) in new[]
                     {
                         (formOnce, (string?)AmbalajFormOlusturCommandHandler.IcSandikAktarimAciklamasi), (aktarOnce, null)
                     })
            {
                var ic = await verify.Set<AmbalajUretimKaydi>().AsNoTracking().SingleAsync(k => k.Id == icId);
                Assert.True(ic.UretimeAlindi);
                var akis = ic.IsAkisKimligi.ToString("D");
                var isKaydi = Assert.Single(await verify.Set<FinansIsKaydi>().Where(f => f.KaynakKayitId == akis).ToListAsync());
                Assert.True(isKaydi.KaynakAktif);
                var aktarimlar = await verify.Set<AmbalajUretimHareketi>()
                    .Where(h => h.AmbalajUretimKaydiId == icId && h.Islem == AmbalajOzelSandikFinansCommandHandler.AktarimIslemi)
                    .Select(h => new { h.IslemGrubu, h.Aciklama }).ToListAsync();
                Assert.Single(aktarimlar.Select(h => h.IslemGrubu).Distinct());
                Assert.All(aktarimlar, h => Assert.Equal(beklenenAciklama, h.Aciklama));
            }
        });
    }

    /// <summary>Proje 70: 15 (701) ve 16 (702) numaralı Ahşap Kapalı sandıklar, İç Sandık Katlanır tipi ve adet tarifesi.</summary>
    private static async Task<int> IcSandikProjesiKurAsync(DbContextOptions<AppDbContext> options)
    {
        await using var seed = new AppDbContext(options);
        seed.Projeler.Add(new Proje { Id = 70, ProjeNo = "PA-70", Musteri = "Sentetik" });
        seed.Sandiklar.AddRange(
            new Sandik { Id = 701, ProjeId = 70, SandikNo = "15", Ad = "Radyatör", TipId = (int)SandikTipi.AhsapKapali,
                Boy = 1400, En = 1000, Yukseklik = 1375 },
            new Sandik { Id = 702, ProjeId = 70, SandikNo = "16", Ad = "Fan", TipId = (int)SandikTipi.AhsapKapali,
                Boy = 1400, En = 1000, Yukseklik = 1375 });
        var tip = new AmbalajIcSandikSablonu { Ad = "QA iç A", SandikCinsi = AmbalajSandikCinsi.IcKatlanir, Boy = 800, En = 400, Yukseklik = 350 };
        seed.Add(tip);
        await seed.SaveChangesAsync();
        await seed.Database.ExecuteSqlRawAsync(
            "SELECT setval(pg_get_serial_sequence('\"AmbalajUretimKayitlari\"', 'Id'), (SELECT MAX(\"Id\") FROM \"AmbalajUretimKayitlari\"))");
        seed.ChangeTracker.Clear();
        await new FinansTestServisleri(seed, new User()).Urun.UrunOlusturAsync(new("ICA", "İç katlanır A",
            FinansFiyatlandirmaBirimi.Adet, true, 0, [new(null, FinansIsTuru.IcSandik, null, null, tip.Id)], 120m, "EUR", 20,
            new DateTime(2026, 1, 1)), default);
        return tip.Id;
    }

    /// <summary>Özel Sandıklar iç sandık kaydı (pencerenin gönderdiği gövdeyle aynı), gerçek senkron ve finansla.</summary>
    private static async Task<int> IcSandikEkleAsync(DbContextOptions<AppDbContext> options, int tipId, int ustSandikId, int adet)
    {
        await using var ctx = new AppDbContext(options);
        using var uow = new UnitOfWork(ctx, NullLogger<UnitOfWork>.Instance);
        var finans = new FinansTestServisleri(ctx, new User()).UretimAktarim;
        var roller = OrtakRoller.TumIzinler();
        var sonuc = await new AmbalajBagimsizSandikKaydetCommandHandler(uow, new User(),
                new AmbalajKaynakSenkronizasyonService(uow, finans), finans, new AmbalajKritikIslemDenetimi(uow, roller, new User()))
            .Handle(new()
            {
                ProjeId = 70, Tur = 3, UstKaynakSandikId = ustSandikId, IcSandikSablonId = tipId, Ad = "QA iç A",
                SandikTipi = IcSandikKatlanirKurali.SandikTipiAdi, Adet = adet, Boy = 800, En = 400, Yukseklik = 350, TalimatVeren = "Usta"
            }, default);
        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        return sonuc.Value!.Id;
    }

    private static AmbalajFormOlusturCommandHandler IcSandikFormHandler(AppDbContext ctx, IUnitOfWork uow)
    {
        var finans = new FinansTestServisleri(ctx, new User()).UretimAktarim;
        return new(uow, new User(), finans, new AmbalajKaynakSenkronizasyonService(uow, finans), new AmbalajFormIslemKilidi(ctx));
    }

    private static AmbalajFormOlusturCommandHandler Handler(AppDbContext ctx, IUnitOfWork uow, bool fail = false) =>
        new(uow, new User(), new Finans(fail), islemKilidi: new AmbalajFormIslemKilidi(ctx));

    private static async Task WithDatabase(Func<DbContextOptions<AppDbContext>, Task> test)
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("THREEK_TEST_POSTGRES"));
        Assert.True(connection.Host is "127.0.0.1" or "localhost");
        Assert.Equal(55439, connection.Port); Assert.Equal("postgres", connection.Database);
        var database = $"uretim_v2_tests_{Guid.NewGuid():N}";
        await using var admin = new NpgsqlConnection(connection.ConnectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            connection.Database = database;
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options;
            await using (var ctx = new AppDbContext(options))
            {
                await ctx.Database.EnsureCreatedAsync();
                ctx.Kullanicilar.Add(new() { Id = 7, RolId = 1, AdSoyad = "Sentetik Üretim Operatörü", Email = "uretim@example.invalid" });
                ctx.Set<AmbalajUretimKaydi>().Add(new()
                {
                    Id = 1, ManuelProjeNo = "SENTETIK", SandikNo = "1", Ad = "Kontra test", SandikCinsi = AmbalajSandikCinsi.Kontrplak,
                    Adet = 4, Boy = 50, En = 60, Yukseklik = 70, M3HesaplamaVersiyonu = "uygulanmaz-v1"
                });
                await ctx.SaveChangesAsync();
            }
            await test(options);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            // Yalnız bu testin oluşturduğu, sabit önek + GUID isimli sentetik veritabanı kaldırılır.
            Assert.Matches("^uretim_v2_tests_[a-f0-9]{32}$", database);
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{database}\" WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
    private sealed class User : ICurrentUserService { public int? UserId => 7; public bool IsAuthenticated => true; }
    private sealed class Roles : IRolService
    {
        public Task<bool> HasUserPermissionAsync(int id, string kod, YetkiTipi tip, CancellationToken ct = default) => Task.FromResult(true);
        public Task<List<MenuTanimi>> GetMenuAgaciAsync(CancellationToken ct = default) => Task.FromResult(new List<MenuTanimi>());
        public Task<List<RolYetki>> GetRolYetkileriAsync(int id, CancellationToken ct = default) => Task.FromResult(new List<RolYetki>());
        public Task YetkileriGuncelleAsync(int id, List<RolYetki> list, CancellationToken ct = default) => Task.CompletedTask;
    }
    private sealed class Finans(bool fail) : IFinansUretimAktarimService
    {
        public Task<FinansSenkronizasyonSonucModel> UretimKayitlariniAktarAsync(IReadOnlyList<FinansUretimAktarimModel> m, CancellationToken ct) =>
            fail ? throw new InvalidOperationException("Sentetik aktarım hatası") : Task.FromResult(new FinansSenkronizasyonSonucModel(0, m.Count, 0));
    }
    private sealed class FinansKaydedici : IFinansUretimAktarimService
    {
        public List<FinansUretimAktarimModel> Modeller { get; } = [];
        public Task<FinansSenkronizasyonSonucModel> UretimKayitlariniAktarAsync(IReadOnlyList<FinansUretimAktarimModel> m, CancellationToken ct)
        {
            Modeller.AddRange(m);
            return Task.FromResult(new FinansSenkronizasyonSonucModel(0, m.Count, 0));
        }
    }
    /// <summary>Finans servisinin kullanıcıya gösterilen iş kuralı reddi (409).</summary>
    private sealed class FinansRed : IFinansUretimAktarimService
    {
        public Task<FinansSenkronizasyonSonucModel> UretimKayitlariniAktarAsync(IReadOnlyList<FinansUretimAktarimModel> m, CancellationToken ct) =>
            throw IsKuraliException.Cakisma("Sentetik: üretim miktarı aktif sipariş miktarının altına düşürülemez.");
    }
}
