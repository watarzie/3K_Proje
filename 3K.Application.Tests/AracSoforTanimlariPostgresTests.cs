using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Behaviors;
using _3K.Application.Common;
using _3K.Application.Features.GridNakliyeIslemleri.Commands;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services.GridNakliye;

namespace _3K.Application.Tests;

/// <summary>
/// Araç ve şoför tanımları, gerçek PostgreSQL şemasıyla: plaka normalize ve benzersiz, sürüm (xmin) çakışması, TC kimlik
/// numarasının yalnız şifreli saklanması, aynı numaranın ikinci şoföre verilmemesi, boş numarayla güncellemede kimliğin
/// korunması ve kimlik silmenin yalnız pasif şoförde yapılması. Reddedilen istekte verinin değişmediği sınanır.
/// Numaralar kuralı sağlayan uydurma değerlerdir.
/// </summary>
public sealed class AracSoforTanimlariPostgresTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private const string Tc1 = "10000000146";
    private const string Tc2 = "10000000214";
    private const string Tc3 = "20000000046";
    private const string Tc4 = "19090909018";
    private const string Tc5 = "11000000068";
    private const string Tc6 = "30000000014";

    /// <summary>Test anahtar halkası bellektedir; canlı halkaya ya da dosyaya dokunmaz.</summary>
    private static readonly SoforKimlikKoruyucu Koruyucu = new(new EphemeralDataProtectionProvider());

    private static AracService AracServisi(AppDbContext db) => new(db, new UnitOfWork(db, NullLogger<UnitOfWork>.Instance));

    private static SoforService SoforServisi(AppDbContext db, ISoforKimlikKoruyucu? koruyucu = null, ILogger<SoforService>? logger = null) =>
        new(db, new UnitOfWork(db, NullLogger<UnitOfWork>.Instance), koruyucu ?? Koruyucu, new TestKullanicisi(),
            logger ?? NullLogger<SoforService>.Instance);

    private static AracKaydi Kayit(string plaka, AracTipi tip = AracTipi.Kamyon, string? markaModel = null, decimal? azamiYukKg = null, string? aciklama = null) =>
        new(plaka, tip, markaModel, azamiYukKg, aciklama);

    /// <summary>Şoför tablosunun bütün satırları JSON metni olarak: düz metin numaranın hiçbir kolonda olmadığını aramak için.</summary>
    private static async Task<string> SoforTablosuMetniAsync(AppDbContext db) =>
        string.Join("\n", await db.Database.SqlQueryRaw<string>("SELECT row_to_json(t)::text AS \"Value\" FROM \"Soforler\" t").ToListAsync());

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Arac_PlakaNormalizeVeBenzersiz_EskiSurumle409_ListeSayfali()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            AracModeli ilk, ikinci;
            await using (var db = new AppDbContext(options))
            {
                ilk = await AracServisi(db).EkleAsync(Kayit("34 abc 123", AracTipi.Cekici, "  Marka A  ", 24_000.5m, "  "), Ct);
                Assert.Equal(("34ABC123", "34 ABC 123", AracTipi.Cekici, "Marka A", (decimal?)24_000.5m, (string?)null, true),
                    (ilk.Plaka, ilk.PlakaGosterim, ilk.AracTipi, ilk.MarkaModel, ilk.AzamiYukKg, ilk.Aciklama, ilk.Aktif));
                Assert.NotEqual(0u, ilk.Version);
            }

            await using (var db = new AppDbContext(options))
            {
                // Aynı aracın başka yazımları ikinci kayıt açmaz.
                foreach (var yazim in new[] { "34-ABC-123", "34abc123", " 34 ABC 123 " })
                {
                    var ayni = await Assert.ThrowsAsync<IsKuraliException>(() => AracServisi(db).EkleAsync(Kayit(yazim), Ct));
                    Assert.Equal((409, AracKurali.PlakaZatenVarMesaji), (ayni.StatusCode, ayni.Message));
                }
                // Geçersiz kayıt servise doğrudan gelse de yazılmaz.
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() => AracServisi(db).EkleAsync(Kayit("34ABC124."), Ct))).StatusCode);
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() => AracServisi(db).EkleAsync(Kayit("34ABC124", (AracTipi)9), Ct))).StatusCode);
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() => AracServisi(db).EkleAsync(Kayit("34ABC124", azamiYukKg: 0), Ct))).StatusCode);
                Assert.Equal(1, await db.Araclar.CountAsync());
            }

            await using (var db = new AppDbContext(options))
                ikinci = await AracServisi(db).EkleAsync(Kayit("06 XY 4567", AracTipi.Kamyonet, "Marka B"), Ct);

            await using (var db = new AppDbContext(options))
            {
                // Eski sürümle, başka aracın plakasıyla ve olmayan kayıtla güncelleme yazmaz.
                var eskiSurum = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    AracServisi(db).GuncelleAsync(ilk.Id, Kayit("34 ABC 123", AracTipi.Diger), aktif: false, ilk.Version + 1, Ct));
                Assert.Equal((409, NakliyeTanimKurali.KayitDegistiMesaji), (eskiSurum.StatusCode, eskiSurum.Message));
            }
            await using (var db = new AppDbContext(options))
            {
                var baskaPlaka = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    AracServisi(db).GuncelleAsync(ilk.Id, Kayit("06-xy-4567"), aktif: true, ilk.Version, Ct));
                Assert.Equal((409, AracKurali.PlakaZatenVarMesaji), (baskaPlaka.StatusCode, baskaPlaka.Message));
            }
            await using (var db = new AppDbContext(options))
            {
                await Assert.ThrowsAsync<KayitBulunamadiException>(() => AracServisi(db).GuncelleAsync(999_999, Kayit("34 ABC 123"), true, ilk.Version, Ct));
                var degismedi = await db.Araclar.AsNoTracking().SingleAsync(a => a.Id == ilk.Id);
                Assert.Equal((ilk.Plaka, AracTipi.Cekici, "Marka A", true, ilk.Version),
                    (degismedi.Plaka, degismedi.AracTipi, degismedi.MarkaModel, degismedi.Aktif, degismedi.Version));
            }

            AracModeli guncel;
            await using (var db = new AppDbContext(options))
            {
                // Güncel sürümle güncelleme: plaka değişir, araç pasife alınır, sürüm ilerler.
                guncel = await AracServisi(db).GuncelleAsync(ilk.Id, Kayit("34 abc 124", AracTipi.Kamyon, "Marka A2", null, "Satıldı"), aktif: false, ilk.Version, Ct);
                Assert.Equal(("34ABC124", "34 ABC 124", AracTipi.Kamyon, "Marka A2", (decimal?)null, "Satıldı", false),
                    (guncel.Plaka, guncel.PlakaGosterim, guncel.AracTipi, guncel.MarkaModel, guncel.AzamiYukKg, guncel.Aciklama, guncel.Aktif));
                Assert.NotEqual(ilk.Version, guncel.Version);
            }
            await using (var db = new AppDbContext(options))
            {
                Assert.Equal(guncel.Version, (await db.Araclar.AsNoTracking().SingleAsync(a => a.Id == ilk.Id)).Version);
                // Ekranda kalmış önceki sürümle ikinci güncelleme reddedilir (iki kullanıcı aynı kaydı düzenliyor).
                var cakisma = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    AracServisi(db).GuncelleAsync(ilk.Id, Kayit("34 abc 124"), aktif: true, ilk.Version, Ct));
                Assert.Equal(409, cakisma.StatusCode);
                Assert.False((await db.Araclar.AsNoTracking().SingleAsync(a => a.Id == ilk.Id)).Aktif);
            }

            await using (var db = new AppDbContext(options))
            {
                // Liste: plakaya göre sıralı; pasif araç yalnız istenirse gelir.
                var aktifler = await AracServisi(db).ListeleAsync(null, pasifleriGoster: false, null, null, Ct);
                Assert.Equal(["06XY4567"], aktifler.Items.Select(a => a.Plaka));
                var hepsi = await AracServisi(db).ListeleAsync(null, pasifleriGoster: true, null, null, Ct);
                Assert.Equal(["06XY4567", "34ABC124"], hepsi.Items.Select(a => a.Plaka));
                Assert.Equal(2, hepsi.TotalCount);
                Assert.Equal(guncel.Version, hepsi.Items.Single(a => a.Id == ilk.Id).Version);
                // Arama: yazıldığı gibi değil normalize plakada; marka/modelde harf duyarsız; joker karakter düz metindir.
                Assert.Equal([ilk.Id], (await AracServisi(db).ListeleAsync("34 abc", true, null, null, Ct)).Items.Select(a => a.Id));
                Assert.Equal([ilk.Id], (await AracServisi(db).ListeleAsync("34-ABC-124", true, null, null, Ct)).Items.Select(a => a.Id));
                Assert.Equal([ikinci.Id], (await AracServisi(db).ListeleAsync("marka b", true, null, null, Ct)).Items.Select(a => a.Id));
                Assert.Empty((await AracServisi(db).ListeleAsync("%", true, null, null, Ct)).Items);
                Assert.Empty((await AracServisi(db).ListeleAsync("34 abc", false, null, null, Ct)).Items);
                // Sayfalama veritabanında: boyut 1, ikinci sayfa; sınır dışı sayfa son sayfaya çekilir.
                var sayfa2 = await AracServisi(db).ListeleAsync(null, true, sayfa: 2, boyut: 1, Ct);
                Assert.Equal(["34ABC124"], sayfa2.Items.Select(a => a.Plaka));
                Assert.Equal((2, 1, 2), (sayfa2.PageNumber, sayfa2.PageSize, sayfa2.TotalCount));
                Assert.Equal(2, (await AracServisi(db).ListeleAsync(null, true, sayfa: 9, boyut: 1, Ct)).PageNumber);
            }
        });
    }

    /// <summary>
    /// Türkçe klavyeyle yazılan ı, İ ve i aynı I harfidir: üç yazım da aynı araçtır (409). Türkçe'ye özgü başka harf,
    /// başka alfabenin benzer harfi ve Arap-Hint rakamı plakada kabul edilmez (400); hiçbiri ikinci kayıt açmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Arac_TurkceIHarfleriAyniPlaka409_BaskaAlfabe400()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            var ilk = await AracServisi(db).EkleAsync(Kayit("34 abı 123"), Ct);
            Assert.Equal(("34ABI123", "34 ABI 123"), (ilk.Plaka, ilk.PlakaGosterim));

            foreach (var yazim in new[] { "34 ABİ 123", "34 abi 123", "34-ABI-123", "34 abı 123" })
            {
                var ayni = await Assert.ThrowsAsync<IsKuraliException>(() => AracServisi(db).EkleAsync(Kayit(yazim), Ct));
                Assert.Equal((409, AracKurali.PlakaZatenVarMesaji), (ayni.StatusCode, ayni.Message));
            }
            foreach (var gecersiz in new[] { "34 ÇB 123", "34 АВІ 123", "٣٤ ABI ١٢٣" })
            {
                var hata = await Assert.ThrowsAsync<IsKuraliException>(() => AracServisi(db).EkleAsync(Kayit(gecersiz), Ct));
                Assert.Equal((400, AracKurali.PlakaMesaji), (hata.StatusCode, hata.Message));
            }
            Assert.Equal("34ABI123", (await db.Araclar.AsNoTracking().SingleAsync()).Plaka);

            // Arama da aynı kuralla normalize edilir.
            foreach (var arama in new[] { "34 abı", "34 ABİ", "abi 123" })
                Assert.Equal([ilk.Id], (await AracServisi(db).ListeleAsync(arama, true, null, null, Ct)).Items.Select(a => a.Id));

            // Güncellemede de aynı araç sayılır: ikinci aracın plakası ilkinin başka yazımına çevrilemez.
            var ikinci = await AracServisi(db).EkleAsync(Kayit("06 XY 4567"), Ct);
            var cakisma = await Assert.ThrowsAsync<IsKuraliException>(() =>
                AracServisi(db).GuncelleAsync(ikinci.Id, Kayit("34 ABİ 123"), aktif: true, ikinci.Version, Ct));
            Assert.Equal((409, AracKurali.PlakaZatenVarMesaji), (cakisma.StatusCode, cakisma.Message));
        });
    }

    /// <summary>
    /// Benzersiz plaka indeksinin yarış yolu, belirlenimci: birinci istek aynı plakayı yazmış ama commit etmemişken ikinci
    /// istek ön denetimi geçer (commit edilmemiş satırı göremez) ve yazarken indekste bekler. Birinci commit edince ikinci
    /// benzersizlik ihlaliyle 409 alır; tabloda tek araç kalır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Arac_AyniPlakaCommitEdilmemisken_IkinciEklemeIndekste409()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var birinci = new AppDbContext(options);
            await using var transaction = await birinci.Database.BeginTransactionAsync(Ct);
            birinci.Araclar.Add(new Arac { Plaka = "16YRS16", AracTipi = AracTipi.Kamyon });
            await birinci.SaveChangesAsync(Ct);

            await using var ikinci = new AppDbContext(options);
            var ikinciIstek = AracServisi(ikinci).EkleAsync(Kayit("16 yrs 16"), Ct);
            await KilitBekleyeneKadarAsync(options, ikinciIstek);
            await transaction.CommitAsync(Ct);

            var hata = await Assert.ThrowsAsync<IsKuraliException>(() => ikinciIstek);
            Assert.Equal((409, AracKurali.PlakaZatenVarMesaji), (hata.StatusCode, hata.Message));
            // Ret ön denetimden değil benzersiz indeksten gelmiştir.
            Assert.IsType<UniqueConstraintViolationException>(hata.InnerException);
            await using var okuma = new AppDbContext(options);
            Assert.Equal(1, await okuma.Araclar.CountAsync());
        });
    }

    /// <summary>
    /// xmin'in veritabanı yolu, belirlenimci: kayıt bir bağlamda okunduktan (izlenirken) sonra başka bir istek onu
    /// günceller. İlk bağlamdaki servis eski sürümle çağrılınca bellekteki sürüm denetimi geçer (izlenen kayıt eskidir),
    /// ama UPDATE "xmin = okunan sürüm" koşuluyla hiçbir satırı değiştirmez: 409 döner ve öteki isteğin yazdığı korunur.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OkumadanSonraDegisenKayit_VeritabaniSurumDenetimiyle409_OncekiYazimKorunur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            static void VeritabaniCakismasi(IsKuraliException hata)
            {
                Assert.Equal((409, NakliyeTanimKurali.KayitDegistiMesaji), (hata.StatusCode, hata.Message));
                // Ret bellekteki sürüm karşılaştırmasından değil, SaveChanges'in 0 satır güncellemesinden gelmiştir.
                Assert.IsType<ConcurrencyConflictException>(hata.InnerException);
            }

            // Araç
            AracModeli arac;
            await using (var db = new AppDbContext(options))
                arac = await AracServisi(db).EkleAsync(Kayit("34 ABC 123", AracTipi.Cekici, "İlk"), Ct);
            AracModeli otekininYazdigi;
            await using (var eskiOkuyan = new AppDbContext(options))
            {
                Assert.Equal(arac.Version, (await eskiOkuyan.Araclar.SingleAsync(a => a.Id == arac.Id)).Version);
                await using (var oteki = new AppDbContext(options))
                    otekininYazdigi = await AracServisi(oteki).GuncelleAsync(arac.Id, Kayit("34 ABC 123", AracTipi.Cekici, "Ötekinin yazdığı"), aktif: true, arac.Version, Ct);
                VeritabaniCakismasi(await Assert.ThrowsAsync<IsKuraliException>(() =>
                    AracServisi(eskiOkuyan).GuncelleAsync(arac.Id, Kayit("34 ABC 124", AracTipi.Diger, "Eski okuyanın yazdığı"), aktif: false, arac.Version, Ct)));
            }
            await using (var db = new AppDbContext(options))
            {
                var satir = await db.Araclar.AsNoTracking().SingleAsync();
                Assert.Equal(("34ABC123", AracTipi.Cekici, "Ötekinin yazdığı", true, otekininYazdigi.Version),
                    (satir.Plaka, satir.AracTipi, satir.MarkaModel, satir.Aktif, satir.Version));
            }

            // Şoför: kimliksiz güncelleme, kimlik değiştiren güncelleme (kilitli transaction yolu) ve kimlik silme.
            SoforModeli sofor;
            await using (var db = new AppDbContext(options))
            {
                var eklenen = await SoforServisi(db).EkleAsync("Deneme Şoför", Tc1, "İlk", Ct);
                sofor = await SoforServisi(db).GuncelleAsync(eklenen.Id, "Deneme Şoför", null, "İlk", aktif: false, eklenen.Version, Ct);
            }
            SoforModeli otekininYazdigiSofor;
            await using (var kimliksizGuncelleyen = new AppDbContext(options))
            await using (var kimlikDegistiren = new AppDbContext(options))
            await using (var kimlikSilen = new AppDbContext(options))
            {
                foreach (var eskiOkuyan in new[] { kimliksizGuncelleyen, kimlikDegistiren, kimlikSilen })
                    Assert.Equal(sofor.Version, (await eskiOkuyan.Soforler.SingleAsync(s => s.Id == sofor.Id)).Version);
                await using (var oteki = new AppDbContext(options))
                    otekininYazdigiSofor = await SoforServisi(oteki).GuncelleAsync(sofor.Id, "Ötekinin Yazdığı", null, "Öteki", aktif: false, sofor.Version, Ct);

                VeritabaniCakismasi(await Assert.ThrowsAsync<IsKuraliException>(() =>
                    SoforServisi(kimliksizGuncelleyen).GuncelleAsync(sofor.Id, "Eski Okuyan", null, "Eski", aktif: true, sofor.Version, Ct)));
                VeritabaniCakismasi(await Assert.ThrowsAsync<IsKuraliException>(() =>
                    SoforServisi(kimlikDegistiren).GuncelleAsync(sofor.Id, "Eski Okuyan", Tc2, "Eski", aktif: true, sofor.Version, Ct)));
                VeritabaniCakismasi(await Assert.ThrowsAsync<IsKuraliException>(() =>
                    SoforServisi(kimlikSilen).KimlikSilAsync(sofor.Id, sofor.Version, Ct)));
            }
            await using (var db = new AppDbContext(options))
            {
                var satir = await db.Soforler.AsNoTracking().SingleAsync();
                Assert.Equal(("Ötekinin Yazdığı", "Öteki", false, "46", otekininYazdigiSofor.Version),
                    (satir.AdSoyad, satir.Aciklama, satir.Aktif, satir.TcKimlikNoSonIki, satir.Version));
                Assert.Equal(Tc1, Koruyucu.Coz(satir.TcKimlikNoSifreli!));
            }
        });
    }

    /// <summary>
    /// Aynı TC kimlik numarası yarışı, belirlenimci. Şifreleme belirlenimci olmadığı için benzersiz indeks yoktur; denetim
    /// ve yazma numaranın son iki hanesine göre alınan advisory lock altında tek transaction'dır. Birinci istek kilidi
    /// tutup şoförü yazmış ama commit etmemişken ikinci istek (ekleme ya da kimlik değiştiren güncelleme) kilitte bekler;
    /// birinci commit edince ikinci onun kaydını görür ve 409 alır. Başka son iki haneli numara beklemez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Sofor_AyniTcCommitEdilmemisken_IkinciIstekKilitteBekler409()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            // Birinci istek: servisin aldığı kilidin aynısını alır, numarayı yazar, commit etmez.
            async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> KilitliYazAsync(AppDbContext db, string adSoyad, string tc)
            {
                var transaction = await db.Database.BeginTransactionAsync(Ct);
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock({SoforService.KimlikKilidiAlani}, {SoforService.KimlikKilidiAnahtari(tc)})", Ct);
                db.Soforler.Add(new Sofor { AdSoyad = adSoyad, TcKimlikNoSifreli = Koruyucu.Sifrele(tc), TcKimlikNoSonIki = TcKimlikNoKurali.SonIki(tc) });
                await db.SaveChangesAsync(Ct);
                return transaction;
            }

            // Ekleme
            SoforModeli baska;
            await using (var birinci = new AppDbContext(options))
            await using (var transaction = await KilitliYazAsync(birinci, "Önce Yazan", Tc1))
            {
                // Kilit dardır: son iki hanesi farklı numara beklemeden yazılır.
                await using (var serbest = new AppDbContext(options))
                    baska = await SoforServisi(serbest).EkleAsync("Başka Numara", Tc2, null, Ct);

                await using var ikinci = new AppDbContext(options);
                var ikinciIstek = SoforServisi(ikinci).EkleAsync("Sonra Gelen", Tc1, null, Ct);
                await KilitBekleyeneKadarAsync(options, ikinciIstek);
                await transaction.CommitAsync(Ct);
                var hata = await Assert.ThrowsAsync<IsKuraliException>(() => ikinciIstek);
                Assert.Equal((409, SoforKurali.KimlikZatenVarMesaji), (hata.StatusCode, hata.Message));
            }

            // Kimlik değiştiren güncelleme (Tc3'ün son iki hanesi Tc1 ile aynıdır; kilit anahtarı da aynıdır).
            await using (var birinci = new AppDbContext(options))
            await using (var transaction = await KilitliYazAsync(birinci, "Önce Yazan 2", Tc3))
            {
                await using var ikinci = new AppDbContext(options);
                var ikinciIstek = SoforServisi(ikinci).GuncelleAsync(baska.Id, "Başka Numara", Tc3, null, aktif: true, baska.Version, Ct);
                await KilitBekleyeneKadarAsync(options, ikinciIstek);
                await transaction.CommitAsync(Ct);
                var hata = await Assert.ThrowsAsync<IsKuraliException>(() => ikinciIstek);
                Assert.Equal((409, SoforKurali.KimlikZatenVarMesaji), (hata.StatusCode, hata.Message));
            }

            await using var okuma = new AppDbContext(options);
            var satirlar = await okuma.Soforler.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
            Assert.Equal(["Önce Yazan", "Başka Numara", "Önce Yazan 2"], satirlar.Select(s => s.AdSoyad));
            // Her numara tek şofördedir; reddedilen güncelleme şoförün numarasını ve sürümünü değiştirmemiştir.
            Assert.Equal([Tc1, Tc2, Tc3], satirlar.Select(s => Koruyucu.Coz(s.TcKimlikNoSifreli!)));
            Assert.Equal(baska.Version, satirlar[1].Version);
        });
    }

    /// <summary>
    /// Aynı TC kimlik numarası yarışı, gerçek servisle paralel: aynı numarayı aynı anda yazan isteklerden yalnız biri
    /// başarılı olur, ötekiler 409 alır ve numara tek şoförde kalır (ekleme ve kimlik değiştiren güncelleme).
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Sofor_AyniTcParalelIstekler_YalnizBiriYazar()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            async Task<int?> DeneAsync(Func<SoforService, Task> istek)
            {
                await using var db = new AppDbContext(options);
                try { await istek(SoforServisi(db)); return null; }
                catch (IsKuraliException hata) { return hata.StatusCode; }
            }
            async Task<int> NumaraninSoforSayisiAsync(string tc)
            {
                await using var db = new AppDbContext(options);
                var sifreliler = await db.Soforler.AsNoTracking().Where(s => s.TcKimlikNoSifreli != null).Select(s => s.TcKimlikNoSifreli!).ToListAsync();
                return sifreliler.Count(s => Koruyucu.Coz(s) == tc);
            }

            // Ekleme: dört istek aynı numarayla.
            var eklemeler = await Task.WhenAll(Enumerable.Range(1, 4).Select(i => DeneAsync(s => s.EkleAsync($"Paralel Şoför {i}", Tc1, null, Ct))));
            Assert.Equal(new int?[] { null, 409, 409, 409 }, eklemeler.OrderBy(x => x ?? 0).ToArray());
            Assert.Equal(1, await NumaraninSoforSayisiAsync(Tc1));

            // Güncelleme: farklı numaralı dört şoför aynı anda aynı yeni numaraya çevrilir.
            var soforler = new List<SoforModeli>();
            await using (var db = new AppDbContext(options))
            {
                foreach (var tc in new[] { Tc2, Tc4, Tc5, Tc6 })
                    soforler.Add(await SoforServisi(db).EkleAsync($"Şoför {tc[^2..]}", tc, null, Ct));
            }
            var guncellemeler = await Task.WhenAll(soforler.Select(sofor =>
                DeneAsync(s => s.GuncelleAsync(sofor.Id, sofor.AdSoyad, Tc3, null, aktif: true, sofor.Version, Ct))));
            Assert.Equal(new int?[] { null, 409, 409, 409 }, guncellemeler.OrderBy(x => x ?? 0).ToArray());
            Assert.Equal(1, await NumaraninSoforSayisiAsync(Tc3));
        });
    }

    /// <summary>
    /// Kimliğin değiştirilmesi ve silinmesi kalıcı iz bırakır (Warning): şoför, işlem ve işlemi yapan kullanıcı; numara
    /// ya da maskesi yazılmaz. Kimliği değiştirmeyen güncelleme, reddedilen istek ve zaten boş kimliğin silinmesi iz
    /// bırakmaz; sonuncusu satırı da yazmaz (sürüm değişmez).
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Sofor_KimlikDegisikligiVeSilme_NumarasizIzBirakir_BosKimlikSilmeYazmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var logger = new ToplayanLogger<SoforService>();
            await using var db = new AppDbContext(options);
            var servis = SoforServisi(db, logger: logger);

            var sofor = await servis.EkleAsync("Deneme Şoför", Tc1, null, Ct);
            var oteki = await servis.EkleAsync("Öteki Şoför", Tc4, null, Ct);
            sofor = await servis.GuncelleAsync(sofor.Id, "Deneme Şoför", null, "Not", aktif: true, sofor.Version, Ct);
            sofor = await servis.GuncelleAsync(sofor.Id, "Deneme Şoför", Tc1, "Not 2", aktif: true, sofor.Version, Ct);
            // Reddedilen kimlik değişikliği ve aktif şoförde silme iz bırakmaz.
            await Assert.ThrowsAsync<IsKuraliException>(() => servis.GuncelleAsync(sofor.Id, "Deneme Şoför", Tc4, "Not 2", true, sofor.Version, Ct));
            await Assert.ThrowsAsync<IsKuraliException>(() => servis.KimlikSilAsync(sofor.Id, sofor.Version, Ct));
            Assert.Empty(logger.Kayitlar);

            sofor = await servis.GuncelleAsync(sofor.Id, "Deneme Şoför", Tc2, "Not 2", aktif: false, sofor.Version, Ct);
            var degisti = Assert.Single(logger.Kayitlar);
            Assert.Equal((LogLevel.Warning, $"Şoför {sofor.Id} kimlik bilgisi değiştirildi; işlemi yapan kullanıcı 7."), degisti);

            sofor = await servis.KimlikSilAsync(sofor.Id, sofor.Version, Ct);
            Assert.Equal(2, logger.Kayitlar.Count);
            Assert.Equal((LogLevel.Warning, $"Şoför {sofor.Id} kimlik bilgisi silindi; işlemi yapan kullanıcı 7."), logger.Kayitlar[1]);
            Assert.All(logger.Kayitlar, kayit =>
            {
                foreach (var gizli in new[] { Tc1, Tc2, Tc4, "*********" })
                    Assert.DoesNotContain(gizli, kayit.Mesaj);
            });

            // Kimliği zaten boş pasif şoför: 200, hiçbir şey yazılmaz (sürüm aynı), iz bırakılmaz.
            var tekrar = await servis.KimlikSilAsync(sofor.Id, sofor.Version, Ct);
            Assert.Equal((false, (string?)null, sofor.Version), (tekrar.KimlikVar, tekrar.TcKimlikNoMaskeli, tekrar.Version));
            Assert.Equal(2, logger.Kayitlar.Count);
            await using var okuma = new AppDbContext(options);
            var satir = await okuma.Soforler.AsNoTracking().SingleAsync(s => s.Id == sofor.Id);
            Assert.Equal((sofor.Version, (string?)null), (satir.Version, satir.TcKimlikNoSifreli));
            // Boş kimlikte de eski sürüm reddedilir ve öteki şoför etkilenmez.
            Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => servis.KimlikSilAsync(sofor.Id, sofor.Version + 1, Ct))).StatusCode);
            Assert.Equal(Tc4, Koruyucu.Coz((await okuma.Soforler.AsNoTracking().SingleAsync(s => s.Id == oteki.Id)).TcKimlikNoSifreli!));
        });
    }

    /// <summary>
    /// İkinci istek veritabanında bir kilitte (benzersiz indeks ya da advisory lock) beklemeye başlayana kadar bekler.
    /// İstek beklemeden biterse ya da hiç beklemezse test düşer: yarış penceresi gerçekten açılmış olmalıdır.
    /// </summary>
    private static async Task KilitBekleyeneKadarAsync(DbContextOptions<AppDbContext> options, Task bekleyenIstek)
    {
        await using var izleme = new AppDbContext(options);
        for (var deneme = 0; deneme < 400 && !bekleyenIstek.IsCompleted; deneme++)
        {
            var bekleyen = (await izleme.Database.SqlQueryRaw<int>(
                """
                SELECT count(*)::int AS "Value"
                FROM pg_locks kilit JOIN pg_stat_activity oturum ON oturum.pid = kilit.pid
                WHERE NOT kilit.granted AND oturum.datname = current_database()
                """).ToListAsync()).Single();
            if (bekleyen > 0)
                return;
            await Task.Delay(25);
        }
        Assert.Fail("İkinci istek kilitte beklemedi: denetim ile yazma arasındaki yarış penceresi korunmuyor.");
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Sofor_KimlikYalnizSifreliSaklanir_AyniTc409_BosTcKimligiDegistirmez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            SoforModeli ilk, ikinci;
            string ilkSifreli;
            await using (var db = new AppDbContext(options))
            {
                ilk = await SoforServisi(db).EkleAsync("  Deneme Şoför  ", $" {Tc1} ", "  ", Ct);
                // Yanıt maskelidir; numaranın kendisini taşıyan alan yoktur.
                Assert.Equal(("Deneme Şoför", "*********46", true, (string?)null, true),
                    (ilk.AdSoyad, ilk.TcKimlikNoMaskeli, ilk.KimlikVar, ilk.Aciklama, ilk.Aktif));
                Assert.NotEqual(0u, ilk.Version);
            }

            await using (var db = new AppDbContext(options))
            {
                // Veritabanında düz metin numara yoktur: şifreli değer numarayı içermez, çözülünce numaradır.
                var satir = await db.Soforler.AsNoTracking().SingleAsync();
                ilkSifreli = satir.TcKimlikNoSifreli!;
                Assert.Equal("46", satir.TcKimlikNoSonIki);
                Assert.DoesNotContain(Tc1, ilkSifreli);
                Assert.Equal(Tc1, Koruyucu.Coz(ilkSifreli));
                Assert.DoesNotContain(Tc1, await SoforTablosuMetniAsync(db));
                Assert.Equal(0, await db.HareketGecmisleri.CountAsync());

                // Aynı numara (kırpılmış ya da değil) ikinci şoföre verilmez; mesaj numarayı taşımaz, kayıt yazılmaz.
                var ayni = await Assert.ThrowsAsync<IsKuraliException>(() => SoforServisi(db).EkleAsync("Başka Şoför", Tc1, null, Ct));
                Assert.Equal((409, SoforKurali.KimlikZatenVarMesaji), (ayni.StatusCode, ayni.Message));
                Assert.DoesNotContain(Tc1, ayni.ToString());
                // Geçersiz ve boş numara servise doğrudan gelse de yazılmaz; mesaj numarayı taşımaz.
                var gecersiz = await Assert.ThrowsAsync<IsKuraliException>(() => SoforServisi(db).EkleAsync("Başka Şoför", "10000000147", null, Ct));
                Assert.Equal((400, TcKimlikNoKurali.GecersizMesaji), (gecersiz.StatusCode, gecersiz.Message));
                Assert.DoesNotContain("10000000147", gecersiz.ToString());
                Assert.Equal(TcKimlikNoKurali.ZorunluMesaji, (await Assert.ThrowsAsync<IsKuraliException>(() => SoforServisi(db).EkleAsync("Başka Şoför", "  ", null, Ct))).Message);
                Assert.Equal(1, await db.Soforler.CountAsync());
            }

            await using (var db = new AppDbContext(options))
            {
                // Farklı numara ayrı şofördür. Şifreleme belirlenimci değildir (aynı numara iki kez şifrelenince farklı metin
                // çıkar); bu yüzden eşitlik şifreli metinle değil çözülmüş değerle aranır.
                ikinci = await SoforServisi(db).EkleAsync("Ayşe Yılmaz", Tc2, "Gece vardiyası", Ct);
                Assert.Equal(("*********14", true), (ikinci.TcKimlikNoMaskeli, ikinci.KimlikVar));
                Assert.NotEqual(Koruyucu.Sifrele(Tc1), Koruyucu.Sifrele(Tc1));
            }

            SoforModeli guncel;
            await using (var db = new AppDbContext(options))
            {
                // Boş numarayla güncelleme kimliği değiştirmez (şifreli değer aynen kalır); diğer alanlar yazılır.
                guncel = await SoforServisi(db).GuncelleAsync(ilk.Id, "Deneme Şoför Yeni", null, "Not", aktif: true, ilk.Version, Ct);
                Assert.Equal(("Deneme Şoför Yeni", "*********46", true, "Not", true),
                    (guncel.AdSoyad, guncel.TcKimlikNoMaskeli, guncel.KimlikVar, guncel.Aciklama, guncel.Aktif));
                Assert.NotEqual(ilk.Version, guncel.Version);
            }
            await using (var db = new AppDbContext(options))
            {
                Assert.Equal(ilkSifreli, (await db.Soforler.AsNoTracking().SingleAsync(s => s.Id == ilk.Id)).TcKimlikNoSifreli);
                // Boşluktan ibaret numara da "değişmesin" demektir; aynı numara yeniden gönderilirse şifreli değer yeniden üretilmez.
                guncel = await SoforServisi(db).GuncelleAsync(ilk.Id, "Deneme Şoför Yeni", "   ", "Not 2", true, guncel.Version, Ct);
                guncel = await SoforServisi(db).GuncelleAsync(ilk.Id, "Deneme Şoför Yeni", Tc1, "Not 3", true, guncel.Version, Ct);
            }
            await using (var db = new AppDbContext(options))
            {
                var satir = await db.Soforler.AsNoTracking().SingleAsync(s => s.Id == ilk.Id);
                Assert.Equal((ilkSifreli, "46", "Not 3"), (satir.TcKimlikNoSifreli, satir.TcKimlikNoSonIki, satir.Aciklama));

                // Başka şoförün numarası, eski sürüm, geçersiz numara ve olmayan kayıt: hiçbiri yazmaz.
                var baskasinin = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    SoforServisi(db).GuncelleAsync(ikinci.Id, "Ayşe Yılmaz", Tc1, null, true, ikinci.Version, Ct));
                Assert.Equal((409, SoforKurali.KimlikZatenVarMesaji), (baskasinin.StatusCode, baskasinin.Message));
            }
            await using (var db = new AppDbContext(options))
            {
                var eskiSurum = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    SoforServisi(db).GuncelleAsync(ilk.Id, "Deneme Şoför Yeni", Tc3, null, false, ilk.Version, Ct));
                Assert.Equal((409, NakliyeTanimKurali.KayitDegistiMesaji), (eskiSurum.StatusCode, eskiSurum.Message));
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() =>
                    SoforServisi(db).GuncelleAsync(ilk.Id, "Deneme Şoför Yeni", "10000000147", null, false, guncel.Version, Ct))).StatusCode);
                await Assert.ThrowsAsync<KayitBulunamadiException>(() => SoforServisi(db).GuncelleAsync(999_999, "Olmayan Şoför", null, null, true, 1, Ct));
            }
            await using (var db = new AppDbContext(options))
            {
                var ilkSatir = await db.Soforler.AsNoTracking().SingleAsync(s => s.Id == ilk.Id);
                Assert.Equal((ilkSifreli, true, guncel.Version), (ilkSatir.TcKimlikNoSifreli, ilkSatir.Aktif, ilkSatir.Version));
                var ikinciSatir = await db.Soforler.AsNoTracking().SingleAsync(s => s.Id == ikinci.Id);
                Assert.Equal((Tc2, ikinci.Version, "Gece vardiyası"), (Koruyucu.Coz(ikinciSatir.TcKimlikNoSifreli!), ikinciSatir.Version, ikinciSatir.Aciklama));
            }

            await using (var db = new AppDbContext(options))
            {
                // Dolu ve farklı numara doğrulanır ve değiştirilir (son iki hanesi aynı olan başka bir numara); eski numara
                // artık başka şoföre verilebilir: son iki hanesi tutan kayıtlar çözülerek ayırt edilir.
                guncel = await SoforServisi(db).GuncelleAsync(ilk.Id, "Deneme Şoför Yeni", Tc3, "Not 3", true, guncel.Version, Ct);
                Assert.Equal("*********46", guncel.TcKimlikNoMaskeli);
                var satir = await db.Soforler.AsNoTracking().SingleAsync(s => s.Id == ilk.Id);
                Assert.NotEqual(ilkSifreli, satir.TcKimlikNoSifreli);
                Assert.Equal(Tc3, Koruyucu.Coz(satir.TcKimlikNoSifreli!));
            }
            await using (var db = new AppDbContext(options))
            {
                var ucuncu = await SoforServisi(db).EkleAsync("Mehmet Kaya", Tc1, null, Ct);
                // Pasife alınan şoförün numarası (kimliği silinmedikçe) yine kayıtlıdır.
                await SoforServisi(db).GuncelleAsync(ucuncu.Id, "Mehmet Kaya", null, null, aktif: false, ucuncu.Version, Ct);
            }
            await using (var db = new AppDbContext(options))
            {
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => SoforServisi(db).EkleAsync("Dördüncü Şoför", Tc1, null, Ct))).StatusCode);

                // Liste: ad soyada göre sıralı; pasif yalnız istenirse; arama yalnız ad soyadda (numarayla arama sonuç vermez).
                var aktifler = await SoforServisi(db).ListeleAsync(null, pasifleriGoster: false, null, null, Ct);
                Assert.Equal(["Ayşe Yılmaz", "Deneme Şoför Yeni"], aktifler.Items.Select(s => s.AdSoyad));
                var hepsi = await SoforServisi(db).ListeleAsync(null, pasifleriGoster: true, null, null, Ct);
                Assert.Equal(["Ayşe Yılmaz", "Deneme Şoför Yeni", "Mehmet Kaya"], hepsi.Items.Select(s => s.AdSoyad));
                Assert.Equal(3, hepsi.TotalCount);
                Assert.Equal(["*********14", "*********46", "*********46"], hepsi.Items.Select(s => s.TcKimlikNoMaskeli));
                Assert.All(hepsi.Items, s => Assert.True(s.KimlikVar));
                Assert.Equal(guncel.Version, hepsi.Items.Single(s => s.Id == ilk.Id).Version);
                Assert.Equal(["Ayşe Yılmaz"], (await SoforServisi(db).ListeleAsync("yılmaz", true, null, null, Ct)).Items.Select(s => s.AdSoyad));
                foreach (var numara in new[] { Tc1, Tc2, Tc3, "46" })
                    Assert.Empty((await SoforServisi(db).ListeleAsync(numara, true, null, null, Ct)).Items);
                var sayfa2 = await SoforServisi(db).ListeleAsync(null, true, sayfa: 2, boyut: 2, Ct);
                Assert.Equal(["Mehmet Kaya"], sayfa2.Items.Select(s => s.AdSoyad));
                Assert.Equal((2, 2, 3), (sayfa2.PageNumber, sayfa2.PageSize, sayfa2.TotalCount));

                // Hiçbir adımda düz metin numara tabloya yazılmadı.
                var tablo = await SoforTablosuMetniAsync(db);
                foreach (var numara in new[] { Tc1, Tc2, Tc3 })
                    Assert.DoesNotContain(numara, tablo);
            }
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Sofor_KimlikSil_YalnizPasifte_AktifteVeEskiSurumle409()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            SoforModeli sofor;
            await using (var db = new AppDbContext(options))
                sofor = await SoforServisi(db).EkleAsync("Deneme Şoför", Tc1, "Not", Ct);

            await using (var db = new AppDbContext(options))
            {
                // Aktif şoförde kimlik silinmez.
                var aktif = await Assert.ThrowsAsync<IsKuraliException>(() => SoforServisi(db).KimlikSilAsync(sofor.Id, sofor.Version, Ct));
                Assert.Equal((409, SoforKurali.KimlikSilAktifMesaji), (aktif.StatusCode, aktif.Message));
                await Assert.ThrowsAsync<KayitBulunamadiException>(() => SoforServisi(db).KimlikSilAsync(999_999, sofor.Version, Ct));
            }

            SoforModeli pasif;
            await using (var db = new AppDbContext(options))
            {
                var satir = await db.Soforler.AsNoTracking().SingleAsync();
                Assert.Equal((Tc1, "46", sofor.Version), (Koruyucu.Coz(satir.TcKimlikNoSifreli!), satir.TcKimlikNoSonIki, satir.Version));
                pasif = await SoforServisi(db).GuncelleAsync(sofor.Id, "Deneme Şoför", null, "Not", aktif: false, sofor.Version, Ct);
                Assert.Equal((false, true), (pasif.Aktif, pasif.KimlikVar));
            }
            await using (var db = new AppDbContext(options))
            {
                // Pasife almadan önce okunmuş (eski) sürümle silme reddedilir; kimlik yerinde kalır.
                var eskiSurum = await Assert.ThrowsAsync<IsKuraliException>(() => SoforServisi(db).KimlikSilAsync(sofor.Id, sofor.Version, Ct));
                Assert.Equal((409, NakliyeTanimKurali.KayitDegistiMesaji), (eskiSurum.StatusCode, eskiSurum.Message));
                Assert.NotNull((await db.Soforler.AsNoTracking().SingleAsync()).TcKimlikNoSifreli);
            }

            SoforModeli silinmis;
            await using (var db = new AppDbContext(options))
            {
                silinmis = await SoforServisi(db).KimlikSilAsync(sofor.Id, pasif.Version, Ct);
                Assert.Equal(((string?)null, false, false, "Deneme Şoför", "Not"),
                    (silinmis.TcKimlikNoMaskeli, silinmis.KimlikVar, silinmis.Aktif, silinmis.AdSoyad, silinmis.Aciklama));
                Assert.NotEqual(pasif.Version, silinmis.Version);
            }
            await using (var db = new AppDbContext(options))
            {
                // Şifreli değer ve son iki hane boşaltılmıştır; ad soyad ve açıklama kalır.
                var satir = await db.Soforler.AsNoTracking().SingleAsync();
                Assert.Equal(((string?)null, (string?)null, "Deneme Şoför", false), (satir.TcKimlikNoSifreli, satir.TcKimlikNoSonIki, satir.AdSoyad, satir.Aktif));
                var listede = Assert.Single((await SoforServisi(db).ListeleAsync(null, true, null, null, Ct)).Items);
                Assert.Equal(((string?)null, false, silinmis.Version), (listede.TcKimlikNoMaskeli, listede.KimlikVar, listede.Version));
                // Silinen numara artık kayıtlı değildir: başka şoföre verilebilir.
                var yeni = await SoforServisi(db).EkleAsync("Yeni Şoför", Tc1, null, Ct);
                Assert.True(yeni.KimlikVar);
            }
            await using (var db = new AppDbContext(options))
            {
                // Kimliği silinmiş şoför numara girilmeden aktif edilemez (400) ve kayıt değişmez; pasif kalırken boş
                // numarayla güncellenebilir; numarayla aktif edilir.
                var kimliksiz = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    SoforServisi(db).GuncelleAsync(sofor.Id, "Deneme Şoför", "  ", "Not", aktif: true, silinmis.Version, Ct));
                Assert.Equal((400, SoforKurali.AktifEtmekIcinKimlikMesaji), (kimliksiz.StatusCode, kimliksiz.Message));
                db.ChangeTracker.Clear();
                var degismedi = await db.Soforler.AsNoTracking().SingleAsync(s => s.Id == sofor.Id);
                Assert.Equal((false, (string?)null, silinmis.Version), (degismedi.Aktif, degismedi.TcKimlikNoSifreli, degismedi.Version));
                var pasifKalan = await SoforServisi(db).GuncelleAsync(sofor.Id, "Deneme Şoför", null, "Yeni not", aktif: false, silinmis.Version, Ct);
                Assert.Equal((false, false, "Yeni not"), (pasifKalan.Aktif, pasifKalan.KimlikVar, pasifKalan.Aciklama));
                var numarali = await SoforServisi(db).GuncelleAsync(sofor.Id, "Deneme Şoför", Tc2, "Not", aktif: true, pasifKalan.Version, Ct);
                Assert.Equal((true, true, "*********14"), (numarali.Aktif, numarali.KimlikVar, numarali.TcKimlikNoMaskeli));
                // Kimlikli aktif şoförde boş numara "değişmesin" demektir.
                var ayni = await SoforServisi(db).GuncelleAsync(sofor.Id, "Deneme Şoför", null, "Not", aktif: true, numarali.Version, Ct);
                Assert.Equal((true, "*********14"), (ayni.KimlikVar, ayni.TcKimlikNoMaskeli));
            }
        });
    }

    /// <summary>
    /// Anahtar halkası değişirse (yedekten geri yükleme, kaybolan halka) eski şifreli değerler çözülemez. Aynı numara
    /// denetimi bu kayıtları atlar, istek çökmez ve atlanan kayıt sayısı numarasız loglanır; kayıt düzenlenebilir kalır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Sofor_CozulemeyenKimlik_KarsilastirmadaAtlanir_IstekCokmez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            SoforModeli eski;
            await using (var db = new AppDbContext(options))
                eski = await SoforServisi(db).EkleAsync("Eski Halka Şoförü", Tc1, null, Ct);

            var yeniHalka = new SoforKimlikKoruyucu(new EphemeralDataProtectionProvider());
            var logger = new ToplayanLogger<SoforService>();
            await using (var db = new AppDbContext(options))
            {
                Assert.Null(yeniHalka.Coz((await db.Soforler.AsNoTracking().SingleAsync()).TcKimlikNoSifreli!));
                Assert.Null(yeniHalka.Coz("bozuk-metin"));

                var yeni = await SoforServisi(db, yeniHalka, logger).EkleAsync("Yeni Halka Şoförü", Tc1, null, Ct);
                Assert.Equal("*********46", yeni.TcKimlikNoMaskeli);
                var uyari = Assert.Single(logger.Kayitlar);
                Assert.Equal(LogLevel.Warning, uyari.Seviye);
                Assert.Contains("1 kaydın şifreli değeri çözülemedi", uyari.Mesaj);
                Assert.DoesNotContain(Tc1, uyari.Mesaj);
            }
            await using (var db = new AppDbContext(options))
            {
                // Çözülemeyen kayıt boş numarayla güncellenebilir (kimliği aynen kalır) ve numarası yeniden girilebilir.
                var guncel = await SoforServisi(db, yeniHalka).GuncelleAsync(eski.Id, "Eski Halka Şoförü", null, "Not", true, eski.Version, Ct);
                Assert.True(guncel.KimlikVar);
                var yenidenGirilen = await SoforServisi(db, yeniHalka).GuncelleAsync(eski.Id, "Eski Halka Şoförü", Tc2, "Not", true, guncel.Version, Ct);
                Assert.Equal("*********14", yenidenGirilen.TcKimlikNoMaskeli);
                Assert.Equal(Tc2, yeniHalka.Coz((await db.Soforler.AsNoTracking().SingleAsync(s => s.Id == eski.Id)).TcKimlikNoSifreli!));
            }
        });
    }

    /// <summary>
    /// Uçtan uca (handler + pipeline davranışları): aynı numara ve eski sürüm 409 döner, kimlik silme aktif şoförde 409
    /// döner; hata gövdesi ve hata logu numarayı taşımaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SoforKomutlari_409VeLogdaNumaraYok()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<SoforEkleCommand, Result<SoforModeli>>>();
            async Task<Result<SoforModeli>> Ekle(SoforEkleCommand komut)
            {
                await using var db = new AppDbContext(options);
                var handler = new SoforCommandHandlers(SoforServisi(db));
                var hata = new UnhandledExceptionBehavior<SoforEkleCommand, Result<SoforModeli>>(
                    NullLogger<UnhandledExceptionBehavior<SoforEkleCommand, Result<SoforModeli>>>.Instance);
                return await new IsHatasiLoglamaBehavior<SoforEkleCommand, Result<SoforModeli>>(logger, new TestKullanicisi())
                    .Handle(komut, () => hata.Handle(komut, () => handler.Handle(komut, Ct), Ct), Ct);
            }

            var ilk = await Ekle(new SoforEkleCommand { AdSoyad = "Deneme Şoför", TcKimlikNo = Tc1 });
            Assert.True(ilk.IsSuccess, ilk.Error?.Message);
            Assert.Empty(logger.Kayitlar);

            var ayni = await Ekle(new SoforEkleCommand { AdSoyad = "Başka Şoför", TcKimlikNo = Tc1 });
            Assert.Equal((409, SoforKurali.KimlikZatenVarMesaji), (ayni.StatusCode, ayni.Error!.Message));
            var satir = Assert.Single(logger.Kayitlar).Mesaj;
            Assert.Contains("İş hatası 409", satir);
            Assert.Contains("\"tcKimlikNo\":\"***\"", satir);
            Assert.DoesNotContain(Tc1, satir);

            await using var okuma = new AppDbContext(options);
            var komutlar = new SoforCommandHandlers(SoforServisi(okuma));
            async Task<Result<SoforModeli>> Calistir<TKomut>(TKomut komut, Func<Task<Result<SoforModeli>>> isle) where TKomut : notnull =>
                await new UnhandledExceptionBehavior<TKomut, Result<SoforModeli>>(NullLogger<UnhandledExceptionBehavior<TKomut, Result<SoforModeli>>>.Instance)
                    .Handle(komut, () => isle(), Ct);

            var eskiSurum = new SoforGuncelleCommand { Id = ilk.Value!.Id, AdSoyad = "Deneme Şoför", Aktif = true, Version = ilk.Value.Version + 1 };
            Assert.Equal(409, (await Calistir(eskiSurum, () => komutlar.Handle(eskiSurum, Ct))).StatusCode);
            var aktifSil = new SoforKimlikSilCommand { Id = ilk.Value.Id, Version = ilk.Value.Version };
            var aktifSonuc = await Calistir(aktifSil, () => komutlar.Handle(aktifSil, Ct));
            Assert.Equal((409, SoforKurali.KimlikSilAktifMesaji), (aktifSonuc.StatusCode, aktifSonuc.Error!.Message));
            var olmayan = new SoforKimlikSilCommand { Id = 999_999, Version = 1 };
            Assert.Equal(404, (await Calistir(olmayan, () => komutlar.Handle(olmayan, Ct))).StatusCode);
            Assert.Equal(1, await okuma.Soforler.CountAsync());
        });
    }

    private sealed class TestKullanicisi : ICurrentUserService
    {
        public int? UserId => 7;
        public bool IsAuthenticated => true;
        public string? KullaniciAdi => "Test Kullanıcısı";
    }

    private sealed class ToplayanLogger<T> : ILogger<T>
    {
        public List<(LogLevel Seviye, string Mesaj)> Kayitlar { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Kayitlar.Add((logLevel, formatter(state, exception)));
    }
}
