using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Behaviors;
using _3K.Application.Common;
using _3K.Application.Features.ProjeIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.Cekiler;

namespace _3K.Application.Tests;

/// <summary>
/// Proje görünürlük kapısı gerçek PostgreSQL'de (Madde 2, Y-21; izole sunucu, <c>THREEK_TEST_POSTGRES</c> yoksa atlanır).
/// Kapsam gerçek rol izninden (betik 48) ve projenin müdür kullanıcısından okunur, kimlikler gerçek ilişkilerden projeye
/// çözülür:
/// kapsamı sınırlı kullanıcı kendi projesinin sandığını açar, başkasınınkini ve olmayanı aynı 403'le açamaz; saha projesi
/// ve kaynak projesi birlikte kapsamda olmalıdır; Admin de kendi rolüyle değerlendirilir. Çeki yüklemesi ve revizyon
/// kapsam dışı projeye ya da başka kullanıcıya eşleşen ada hiçbir şey yazmadan 403 döner; müdür seçenekleri kapsamla
/// süzülür. Adlar sentetiktir.
/// </summary>
public sealed class ProjeGorunurlukKapisiPostgresTests
{
    private const string Betik48 = "uygulandi/2026-12/20261205_01_Proje_Mudurleri.sql";

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SinirliKullanici_KendiSandiginiAcar_BaskasininkiVeOlmayan403_SahaVeKaynak()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            await using var db = new AppDbContext(options);
            var kullanici = new DegisenKullanici(v.MudurKullaniciId);
            var kapi = new Kapi(db, kullanici);

            // Kendi projesinin ve kendi saha projesinin sandığı açılır.
            Assert.True((await kapi.Run(new GetSandikIcerikQuery { SandikId = v.KendiSandikId })).IsSuccess);
            Assert.True((await kapi.Run(new GetSandikIcerikQuery { SandikId = v.SahaSandikId })).IsSuccess);

            // Başkasının, müdürsüz projenin ve olmayan sandık aynı 403.
            var baskasi = await kapi.Run(new GetSandikIcerikQuery { SandikId = v.BaskaSandikId });
            var mudursuz = await kapi.Run(new GetSandikIcerikQuery { SandikId = v.MudursuzSandikId });
            var olmayan = await kapi.Run(new GetSandikIcerikQuery { SandikId = int.MaxValue });
            Assert.All([baskasi, mudursuz, olmayan], r =>
                Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), (r.StatusCode, r.Error!.Message)));
            Assert.Equal(2, kapi.Executed);

            // Saha ve kaynak: kaynağı kendi projesi olan aktarım geri alınabilir; kaynağı başka müdürün projesi olan alınamaz.
            Assert.True((await kapi.Run(new SahaAktarimiGeriAlCommand { SahaAktarimId = v.KendiKaynakliAktarimId })).IsSuccess);
            Assert.Equal(403, (await kapi.Run(new SahaAktarimiGeriAlCommand { SahaAktarimId = v.BaskaKaynakliAktarimId })).StatusCode);
            Assert.True((await kapi.Run(new GetProjedenKarsilamaKaynaklariQuery
                { HedefProjeId = v.SahaProjeId, KaynakProjeId = v.KendiProjeId })).IsSuccess);
            Assert.Equal(403, (await kapi.Run(new GetProjedenKarsilamaKaynaklariQuery
                { HedefProjeId = v.SahaProjeId, KaynakProjeId = v.BaskaProjeId })).StatusCode);
            // Çeki satırı kimliği (proje bağı olmayan eski uç) gerçek ilişkiyle çözülür.
            Assert.Equal(403, (await kapi.Run(new SahaAktarimGeriAlCommand { SahaCekiSatiriId = v.BaskaSatirId })).StatusCode);
            Assert.True((await kapi.Run(new SahaAktarimGeriAlCommand { SahaCekiSatiriId = v.KendiSatirId })).IsSuccess);

            // Bütün projeleri gören kullanıcı (betik 48'den R'si olan rol) her şeyi açar; olmayan kayıt kapıya takılmaz.
            kullanici.KullaniciId = v.YoneticiKullaniciId;
            var yonetici = new Kapi(db, kullanici);
            Assert.True((await yonetici.Run(new GetSandikIcerikQuery { SandikId = v.BaskaSandikId })).IsSuccess);
            Assert.True((await yonetici.Run(new GetSandikIcerikQuery { SandikId = int.MaxValue })).IsSuccess);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Admin_KendiRoluyle_TumProjelerIzniKaldirilincaKapsamiSinirli_OnbellekKullaniciyaBagli()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            await using var db = new AppDbContext(options);

            // Aynı kapsam servisi farklı kullanıcıyla sorulursa önceki kullanıcının kapsamını döndürmez.
            var kullanici = new DegisenKullanici(v.YoneticiKullaniciId);
            var servis = new ProjeGorunurlukService(new RolService(db), kullanici);
            Assert.True((await servis.KapsamAsync()).TumProjeler);
            kullanici.KullaniciId = v.MudurKullaniciId;
            var mudur = await servis.KapsamAsync();
            Assert.Equal((false, (int?)v.MudurKullaniciId), (mudur.TumProjeler, mudur.MudurKullaniciId));

            // Admin rolünden bütün projeler izni kaldırılır: Admin bypass değildir, hiçbir projenin müdürü olmadığından görmez.
            // Kontrol sorgusu (kontrol/Tum_Projeler_Izni_Olmayan_Roller.sql): betikten sonra açılan izinsiz müdür rolü listelenir,
            // 5277 R'si olan Admin listelenmez; izin kaldırılınca Admin de görünür (iki kullanıcı: biri başka projenin müdürü).
            Assert.Equal([(77, 1L, 1L, 0L)], await SinirliRollerAsync(db));
            await db.Database.ExecuteSqlRawAsync(
                $"DELETE FROM \"RolYetkileri\" WHERE \"RolId\" = {SistemRolleri.AdminId} AND \"MenuTanimiId\" = 5277");
            Assert.Equal([(SistemRolleri.AdminId, 2L, 1L, 1L), (77, 1L, 1L, 0L)], await SinirliRollerAsync(db));
            await using var temiz = new AppDbContext(options);
            var kapi = new Kapi(temiz, new DegisenKullanici(v.YoneticiKullaniciId));
            Assert.Equal(403, (await kapi.Run(new GetSandikIcerikQuery { SandikId = v.KendiSandikId })).StatusCode);
            Assert.Equal(0, kapi.Executed);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_CekiYukleme_SinirliKullanici_KapsamDisiProjeVeMudur403_HicbirSeyYazilmaz_KendiMuduruYuklenir()
    {
        var uploads = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "Uploads"));
        var baz = System.Security.Cryptography.RandomNumberGenerator.GetInt32(1_000_000_000, 2_000_000_000);
        var klasorler = Enumerable.Range(1, 5).Select(i => Path.Combine(uploads, (baz + i).ToString())).ToList();
        Assert.All(klasorler, k => Assert.False(Directory.Exists(k)));
        try
        {
            await FinansPostgresTests.InDatabase(async options =>
            {
                var v = await KurAsync(options);
                await using (var hazirlik = new AppDbContext(options))
                {
                    await hazirlik.Database.ExecuteSqlAsync(
                        $"SELECT setval(pg_get_serial_sequence('\"Projeler\"', 'Id'), {baz})");
                    // Çekisi henüz yüklenmemiş, başka müdürün mevcut projesi.
                    hazirlik.Projeler.Add(new Proje { ProjeNo = "PG-BASKA-CEKISIZ", FBNo = "PG-BASKA-CEKISIZ", Musteri = "M", ProjeMuduruKullaniciId = v.BaskaKullaniciId });
                    await hazirlik.SaveChangesAsync();
                }

                async Task<(int Proje, int Ceki, int Yazilis, int Kullanici, int Hareket)> SayilarAsync()
                {
                    await using var db = new AppDbContext(options);
                    return (await db.Projeler.CountAsync(), await db.Cekiler.CountAsync(), await db.ProjeMuduruYazilislari.CountAsync(),
                        await db.Kullanicilar.CountAsync(), await db.HareketGecmisleri.CountAsync());
                }

                var once = await SayilarAsync();
                var reddler = new[]
                {
                    // Mevcut ama kapsam dışı proje: "zaten yüklenmiş"/proje no/müdür adı sızmaz.
                    await Assert.ThrowsAsync<IsKuraliException>(() => YukleAsync(options, "PG-BASKA-CEKISIZ", "Kendi Müdür", v.MudurKullaniciId)),
                    // Yeni proje, çekideki ad başka bir kullanıcıya eşleşiyor.
                    await Assert.ThrowsAsync<IsKuraliException>(() => YukleAsync(options, "PG-YENI-1", "Başka Müdür", v.MudurKullaniciId)),
                    // Yeni proje, çekideki ad hiçbir kullanıcıya inmiyor (kullanıcı oluşturulmaz).
                    await Assert.ThrowsAsync<IsKuraliException>(() => YukleAsync(options, "PG-YENI-2", "Eşleşmeyen Ad", v.MudurKullaniciId)),
                    // Yeni proje, çekide müdür yok.
                    await Assert.ThrowsAsync<IsKuraliException>(() => YukleAsync(options, "PG-YENI-3", null, v.MudurKullaniciId))
                };
                Assert.All(reddler, r => Assert.Equal((403, ProjeGorunurlukKurali.CekiKapsamDisiMesaji), (r.StatusCode, r.Message)));
                Assert.All(reddler, r => Assert.DoesNotContain("PG-", r.Message));
                Assert.Equal(once, await SayilarAsync());

                // Kendi adıyla (farklı yazım) yeni proje yüklenir ve kendisine atanır.
                var sonuc = await YukleAsync(options, "PG-YENI-KENDI", "KENDI MUDUR", v.MudurKullaniciId);
                Assert.Equal(ProjeMuduruDurumu.Atandi, sonuc.ProjeMuduruDurumu);
                await using var kontrol = new AppDbContext(options);
                Assert.Equal(v.MudurKullaniciId, (await kontrol.Projeler.AsNoTracking().SingleAsync(p => p.ProjeNo == "PG-YENI-KENDI")).ProjeMuduruKullaniciId);
            });
        }
        finally
        {
            foreach (var klasor in klasorler)
            {
                Assert.Equal(uploads, Directory.GetParent(klasor)!.FullName);
                if (Directory.Exists(klasor)) Directory.Delete(klasor, recursive: true);
            }
        }
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Revizyon_SinirliKullanici_GorunmeyenVeOlmayanProjeAyni403()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            await using var db = new AppDbContext(options);
            var sinirli = new CekiRevizyonSorgulari(db, SabitGorunurluk.Mudur(v.MudurKullaniciId));

            var gorunmeyen = await Assert.ThrowsAsync<IsKuraliException>(() =>
                sinirli.RevizyonBaglaminiYukleAsync(new CiktiImportBilgisi { FbNo = "PG-BASKA" }, default));
            var olmayan = await Assert.ThrowsAsync<IsKuraliException>(() =>
                sinirli.RevizyonBaglaminiYukleAsync(new CiktiImportBilgisi { FbNo = "PG-HIC-YOK" }, default));
            Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), (gorunmeyen.StatusCode, gorunmeyen.Message));
            Assert.Equal((gorunmeyen.StatusCode, gorunmeyen.Message), (olmayan.StatusCode, olmayan.Message));

            // Kendi projesi kapıdan geçer ve revizyon bağlamı ana çekisiyle kurulur.
            // Kapsam isteğin iptal belirteciyle okunur (Faz 5 inceleme düzeltmesi).
            using var iptal = new CancellationTokenSource();
            var gorunurluk = SabitGorunurluk.Mudur(v.MudurKullaniciId);
            var kendi = await new CekiRevizyonSorgulari(db, gorunurluk)
                .RevizyonBaglaminiYukleAsync(new CiktiImportBilgisi { FbNo = "PG-KENDI" }, iptal.Token);
            Assert.Equal(v.KendiProjeId, kendi.Proje.Id);
            Assert.Equal(iptal.Token, gorunurluk.SonBelirtec);
            // Bütün projeleri gören kullanıcıda davranış aynıdır: olmayan proje eski 409 iletisini alır.
            await Assert.ThrowsAsync<CekiRevizyonConflictException>(() => new CekiRevizyonSorgulari(db, SabitGorunurluk.Tumu)
                .RevizyonBaglaminiYukleAsync(new CiktiImportBilgisi { FbNo = "PG-HIC-YOK" }, default));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_MudurSecenekleri_KapsamlaSuzulur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            await using var db = new AppDbContext(options);
            var servis = new ProjeMuduruService(db, new UnitOfWork(db, NullLogger<UnitOfWork>.Instance));

            // Sınırlı kapsam yalnız kendisini (kendi projelerinin müdürü), bütün projeler iki müdürü görür; müdürü olmayan
            // yönetici seçeneklerde yoktur.
            Assert.Equal([v.MudurKullaniciId],
                (await servis.SecenekleriAsync(null, null, ProjeGorunurlukKapsami.Mudur(v.MudurKullaniciId), CancellationToken.None)).Select(x => x.Id));
            Assert.Equal(new[] { v.BaskaKullaniciId, v.MudurKullaniciId }.Order(),
                (await servis.SecenekleriAsync(null, null, ProjeGorunurlukKapsami.Tumu, CancellationToken.None)).Select(x => x.Id).Order());
            Assert.Empty(await servis.SecenekleriAsync(null, null, ProjeGorunurlukKapsami.Mudur(v.YoneticiKullaniciId), CancellationToken.None));
            Assert.Empty(await servis.SecenekleriAsync(null, null, ProjeGorunurlukKapsami.Hicbiri, CancellationToken.None));
        });
    }

    /// <summary>
    /// Gerçek rol servisi + yetki adımı + kapı, istek kapsamında tek çözücüyle (DI'daki gibi): bütün projeleri gören
    /// kullanıcıda kapı veritabanına hiç gitmez (kapsam yetki adımının izin önbelleğinden); kapsamı sınırlı kullanıcıda
    /// yetki adımının kimlik çözümü kapıda yeniden sorgulanmaz. Ölçüm gerçek SQL komut sayısıdır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_YetkiVeKapi_GercekRolServisi_KapiEkSorguAtmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            await using (var kurulum = new AppDbContext(options))
            {
                // Sentetik müdür rolüne Admin'in bütün izinleri (bütün projeler izni hariç): proje tipi izni yetkiden geçer.
                await kurulum.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate")
                    SELECT 77, "MenuTanimiId", "YetkiTipiId", now() FROM "RolYetkileri"
                    WHERE "RolId" = 1 AND "MenuTanimiId" <> 5277
                    """);
            }
            var sayac = new KomutSayaci();
            var sayanOptions = new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(sayac).Options;

            async Task<(bool Gecti, int KapiKomutu)> HatAsync(int kullaniciId, int sandikId)
            {
                await using var db = new AppDbContext(sayanOptions);
                var kullanici = new DegisenKullanici(kullaniciId);
                var rol = new RolService(db);
                var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                var okuyucu = new EntityFrameworkReadQueryExecutor();
                var cozucu = new ProjeBaglamCozucu(uow, okuyucu);
                var istek = new GetSandikIcerikQuery { SandikId = sandikId };
                var yetki = new AuthorizationBehavior<GetSandikIcerikQuery, Result>(kullanici, rol,
                    new RequestMenuPermissionResolver(uow, okuyucu, kullanici, cozucu), new ApprovalExecutionContext());
                var kapi = new ProjeGorunurlukBehavior<GetSandikIcerikQuery, Result>(kullanici,
                    new ProjeGorunurlukService(rol, kullanici), cozucu);
                var (gecti, kapiKomutu) = (false, -1);
                await yetki.Handle(istek, async () =>
                {
                    var once = sayac.Sayi;
                    var sonuc = await kapi.Handle(istek, () => { gecti = true; return Task.FromResult(Result.Success()); }, default);
                    kapiKomutu = sayac.Sayi - once;
                    return sonuc;
                }, default);
                return (gecti, kapiKomutu);
            }

            Assert.Equal((true, 0), await HatAsync(v.YoneticiKullaniciId, v.BaskaSandikId));
            Assert.Equal((true, 0), await HatAsync(v.MudurKullaniciId, v.KendiSandikId));
            Assert.Equal((false, 0), await HatAsync(v.MudurKullaniciId, v.BaskaSandikId));
        });
    }

    /// <summary>Bağlamın çalıştırdığı SQL komutlarını sayar.</summary>
    private sealed class KomutSayaci : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public int Sayi { get; private set; }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Sayi++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> ReaderExecuting(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result)
        {
            Sayi++;
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<object>> ScalarExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Sayi++;
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>Gerçek kapsam servisi, gerçek ilişki sorguları ve kapı; handler yerine çalışma sayacı.</summary>
    private sealed class Kapi(AppDbContext db, ICurrentUserService kullanici)
    {
        private readonly ProjeGorunurlukService _gorunurluk = new(new RolService(db), kullanici);
        private readonly ProjeBaglamCozucu _cozucu = new(new UnitOfWork(db, NullLogger<UnitOfWork>.Instance), new EntityFrameworkReadQueryExecutor());
        public int Executed { get; private set; }

        public Task<Result> Run<T>(T request) where T : notnull =>
            new ProjeGorunurlukBehavior<T, Result>(kullanici, _gorunurluk, _cozucu)
                .Handle(request, () => { Executed++; return Task.FromResult(Result.Success()); }, default);
    }

    /// <summary>Kontrol sorgusunun satırları: rol, kullanıcı sayısı, proje müdürü olan kullanıcı, hiçbir projeyi görmeyen.</summary>
    private static async Task<List<(int Rol, long Kullanici, long Esli, long Gormeyen)>> SinirliRollerAsync(AppDbContext db)
    {
        await db.Database.OpenConnectionAsync();
        await using var komut = db.Database.GetDbConnection().CreateCommand();
        komut.CommandText = await File.ReadAllTextAsync(
            CanliyaAlimBetikleriTests.Betik(Path.Combine("kontrol", "Tum_Projeler_Izni_Olmayan_Roller.sql")));
        await using var okuyucu = await komut.ExecuteReaderAsync();
        var satirlar = new List<(int, long, long, long)>();
        while (await okuyucu.ReadAsync())
            satirlar.Add((okuyucu.GetInt32(0), okuyucu.GetInt64(2), okuyucu.GetInt64(3), okuyucu.GetInt64(4)));
        return satirlar;
    }

    internal sealed class DegisenKullanici(int kullaniciId) : ICurrentUserService
    {
        public int KullaniciId { get; set; } = kullaniciId;
        public int? UserId => KullaniciId;
        public bool IsAuthenticated => true;
    }

    internal sealed record Veri(
        int MudurKullaniciId, int YoneticiKullaniciId, int BaskaKullaniciId,
        int KendiProjeId, int BaskaProjeId, int SahaProjeId,
        int KendiSandikId, int BaskaSandikId, int MudursuzSandikId, int SahaSandikId,
        int KendiSatirId, int BaskaSatirId, int KendiKaynakliAktarimId, int BaskaKaynakliAktarimId);

    /// <summary>
    /// Betik 48 (mevcut rollere bütün projeler R), betikten sonra açılan izinsiz müdür rolü ve kullanıcısı ("Kendi Müdür"),
    /// Admin rolünde yönetici ve başka müdür ("Başka Müdür") kullanıcıları, kendi/başka/müdürsüz normal projeler, kendi
    /// müdürlü saha projesi ve iki saha aktarımı (kaynak kendi / kaynak başka).
    /// </summary>
    internal static async Task<Veri> KurAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        await CanliyaAlimBetikleriTests.CalistirAsync(db, Betik48);
        db.Roller.Add(new Rol { Id = 77, Ad = "Sentetik müdür rolü" });
        var mudur = new Kullanici { AdSoyad = "Kendi Müdür", Email = "m@example.invalid", SifreHash = "x", RolId = 77 };
        var yonetici = new Kullanici { AdSoyad = "Sentetik Yönetici", Email = "y@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
        var baska = new Kullanici { AdSoyad = "Başka Müdür", Email = "b@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
        db.AddRange(mudur, yonetici, baska);
        await db.SaveChangesAsync();

        var kendiProje = Proje("PG-KENDI", ProjeTipi.Normal, mudur.Id);
        var baskaProje = Proje("PG-BASKA", ProjeTipi.Normal, baska.Id);
        var mudursuzProje = Proje("PG-MUDURSUZ", ProjeTipi.Normal, null);
        var sahaProje = Proje("PG-SAHA", ProjeTipi.Saha, mudur.Id);
        db.AddRange(kendiProje, baskaProje, mudursuzProje, sahaProje);
        await db.SaveChangesAsync();

        var kendiAktarim = new SahaAktarim { SahaProjeId = sahaProje.Id, KaynakProjeId = kendiProje.Id };
        var baskaAktarim = new SahaAktarim { SahaProjeId = sahaProje.Id, KaynakProjeId = baskaProje.Id };
        db.AddRange(kendiAktarim, baskaAktarim);
        await db.SaveChangesAsync();

        static int Sandik(Proje p) => p.Sandiklar.Single().Id;
        static int Satir(Proje p) => p.Cekiler.Single().CekiSatirlari.Single().Id;
        return new Veri(mudur.Id, yonetici.Id, baska.Id, kendiProje.Id, baskaProje.Id, sahaProje.Id,
            Sandik(kendiProje), Sandik(baskaProje), Sandik(mudursuzProje), Sandik(sahaProje),
            Satir(kendiProje), Satir(baskaProje), kendiAktarim.Id, baskaAktarim.Id);
    }

    private static Proje Proje(string no, ProjeTipi tip, int? mudurKullaniciId)
    {
        var proje = new Proje { ProjeNo = no, FBNo = no, Musteri = "QA", ProjeTipiId = (int)tip, ProjeMuduruKullaniciId = mudurKullaniciId };
        var sandik = new Sandik { SandikNo = "1", Ad = "QA sandık", TipId = (int)SandikTipi.AhsapKapali, DurumId = (int)SandikDurum.Hazirlaniyor };
        proje.Sandiklar.Add(sandik);
        var ceki = new Ceki { CekiTipiId = (int)CekiTipi.Normal };
        ceki.CekiSatirlari.Add(new CekiSatiri { SiraNo = 1, BarkodNo = "B-1", Aciklama = "Sentetik ürün", CekideGecenSandikNo = "1", IstenenAdet = 1 });
        proje.Cekiler.Add(ceki);
        return proje;
    }

    private static async Task<CekiYuklemeSonucu> YukleAsync(
        DbContextOptions<AppDbContext> options, string fbNo, string? mudur, int kullaniciId)
    {
        await using var db = new AppDbContext(options);
        using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
        var kullanici = new DegisenKullanici(kullaniciId);
        using var kitap = new XLWorkbook();
        var cikti = kitap.AddWorksheet("ÇIKTI SAYFASI");
        cikti.Cell(1, 1).Value = "FB NO";
        cikti.Cell(1, 2).Value = fbNo;
        cikti.Cell(6, 1).Value = 1;
        cikti.Cell(6, 3).Value = "B-1";
        cikti.Cell(6, 4).Value = "Sentetik ürün";
        cikti.Cell(6, 5).Value = "1";
        cikti.Cell(6, 6).Value = 2;
        cikti.Cell(6, 7).Value = "Adet";
        var liste = kitap.AddWorksheet("ÇEKİ LİSTESİ (1)");
        liste.Cell(9, 2).Value = "Project Manager";
        liste.Cell(9, 6).Value = ":";
        if (mudur is not null)
            liste.Cell(9, 7).Value = mudur;
        using var akis = new MemoryStream();
        kitap.SaveAs(akis);
        akis.Position = 0;
        return await new CekiYuklemeService(uow, db, new ProjeMuduruService(db, uow), kullanici,
                new ProjeGorunurlukService(new RolService(db), kullanici))
            .CekiYukleAsync(akis, $"{fbNo}.xlsx", CancellationToken.None);
    }
}
