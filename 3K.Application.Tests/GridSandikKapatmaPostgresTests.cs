using System.Data;
using System.Data.Common;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.GridNakliye;
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// Grid'den sandık kapatma (C-18) gerçek PostgreSQL'de, üretimdeki interceptor zinciriyle: başarıda kapanma tarihi yazılır ve
/// olay kaynağı Grid'dir (5), açılış/kapanış istatistiği ve Excel özeti bunu ayrı Grid sayacında gösterir; retten sonra sandık, olay ve hareket değişmez. Eşzamanlılık: kapatmanın anlık görüntüsünden
/// sonra satırı Grid İptal'e çeken yazar commit edilirse kapatma 409 ile geri alınır (sonra yeniden denenince reddedilir);
/// kapatma satır kilidini aldıktan sonra gelen yazar kapatma commit edilene kadar bekler. İkinci sıra "önce kapatma, sonra
/// İptal"e eşdeğerdir; Grid durum güncellemesi kapalı sandığı yeniden açmadığı için bu, sırayla da ulaşılabilen bir sonuçtur.
/// Sandık görünümünün toplu uygunluk sorgusu (G-116) sandık sayısından bağımsız komut sayısıyla tekil kararı verir.
/// </summary>
public sealed class GridSandikKapatmaPostgresTests
{
    private const int Iptal = (int)GridDurum.Iptal;

    [SandikPostgresFact]
    [Trait("Category", "Postgres")]
    public async Task Kapat_ButunUrunlerGridKapandi_KapanmaTarihiVeGridKaynakliOlayYazar()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);

            var sonuc = await k.KapatAsync();

            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            var sandik = await k.SandikAsync();
            Assert.Equal((int)SandikDurum.Kapandi, sandik.DurumId);
            Assert.NotNull(sandik.KapanmaTarihi);
            await using var db = new AppDbContext(temel);
            var olay = await db.SandikDurumOlaylari.AsNoTracking().SingleAsync(o => o.SandikId == k.SandikId);
            Assert.Equal((5, SandikDurumOlayTuru.Kapandi, (int?)(int)SandikDurum.Hazirlaniyor, (int)SandikDurum.Kapandi, (int?)k.KullaniciId),
                ((int)olay.Kaynak, olay.Tur, olay.EskiDurumId, olay.YeniDurumId, olay.KullaniciId));
            Assert.Equal(1, await db.HareketGecmisleri.CountAsync(h => h.Islem == "Grid Sandık Kapatma" && h.ReferansId == k.SandikId.ToString()));
            // Ürün satırlarına dokunulmaz.
            Assert.All(await db.CekiSatirlari.AsNoTracking().ToListAsync(), s => Assert.Equal((int)GridDurum.GridKapandi, s.GridDurumuId));

            // İstatistik Grid kapanmasını ayrı sayar (toplu/otomatik değildir); Excel özetinde de ayrı satırdır.
            var servis = new SandikDurumIstatistikService(db);
            var ozet = (await servis.IstatistikAsync(new(null, null, null, null), ProjeGorunurlukKapsami.Tumu, default)).Ozet;
            Assert.Equal((1, 0, 0, 1), (ozet.KapanmaSayisi, ozet.TopluKapanmaSayisi, ozet.OtomatikKapanmaSayisi, ozet.GridKapanmaSayisi));
            using var excel = new XLWorkbook(new MemoryStream(await servis.ExcelOlusturAsync(new(null, null, null, null), ProjeGorunurlukKapsami.Tumu, default)));
            var gridSatiri = Assert.Single(excel.Worksheet("Özet").RowsUsed(), r => r.Cell(1).GetString() == "– Grid'den");
            Assert.Equal(1, gridSatiri.Cell(2).GetValue<int>());
        });
    }

    [SandikPostgresFact]
    [Trait("Category", "Postgres")]
    public async Task Kapat_GridIptalSatirVarsa_400VeHicbirKayitDegismez()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            await k.SatiriIptalEtAsync();
            var once = await k.AnlikDurumAsync();

            var sonuc = await k.KapatAsync();

            Assert.Equal((400, "Sandıktaki bütün ürünler Grid Kapandı olmalıdır; 1 ürün Grid Kapandı değil."),
                (sonuc.StatusCode, sonuc.Error!.Message));
            Assert.Equal(once, await k.AnlikDurumAsync());
        });
    }

    /// <summary>
    /// Grid durum güncellemesi gibi Serializable bir yazar sandığı okuyup satırı İptal'e çeker ve commit etmeden bekler.
    /// Kapatma satır kilidinde bekler; yazar commit edilince kapatma serileştirme hatasıyla (409) geri alınır ve hiçbir şey
    /// yazmaz. Yeniden denenen kapatma güncel durumu görür ve reddedilir.
    /// </summary>
    [SandikPostgresFact]
    [Trait("Category", "Postgres")]
    public async Task Yaris_SatiriIptaleCekenYazarOnceyse_KapatmaBekler409OlurVeVeriDegismez()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            var once = await k.AnlikDurumAsync();

            await using var yazarDb = k.Db();
            await using var yazar = await yazarDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            _ = await yazarDb.Sandiklar.AsNoTracking().SingleAsync(s => s.Id == k.SandikId);
            var satir = await yazarDb.CekiSatirlari.SingleAsync(s => s.Id == k.IkinciSatirId);
            satir.GridDurumuId = Iptal;
            await yazarDb.SaveChangesAsync();

            var kapatma = Task.Run(() => k.KapatAsync());
            await Task.Delay(500);
            Assert.False(kapatma.IsCompleted);
            await yazar.CommitAsync();

            await Assert.ThrowsAsync<ConcurrencyConflictException>(() => kapatma);
            var sonra = await k.AnlikDurumAsync();
            Assert.Equal(once with { IkinciSatirGridDurumu = Iptal }, sonra);

            var tekrar = await k.KapatAsync();
            Assert.Equal(400, tekrar.StatusCode);
            Assert.Equal(sonra, await k.AnlikDurumAsync());
        });
    }

    /// <summary>
    /// Kapatma satır ve sandık kilidini aldıktan sonra başka bağlantı satırı İptal'e çekmeye çalışır: yazar kapatma commit
    /// edilene kadar bekler, sonra uygulanır. Sonuç "önce kapatma, sonra İptal" sırasıdır.
    /// </summary>
    [SandikPostgresFact]
    [Trait("Category", "Postgres")]
    public async Task Yaris_KapatmaKilidiAldiktanSonraGelenYazar_KapatmaBitenceBekler()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            var araya = new KilittenSonraIptalEt(k);

            var sonuc = await k.KapatAsync(araya);

            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            Assert.True(araya.Calisti);
            Assert.False(araya.YazarKilitAltindaBittiMi);
            await araya.Yazar!;

            var sandik = await k.SandikAsync();
            Assert.Equal((int)SandikDurum.Kapandi, sandik.DurumId);
            Assert.NotNull(sandik.KapanmaTarihi);
            Assert.Equal(Iptal, (await k.AnlikDurumAsync()).IkinciSatirGridDurumu);
        });
    }

    /// <summary>
    /// Sandık görünümünün toplu uygunluk sorgusu (G-116) gerçek PostgreSQL'de: veritabanı komut sayısı sandık sayısıyla
    /// büyümez (N+1 yok) ve her sandığın kararı tekil uygunluk sorgusuyla aynıdır. Sorgu veri değiştirmez.
    /// </summary>
    [SandikPostgresFact]
    [Trait("Category", "Postgres")]
    public async Task TopluSorgu_KomutSayisiSandikSayisiylaBuyumez_KararTekilleAyni()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            var tekSandikta = await k.TopluDurumlarAsync();
            Assert.Equal([(k.SandikId, true, (string?)null)], tekSandikta.Durumlar.Select(d => (d.SandikId, d.Kapatilabilir, d.Neden)));

            // Üç sandık daha: biri Grid İptal satırlı, biri boş, biri ilk sandığın satırının bölünmüş payını taşır.
            await using (var db = k.Db())
            {
                var ilkSatir = await db.CekiSatirlari.SingleAsync(s => s.Id == k.IlkSatirId);
                var ceki = await db.Cekiler.SingleAsync(c => c.Id == ilkSatir.CekiId);
                var iptalli = new Sandik { ProjeId = k.ProjeId, SandikNo = "13", DurumId = (int)SandikDurum.Hazirlaniyor };
                db.SandikIcerikleri.Add(new SandikIcerik
                {
                    Sandik = iptalli,
                    CekiSatiri = new CekiSatiri
                    {
                        Ceki = ceki, SiraNo = 3, BarkodNo = "G-3", Aciklama = "Ürün", IstenenAdet = 1, GridDurumuId = Iptal
                    },
                    TahsisMiktari = 1
                });
                db.Sandiklar.Add(new Sandik { ProjeId = k.ProjeId, SandikNo = "14", DurumId = (int)SandikDurum.Bos });
                db.SandikIcerikleri.Add(new SandikIcerik
                {
                    Sandik = new Sandik { ProjeId = k.ProjeId, SandikNo = "15", DurumId = (int)SandikDurum.Hazirlaniyor },
                    CekiSatiriId = k.IlkSatirId,
                    TahsisMiktari = 1
                });
                await db.SaveChangesAsync();
            }
            var once = await k.AnlikDurumAsync();

            var dortSandikta = await k.TopluDurumlarAsync();

            Assert.Equal(tekSandikta.KomutSayisi, dortSandikta.KomutSayisi);
            // Ekleme sırası kimlik sırasını garanti etmez; karar sandık numarasıyla eşlenir, liste kimlik sırasındadır.
            Assert.Equal(dortSandikta.Durumlar.Select(d => d.SandikId).Order(), dortSandikta.Durumlar.Select(d => d.SandikId));
            Assert.Equal(
                [("12", true, (string?)null),
                    ("13", false, "Sandıktaki bütün ürünler Grid Kapandı olmalıdır; 1 ürün Grid Kapandı değil."),
                    ("14", false, GridSandikKapanisKurali.BosSandikMesaji), ("15", true, null)],
                dortSandikta.Durumlar.OrderBy(d => d.SandikNo).Select(d => (d.SandikNo, d.Kapatilabilir, d.Neden)));
            foreach (var durum in dortSandikta.Durumlar)
            {
                var tekil = await k.TekilDurumAsync(durum.SandikId);
                Assert.Equal((tekil.Kapatilabilir, tekil.Neden, tekil.DurumId), (durum.Kapatilabilir, durum.Neden, durum.DurumId));
            }
            Assert.Equal(once, await k.AnlikDurumAsync());
        });
    }

    /// <summary>Bağlamın çalıştırdığı veritabanı komutlarını sayar.</summary>
    private sealed class KomutSayaci : DbCommandInterceptor
    {
        public int Sayi { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Sayi++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Sayi++;
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Sayi++;
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed record AnlikDurum(int SandikDurumId, DateTime? KapanmaTarihi, uint SandikVersion, int OlaySayisi,
        int HareketSayisi, int IlkSatirGridDurumu, int IkinciSatirGridDurumu);

    private sealed class Kurgu
    {
        public string BaglantiCumlesi { get; private set; } = string.Empty;
        public int ProjeId { get; private set; }
        public int SandikId { get; private set; }
        public int IlkSatirId { get; private set; }
        public int IkinciSatirId { get; private set; }
        public int KullaniciId { get; private set; }
        public OrtakUser Kullanici => new(KullaniciId);

        /// <summary>Hazırlanıyor sandıkta iki ürün; ikisinin de satırı Grid Kapandı.</summary>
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
            }
            await using (var db = kurgu.Db())
            {
                var proje = new Proje { ProjeNo = "PA-GRID-KAPAT", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Normal };
                var ceki = new Ceki { Proje = proje, OrijinalDosyaYolu = "ceki.xlsx", YuklemeTarihi = new DateTime(2026, 11, 1, 9, 0, 0) };
                var sandik = new Sandik { Proje = proje, SandikNo = "12", DurumId = (int)SandikDurum.Hazirlaniyor };
                CekiSatiri Satir(int sira)
                {
                    var satir = new CekiSatiri
                    {
                        Ceki = ceki, SiraNo = sira, BarkodNo = $"G-{sira}", Aciklama = "Ürün", IstenenAdet = 2,
                        GridDurumuId = (int)GridDurum.GridKapandi
                    };
                    db.SandikIcerikleri.Add(new SandikIcerik { Sandik = sandik, CekiSatiri = satir, TahsisMiktari = 2 });
                    return satir;
                }
                var ilk = Satir(1);
                var ikinci = Satir(2);
                await db.SaveChangesAsync();
                (kurgu.ProjeId, kurgu.SandikId, kurgu.IlkSatirId, kurgu.IkinciSatirId) = (proje.Id, sandik.Id, ilk.Id, ikinci.Id);
            }
            return kurgu;
        }

        /// <summary>Üretimdeki DI sırasıyla, her bağlam için yeni interceptor örnekleri.</summary>
        public AppDbContext Db(params IInterceptor[] ek) =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(BaglantiCumlesi)
                .AddInterceptors(
                [
                    new SandikDurumOlayInterceptor(Kullanici),
                    new SandikKaliteOnayInterceptor(Kullanici, NullLogger<SandikKaliteOnayInterceptor>.Instance),
                    new GridSevkKaydiInterceptor(new GridSevkBaglamDurumu(), Kullanici, NullLogger<GridSevkKaydiInterceptor>.Instance),
                    new AuditInterceptor(Kullanici),
                    new ProjectLockInterceptor(),
                    .. ek
                ]).Options);

        public async Task<Result> KapatAsync(params IInterceptor[] ek)
        {
            await using var db = Db(ek);
            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
            return await new GridSandikKapatCommandHandler(uow, Kullanici, new HareketService(uow, db), new SahaTamamlamaService(db),
                    new GridSandikKapanisKilidi(db))
                .Handle(new GridSandikKapatCommand { ProjeId = ProjeId, SandikId = SandikId }, default);
        }

        /// <summary>Projenin toplu kapanış uygunluğu ve bu sorgunun çalıştırdığı veritabanı komutu sayısı.</summary>
        public async Task<(List<Features.GridIslemleri.DTOs.GridSandikKapanisDurumuDto> Durumlar, int KomutSayisi)> TopluDurumlarAsync()
        {
            var sayac = new KomutSayaci();
            await using var db = Db(sayac);
            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
            var sonuc = await new GetGridSandikKapanisDurumlariQueryHandler(uow, new SahaTamamlamaService(db))
                .Handle(new GetGridSandikKapanisDurumlariQuery { ProjeId = ProjeId }, default);
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return (sonuc.Value!, sayac.Sayi);
        }

        public async Task<Features.GridIslemleri.DTOs.GridSandikKapanisDurumuDto> TekilDurumAsync(int sandikId)
        {
            await using var db = Db();
            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
            var sonuc = await new GetGridSandikKapanisDurumuQueryHandler(uow, new SahaTamamlamaService(db))
                .Handle(new GetGridSandikKapanisDurumuQuery { ProjeId = ProjeId, SandikId = sandikId }, default);
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return sonuc.Value!;
        }

        /// <summary>Ayrı bağlantıda, kendi kısa transaction'ında (READ COMMITTED) ikinci satırı Grid İptal yapar.</summary>
        public async Task SatiriIptalEtAsync()
        {
            await using var db = Db();
            var satir = await db.CekiSatirlari.SingleAsync(s => s.Id == IkinciSatirId);
            satir.GridDurumuId = Iptal;
            await db.SaveChangesAsync();
        }

        public async Task<Sandik> SandikAsync()
        {
            await using var db = Db();
            return await db.Sandiklar.AsNoTracking().SingleAsync(s => s.Id == SandikId);
        }

        public async Task<AnlikDurum> AnlikDurumAsync()
        {
            await using var db = Db();
            var sandik = await db.Sandiklar.AsNoTracking().SingleAsync(s => s.Id == SandikId);
            var satirlar = await db.CekiSatirlari.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.GridDurumuId);
            return new AnlikDurum(sandik.DurumId, sandik.KapanmaTarihi, sandik.Version,
                await db.SandikDurumOlaylari.CountAsync(o => o.SandikId == SandikId),
                await db.HareketGecmisleri.CountAsync(h => h.ReferansTipi == "Sandik" && h.ReferansId == SandikId.ToString()),
                satirlar[IlkSatirId], satirlar[IkinciSatirId]);
        }
    }

    /// <summary>
    /// Kapatmanın sandık kilidi komutu döndükten hemen sonra (kapatma transaction'ı açıkken) ayrı bağlantıda satırı İptal'e
    /// çeken yazarı başlatır ve yarım saniye bekler; yazar o sürede bitmemelidir (bir kez).
    /// </summary>
    private sealed class KilittenSonraIptalEt(Kurgu kurgu) : DbCommandInterceptor
    {
        public bool Calisti { get; private set; }
        public bool YazarKilitAltindaBittiMi { get; private set; }
        public Task? Yazar { get; private set; }

        public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (!Calisti && command.CommandText.Contains("FROM \"Sandiklar\"", StringComparison.Ordinal) &&
                command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal))
            {
                Calisti = true;
                Yazar = Task.Run(kurgu.SatiriIptalEtAsync, CancellationToken.None);
                await Task.Delay(500, CancellationToken.None);
                YazarKilitAltindaBittiMi = Yazar.IsCompleted;
            }
            return result;
        }
    }
}
