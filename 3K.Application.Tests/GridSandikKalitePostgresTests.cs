using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.GridNakliye;

namespace _3K.Application.Tests;

/// <summary>
/// Grid'den kalite onayı (C-23) gerçek PostgreSQL'de, üretimdeki interceptor zinciri ve kalite kilidiyle: Grid kapatır →
/// sandık listesinde <c>GridKapattiMi</c> → Grid kalite penceresi → beş madde Grid'den Uygun (son madde onayı yazar) →
/// tekil onay "zaten onaylı" → gerekçeyle kaldırma; 3K sandığı açıp yeniden kapatınca liste <c>GridKapattiMi</c>'yi düşürür
/// ve Grid komutu 409 alır, hiçbir şey yazmaz. Ayrıca "Grid kapattı" kuralının SQL ifadesi (<see cref="SandikGridKapanisKurali.GridKapattiIfadesi"/>)
/// veritabanında bellekteki kararla aynı sandıkları seçer.
/// </summary>
public sealed class GridSandikKalitePostgresTests
{
    [SandikPostgresFact]
    [Trait("Category", "Postgres")]
    public async Task UctanUca_GridKapatMaddeOnayKaldir_3KYenidenKapatinca409()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            Assert.True((await k.GridKapatAsync()).IsSuccess);
            Assert.True((await k.ListeAsync()).GridKapattiMi);

            var pencere = await k.KaliteKontrolAsync();
            Assert.Equal((false, 0, 5), (pencere.GecerliOnayVar, pencere.UygunSayisi, pencere.ToplamMadde));

            foreach (var madde in pencere.Maddeler)
            {
                var sonuc = await k.SonucVerAsync(madde.TanimId);
                Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            }
            await using (var db = new AppDbContext(temel))
            {
                var onay = await db.SandikKaliteOnaylari.AsNoTracking().SingleAsync(o => o.SandikId == k.SandikId);
                var sandik = await db.Sandiklar.AsNoTracking().SingleAsync(s => s.Id == k.SandikId);
                // Onay 3K'dakiyle aynı tabloya, işlemi yapan kullanıcı ve sandığın Grid kapanışının tarihiyle yazılır.
                Assert.Equal((k.KullaniciId, sandik.KapanmaTarihi, (DateTime?)null),
                    (onay.OnaylayanKullaniciId, onay.KapanmaTarihi, onay.KaldirmaTarihi));
                Assert.Equal(5, await db.SandikKaliteKontrolMaddeleri.CountAsync(m => m.SandikId == k.SandikId && m.KaldirmaTarihi == null));
            }
            var liste = await k.ListeAsync();
            Assert.Equal((true, true), (liste.GridKapattiMi, liste.KaliteOnayliMi));

            var tekrar = await k.OnaylaAsync();
            Assert.Equal((0, 1), (tekrar.Value!.OnaylananSayisi, tekrar.Value.ZatenOnayliSayisi));
            Assert.True((await k.KaldirAsync("Kapak hasarlı")).IsSuccess);
            Assert.True((await k.GecmisAsync()).Kayitlar.Single().KaldirmaTarihi is not null);

            // 3K sandığı açıp yeniden kapatır: şimdiki kapanış artık Grid'in değil.
            await k.UcKAcipYenidenKapatAsync();
            Assert.False((await k.ListeAsync()).GridKapattiMi);
            int OnaySayisi() { using var db = new AppDbContext(temel); return db.SandikKaliteOnaylari.Count(); }
            var onaylarOnce = OnaySayisi();

            var ret = await k.OnaylaAsync();
            var maddeRet = await k.SonucVerAsync(pencere.Maddeler[0].TanimId);

            Assert.Equal((409, SandikGridKapanisKurali.GridKapatmadiMesaji), (ret.StatusCode, ret.Error!.Message));
            Assert.Equal(409, maddeRet.StatusCode);
            Assert.Equal(onaylarOnce, OnaySayisi());
            await using (var db = new AppDbContext(temel))
                Assert.Equal(0, await db.SandikKaliteKontrolMaddeleri.CountAsync(m => m.SandikId == k.SandikId && m.KaldirmaTarihi == null));
        });
    }

    /// <summary>
    /// SQL ifadesi ile bellekteki karar aynı sandıkları seçer: Grid kapattı (Kapandı ve Sevk edildi), 3K kapattı, Grid
    /// kapattı sonra 3K açıp yeniden kapattı, açık sandık ve olaysız eski kapanış. Zaman damgası veritabanından okunan
    /// değerle karşılaştırılır (mikrosaniye).
    /// </summary>
    [SandikPostgresFact]
    [Trait("Category", "Postgres")]
    public async Task GridKapattiIfadesi_VeritabanindaBellektekiKararlaAyni()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            int projeId;
            var gridKapanis = new DateTime(2026, 12, 8, 9, 0, 0).AddTicks(1234560);
            var ucKKapanis = new DateTime(2026, 12, 8, 11, 0, 0).AddTicks(7654320);
            await using (var db = new AppDbContext(temel))
            {
                var proje = new Proje { ProjeNo = "PA-GRID-KALITE", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal };
                db.Projeler.Add(proje);
                await db.SaveChangesAsync();
                projeId = proje.Id;
                Sandik Sandik(string no, SandikDurum durum, DateTime? kapanma)
                {
                    var s = new Sandik { ProjeId = projeId, SandikNo = no, DurumId = (int)durum, KapanmaTarihi = kapanma };
                    db.Sandiklar.Add(s);
                    return s;
                }
                void Olay(Sandik s, SandikDurumOlayTuru tur, SandikDurumOlayKaynagi kaynak, DateTime tarih) =>
                    db.SandikDurumOlaylari.Add(new SandikDurumOlayi
                    {
                        ProjeId = projeId, Sandik = s, SandikNo = s.SandikNo, Tur = tur, Kaynak = kaynak,
                        YeniDurumId = tur == SandikDurumOlayTuru.Kapandi ? (int)SandikDurum.Kapandi : (int)SandikDurum.Hazirlaniyor, Tarih = tarih
                    });
                Olay(Sandik("1", SandikDurum.Kapandi, gridKapanis), SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, gridKapanis);
                Olay(Sandik("2", SandikDurum.Sevkedildi, gridKapanis), SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, gridKapanis);
                Olay(Sandik("3", SandikDurum.Kapandi, ucKKapanis), SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, ucKKapanis);
                var yeniden = Sandik("4", SandikDurum.Kapandi, ucKKapanis);
                Olay(yeniden, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, gridKapanis);
                Olay(yeniden, SandikDurumOlayTuru.Acildi, SandikDurumOlayKaynagi.Elle, gridKapanis.AddMinutes(10));
                Olay(yeniden, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Toplu, ucKKapanis);
                var acik = Sandik("5", SandikDurum.Hazirlaniyor, null);
                Olay(acik, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, gridKapanis);
                Olay(acik, SandikDurumOlayTuru.Acildi, SandikDurumOlayKaynagi.Elle, gridKapanis.AddMinutes(10));
                Sandik("6", SandikDurum.Kapandi, gridKapanis);
                await db.SaveChangesAsync();
            }

            await using (var db = new AppDbContext(temel))
            {
                var sql = await db.Sandiklar.AsNoTracking()
                    .Where(s => s.ProjeId == projeId)
                    .Where(SandikGridKapanisKurali.GridKapattiIfadesi(db.SandikDurumOlaylari))
                    .Select(s => s.SandikNo).OrderBy(x => x).ToListAsync();
                var sandiklar = await db.Sandiklar.AsNoTracking().Where(s => s.ProjeId == projeId).ToListAsync();
                var olaylar = await db.SandikDurumOlaylari.AsNoTracking().ToListAsync();
                var bellek = sandiklar.Where(s => SandikGridKapanisKurali.GridKapattiMi(s, olaylar))
                    .Select(s => s.SandikNo).OrderBy(x => x).ToList();

                Assert.Equal(["1", "2"], bellek);
                Assert.Equal(bellek, sql);
            }
        });
    }

    private sealed class Kurgu
    {
        private string BaglantiCumlesi { get; set; } = string.Empty;
        public int ProjeId { get; private set; }
        public int SandikId { get; private set; }
        public int KullaniciId { get; private set; }
        public OrtakUser Kullanici => new(KullaniciId);

        /// <summary>Hazırlanıyor sandıkta iki ürün, satırları Grid Kapandı; beş başlangıç kalite maddesi.</summary>
        public static async Task<Kurgu> KurAsync(DbContextOptions<AppDbContext> temel)
        {
            var kurgu = new Kurgu();
            await using (var db = new AppDbContext(temel))
            {
                kurgu.BaglantiCumlesi = db.Database.GetConnectionString()!;
                var kullanici = new Kullanici { AdSoyad = "Grid Sorumlusu", BasHarf = "GS", Email = "gs@ornek.invalid", RolId = 1 };
                db.Kullanicilar.Add(kullanici);
                await db.SaveChangesAsync();
                kurgu.KullaniciId = kullanici.Id;
                await KaliteMaddeTestDestegi.TanimlariEkleAsync(db);
            }
            await using (var db = kurgu.Db())
            {
                var proje = new Proje { ProjeNo = "PA-GRID-KALITE", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Normal };
                var ceki = new Ceki { Proje = proje, OrijinalDosyaYolu = "ceki.xlsx", YuklemeTarihi = new DateTime(2026, 11, 1, 9, 0, 0) };
                var sandik = new Sandik { Proje = proje, SandikNo = "12", DurumId = (int)SandikDurum.Hazirlaniyor };
                for (var sira = 1; sira <= 2; sira++)
                {
                    var satir = new CekiSatiri
                    {
                        Ceki = ceki, SiraNo = sira, BarkodNo = $"G-{sira}", Aciklama = "Ürün", IstenenAdet = 2,
                        GridDurumuId = (int)GridDurum.GridKapandi
                    };
                    db.SandikIcerikleri.Add(new SandikIcerik { Sandik = sandik, CekiSatiri = satir, TahsisMiktari = 2 });
                }
                await db.SaveChangesAsync();
                (kurgu.ProjeId, kurgu.SandikId) = (proje.Id, sandik.Id);
            }
            return kurgu;
        }

        /// <summary>Üretimdeki DI sırasıyla, her bağlam için yeni interceptor örnekleri.</summary>
        private AppDbContext Db() =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(BaglantiCumlesi)
                .AddInterceptors(
                    new SandikDurumOlayInterceptor(Kullanici),
                    new SandikKaliteOnayInterceptor(Kullanici, NullLogger<SandikKaliteOnayInterceptor>.Instance),
                    new GridSevkKaydiInterceptor(new GridSevkBaglamDurumu(), Kullanici, NullLogger<GridSevkKaydiInterceptor>.Instance),
                    new AuditInterceptor(Kullanici),
                    new ProjectLockInterceptor()).Options);

        private async Task<T> CalistirAsync<T>(Func<UnitOfWork, AppDbContext, Task<T>> islem)
        {
            await using var db = Db();
            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
            return await islem(uow, db);
        }

        public Task<Result> GridKapatAsync() =>
            CalistirAsync((uow, db) => new GridSandikKapatCommandHandler(uow, Kullanici, new HareketService(uow, db),
                    new SahaTamamlamaService(db), new GridSandikKapanisKilidi(db))
                .Handle(new GridSandikKapatCommand { ProjeId = ProjeId, SandikId = SandikId }, default));

        public Task<Result<SandikKaliteKontrolDto>> SonucVerAsync(int tanimId) =>
            CalistirAsync((uow, db) => new GridSandikKaliteMaddesiIsaretleCommandHandler(uow, Kullanici,
                    new EntityFrameworkReadQueryExecutor(), new SahaTamamlamaService(db), new SandikKaliteOnayKilidi(db))
                .Handle(new GridSandikKaliteMaddesiIsaretleCommand
                {
                    ProjeId = ProjeId, SandikId = SandikId, MaddeTanimId = tanimId, Sonuc = SandikKaliteMaddeSonucu.Uygun
                }, default));

        public Task<Result<SandikKaliteOnaySonucDto>> OnaylaAsync() =>
            CalistirAsync((uow, db) => new GridSandikKaliteOnaylaCommandHandler(uow, Kullanici, new SahaTamamlamaService(db),
                    new SandikKaliteOnayKilidi(db))
                .Handle(new GridSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikId = SandikId }, default));

        public Task<Result> KaldirAsync(string gerekce) =>
            CalistirAsync((uow, db) => new GridSandikKaliteOnayiKaldirCommandHandler(uow, new HareketService(uow, db), Kullanici,
                    new SandikKaliteOnayKilidi(db))
                .Handle(new GridSandikKaliteOnayiKaldirCommand { ProjeId = ProjeId, SandikId = SandikId, Gerekce = gerekce }, default));

        public async Task<SandikKaliteKontrolDto> KaliteKontrolAsync()
        {
            var sonuc = await CalistirAsync((uow, _) => new GetGridSandikKaliteQueryHandlers(uow, new EntityFrameworkReadQueryExecutor())
                .Handle(new GetGridSandikKaliteKontrolQuery { ProjeId = ProjeId, SandikId = SandikId }, default));
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return sonuc.Value!;
        }

        public async Task<SandikKaliteOnayGecmisiDto> GecmisAsync()
        {
            var sonuc = await CalistirAsync((uow, _) => new GetGridSandikKaliteQueryHandlers(uow, new EntityFrameworkReadQueryExecutor())
                .Handle(new GetGridSandikKaliteOnayGecmisiQuery { ProjeId = ProjeId, SandikId = SandikId }, default));
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return sonuc.Value!;
        }

        public async Task<SandikDto> ListeAsync()
        {
            var sonuc = await CalistirAsync((uow, db) => new GetProjeSandiklariQueryHandler(new SandikService(uow, db), new Lookup(),
                    new SahaTamamlamaService(db), new SahaAktarimSilmeKorumaService(db), uow, new EntityFrameworkReadQueryExecutor())
                .Handle(new GetProjeSandiklariQuery { ProjeId = ProjeId }, default));
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return Assert.Single(sonuc.Value!, s => s.Id == SandikId);
        }

        /// <summary>
        /// 3K'nın açıp yeniden kapatması (kaydetme anında interceptor açılış ve kapanış olayını yazar, kapanma tarihini
        /// yeniler); kalite onayı ve maddeler kapanma tarihine bağlı olduğu için düşer.
        /// </summary>
        public async Task UcKAcipYenidenKapatAsync()
        {
            await using var db = Db();
            var sandik = await db.Sandiklar.SingleAsync(s => s.Id == SandikId);
            sandik.DurumId = (int)SandikDurum.Hazirlaniyor;
            await db.SaveChangesAsync();
            sandik.DurumId = (int)SandikDurum.Kapandi;
            await db.SaveChangesAsync();
        }
    }

    private sealed class Lookup : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase => id.ToString();
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }
}
