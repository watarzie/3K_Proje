using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Features.DashboardIslemleri.DTOs;
using _3K.Application.Features.DashboardIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;

namespace _3K.Application.Tests;

/// <summary>
/// Dashboard genel bakışının gerçek SQL'i (izole PostgreSQL): hafta sırası gruplaması (zaman farkının günü / 7), hafta
/// başına ayrık sandık sayısı, aralık pencereleri, sevk takvimi alt sayımları ve Finans onayının sayılmaması veritabanında
/// çalışır; proje tipi izni ve müdür kapsamı (Y-21) sayaçları süzer.
/// </summary>
public sealed class DashboardGenelBakisPostgresTests
{
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_GenelBakis_SayaclarEgilimTakvimOnaylar_TipVeKapsamSuzgeci()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var bugun = TurkeyTime.Now.Date;
            int benId, normalId, sahaId;
            await using (var db = new AppDbContext(options))
            {
                var ben = new Kullanici { AdSoyad = "Sentetik Müdür", Email = "m@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
                var baska = new Kullanici { AdSoyad = "Sentetik Talep", Email = "t@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
                db.AddRange(ben, baska);
                await db.SaveChangesAsync();

                Sandik S(string no, SandikDurum durum, DateTime? kapanma) => new()
                {
                    SandikNo = no, Ad = "QA", TipId = (int)SandikTipi.AhsapKapali, DurumId = (int)durum, KapanmaTarihi = kapanma
                };
                var normal = new Proje
                {
                    ProjeNo = "PG-N", Musteri = "QA", ProjeTipiId = (int)ProjeTipi.Normal, DurumId = (int)ProjeDurum.Hazirlaniyor,
                    PlanlananSevkTarihi = bugun.AddDays(3), ProjeMuduruKullaniciId = ben.Id
                };
                var kapanan = S("1", SandikDurum.Kapandi, bugun.AddMinutes(1));
                var sevkli = S("2", SandikDurum.Sevkedildi, bugun.AddDays(-8));
                normal.Sandiklar.Add(kapanan);
                normal.Sandiklar.Add(sevkli);
                var saha = new Proje
                {
                    ProjeNo = "PG-S", Musteri = "QA", ProjeTipiId = (int)ProjeTipi.Saha, DurumId = (int)ProjeDurum.Devam,
                    PlanlananSevkTarihi = bugun.AddDays(-2).AddHours(10), ProjeMuduruKullaniciId = baska.Id
                };
                var sahaSandik = S("1", SandikDurum.Sevkedildi, bugun.AddDays(-4));
                saha.Sandiklar.Add(sahaSandik);
                db.AddRange(normal, saha);
                await db.SaveChangesAsync();

                void Sevk(Proje p, int no, DateTime tarih, Sandik sandik)
                {
                    var sevkiyat = new Sevkiyat { ProjeId = p.Id, SevkiyatNo = no, SevkTarihi = tarih, KullaniciId = ben.Id };
                    sevkiyat.Sandiklar.Add(new SevkiyatSandik { Sandik = sandik });
                    db.Sevkiyatlar.Add(sevkiyat);
                }
                Sevk(normal, 1, bugun.AddDays(-40), sevkli);
                Sevk(normal, 2, bugun.AddHours(0.5), sevkli);  // kilit açılıp yeniden sevk: bugün bir kez
                Sevk(saha, 1, bugun.AddDays(-3), sahaSandik);

                db.HareketGecmisleri.AddRange(
                    new HareketGecmisi { ProjeId = normal.Id, KullaniciId = ben.Id, ReferansTipi = "Sandik", Islem = "Sandık Kapatıldı", Tarih = bugun.AddMinutes(2) },
                    new HareketGecmisi { ProjeId = saha.Id, KullaniciId = baska.Id, ReferansTipi = "Proje", Islem = "Sevk Edildi", Tarih = bugun.AddMinutes(1) });

                OnayBekleyenIslem Onay(int talepEden, string kod, int? projeId, string? referans = null) => new()
                {
                    IslemKodu = kod, IslemAciklamasi = "QA", TalepEdenKullaniciId = talepEden, ProjeId = projeId,
                    ReferansTipi = referans, Durum = OnayDurumu.Bekliyor
                };
                db.OnayBekleyenIslemler.AddRange(
                    Onay(ben.Id, OnayIslemKodlari.Genel, normal.Id),
                    Onay(ben.Id, OnayIslemKodlari.FinansPoIsOnayi, normal.Id, OnayReferansTipleri.FinansPoOnayTalebi),
                    Onay(baska.Id, OnayIslemKodlari.SandikKilidiAc, saha.Id, OnayReferansTipleri.Sandik),
                    Onay(baska.Id, OnayIslemKodlari.FinansPoIsOnayi, saha.Id, OnayReferansTipleri.FinansPoOnayTalebi));
                await db.SaveChangesAsync();
                (benId, normalId, sahaId) = (ben.Id, normal.Id, saha.Id);
            }

            async Task<DashboardGenelBakisDto> Calistir(OrtakRoller roller, SabitGorunurluk gorunurluk)
            {
                await using var db = new AppDbContext(options);
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                var sonuc = await new DashboardGenelBakisQueryHandler(uow, new EntityFrameworkReadQueryExecutor(), roller,
                        new OrtakUser(benId), gorunurluk, new OnayIslemRepository(db), new KendiDisindakiler(), new Etiketler())
                    .Handle(new DashboardGenelBakisQuery(), default);
                Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
                return sonuc.Value!;
            }

            var hepsi = await Calistir(OrtakRoller.TumIzinler(), SabitGorunurluk.Tumu);
            var op = hepsi.Operasyon!;
            Assert.Equal((2, 1), (op.AktifProje, op.YaklasanSevk));
            Assert.Equal((1, 1), (op.BugunKapananSandik, op.BugunSevkEdilenSandik));
            Assert.Equal((2, 1), (op.Son30GunSevkEdilenSandik, op.Onceki30GunSevkEdilenSandik));
            Assert.Equal([0, 0, 1, 2], op.SandikDurumlari.Select(d => d.SandikSayisi));

            var p = DashboardGenelBakisKurali.Pencereler(bugun);
            var beklenenKapanan = new int[12];
            var beklenenSevk = new int[12];
            foreach (var (tarih, dizi) in new[]
                     {
                         (bugun.AddMinutes(1), beklenenKapanan), (bugun.AddDays(-8), beklenenKapanan), (bugun.AddDays(-4), beklenenKapanan),
                         (bugun.AddDays(-40), beklenenSevk), (bugun.AddHours(0.5), beklenenSevk), (bugun.AddDays(-3), beklenenSevk)
                     })
                dizi[DashboardGenelBakisKurali.HaftaSirasi(tarih, p.EgilimBaslangici)]++;
            Assert.Equal(12, op.HaftalikEgilim.Count);
            Assert.Equal(beklenenKapanan, op.HaftalikEgilim.Select(h => h.KapananSandik));
            Assert.Equal(beklenenSevk, op.HaftalikEgilim.Select(h => h.SevkEdilenSandik));
            Assert.Equal(p.EgilimBaslangici, op.HaftalikEgilim[0].HaftaBaslangici);

            var takvim = hepsi.SevkTakvimi!;
            // Saha projesinin planlanan günü geçti: gecikmiş sevk panoda gösterilmez.
            Assert.Equal(1, takvim.ToplamKayit);
            Assert.Equal([(normalId, 3, 2, 2)],
                takvim.Kayitlar.Select(k => (k.ProjeId, k.KalanGun, k.ToplamSandik, k.HazirSandik)));

            var hareketler = hepsi.SonHareketler!;
            Assert.Equal(["PG-N", "PG-S"], hareketler.Select(h => h.ProjeNo));
            Assert.Equal("Sentetik Müdür", hareketler[0].KullaniciAdi);

            // Kendi talebi onaylanamaz; başkasının Finans PO onayı sayılmaz. Kendi Finans talebi "taleplerim"e girmez.
            var onay = hepsi.Onaylar!;
            Assert.Equal((1, 1), (onay.BekleyenSayisi, onay.TaleplerimBekleyen));
            Assert.Equal(OnayIslemKodlari.SandikKilidiAc, Assert.Single(onay.IlkKayitlar).IslemKodu);

            // Yalnız Normal okuma izni: saha projesi, sandığı, sevki ve hareketi hiçbir sayaca girmez.
            var normalci = await Calistir(OrtakRoller.Yalniz(YetkiKodlari.Dashboard, YetkiKodlari.Proje.AktifProjeler,
                YetkiKodlari.HareketGecmisi), SabitGorunurluk.Tumu);
            Assert.Equal([(int)ProjeTipi.Normal], normalci.GorunenProjeTipleri);
            Assert.Equal((1, 1, 1, 1), (normalci.Operasyon!.AktifProje, normalci.Operasyon.YaklasanSevk,
                normalci.Operasyon.Son30GunSevkEdilenSandik, normalci.Operasyon.Onceki30GunSevkEdilenSandik));
            Assert.Equal([normalId], normalci.SevkTakvimi!.Kayitlar.Select(k => k.ProjeId));
            Assert.Equal(["PG-N"], normalci.SonHareketler!.Select(h => h.ProjeNo));
            Assert.Null(normalci.Onaylar);

            // Y-21: müdür kapsamı yalnız kendi projesini sayar; başkasının projesindeki bekleyen onay görünmez.
            var mudur = await Calistir(OrtakRoller.TumIzinler(), SabitGorunurluk.Mudur(benId));
            Assert.Equal((1, 1, 1), (mudur.Operasyon!.AktifProje, mudur.Operasyon.YaklasanSevk, mudur.Operasyon.Son30GunSevkEdilenSandik));
            Assert.Equal(["PG-N"], mudur.SonHareketler!.Select(h => h.ProjeNo));
            Assert.Equal((0, 1), (mudur.Onaylar!.BekleyenSayisi, mudur.Onaylar.TaleplerimBekleyen));
        });
    }

    /// <summary>Bütün işlemleri onaylayabilir, kendi talebini onaylayamaz.</summary>
    private sealed class KendiDisindakiler : IOnayYetkiService
    {
        public Task<bool> KullaniciIslemOnaylayabilirMiAsync(int kullaniciId, string? islemKodu, int talepEdenKullaniciId,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task<OnayErisimKapsami> GetErisimKapsamiAsync(int kullaniciId, CancellationToken ct = default) =>
            Task.FromResult(new OnayErisimKapsami { TumIslemler = true, KendiTalepleriniOnaylayabilir = false });
    }

    private sealed class Etiketler : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase => $"Durum {id}";
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }
}
