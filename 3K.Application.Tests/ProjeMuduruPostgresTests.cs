using System.Security.Cryptography;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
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
/// Proje müdürü = sistem kullanıcısı, gerçek PostgreSQL'de (Madde 2; izole sunucu, <c>THREEK_TEST_POSTGRES</c> yoksa
/// atlanır): betik 48 her role bütün projeleri görme R'si verir, atama düğümü rotasızdır ve tekrar çalıştırma izinleri
/// değiştirmez; kullanıcı silinince proje bağı boşalır ve yazılışı silinir; aynı yazılışı aynı anda iki atama yazarsa
/// ikincisi 409; ana çeki yüklemesi durum 1–5'i üretir ve kullanıcı oluşturmaz (K-065); elle atama yazılışı hatırlar,
/// düzeltir, kaldırmada siler, hareket yazar (Y-19); seçenek/aday/liste süzgeci; sevkli projede yalnız müdür alanı kilit
/// dışı (L-03); görünürlük kapsamı izinden ve projenin müdüründen okunur (Y-18). Adlar sentetiktir.
/// </summary>
public sealed class ProjeMuduruPostgresTests
{
    private const string Betik = "uygulandi/2026-12/20261205_01_Proje_Mudurleri.sql";

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik48_HerRoleButunProjelerR_AtamaDugumuRotasiz_TekrarCalistirmaIzinleriDegistirmez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            db.Roller.Add(new Rol { Id = 77, Ad = "Sentetik rol" });
            await db.SaveChangesAsync();

            await CanliyaAlimBetikleriTests.CalistirAsync(db, Betik);

            var roller = await db.Roller.AsNoTracking().OrderBy(r => r.Id).Select(r => r.Id).ToListAsync();
            Assert.Contains(77, roller);
            Assert.Equal(roller.Select(id => (id, (int)YetkiTipi.R)), await IzinlerAsync(db, YetkiKodlari.Proje.TumProjeler));
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], await IzinlerAsync(db, YetkiKodlari.Proje.ProjeMudurleri));
            // Atama düğümü ekran değildir (ayrı tanım ekranı yok): rota yok, kök düzeyinde işlem izni.
            var atama = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5278);
            Assert.Equal((YetkiKodlari.Proje.ProjeMudurleri, (string?)null, (int?)null, "MENU.PROJE_MUDURLERI"),
                (atama.Kod, atama.Route, atama.ParentId, atama.LabelKey));
            Assert.Equal(0, await db.ProjeMuduruYazilislari.CountAsync());
            Assert.Equal(0, await db.Projeler.CountAsync(p => p.ProjeMuduruKullaniciId != null));

            // Rol yönetiminden sonra: bir rolün izni kaldırılır, birininki değiştirilir, yeni rol açılır. Tekrar çalıştırma
            // kaldırılan izni geri vermez, değiştirileni ezmez, yeni role izin eklemez.
            await db.Database.ExecuteSqlRawAsync(
                "DELETE FROM \"RolYetkileri\" WHERE \"RolId\" = 2 AND \"MenuTanimiId\" = 5277");
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE \"RolYetkileri\" SET \"YetkiTipiId\" = 3 WHERE \"RolId\" = 4 AND \"MenuTanimiId\" = 5277");
            await db.Database.ExecuteSqlRawAsync(
                "DELETE FROM \"RolYetkileri\" WHERE \"RolId\" = 1 AND \"MenuTanimiId\" = 5278");
            db.Roller.Add(new Rol { Id = 78, Ad = "Sonraki sentetik rol" });
            await db.SaveChangesAsync();
            var tumuOnce = await IzinlerAsync(db, YetkiKodlari.Proje.TumProjeler);
            var dugumler = await db.MenuTanimlari.AsNoTracking().Where(m => m.Id == 5277 || m.Id == 5278)
                .OrderBy(m => m.Id).Select(m => new { m.Id, m.Kod, m.Sira, m.ParentId, m.Route }).ToListAsync();

            await CanliyaAlimBetikleriTests.CalistirAsync(db, Betik);

            Assert.Equal(tumuOnce, await IzinlerAsync(db, YetkiKodlari.Proje.TumProjeler));
            Assert.Empty(await IzinlerAsync(db, YetkiKodlari.Proje.ProjeMudurleri));
            Assert.DoesNotContain(tumuOnce, x => x.RolId is 2 or 78);
            Assert.Contains((4, (int)YetkiTipi.W), tumuOnce);
            Assert.Equal(dugumler, await db.MenuTanimlari.AsNoTracking().Where(m => m.Id == 5277 || m.Id == 5278)
                .OrderBy(m => m.Id).Select(m => new { m.Id, m.Kod, m.Sira, m.ParentId, m.Route }).ToListAsync());
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KullaniciSilinince_ProjeBagiBosalir_YazilisSilinir_HamAdKalir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            var kullanici = new Kullanici { AdSoyad = "Deneme Müdür", Email = "mudur@example.invalid", SifreHash = "x", RolId = 1 };
            var proje = new Proje { ProjeNo = "PA-DENEME", Musteri = "M", ProjeMuduru = "D. Müdür", ProjeMuduruKullanici = kullanici };
            db.AddRange(kullanici, proje,
                new ProjeMuduruYazilisi { Ad = "D. Müdür", AdAnahtari = "D MUDUR", Kullanici = kullanici });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            await db.Database.ExecuteSqlAsync($"DELETE FROM \"Kullanicilar\" WHERE \"Id\" = {kullanici.Id}");

            var kalan = await db.Projeler.AsNoTracking().SingleAsync();
            Assert.Equal(((int?)null, "D. Müdür"), (kalan.ProjeMuduruKullaniciId, kalan.ProjeMuduru));
            Assert.Equal(0, await db.ProjeMuduruYazilislari.CountAsync());
            // Silinen kullanıcı eşleşme kümesinde yoktur: aynı ad artık kimseye eşleşmez.
            var kural = await Servis(db).EslesmeKuraliAsync();
            Assert.Equal(ProjeMuduruEslesmeSonucu.KullaniciBulunamadi, kural.Eslestir("Deneme Müdür").Sonuc);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_EsZamanliIkiAtama_AyniYazilis_Ikincisi409_HicbirSeyYazmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            int birinci, ikinci, a, b, aktor;
            await using (var hazirlik = new AppDbContext(options))
            {
                var ka = new Kullanici { AdSoyad = "Deneme Bir", Email = "a@example.invalid", SifreHash = "x", RolId = 1 };
                var kb = new Kullanici { AdSoyad = "Deneme İki", Email = "b@example.invalid", SifreHash = "x", RolId = 1 };
                var ky = new Kullanici { AdSoyad = "Sentetik Yönetici", Email = "y@example.invalid", SifreHash = "x", RolId = 1 };
                var p1 = new Proje { ProjeNo = "PA-1", Musteri = "M", ProjeMuduru = "Ortak Yazılış" };
                var p2 = new Proje { ProjeNo = "PA-2", Musteri = "M", ProjeMuduru = "ORTAK YAZILIS" };
                hazirlik.AddRange(ka, kb, ky, p1, p2);
                await hazirlik.SaveChangesAsync();
                (birinci, ikinci, a, b, aktor) = (p1.Id, p2.Id, ka.Id, kb.Id, ky.Id);
            }

            await using var dbA = new AppDbContext(options);
            await using var dbB = new AppDbContext(options);
            await using (var islem = await dbA.Database.BeginTransactionAsync())
            {
                await Servis(dbA).ProjeyeAtaAsync(birinci, a, aktor, CancellationToken.None);

                // İkinci atama aynı yazılışı (anahtar) başka kullanıcıya ekler: ilk transaction bitene kadar benzersiz
                // indekste bekler, ilki commit edince 409 alır.
                var ikinciGorev = Servis(dbB).ProjeyeAtaAsync(ikinci, b, aktor, CancellationToken.None);
                await KilitBeklemesiGorulenceyeKadarAsync(dbA.Database.GetConnectionString()!);
                Assert.False(ikinciGorev.IsCompleted);
                await islem.CommitAsync();

                var hata = await Assert.ThrowsAsync<IsKuraliException>(() => ikinciGorev);
                Assert.Equal((409, ProjeMuduruService.EszamanliAtamaMesaji), (hata.StatusCode, hata.Message));
            }

            await using var kontrol = new AppDbContext(options);
            var yazilis = await kontrol.ProjeMuduruYazilislari.AsNoTracking().SingleAsync();
            Assert.Equal(("ORTAK YAZILIS", a), (yazilis.AdAnahtari, yazilis.KullaniciId));
            var projeler = await kontrol.Projeler.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.ProjeMuduruKullaniciId);
            Assert.Equal(((int?)a, (int?)null), (projeler[birinci], projeler[ikinci]));
            Assert.False(await kontrol.HareketGecmisleri.AnyAsync(h => h.ProjeId == ikinci));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_GorunurlukKapsami_IzinVeyaProjeninMudurundenOkunur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            await CanliyaAlimBetikleriTests.CalistirAsync(db, Betik);
            // Betikten sonra açılan rol bütün projeleri görme iznini almaz (müdür rolü).
            db.Roller.Add(new Rol { Id = 77, Ad = "Sentetik müdür rolü" });
            var mudur = new Kullanici { AdSoyad = "Sentetik Müdür", Email = "m@example.invalid", SifreHash = "x", RolId = 77 };
            var baska = new Kullanici { AdSoyad = "Başka Müdür", Email = "b@example.invalid", SifreHash = "x", RolId = 77 };
            var yonetici = new Kullanici { AdSoyad = "Sentetik Yönetici", Email = "y@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
            db.AddRange(mudur, baska, yonetici);
            await db.SaveChangesAsync();

            var mudurServisi = new ProjeGorunurlukService(new RolService(db), new OrtakUser(mudur.Id));
            var kapsam = await mudurServisi.KapsamAsync();
            Assert.Equal((false, (int?)mudur.Id), (kapsam.TumProjeler, kapsam.MudurKullaniciId));
            Assert.Same(kapsam, await mudurServisi.KapsamAsync());

            Assert.True((await new ProjeGorunurlukService(new RolService(db), new OrtakUser(yonetici.Id)).KapsamAsync()).TumProjeler);
            var anonim = await new ProjeGorunurlukService(new RolService(db), new OrtakUser(null, false)).KapsamAsync();
            Assert.Equal((false, (int?)null), (anonim.TumProjeler, anonim.MudurKullaniciId));

            // İfade sorguya çevrilir: müdür yalnız kendi projesini, yönetici hepsini, oturumsuz hiçbirini görür.
            db.Projeler.AddRange(
                new Proje { ProjeNo = "PA-1", Musteri = "M", ProjeMuduruKullaniciId = mudur.Id },
                new Proje { ProjeNo = "PA-3", Musteri = "M", ProjeMuduruKullaniciId = baska.Id },
                new Proje { ProjeNo = "PA-0", Musteri = "M", ProjeMuduru = "Sentetik Müdür" });
            await db.SaveChangesAsync();
            Assert.Equal(["PA-1"], await db.Projeler.AsNoTracking().Where(ProjeGorunurlukKurali.ProjeIfadesi(kapsam))
                .Select(p => p.ProjeNo).ToListAsync());
            Assert.Equal(3, await db.Projeler.CountAsync(ProjeGorunurlukKurali.ProjeIfadesi(ProjeGorunurlukKapsami.Tumu)));
            Assert.Equal(0, await db.Projeler.CountAsync(ProjeGorunurlukKurali.ProjeIfadesi(anonim)));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_AnaCekiYukleme_Durumlar1Ile5_KullaniciOlusturmaz_MevcutMuduruKorur()
    {
        var uploads = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "Uploads"));
        var baz = RandomNumberGenerator.GetInt32(1_000_000_000, 2_000_000_000);
        // Yalnız bu testin projelerinin klasörleri (başta olmadıkları doğrulanır, sonda silinir).
        var klasorler = Enumerable.Range(1, 5).Select(i => baz + i).Append(baz + 10)
            .Select(id => Path.Combine(uploads, id.ToString())).ToList();
        Assert.All(klasorler, k => Assert.False(Directory.Exists(k)));
        try
        {
            await FinansPostgresTests.InDatabase(async options =>
            {
                int yukleyen, deneme, kayitli;
                await using (var hazirlik = new AppDbContext(options))
                {
                    await hazirlik.Database.ExecuteSqlAsync(
                        $"SELECT setval(pg_get_serial_sequence('\"Projeler\"', 'Id'), {baz})");
                    Kullanici K(string adSoyad, string eposta) => hazirlik.Kullanicilar.Add(
                        new Kullanici { AdSoyad = adSoyad, Email = eposta, SifreHash = "x", RolId = SistemRolleri.AdminId }).Entity;
                    var y = K("Sentetik Yükleyen", "y@example.invalid");
                    var d = K("Deneme Müdür", "d@example.invalid");
                    var k = K("Kayıtlı Müdür", "k@example.invalid");
                    K("Ortak Ad", "o1@example.invalid");
                    K("Ortak Ad", "o2@example.invalid");
                    hazirlik.ProjeMuduruYazilislari.Add(new ProjeMuduruYazilisi { Ad = "Kısa Ad", AdAnahtari = "KISA AD", Kullanici = d });
                    hazirlik.Projeler.Add(new Proje { Id = baz + 10, ProjeNo = "PA-KORUNAN", FBNo = "PA-KORUNAN", Musteri = "M", ProjeMuduruKullanici = k });
                    await hazirlik.SaveChangesAsync();
                    (yukleyen, deneme, kayitli) = (y.Id, d.Id, k.Id);
                }

                async Task Bekle(string fbNo, string? cekidekiAd, string? beklenenAd, string? adSoyad, ProjeMuduruDurumu durum)
                {
                    var sonuc = await YukleAsync(options, fbNo, cekidekiAd, yukleyen);
                    Assert.Equal((fbNo, beklenenAd, adSoyad, durum),
                        (fbNo, sonuc.ProjeMuduruAdi, sonuc.ProjeMuduruKullaniciAdSoyad, sonuc.ProjeMuduruDurumu));
                }

                await Bekle("PA-YENI", ": Deneme  Müdür", "Deneme Müdür", "Deneme Müdür", ProjeMuduruDurumu.Atandi);
                await Bekle("PA-KISA", "kısa ad", "kısa ad", "Deneme Müdür", ProjeMuduruDurumu.Atandi);
                await Bekle("PA-YOK", "Eşleşmeyen Ad", "Eşleşmeyen Ad", null, ProjeMuduruDurumu.KullaniciBulunamadi);
                await Bekle("PA-MUDURSUZ", null, null, null, ProjeMuduruDurumu.CekideYok);
                await Bekle("PA-KORUNAN", "Deneme Müdür", "Deneme Müdür", "Kayıtlı Müdür", ProjeMuduruDurumu.MevcutKorundu);
                await Bekle("PA-COK", "ORTAK AD", "ORTAK AD", null, ProjeMuduruDurumu.BirdenCokKullanici);

                await using var db = new AppDbContext(options);
                var projeler = await db.Projeler.AsNoTracking().ToDictionaryAsync(p => p.ProjeNo, p => (p.ProjeMuduruKullaniciId, p.ProjeMuduru));
                Assert.Equal(
                    new Dictionary<string, (int?, string?)>
                    {
                        // Müdürsüz projede çekideki geçerli ad eşleşse de eşleşmese de ize yazılır (elle atamada hatırlanır).
                        ["PA-YENI"] = (deneme, "Deneme Müdür"), ["PA-KISA"] = (deneme, "kısa ad"),
                        ["PA-YOK"] = (null, "Eşleşmeyen Ad"), ["PA-MUDURSUZ"] = (null, null),
                        // Bağlanılan projenin müdürü ve ham ad izi değişmez.
                        ["PA-KORUNAN"] = (kayitli, null), ["PA-COK"] = (null, "ORTAK AD")
                    },
                    projeler);
                // Kullanıcı oluşturulmaz, yazılış hatırlanmaz (yalnız elle atamada).
                Assert.Equal(5, await db.Kullanicilar.CountAsync());
                Assert.Equal(["KISA AD"], await db.ProjeMuduruYazilislari.AsNoTracking().Select(y => y.AdAnahtari).ToListAsync());

                // Atama hareket geçmişine yazılır; atanmayan ve korunan yüklemede müdür hareketi yoktur.
                var hareketler = await db.HareketGecmisleri.AsNoTracking()
                    .Where(h => h.Islem == ProjeMuduruHareketi.AtandiIslemi)
                    .Select(h => new { h.ProjeId, h.KullaniciId, h.YeniDeger, h.Aciklama, h.IslemTipiId })
                    .ToListAsync();
                var id = await db.Projeler.AsNoTracking().ToDictionaryAsync(p => p.ProjeNo, p => p.Id);
                Assert.Equal(
                    [
                        (id["PA-YENI"], yukleyen, "Deneme Müdür", $"Proje müdürü atandı: kullanıcı #{deneme}; çeki yüklemesi."),
                        (id["PA-KISA"], yukleyen, "Deneme Müdür", $"Proje müdürü atandı: kullanıcı #{deneme}; çeki yüklemesi.")
                    ],
                    hareketler.Select(h => (h.ProjeId, h.KullaniciId, h.YeniDeger!, h.Aciklama!)).OrderBy(h => h.ProjeId).ToList());
                Assert.All(hareketler, h => Assert.Null(h.IslemTipiId));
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
    public async Task Postgres_ElleAtama_YazilisHatirlar_Duzeltir_KaldirmadaSiler_HareketYazar_HamIzDegismez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            int p1, p2, p3, a, b, aktor;
            await using (var hazirlik = new AppDbContext(options))
            {
                var ka = new Kullanici { AdSoyad = "Deneme Müdür", Email = "a@example.invalid", SifreHash = "x", RolId = 1 };
                var kb = new Kullanici { AdSoyad = "Başka Kişi", Email = "b@example.invalid", SifreHash = "x", RolId = 1 };
                var ky = new Kullanici { AdSoyad = "Sentetik Yönetici", Email = "y@example.invalid", SifreHash = "x", RolId = 1 };
                var bir = new Proje { ProjeNo = "PA-1", Musteri = "M", ProjeMuduru = "D. Müdür" };
                var iki = new Proje { ProjeNo = "PA-2", Musteri = "M", ProjeMuduru = "d mudur" };
                var uc = new Proje { ProjeNo = "PA-3", Musteri = "M" };
                hazirlik.AddRange(ka, kb, ky, bir, iki, uc);
                await hazirlik.SaveChangesAsync();
                (p1, p2, p3, a, b, aktor) = (bir.Id, iki.Id, uc.Id, ka.Id, kb.Id, ky.Id);
            }

            async Task<ProjeMuduruAtamaSonucu> Ata(int projeId, int? kullaniciId)
            {
                await using var db = new AppDbContext(options);
                return await Servis(db).ProjeyeAtaAsync(projeId, kullaniciId, aktor, CancellationToken.None);
            }

            async Task<(int? KullaniciId, ProjeMuduruEslesmeTuru? Tur)> EslesmeAsync(string ad)
            {
                await using var db = new AppDbContext(options);
                var e = (await Servis(db).EslesmeKuraliAsync()).Eslestir(ad);
                return (e.KullaniciId, e.Tur);
            }

            // "D. Müdür" AdSoyad'la eşleşmez; elle B'ye atanınca yazılış hatırlanır ve sonraki çekide B'ye eşleşir.
            Assert.Equal(((int?)null, (ProjeMuduruEslesmeTuru?)null), await EslesmeAsync("D. Müdür"));
            var ilk = await Ata(p1, b);
            Assert.Equal((p1, (int?)b, "Başka Kişi", true), (ilk.ProjeId, ilk.KullaniciId, ilk.KullaniciAdSoyad, ilk.YazilisHatirlandi));
            Assert.Equal(((int?)b, (ProjeMuduruEslesmeTuru?)ProjeMuduruEslesmeTuru.HatirlananYazilis), await EslesmeAsync("d mudur"));

            // Düzeltme: aynı yazılış A'ya atanınca yazılış A'yı gösterir. Aynı atama tekrarı hareket yazmaz.
            await Ata(p1, a);
            await Ata(p1, a);
            Assert.Equal(((int?)a, (ProjeMuduruEslesmeTuru?)ProjeMuduruEslesmeTuru.HatirlananYazilis), await EslesmeAsync("D. Müdür"));

            // Aynı yazılışlı başka projenin müdürü (B; çeki yüklemesi ya da geçmiş doldurmayla atanmış gibi, yazılışa dokunmadan)
            // kaldırılınca yazılış A'yı gösterdiği için silinmez.
            await using (var ara = new AppDbContext(options))
                await ara.Database.ExecuteSqlAsync($"UPDATE \"Projeler\" SET \"ProjeMuduruKullaniciId\" = {b} WHERE \"Id\" = {p2}");
            await Ata(p2, null);
            Assert.Equal(((int?)a, (ProjeMuduruEslesmeTuru?)ProjeMuduruEslesmeTuru.HatirlananYazilis), await EslesmeAsync("D. Müdür"));
            await using (var ara = new AppDbContext(options))
                Assert.Equal(a, (await ara.ProjeMuduruYazilislari.AsNoTracking().SingleAsync()).KullaniciId);

            // Kaldırma: yazılış kaldırılan kullanıcıyı (A) gösteriyor, silinir.
            var kaldirilan = await Ata(p1, null);
            Assert.Equal(((int?)null, (string?)null, false), (kaldirilan.KullaniciId, kaldirilan.KullaniciAdSoyad, kaldirilan.YazilisHatirlandi));
            Assert.Equal(((int?)null, (ProjeMuduruEslesmeTuru?)null), await EslesmeAsync("D. Müdür"));

            // Ham adı olmayan projede hatırlanacak yazılış yoktur.
            var hamsiz = await Ata(p3, a);
            Assert.Equal(((int?)a, false), (hamsiz.KullaniciId, hamsiz.YazilisHatirlandi));

            await using (var db = new AppDbContext(options))
            {
                var servis = Servis(db);
                var kullaniciYok = await Assert.ThrowsAsync<KayitBulunamadiException>(() =>
                    servis.ProjeyeAtaAsync(p1, 999_999, aktor, CancellationToken.None));
                Assert.Equal(ProjeMuduruKurali.KullaniciBulunamadiMesaji, kullaniciYok.Message);
                var projeYok = await Assert.ThrowsAsync<KayitBulunamadiException>(() =>
                    servis.ProjeyeAtaAsync(999_999, a, aktor, CancellationToken.None));
                Assert.Equal(ProjeMuduruKurali.ProjeBulunamadiMesaji, projeYok.Message);
            }

            await using var kontrol = new AppDbContext(options);
            Assert.Equal(0, await kontrol.ProjeMuduruYazilislari.CountAsync());
            var son = await kontrol.Projeler.AsNoTracking().OrderBy(p => p.Id).Select(p => new { p.ProjeMuduruKullaniciId, p.ProjeMuduru }).ToListAsync();
            // Elle atama ham ad izini değiştirmez.
            Assert.Equal([((int?)null, "D. Müdür"), ((int?)null, "d mudur"), ((int?)a, (string?)null)],
                son.Select(p => (p.ProjeMuduruKullaniciId, p.ProjeMuduru)).ToList());
            var hareketler = await kontrol.HareketGecmisleri.AsNoTracking().Where(h => h.ProjeId == p1).OrderBy(h => h.Id)
                .Select(h => new { h.Islem, h.EskiDeger, h.YeniDeger, h.KullaniciId, h.Aciklama }).ToListAsync();
            Assert.Equal(
                [
                    (ProjeMuduruHareketi.AtandiIslemi, "Yok", "Başka Kişi", $"Proje müdürü atandı: kullanıcı #{b}; elle."),
                    (ProjeMuduruHareketi.AtandiIslemi, "Başka Kişi", "Deneme Müdür", $"Proje müdürü atandı: kullanıcı #{a}; elle."),
                    // Yazılış B'den A'ya taşındı: sonraki çekilerin eşleşmesini değiştirdiği için ayrı iz (B-4).
                    (ProjeMuduruHareketi.YazilisTasindiIslemi, "Başka Kişi", "Deneme Müdür",
                        $"Hatırlanan yazılış \"D. Müdür\" kullanıcı #{b} yerine #{a} kullanıcısına bağlandı; elle."),
                    (ProjeMuduruHareketi.KaldirildiIslemi, "Deneme Müdür", "Yok", "Proje müdürü kaldırıldı; elle.")
                ],
                hareketler.Select(h => (h.Islem, h.EskiDeger!, h.YeniDeger!, h.Aciklama!)).ToList());
            Assert.All(hareketler, h => Assert.Equal(aktor, h.KullaniciId));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_ElleAtama_ArayaGirenMudurDegisikligi_KosulluGuncelleme409_HicbirSeyYazmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            int projeId, a, b, aktor;
            string baglanti;
            await using (var hazirlik = new AppDbContext(options))
            {
                var ka = new Kullanici { AdSoyad = "Deneme Bir", Email = "a@example.invalid", SifreHash = "x", RolId = 1 };
                var kb = new Kullanici { AdSoyad = "Deneme İki", Email = "b@example.invalid", SifreHash = "x", RolId = 1 };
                var ky = new Kullanici { AdSoyad = "Sentetik Yönetici", Email = "y@example.invalid", SifreHash = "x", RolId = 1 };
                // Ham adı olmayan proje: yazılış yoktur, eşzamanlılığı yalnız proje bağının koşullu yazımı yakalar.
                var proje = new Proje { ProjeNo = "PA-1", Musteri = "M" };
                hazirlik.AddRange(ka, kb, ky, proje);
                await hazirlik.SaveChangesAsync();
                (projeId, a, b, aktor) = (proje.Id, ka.Id, kb.Id, ky.Id);
                baglanti = hazirlik.Database.GetConnectionString()!;
            }

            // Servis projeyi (eski müdür: yok) okuduktan sonra, kendi yazımından hemen önce başka bir istek müdürü B yapıp
            // commit eder. Projeler'de satır sürümü yoktur; koşullu güncelleme 0 satır bulur ve 409 döner.
            var araya = new ArayaGirenMudurDegisikligi(baglanti, projeId, b);
            var yarisli = new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(araya).Options;
            await using (var db = new AppDbContext(yarisli))
            {
                var hata = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    Servis(db).ProjeyeAtaAsync(projeId, a, aktor, CancellationToken.None));
                Assert.Equal((409, ProjeMuduruService.EszamanliAtamaMesaji), (hata.StatusCode, hata.Message));
            }

            Assert.True(araya.Calisti);
            await using (var kontrol = new AppDbContext(options))
            {
                Assert.Equal(b, (await kontrol.Projeler.AsNoTracking().SingleAsync(p => p.Id == projeId)).ProjeMuduruKullaniciId);
                // Reddedilen atama hareket yazmaz: eski değeri "Yok" olan yanlış bir kayıt oluşmaz.
                Assert.False(await kontrol.HareketGecmisleri.AnyAsync(h => h.ProjeId == projeId));
                Assert.Equal(0, await kontrol.ProjeMuduruYazilislari.CountAsync());
            }

            // Güncel durumla yeniden deneme başarılıdır ve eski değer olarak araya giren müdürü yazar.
            await using (var db = new AppDbContext(options))
                await Servis(db).ProjeyeAtaAsync(projeId, a, aktor, CancellationToken.None);
            await using var son = new AppDbContext(options);
            Assert.Equal(a, (await son.Projeler.AsNoTracking().SingleAsync(p => p.Id == projeId)).ProjeMuduruKullaniciId);
            Assert.Equal([("Deneme İki", "Deneme Bir")],
                (await son.HareketGecmisleri.AsNoTracking().Where(h => h.ProjeId == projeId)
                    .Select(h => new { h.EskiDeger, h.YeniDeger }).ToListAsync()).Select(h => (h.EskiDeger!, h.YeniDeger!)).ToList());
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SeceneklerAdaylar_ProjeListesiMudurSuzgeci()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            int cag, ali, zeki;
            await using (var hazirlik = new AppDbContext(options))
            {
                Kullanici K(string adSoyad, string eposta) => hazirlik.Kullanicilar.Add(
                    new Kullanici { AdSoyad = adSoyad, Email = eposta, SifreHash = "x", RolId = SistemRolleri.AdminId }).Entity;
                var kc = K("Bora Çağ", "c@example.invalid");
                var ka = K("Ali Deneme", "a@example.invalid");
                var kz = K("Zeki 2", "z@example.invalid");
                // PA-1 sevk edilmiş Normal, PA-2 Saha: seçeneklerin tip/sevk süzgeci bunlarla sınanır.
                hazirlik.Projeler.AddRange(
                    new Proje { ProjeNo = "PA-1", Musteri = "M", ProjeMuduruKullanici = kc, DurumId = (int)ProjeDurum.SevkEdildi },
                    new Proje { ProjeNo = "PA-2", Musteri = "M", ProjeMuduruKullanici = kc, ProjeTipiId = (int)ProjeTipi.Saha },
                    new Proje { ProjeNo = "PA-3", Musteri = "M", ProjeMuduruKullanici = ka, ProjeMuduru = "ALI DENEME" },
                    new Proje { ProjeNo = "PA-4", Musteri = "M", ProjeMuduru = "Eski Ham Ad" });
                await hazirlik.SaveChangesAsync();
                (cag, ali, zeki) = (kc.Id, ka.Id, kz.Id);
            }

            await using var db = new AppDbContext(options);
            var servis = Servis(db);

            // Seçenekler: görünen projelerde müdür olan kullanıcılar (projesi olmayan yok), ada göre.
            Assert.Equal([ali, cag], (await servis.SecenekleriAsync(null, null, ProjeGorunurlukKapsami.Tumu, CancellationToken.None)).Select(x => x.Id));
            Assert.Equal([cag], (await servis.SecenekleriAsync(null, null, ProjeGorunurlukKapsami.Mudur(cag), CancellationToken.None)).Select(x => x.Id));
            Assert.Empty(await servis.SecenekleriAsync(null, null, ProjeGorunurlukKapsami.Mudur(zeki), CancellationToken.None));

            // Tip/sevk süzgeci proje listesiyle aynı ifadedir: her birleşimde seçenekler, aynı süzgeçli listenin müdürleridir.
            var listeRepo = new ProjeRepository(db);
            var normal = (int)ProjeTipi.Normal;
            var saha = (int)ProjeTipi.Saha;
            foreach (var (tip, sevk, kapsam, beklenen) in new (int?, bool?, ProjeGorunurlukKapsami, int[])[]
            {
                (normal, null, ProjeGorunurlukKapsami.Tumu, [ali, cag]),
                (normal, false, ProjeGorunurlukKapsami.Tumu, [ali]),
                (normal, true, ProjeGorunurlukKapsami.Tumu, [cag]),
                (saha, false, ProjeGorunurlukKapsami.Tumu, [cag]),
                (saha, true, ProjeGorunurlukKapsami.Tumu, []),
                (normal, false, ProjeGorunurlukKapsami.Mudur(cag), []),
                (normal, true, ProjeGorunurlukKapsami.Mudur(cag), [cag])
            })
            {
                var secenekler = (await servis.SecenekleriAsync(tip, sevk, kapsam, CancellationToken.None)).Select(x => x.Id).ToArray();
                Assert.Equal(beklenen, secenekler);
                var listeMudurleri = (await listeRepo.GetFilteredPagedAsync(tip, null, sevk, null, 1, 100, kapsam)).Items
                    .Where(p => p.ProjeMuduruKullaniciId.HasValue).Select(p => p.ProjeMuduruKullaniciId!.Value).Distinct().Order().ToArray();
                Assert.Equal(listeMudurleri, secenekler.Order().ToArray());
            }

            // Adaylar: bütün kullanıcılar; aksansız/küçük harfle arama anahtar üzerinden, yalnız rakam düz metinde.
            var tumAdaylar = await servis.AdaylariAsync(null, CancellationToken.None);
            Assert.Equal(["Ali Deneme", "Bora Çağ", "Zeki 2"], tumAdaylar.Select(x => x.AdSoyad));
            Assert.All(tumAdaylar, x => Assert.False(string.IsNullOrEmpty(x.RolAdi)));
            Assert.Equal([cag], (await servis.AdaylariAsync("çag", CancellationToken.None)).Select(x => x.Id));
            Assert.Equal([cag], (await servis.AdaylariAsync("CAG", CancellationToken.None)).Select(x => x.Id));
            Assert.Equal([zeki], (await servis.AdaylariAsync("2", CancellationToken.None)).Select(x => x.Id));
            Assert.Equal([ali], (await servis.AdaylariAsync("deneme", CancellationToken.None)).Select(x => x.Id));
            Assert.Empty(await servis.AdaylariAsync("yok", CancellationToken.None));

            // Proje listesi süzgeci ve müdür kullanıcısı (ad gösterimi için) veritabanında.
            var repo = new ProjeRepository(db);
            var (projeler, toplam) = await repo.GetFilteredPagedAsync(null, null, null, cag, 1, 100, ProjeGorunurlukKapsami.Tumu);
            Assert.Equal(2, toplam);
            // Liste kullanıcı varlığını yüklemez; ad ayrı, yalnız ad okuyan sorgudan gelir.
            Assert.All(projeler, p => Assert.Null(p.ProjeMuduruKullanici));
            Assert.Equal(new Dictionary<int, string> { [cag] = "Bora Çağ", [ali] = "Ali Deneme" },
                await repo.ProjeMuduruAdlariAsync([cag, ali, 999_999]));
            Assert.Equal(["PA-1", "PA-2"], projeler.Select(p => p.ProjeNo).Order().ToArray());
            Assert.Equal(["PA-1", "PA-2"],
                (await repo.GetLightFilteredAsync(null, null, null, cag, 100, null, ProjeGorunurlukKapsami.Tumu)).Select(p => p.ProjeNo).Order().ToArray());
            Assert.Equal(4, (await repo.GetFilteredPagedAsync(null, null, null, null, 1, 100, ProjeGorunurlukKapsami.Tumu)).TotalCount);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SevkliProje_ElleAtamaVeKaldirmaKilitDisi_BaskaAlanVeSandikKilitliKalir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            int projeId, aktorId, mudurId, sandikId;
            await using (var hazirlik = new AppDbContext(options))
            {
                var aktor = new Kullanici { AdSoyad = "Sentetik Yönetici", Email = "y@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
                var mudur = new Kullanici { AdSoyad = "Deneme Müdür", Email = "m@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
                var proje = new Proje { ProjeNo = "PA-SEVKLI", Musteri = "M", DurumId = (int)ProjeDurum.SevkEdildi, ProjeMuduru = "D. Müdür" };
                var sandik = new Sandik { Proje = proje, SandikNo = "1", Ad = "Sandık 1", DurumId = (int)SandikDurum.Sevkedildi };
                hazirlik.AddRange(aktor, mudur, proje, sandik);
                await hazirlik.SaveChangesAsync();
                (projeId, aktorId, mudurId, sandikId) = (proje.Id, aktor.Id, mudur.Id, sandik.Id);
            }

            // Üretimdeki sevk kilidi açık: yalnız müdür bağı (ve güncelleme izi) değişen kayıt kilide takılmaz; yazılış ve
            // hareket kaydı kilit zincirinde değildir.
            var kilitli = new DbContextOptionsBuilder<AppDbContext>(options)
                .AddInterceptors(new _3K.Infrastructure.Data.Interceptors.ProjectLockInterceptor()).Options;
            await using (var db = new AppDbContext(kilitli))
            {
                var atanan = await Servis(db).ProjeyeAtaAsync(projeId, mudurId, aktorId, CancellationToken.None);
                Assert.Equal(((int?)mudurId, true), (atanan.KullaniciId, atanan.YazilisHatirlandi));
            }

            await using (var db = new AppDbContext(kilitli))
            {
                var kaldirilan = await Servis(db).ProjeyeAtaAsync(projeId, null, aktorId, CancellationToken.None);
                Assert.Null(kaldirilan.KullaniciId);
            }

            await using (var db = new AppDbContext(kilitli))
            {
                // Müdürle birlikte başka proje alanı değişirse kilit eskisi gibidir.
                var proje = await db.Projeler.SingleAsync(p => p.Id == projeId);
                proje.ProjeMuduruKullaniciId = mudurId;
                proje.Musteri = "Değişti";
                await Assert.ThrowsAsync<ProjectLockedException>(() => db.SaveChangesAsync());
            }

            await using (var db = new AppDbContext(kilitli))
            {
                // Sevkli sandık değişikliği müdür bağıyla aynı kayıtta da reddedilir.
                (await db.Projeler.SingleAsync(p => p.Id == projeId)).ProjeMuduruKullaniciId = mudurId;
                (await db.Sandiklar.SingleAsync(s => s.Id == sandikId)).Boy = 9999;
                await Assert.ThrowsAsync<ProjectLockedException>(() => db.SaveChangesAsync());
            }

            await using var kontrol = new AppDbContext(options);
            var son = await kontrol.Projeler.AsNoTracking().SingleAsync(p => p.Id == projeId);
            Assert.Equal(((int?)null, "M", (int)ProjeDurum.SevkEdildi, "D. Müdür"), (son.ProjeMuduruKullaniciId, son.Musteri, son.DurumId, son.ProjeMuduru));
            Assert.NotEqual(9999, (await kontrol.Sandiklar.AsNoTracking().SingleAsync(s => s.Id == sandikId)).Boy);
            Assert.Equal(0, await kontrol.ProjeMuduruYazilislari.CountAsync());
            Assert.Equal(
                [ProjeMuduruHareketi.AtandiIslemi, ProjeMuduruHareketi.KaldirildiIslemi],
                await kontrol.HareketGecmisleri.AsNoTracking().Where(h => h.ProjeId == projeId).OrderBy(h => h.Id)
                    .Select(h => h.Islem).ToListAsync());
        });
    }

    private static ProjeMuduruService Servis(AppDbContext db) =>
        new(db, new UnitOfWork(db, NullLogger<UnitOfWork>.Instance));

    private static async Task<CekiYuklemeSonucu> YukleAsync(
        DbContextOptions<AppDbContext> options, string fbNo, string? mudur, int kullaniciId)
    {
        await using var db = new AppDbContext(options);
        using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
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
        return await new CekiYuklemeService(uow, db, new ProjeMuduruService(db, uow), new OrtakUser(kullaniciId), SabitGorunurluk.Tumu)
            .CekiYukleAsync(akis, $"{fbNo}.xlsx", CancellationToken.None);
    }

    /// <summary>
    /// İlk proje güncelleme komutundan hemen önce ayrı bir bağlantıda projenin müdürünü değiştirip commit eder: okuma ile
    /// koşullu yazım arasına giren eşzamanlı isteği belirlenimci kurar. Servisin transaction'ı henüz anlık görüntü almadığı
    /// için (ilk sorgusu bu komuttur) commit edilen değişikliği görür ve koşul tutmaz.
    /// </summary>
    private sealed class ArayaGirenMudurDegisikligi(string baglanti, int projeId, int kullaniciId) : DbCommandInterceptor
    {
        public bool Calisti { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!Calisti && command.CommandText.StartsWith("UPDATE \"Projeler\"", StringComparison.Ordinal))
            {
                Calisti = true;
                await using var ayri = new NpgsqlConnection(baglanti);
                await ayri.OpenAsync(cancellationToken);
                await using var degistir = new NpgsqlCommand(
                    "UPDATE \"Projeler\" SET \"ProjeMuduruKullaniciId\" = @k WHERE \"Id\" = @p", ayri);
                degistir.Parameters.AddWithValue("k", kullaniciId);
                degistir.Parameters.AddWithValue("p", projeId);
                await degistir.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }

    /// <summary>Aynı veritabanında kilit bekleyen bir bağlantı görülene kadar (en çok 10 sn) bekler.</summary>
    private static async Task KilitBeklemesiGorulenceyeKadarAsync(string baglanti)
    {
        await using var izleyici = new NpgsqlConnection(baglanti);
        await izleyici.OpenAsync();
        await using var komut = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'", izleyici);
        var bitis = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < bitis)
        {
            if ((long)(await komut.ExecuteScalarAsync())! > 0)
                return;
            await Task.Delay(50);
        }

        Assert.Fail("İkinci atama benzersiz anahtarda beklemedi.");
    }

    /// <summary>Oturum: varsayılan kimlik 7 (iz alanı), görünürlük testinde gerçek kullanıcı ya da oturumsuz.</summary>
    private sealed class OrtakUser(int? kullaniciId = 7, bool girisYapti = true) : ICurrentUserService
    {
        public int? UserId => kullaniciId;
        public bool IsAuthenticated => girisYapti;
    }

    private static async Task<List<(int RolId, int YetkiTipiId)>> IzinlerAsync(AppDbContext db, string kod) =>
        (await db.RolYetkileri.AsNoTracking()
            .Where(ry => ry.MenuTanimi.Kod == kod)
            .OrderBy(ry => ry.RolId)
            .Select(ry => new { ry.RolId, ry.YetkiTipiId })
            .ToListAsync())
        .Select(x => (x.RolId, x.YetkiTipiId))
        .ToList();
}
