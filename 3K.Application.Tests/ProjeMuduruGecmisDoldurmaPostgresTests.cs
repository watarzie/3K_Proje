using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;

namespace _3K.Application.Tests;

/// <summary>
/// Geçmiş projelere proje müdürü doldurma gerçek PostgreSQL'de (Madde 2 Faz 4, Y-20; izole sunucu, <c>THREEK_TEST_POSTGRES</c>
/// yoksa atlanır). Uploads kökü geçici klasördür; çalışma kitapları ClosedXML ile üretilir, adlar sentetiktir. Sınanan:
/// önizleme veri değiştirmez ve her durumu (ana çeki, en yeni revizyon, ham ad, hatırlanan yazılış, eşleşmeyen ad (7),
/// birden çok kullanıcı (8), saha tek kaynak/çok kaynak/müdürsüz kaynak, kök dışı yol, bozuk ve müdürsüz dosya, yedek kapsam
/// dışı) eşleşme türüyle doğru sınıflar; eşleşmeyen ad sonraki kaynağa geçmez; uygulama yalnız boşları doldurur, sevk
/// kilitli projeye de bağ kurar, hareket yazar, ham adı ve yazılışları değiştirmez; ikinci çalıştırma 0 günceller; özet
/// farkı 409 ve hiçbir şey yazılmaz; arada elle atanan projeye ve arada silinen kullanıcıya bağ kurulmaz; çağrı başına
/// 200 sınırı.
/// </summary>
public sealed class ProjeMuduruGecmisDoldurmaPostgresTests : IDisposable
{
    private readonly string kok = Path.Combine(Path.GetTempPath(), $"3k-gecmis-doldurma-pg-{Guid.NewGuid():N}");
    private string Uploads => Path.Combine(kok, "Uploads");

    /// <summary>Test başına önbellek ve kilit (üretimde önbellek ortak, kilit tekil); önizleme ile uygulama aynısını paylaşır.</summary>
    private readonly MemoryCache onbellek = new(new MemoryCacheOptions());
    private readonly ProjeMuduruGecmisDoldurmaKilidi kilit = new();

    public void Dispose()
    {
        onbellek.Dispose();
        if (Directory.Exists(kok))
            Directory.Delete(kok, recursive: true);
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Onizleme_DurumlariSiniflar_VeriDegistirmez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            var once = await AnlikGoruntuAsync(options);

            ProjeMuduruDoldurmaOnizlemesi onizleme;
            await using (var db = Baglam(options))
            {
                var tarayan = Servis(db);
                onizleme = await tarayan.OnizleAsync(v.AktorId, null, 100, null, CancellationToken.None);
                // Müdürsüz Normal projelerin dosya kaynakları: GD-1, 2, 4, 5, 7, 8, 9, 10, 11 birer, GD-6 ana çeki + revizyon.
                Assert.Equal(11, tarayan.OkunanDosyaSayisi);
            }

            Assert.Equal(once, await AnlikGoruntuAsync(options));

            var o = onizleme.Ozet;
            Assert.Equal((15, 7, 1, 1, 1, 1, 2, 1, 1),
                (o.ToplamProje, o.Atanacak, o.ZatenAtanmis, o.DosyaYok, o.SatirYok, o.Okunamadi, o.SahaKaynagiYok,
                    o.KullaniciBulunamadi, o.BirdenCokKullanici));
            var satirlar = onizleme.Satirlar.Items.ToDictionary(s => s.ProjeNo);
            Assert.DoesNotContain("GD-Y1", satirlar.Keys);
            Assert.Equal(satirlar.Values.Select(s => s.ProjeId).Order(), satirlar.Values.Select(s => s.ProjeId));

            void Bekle(string no, ProjeMuduruDoldurmaDurumu durum, ProjeMuduruDoldurmaKaynagi? kaynak, string? ad,
                int? kullaniciId, ProjeMuduruEslesmeTuru? eslesme)
            {
                var s = satirlar[no];
                Assert.Equal((no, durum, kaynak, ad, kullaniciId, eslesme),
                    (no, s.Durum, s.Kaynak, s.OkunanAd, s.KullaniciId, s.Eslesme));
            }

            const ProjeMuduruDoldurmaDurumu Atanacak = ProjeMuduruDoldurmaDurumu.Atanacak;
            const ProjeMuduruEslesmeTuru AdSoyad = ProjeMuduruEslesmeTuru.AdSoyad;
            Bekle("GD-1", Atanacak, ProjeMuduruDoldurmaKaynagi.AnaCeki, "Deneme Müdür", v.Deneme, AdSoyad);
            Bekle("GD-2", Atanacak, ProjeMuduruDoldurmaKaynagi.AnaCeki, "DENEME MUDUR", v.Deneme, AdSoyad);
            Bekle("GD-3", ProjeMuduruDoldurmaDurumu.ZatenAtanmis, null, null, v.Kayitli, null);
            Bekle("GD-4", ProjeMuduruDoldurmaDurumu.DosyaYok, ProjeMuduruDoldurmaKaynagi.AnaCeki, null, null, null);
            Bekle("GD-5", ProjeMuduruDoldurmaDurumu.Okunamadi, ProjeMuduruDoldurmaKaynagi.AnaCeki, null, null, null);
            Bekle("GD-6", Atanacak, ProjeMuduruDoldurmaKaynagi.Revizyon, "Revizyon Müdür", v.Revizyon, AdSoyad);
            Bekle("GD-7", Atanacak, ProjeMuduruDoldurmaKaynagi.HamMetin, "kayıtlı müdür", v.Kayitli, AdSoyad);
            Bekle("GD-8", ProjeMuduruDoldurmaDurumu.SatirYok, ProjeMuduruDoldurmaKaynagi.AnaCeki, null, null, null);
            // Ana çekideki ad kimseye eşleşmiyor: ham ad izindeki eşleşen ada geçilmez (yanlış kişiye atamaktansa elle atama).
            Bekle("GD-9", ProjeMuduruDoldurmaDurumu.KullaniciBulunamadi, ProjeMuduruDoldurmaKaynagi.AnaCeki, "Eşleşmeyen Ad", null, null);
            Bekle("GD-10", ProjeMuduruDoldurmaDurumu.BirdenCokKullanici, ProjeMuduruDoldurmaKaynagi.AnaCeki, "Ortak Ad", null, null);
            Bekle("GD-11", Atanacak, ProjeMuduruDoldurmaKaynagi.AnaCeki, "Kısa Yazılış", v.Kayitli, ProjeMuduruEslesmeTuru.HatirlananYazilis);
            Bekle("GD-S1", Atanacak, ProjeMuduruDoldurmaKaynagi.KaynakProje, "Deneme Müdür", v.Deneme, ProjeMuduruEslesmeTuru.KaynakProje);
            Bekle("GD-S2", Atanacak, ProjeMuduruDoldurmaKaynagi.KaynakProje, "Kayıtlı Müdür", v.Kayitli, ProjeMuduruEslesmeTuru.KaynakProje);
            Bekle("GD-S3", ProjeMuduruDoldurmaDurumu.SahaKaynagiYok, null, null, null, null);
            Bekle("GD-S4", ProjeMuduruDoldurmaDurumu.SahaKaynagiYok, null, null, null, null);
            Assert.Equal(("Kayıtlı Müdür", "Deneme Müdür", (string?)null),
                (satirlar["GD-3"].KullaniciAdSoyad, satirlar["GD-1"].KullaniciAdSoyad, satirlar["GD-9"].KullaniciAdSoyad));
            Assert.Equal((int)ProjeTipi.Saha, satirlar["GD-S1"].ProjeTipiId);

            var id = v.Projeler;
            Assert.Equal(ProjeMuduruGecmisDoldurmaKurali.PlanOzeti(
                [
                    (id["GD-1"], v.Deneme), (id["GD-2"], v.Deneme), (id["GD-6"], v.Revizyon), (id["GD-7"], v.Kayitli),
                    (id["GD-11"], v.Kayitli), (id["GD-S1"], v.Deneme), (id["GD-S2"], v.Kayitli)
                ]),
                onizleme.PlanOzeti);

            // Sayfa ve durum süzgeci kullanıcının önbellekteki taramasından döner: dosya açılmaz, özet ve plan özeti aynı.
            await using var db2 = Baglam(options);
            var sayfalayan = Servis(db2);
            var sayfa = sayfalayan.OnbellektenOnizle(v.AktorId, 2, 5, null)!;
            Assert.Equal((15, 2, 5), (sayfa.Satirlar.TotalCount, sayfa.Satirlar.PageNumber, sayfa.Satirlar.Items.Count));
            Assert.Equal(onizleme.Satirlar.Items.Skip(5).Take(5).Select(s => s.ProjeId), sayfa.Satirlar.Items.Select(s => s.ProjeId));
            var atanacak = sayfalayan.OnbellektenOnizle(v.AktorId, null, null, ProjeMuduruDoldurmaDurumu.Atanacak)!;
            Assert.Equal(7, atanacak.Satirlar.TotalCount);
            Assert.All(atanacak.Satirlar.Items, s => Assert.Equal(ProjeMuduruDoldurmaDurumu.Atanacak, s.Durum));
            Assert.Equal((onizleme.PlanOzeti, 15), (atanacak.PlanOzeti, atanacak.Ozet.ToplamProje));
            var eslesmeyen = sayfalayan.OnbellektenOnizle(v.AktorId, null, null, ProjeMuduruDoldurmaDurumu.KullaniciBulunamadi)!;
            Assert.Equal("GD-9", Assert.Single(eslesmeyen.Satirlar.Items).ProjeNo);
            Assert.Equal(0, sayfalayan.OkunanDosyaSayisi);
            // Önbellek kullanıcı başınadır.
            Assert.Null(sayfalayan.OnbellektenOnizle(v.AktorId + 1, null, null, null));
            Assert.Equal(once, await AnlikGoruntuAsync(options));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Uygula_YalnizBoslariDoldurur_HareketYazar_IkinciCalistirmaSifir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            string planOzeti;
            await using (var db = Baglam(options))
                planOzeti = (await Servis(db).OnizleAsync(v.AktorId, null, null, null, CancellationToken.None)).PlanOzeti;

            ProjeMuduruDoldurmaSonucu sonuc;
            await using (var db = Baglam(options))
                sonuc = await Servis(db).UygulaAsync(planOzeti, 200, v.AktorId, CancellationToken.None);
            Assert.Equal((7, 0), (sonuc.GuncellenenProje, sonuc.KalanAtanacak));

            await using var kontrol = new AppDbContext(options);
            var projeler = await kontrol.Projeler.AsNoTracking().ToDictionaryAsync(p => p.ProjeNo);
            Assert.Equal(
                new Dictionary<string, int?>
                {
                    ["GD-1"] = v.Deneme, ["GD-2"] = v.Deneme, ["GD-3"] = v.Kayitli, ["GD-4"] = null, ["GD-5"] = null,
                    ["GD-6"] = v.Revizyon, ["GD-7"] = v.Kayitli, ["GD-8"] = null, ["GD-9"] = null, ["GD-10"] = null,
                    ["GD-11"] = v.Kayitli, ["GD-S1"] = v.Deneme, ["GD-S2"] = v.Kayitli, ["GD-S3"] = null, ["GD-S4"] = null,
                    ["GD-Y1"] = null
                },
                projeler.ToDictionary(p => p.Key, p => p.Value.ProjeMuduruKullaniciId));
            // Ham ad izi boş Normal projeye okunan ad yazılır: bağ alan (GD-1, 2, 6, 11), eşleşmeyen ad (GD-9 izi doluydu,
            // korunur) ve birden çok kullanıcı (GD-10). Dolu iz (GD-7, GD-Y1), zaten atanmış (GD-3), ad okunamayan (GD-4, 5,
            // 8) ve saha projeleri (okunan ad kaynağındır) değişmez. Sevk kilitli proje (GD-7) bağ aldı, sevk durumunda kaldı.
            Assert.Equal(
                new Dictionary<string, string?>
                {
                    ["GD-1"] = "Deneme Müdür", ["GD-2"] = "DENEME MUDUR", ["GD-3"] = null, ["GD-4"] = null, ["GD-5"] = null,
                    ["GD-6"] = "Revizyon Müdür", ["GD-7"] = "kayıtlı müdür", ["GD-8"] = null, ["GD-9"] = "Deneme Müdür",
                    ["GD-10"] = "Ortak Ad", ["GD-11"] = "Kısa Yazılış", ["GD-S1"] = null, ["GD-S2"] = null, ["GD-S3"] = null,
                    ["GD-S4"] = null, ["GD-Y1"] = "Yedek Müdür"
                },
                projeler.ToDictionary(p => p.Key, p => p.Value.ProjeMuduru));
            Assert.Equal(v.AktorId.ToString(System.Globalization.CultureInfo.InvariantCulture), projeler["GD-10"].UpdatedBy);
            Assert.Equal((int)ProjeDurum.SevkEdildi, projeler["GD-7"].DurumId);
            Assert.Equal(v.AktorId.ToString(System.Globalization.CultureInfo.InvariantCulture), projeler["GD-1"].UpdatedBy);
            Assert.Null(projeler["GD-3"].UpdatedBy);
            // Geçmiş doldurma yazılış hatırlamaz (yazılış yalnız elle atamada kaydedilir).
            Assert.Equal(["KISA YAZILIS"], await kontrol.ProjeMuduruYazilislari.AsNoTracking().Select(y => y.AdAnahtari).ToListAsync());

            var hareketler = await kontrol.HareketGecmisleri.AsNoTracking()
                .Where(h => h.Islem == ProjeMuduruHareketi.AtandiIslemi)
                .Select(h => new { h.ProjeId, h.KullaniciId, h.EskiDeger, h.YeniDeger, h.Aciklama, h.IslemTipiId })
                .ToListAsync();
            Assert.Equal(7, hareketler.Count);
            Assert.All(hareketler, h => Assert.Equal((v.AktorId, "Yok", (int?)null), (h.KullaniciId, h.EskiDeger!, h.IslemTipiId)));
            var aciklamalar = hareketler.ToDictionary(h => h.ProjeId, h => (h.YeniDeger, h.Aciklama));
            Assert.Equal(("Deneme Müdür", $"Proje müdürü atandı: kullanıcı #{v.Deneme}; geçmiş doldurma (ana çeki)."),
                aciklamalar[v.Projeler["GD-1"]]);
            Assert.Equal(("Kayıtlı Müdür", $"Proje müdürü atandı: kullanıcı #{v.Kayitli}; geçmiş doldurma (kayıtlı ham ad)."),
                aciklamalar[v.Projeler["GD-7"]]);
            Assert.Equal(("Kayıtlı Müdür", $"Proje müdürü atandı: kullanıcı #{v.Kayitli}; geçmiş doldurma (saha kaynak projesi)."),
                aciklamalar[v.Projeler["GD-S2"]]);
            Assert.Equal(("Revizyon Müdür", $"Proje müdürü atandı: kullanıcı #{v.Revizyon}; geçmiş doldurma (revizyon)."),
                aciklamalar[v.Projeler["GD-6"]]);

            // İkinci çalıştırma: atanacak yok, hiçbir şey yazılmaz.
            var sonra = await AnlikGoruntuAsync(options);
            await using (var db = Baglam(options))
            {
                var servis = Servis(db);
                var ikinci = await servis.OnizleAsync(v.AktorId, null, null, null, CancellationToken.None);
                Assert.Equal((0, 8), (ikinci.Ozet.Atanacak, ikinci.Ozet.ZatenAtanmis));
                var tekrar = await servis.UygulaAsync(ikinci.PlanOzeti, 200, v.AktorId, CancellationToken.None);
                Assert.Equal((0, 0), (tekrar.GuncellenenProje, tekrar.KalanAtanacak));
            }

            Assert.Equal(sonra, await AnlikGoruntuAsync(options));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Uygula_HamAdBosEslesmeyenProjeyeOkunanAdYazilir_AradaYazilanIzKorunur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            // GD-9'un ham ad izi boşaltılır: ana çekideki ad ("Eşleşmeyen Ad") kimseye inmez (durum 7), uygulama izi yazar ki
            // sonraki elle atama bu yazılışı hatırlayabilsin.
            await using (var db = new AppDbContext(options))
                await db.Database.ExecuteSqlAsync($"UPDATE \"Projeler\" SET \"ProjeMuduru\" = NULL WHERE \"Id\" = {v.Projeler["GD-9"]}");

            ProjeMuduruDoldurmaOnizlemesi onizleme;
            await using (var db = Baglam(options))
                onizleme = await Servis(db).OnizleAsync(v.AktorId, null, null, null, CancellationToken.None);
            Assert.Equal((7, 1, 1), (onizleme.Ozet.Atanacak, onizleme.Ozet.KullaniciBulunamadi, onizleme.Ozet.BirdenCokKullanici));

            // Plan yeniden değerlendirilirken GD-10'a başka yoldan ham ad yazılır: koşullu UPDATE dolu izi ezmez.
            var araYazma = new AraIslemYapan(options,
                $"UPDATE \"Projeler\" SET \"ProjeMuduru\" = 'Arada Yazılan' WHERE \"Id\" = {v.Projeler["GD-10"]}");
            ProjeMuduruDoldurmaSonucu sonuc;
            await using (var db = Baglam(options))
                sonuc = await AraIslemliServis(db, araYazma).UygulaAsync(onizleme.PlanOzeti, 200, v.AktorId, CancellationToken.None);

            Assert.True(araYazma.Yapildi);
            // Sonuç sözleşmesi değişmez: ham ad yazımı güncellenen ya da kalan sayısına girmez.
            Assert.Equal((7, 0), (sonuc.GuncellenenProje, sonuc.KalanAtanacak));
            await using (var kontrol = new AppDbContext(options))
            {
                var projeler = await kontrol.Projeler.AsNoTracking().ToDictionaryAsync(p => p.ProjeNo);
                Assert.Equal(("Eşleşmeyen Ad", (int?)null), (projeler["GD-9"].ProjeMuduru, projeler["GD-9"].ProjeMuduruKullaniciId));
                Assert.Equal(("Arada Yazılan", (int?)null), (projeler["GD-10"].ProjeMuduru, projeler["GD-10"].ProjeMuduruKullaniciId));
                // Ham ad yazımı müdür ataması değildir: hareket yazılmaz.
                Assert.False(await kontrol.HareketGecmisleri.AnyAsync(h => h.ProjeId == v.Projeler["GD-9"] || h.ProjeId == v.Projeler["GD-10"]));
            }

            // Plan değişmez (dosya kaynağı önce okunur): durum 7 ve 8 aynı kalır; ikinci uygulama hiçbir şey yazmaz.
            var once = await AnlikGoruntuAsync(options);
            await using (var db = Baglam(options))
            {
                var servis = Servis(db);
                var ikinci = await servis.OnizleAsync(v.AktorId, null, null, null, CancellationToken.None);
                Assert.Equal((0, 1, 1), (ikinci.Ozet.Atanacak, ikinci.Ozet.KullaniciBulunamadi, ikinci.Ozet.BirdenCokKullanici));
                await servis.UygulaAsync(ikinci.PlanOzeti, 200, v.AktorId, CancellationToken.None);
            }
            Assert.Equal(once, await AnlikGoruntuAsync(options));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OzetFarkli_409_HicbirSeyYazilmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            string planOzeti;
            await using (var db = Baglam(options))
                planOzeti = (await Servis(db).OnizleAsync(v.AktorId, null, null, null, CancellationToken.None)).PlanOzeti;

            // Önizlemeden sonra bir projenin okunan adı değişir (ham ad izi; yeni ad kimseye eşleşmez).
            await using (var db = new AppDbContext(options))
                await db.Database.ExecuteSqlAsync(
                    $"UPDATE \"Projeler\" SET \"ProjeMuduru\" = 'Başka Müdür' WHERE \"Id\" = {v.Projeler["GD-7"]}");
            var once = await AnlikGoruntuAsync(options);

            foreach (var ozet in new[] { planOzeti, new string('0', 64) })
            {
                await using var db = Baglam(options);
                var servis = Servis(db);
                var hata = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    servis.UygulaAsync(ozet, 200, v.AktorId, CancellationToken.None));
                Assert.Equal((409, ProjeMuduruGecmisDoldurmaKurali.OnizlemeGuncelDegilMesaji), (hata.StatusCode, hata.Message));
                // 409 kullanıcının önbellekteki planını silmez: sayfa/süzgeç değişimi yine dosya açmadan önbellekten döner.
                Assert.Equal(planOzeti, servis.OnbellektenOnizle(v.AktorId, 2, 5, null)?.PlanOzeti);
            }

            Assert.Equal(once, await AnlikGoruntuAsync(options));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_ArdaElleAtananProje_Dokunulmaz_HareketYazilmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            string planOzeti;
            await using (var db = Baglam(options))
                planOzeti = (await Servis(db).OnizleAsync(v.AktorId, null, null, null, CancellationToken.None)).PlanOzeti;

            // Plan yeniden değerlendirilirken (proje adayları okunduktan sonra, bağlardan önce) GD-2 başka yoldan atanır.
            var araAtama = new AraIslemYapan(options,
                $"UPDATE \"Projeler\" SET \"ProjeMuduruKullaniciId\" = {v.Kayitli} WHERE \"Id\" = {v.Projeler["GD-2"]}");
            ProjeMuduruDoldurmaSonucu sonuc;
            await using (var db = Baglam(options))
                sonuc = await AraIslemliServis(db, araAtama).UygulaAsync(planOzeti, 200, v.AktorId, CancellationToken.None);

            Assert.True(araAtama.Yapildi);
            Assert.Equal((6, 0), (sonuc.GuncellenenProje, sonuc.KalanAtanacak));
            await using var kontrol = new AppDbContext(options);
            Assert.Equal(v.Kayitli, (await kontrol.Projeler.AsNoTracking().SingleAsync(p => p.Id == v.Projeler["GD-2"])).ProjeMuduruKullaniciId);
            Assert.False(await kontrol.HareketGecmisleri.AnyAsync(h => h.ProjeId == v.Projeler["GD-2"]));
            Assert.Equal(6, await kontrol.HareketGecmisleri.CountAsync(h => h.Islem == ProjeMuduruHareketi.AtandiIslemi));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_ArdaSilinenKullanici_BagKurulmaz_HareketYazilmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            string planOzeti;
            await using (var db = Baglam(options))
                planOzeti = (await Servis(db).OnizleAsync(v.AktorId, null, null, null, CancellationToken.None)).PlanOzeti;

            // Plan eşleşme kuralıyla kurulduktan sonra, bağlardan önce GD-6'nın kullanıcısı silinir: koşullu UPDATE
            // "kullanıcı hâlâ var" denetimiyle bağ kurmaz (FK hatası ya da silinmiş kullanıcıya bağ yok).
            var araSilme = new AraIslemYapan(options, $"DELETE FROM \"Kullanicilar\" WHERE \"Id\" = {v.Revizyon}");
            ProjeMuduruDoldurmaSonucu sonuc;
            await using (var db = Baglam(options))
                sonuc = await AraIslemliServis(db, araSilme).UygulaAsync(planOzeti, 200, v.AktorId, CancellationToken.None);

            Assert.True(araSilme.Yapildi);
            Assert.Equal((6, 0), (sonuc.GuncellenenProje, sonuc.KalanAtanacak));
            await using var kontrol = new AppDbContext(options);
            Assert.Null((await kontrol.Projeler.AsNoTracking().SingleAsync(p => p.Id == v.Projeler["GD-6"])).ProjeMuduruKullaniciId);
            Assert.False(await kontrol.HareketGecmisleri.AnyAsync(h => h.ProjeId == v.Projeler["GD-6"]));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_CagriBasina200Sinir_KalanSonrakiCalistirmada()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            int aktor;
            await using (var db = new AppDbContext(options))
            {
                var kullanici = new Kullanici { AdSoyad = "Sentetik Yönetici", Email = "y@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
                db.Kullanicilar.AddRange(kullanici,
                    new Kullanici { AdSoyad = "Deneme Çift", Email = "c@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId },
                    new Kullanici { AdSoyad = "Deneme Tek", Email = "t@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId });
                // Dosyasız projeler ham ad izinden dolar (dosya açmadan; sınır sınaması için yeterli).
                for (var i = 1; i <= 205; i++)
                    db.Projeler.Add(new Proje { ProjeNo = $"GS-{i:D3}", Musteri = "M", ProjeMuduru = i % 2 == 0 ? "Deneme Çift" : "Deneme Tek" });
                await db.SaveChangesAsync();
                aktor = kullanici.Id;
            }

            await using (var db = Baglam(options))
            {
                var servis = Servis(db);
                var asiri = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    servis.UygulaAsync(new string('0', 64), ProjeMuduruGecmisDoldurmaKurali.EnFazlaProje + 1, aktor, CancellationToken.None));
                Assert.Equal((400, ProjeMuduruGecmisDoldurmaKurali.EnFazlaProjeMesaji), (asiri.StatusCode, asiri.Message));

                var onizleme = await servis.OnizleAsync(aktor, null, null, null, CancellationToken.None);
                Assert.Equal(205, onizleme.Ozet.Atanacak);
                var ilk = await servis.UygulaAsync(onizleme.PlanOzeti, ProjeMuduruGecmisDoldurmaKurali.EnFazlaProje, aktor, CancellationToken.None);
                Assert.Equal((200, 5), (ilk.GuncellenenProje, ilk.KalanAtanacak));
            }

            await using (var kontrol = new AppDbContext(options))
            {
                // Proje kimliği sırasıyla ilk 200 güncellendi.
                var bos = await kontrol.Projeler.AsNoTracking().Where(p => p.ProjeMuduruKullaniciId == null).OrderBy(p => p.Id)
                    .Select(p => p.ProjeNo).ToListAsync();
                Assert.Equal(["GS-201", "GS-202", "GS-203", "GS-204", "GS-205"], bos);
            }

            await using (var db = Baglam(options))
            {
                var servis = Servis(db);
                var ikinci = await servis.OnizleAsync(aktor, null, null, null, CancellationToken.None);
                Assert.Equal((5, 200), (ikinci.Ozet.Atanacak, ikinci.Ozet.ZatenAtanmis));
                var son = await servis.UygulaAsync(ikinci.PlanOzeti, 200, aktor, CancellationToken.None);
                Assert.Equal((5, 0), (son.GuncellenenProje, son.KalanAtanacak));
            }

            await using var sonKontrol = new AppDbContext(options);
            Assert.Equal(0, await sonKontrol.Projeler.CountAsync(p => p.ProjeMuduruKullaniciId == null));
            Assert.Equal(205, await sonKontrol.HareketGecmisleri.CountAsync(h => h.Islem == ProjeMuduruHareketi.AtandiIslemi));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OnbellekliUygulama_YalnizIlkNProjeninDosyasiOkunur_SonraOnbellekDuser()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            string planOzeti;
            await using (var db = Baglam(options))
                planOzeti = (await Servis(db).OnizleAsync(v.AktorId, null, null, null, CancellationToken.None)).PlanOzeti;

            // Atanacaklar kimlik sırasıyla GD-1, GD-2, GD-6, GD-7, GD-11, GD-S1, GD-S2; ilk ikisi işlenir, yalnız onların
            // ana çekisi yeniden okunur (tam tarama 11 dosya açardı).
            await using (var db = Baglam(options))
            {
                var uygulayan = Servis(db);
                var sonuc = await uygulayan.UygulaAsync(planOzeti, 2, v.AktorId, CancellationToken.None);
                Assert.Equal((2, 5), (sonuc.GuncellenenProje, sonuc.KalanAtanacak));
                Assert.Equal(2, uygulayan.OkunanDosyaSayisi);
                Assert.Null(uygulayan.OnbellektenOnizle(v.AktorId, null, null, null));
            }

            await using (var kontrol = new AppDbContext(options))
            {
                var bagli = await kontrol.Projeler.AsNoTracking().Where(p => p.ProjeMuduruKullaniciId != null).Select(p => p.ProjeNo)
                    .OrderBy(no => no).ToListAsync();
                Assert.Equal(["GD-1", "GD-2", "GD-3"], bagli);
            }

            // Önbellek düştü: aynı özetle ikinci çağrı tam tarama yapar ve küme değiştiği için 409 alır.
            var once = await AnlikGoruntuAsync(options);
            await using (var db = Baglam(options))
            {
                var tarayan = Servis(db);
                var hata = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    tarayan.UygulaAsync(planOzeti, 200, v.AktorId, CancellationToken.None));
                Assert.Equal(409, hata.StatusCode);
                Assert.Equal(9, tarayan.OkunanDosyaSayisi);
            }

            Assert.Equal(once, await AnlikGoruntuAsync(options));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OnbellekliUygulama_IslenecekDosyaDegisince409_HicbirSeyYazilmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            string planOzeti;
            await using (var db = Baglam(options))
                planOzeti = (await Servis(db).OnizleAsync(v.AktorId, null, null, null, CancellationToken.None)).PlanOzeti;

            // Önizlemeden sonra GD-2'nin çeki dosyası kimseye eşleşmeyen başka adla değişir.
            await using (var kontrol = new AppDbContext(options))
            {
                var yol = await kontrol.Cekiler.AsNoTracking().Where(c => c.ProjeId == v.Projeler["GD-2"]).Select(c => c.OrijinalDosyaYolu).SingleAsync();
                CekiKitabiYaz(yol, "Başka Müdür");
            }

            var once = await AnlikGoruntuAsync(options);
            await using (var db = Baglam(options))
            {
                var servis = Servis(db);
                var hata = await Assert.ThrowsAsync<IsKuraliException>(() =>
                    servis.UygulaAsync(planOzeti, 200, v.AktorId, CancellationToken.None));
                Assert.Equal((409, ProjeMuduruGecmisDoldurmaKurali.OnizlemeGuncelDegilMesaji), (hata.StatusCode, hata.Message));
                // Önbellekli yolun 409'u da planı silmez; bayat plan bir şey yazdıramaz (işlenecekler her uygulamada yeniden
                // denetlenir), kullanıcı "yenile" ile yeniden tarar.
                Assert.Equal(planOzeti, servis.OnbellektenOnizle(v.AktorId, null, null, null)?.PlanOzeti);
            }

            Assert.Equal(once, await AnlikGoruntuAsync(options));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SahaninKaynagiBuCagridaBagAlamazsa_SahaAtlanir_KalandaSayilir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            string planOzeti;
            await using (var db = Baglam(options))
                planOzeti = (await Servis(db).OnizleAsync(v.AktorId, null, null, null, CancellationToken.None)).PlanOzeti;

            // Plan yeniden değerlendirilirken GD-S1'in kaynağı GD-1 başka yoldan "Kayıtlı Müdür"e atanır: GD-1'in bağı 0
            // satır etkiler, GD-S1 plandaki kullanıcıyı (GD-1'in çekisindeki ad) almaz, bu çağrıda atlanır.
            var araAtama = new AraIslemYapan(options,
                $"UPDATE \"Projeler\" SET \"ProjeMuduruKullaniciId\" = {v.Kayitli} WHERE \"Id\" = {v.Projeler["GD-1"]}");
            ProjeMuduruDoldurmaSonucu sonuc;
            await using (var db = Baglam(options))
                sonuc = await AraIslemliServis(db, araAtama).UygulaAsync(planOzeti, 200, v.AktorId, CancellationToken.None);

            Assert.True(araAtama.Yapildi);
            Assert.Equal((5, 1), (sonuc.GuncellenenProje, sonuc.KalanAtanacak));
            await using (var kontrol = new AppDbContext(options))
            {
                var projeler = await kontrol.Projeler.AsNoTracking().ToDictionaryAsync(p => p.ProjeNo, p => p.ProjeMuduruKullaniciId);
                Assert.Equal(v.Kayitli, projeler["GD-1"]);
                Assert.Null(projeler["GD-S1"]);
                Assert.False(await kontrol.HareketGecmisleri.AnyAsync(h => h.ProjeId == v.Projeler["GD-S1"] || h.ProjeId == v.Projeler["GD-1"]));
            }

            // Sonraki önizleme sahayı kaynağın güncel müdüründen değerlendirir.
            await using (var db = Baglam(options))
            {
                var ikinci = await Servis(db).OnizleAsync(v.AktorId, null, null, ProjeMuduruDoldurmaDurumu.Atanacak, CancellationToken.None);
                var saha = Assert.Single(ikinci.Satirlar.Items);
                Assert.Equal(("GD-S1", v.Kayitli, "Kayıtlı Müdür"), (saha.ProjeNo, saha.KullaniciId!.Value, saha.KullaniciAdSoyad!));
            }
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SahaKaynagi_YalnizNormalKokSayilir_IkiNormalKaynakCokKaynaktir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            int aktor;
            int bir;
            await using (var db = new AppDbContext(options))
            {
                var kullanici = new Kullanici { AdSoyad = "Sentetik Yönetici", Email = "y@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
                var birKullanici = new Kullanici { AdSoyad = "Deneme Bir", Email = "b@example.invalid", SifreHash = "x", RolId = SistemRolleri.AdminId };
                db.Kullanicilar.AddRange(kullanici, birKullanici);
                Proje P(string no, ProjeTipi tip, string? hamAd = null) =>
                    db.Projeler.Add(new Proje { ProjeNo = no, Musteri = "M", ProjeTipiId = (int)tip, ProjeMuduru = hamAd }).Entity;
                var n1 = P("NK-1", ProjeTipi.Normal, "Deneme Bir");
                var n2 = P("NK-2", ProjeTipi.Normal, "Deneme İki");
                var y1 = P("NK-Y", ProjeTipi.Yedek, "Yedek Ad");
                var s1 = P("NK-S1", ProjeTipi.Saha);
                var s2 = P("NK-S2", ProjeTipi.Saha);
                var sira = 0;
                CekiSatiri Satir(Proje proje, CekiSatiri? kokSatir = null)
                {
                    sira++;
                    var ceki = db.Cekiler.Local.FirstOrDefault(c => c.Proje == proje) ??
                               db.Cekiler.Add(new Ceki { Proje = proje, OrijinalDosyaYolu = string.Empty, CekiTipiId = (int)CekiTipi.Normal }).Entity;
                    return db.CekiSatirlari.Add(new CekiSatiri
                    {
                        Ceki = ceki, SiraNo = sira, BarkodNo = $"NK-{sira}", Aciklama = $"Ürün {sira}", IstenenAdet = 1,
                        GridDurumuId = (int)GridDurum.Gelmedi, GridSevkDurumuId = (int)GridSevkDurum.SevkEdilmedi,
                        UcKDurumuId = (int)UcKDurum.Bekliyor, UcKKarsilamaTipiId = (int)UcKDurum.Bekliyor, KaynakCekiSatiri = kokSatir
                    }).Entity;
                }

                var k1 = Satir(n1);
                var k2 = Satir(n2);
                var ky = Satir(y1);
                // NK-S1: bir Normal + bir yedek kök → tek Normal kaynak; NK-S2: iki ayrı Normal kök → çok kaynak.
                Satir(s1, k1);
                Satir(s1, ky);
                Satir(s2, k1);
                Satir(s2, k2);
                await db.SaveChangesAsync();
                aktor = kullanici.Id;
                bir = birKullanici.Id;
            }

            await using var baglam = Baglam(options);
            var onizleme = await Servis(baglam).OnizleAsync(aktor, null, null, null, CancellationToken.None);
            var satirlar = onizleme.Satirlar.Items.ToDictionary(s => s.ProjeNo);
            Assert.Equal((ProjeMuduruDoldurmaDurumu.Atanacak, ProjeMuduruDoldurmaKaynagi.KaynakProje, "Deneme Bir", (int?)bir),
                (satirlar["NK-S1"].Durum, satirlar["NK-S1"].Kaynak, satirlar["NK-S1"].OkunanAd, satirlar["NK-S1"].KullaniciId));
            Assert.Equal(ProjeMuduruDoldurmaDurumu.SahaKaynagiYok, satirlar["NK-S2"].Durum);
            Assert.Equal(ProjeMuduruDoldurmaDurumu.KullaniciBulunamadi, satirlar["NK-2"].Durum);
            Assert.DoesNotContain("NK-Y", satirlar.Keys);
        });
    }

    // ===== Kurulum =====

    private sealed record Veri(int AktorId, int Deneme, int Kayitli, int Revizyon, IReadOnlyDictionary<string, int> Projeler);

    /// <summary>
    /// Kullanıcılar: aktör, "Deneme Müdür", "Kayıtlı Müdür", "Revizyon Müdür" ve aynı adı taşıyan iki "Ortak Ad"; "Kısa
    /// Yazılış" yazılışı "Kayıtlı Müdür"e hatırlatılmış. GD-1/GD-2 ana çekide aynı kişi (farklı yazım), GD-3 zaten atanmış,
    /// GD-4 yolu kök dışında, GD-5 bozuk dosya, GD-6 ana çeki müdürsüz + iki revizyon (en yenisi okunur), GD-7 dosyasız ham ad
    /// (sevk kilitli), GD-8 müdürsüz çeki, GD-9 ana çekide eşleşmeyen ad (ham ad izinde eşleşen ad var), GD-10 iki kullanıcıya
    /// inen ad, GD-11 hatırlanan yazılış; GD-S1 tek kaynak GD-1, GD-S2 tek kaynak GD-3, GD-S3 iki kaynak, GD-S4 tek kaynak
    /// GD-8; GD-Y1 yedek.
    /// </summary>
    private async Task<Veri> KurAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        Kullanici K(string adSoyad, string eposta) =>
            db.Kullanicilar.Add(new Kullanici { AdSoyad = adSoyad, Email = eposta, SifreHash = "x", RolId = SistemRolleri.AdminId }).Entity;
        var aktor = K("Sentetik Yönetici", "y@example.invalid");
        var deneme = K("Deneme Müdür", "d@example.invalid");
        var kayitli = K("Kayıtlı Müdür", "k@example.invalid");
        var revizyon = K("Revizyon Müdür", "r@example.invalid");
        K("Ortak Ad", "o1@example.invalid");
        K("ORTAK  AD", "o2@example.invalid");
        db.ProjeMuduruYazilislari.Add(new ProjeMuduruYazilisi { Ad = "Kısa Yazılış", AdAnahtari = "KISA YAZILIS", Kullanici = kayitli });
        Proje P(string no, ProjeTipi tip = ProjeTipi.Normal) =>
            db.Projeler.Add(new Proje { ProjeNo = no, Musteri = "M", ProjeTipiId = (int)tip }).Entity;
        var p = Enumerable.Range(1, 11).Select(i => $"GD-{i}").ToDictionary(no => no, no => P(no));
        foreach (var no in new[] { "GD-S1", "GD-S2", "GD-S3", "GD-S4" })
            p[no] = P(no, ProjeTipi.Saha);
        p["GD-Y1"] = P("GD-Y1", ProjeTipi.Yedek);
        p["GD-3"].ProjeMuduruKullanici = kayitli;
        p["GD-7"].ProjeMuduru = "kayıtlı müdür";
        p["GD-7"].DurumId = (int)ProjeDurum.SevkEdildi;
        p["GD-9"].ProjeMuduru = "Deneme Müdür";
        p["GD-Y1"].ProjeMuduru = "Yedek Müdür";
        await db.SaveChangesAsync();

        string Dosya(string no, string goreli, string? mudur)
        {
            var yol = Path.Combine(Uploads, p[no].Id.ToString(System.Globalization.CultureInfo.InvariantCulture), goreli);
            Directory.CreateDirectory(Path.GetDirectoryName(yol)!);
            CekiKitabiYaz(yol, mudur);
            return yol;
        }

        Ceki C(string no, string yol, CekiTipi tip = CekiTipi.Normal, DateTime? tarih = null) =>
            db.Cekiler.Add(new Ceki { Proje = p[no], OrijinalDosyaYolu = yol, CekiTipiId = (int)tip, YuklemeTarihi = tarih ?? TurkeyTimeSabit }).Entity;

        var c1 = C("GD-1", Dosya("GD-1", "20260101_000000_a_ceki.xlsx", "Deneme Müdür"));
        C("GD-2", Dosya("GD-2", "ceki.xlsx", "DENEME MUDUR"));
        var c3 = C("GD-3", Dosya("GD-3", "ceki.xlsx", "Başka Ad"));
        var disari = Path.Combine(kok, "disari", "ceki.xlsx");
        Directory.CreateDirectory(Path.GetDirectoryName(disari)!);
        CekiKitabiYaz(disari, "Deneme Müdür");
        C("GD-4", disari);
        var bozuk = Path.Combine(Uploads, p["GD-5"].Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "bozuk.xlsx");
        Directory.CreateDirectory(Path.GetDirectoryName(bozuk)!);
        await File.WriteAllBytesAsync(bozuk, [0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4, 5, 6]);
        C("GD-5", bozuk);
        C("GD-6", Dosya("GD-6", "ceki.xlsx", null));
        C("GD-6", Dosya("GD-6", Path.Combine("Revizyonlar", "eski.xlsx"), "Deneme Müdür"), CekiTipi.Revizyon, TurkeyTimeSabit.AddDays(1));
        C("GD-6", Dosya("GD-6", Path.Combine("Revizyonlar", "yeni.xlsx"), "Revizyon Müdür"), CekiTipi.Revizyon, TurkeyTimeSabit.AddDays(2));
        var c8 = C("GD-8", Dosya("GD-8", "ceki.xlsx", null));
        C("GD-9", Dosya("GD-9", "ceki.xlsx", "Eşleşmeyen Ad"));
        C("GD-10", Dosya("GD-10", "ceki.xlsx", "Ortak Ad"));
        C("GD-11", Dosya("GD-11", "ceki.xlsx", "Kısa Yazılış"));

        var sira = 0;
        CekiSatiri Satir(Ceki ceki, CekiSatiri? kok = null)
        {
            sira++;
            return db.CekiSatirlari.Add(new CekiSatiri
            {
                Ceki = ceki,
                SiraNo = sira,
                BarkodNo = $"B-{sira}",
                Aciklama = $"Ürün {sira}",
                IstenenAdet = 1,
                GridDurumuId = (int)GridDurum.Gelmedi,
                GridSevkDurumuId = (int)GridSevkDurum.SevkEdilmedi,
                UcKDurumuId = (int)UcKDurum.Bekliyor,
                UcKKarsilamaTipiId = (int)UcKDurum.Bekliyor,
                KaynakCekiSatiri = kok
            }).Entity;
        }

        var k1 = Satir(c1);
        var k3 = Satir(c3);
        var k8 = Satir(c8);
        Ceki SahaCeki(string no) => db.Cekiler.Add(new Ceki { Proje = p[no], OrijinalDosyaYolu = string.Empty, CekiTipiId = (int)CekiTipi.Normal }).Entity;
        var s1 = SahaCeki("GD-S1");
        Satir(s1, k1);
        Satir(s1, k1);
        Satir(SahaCeki("GD-S2"), k3);
        var s3 = SahaCeki("GD-S3");
        Satir(s3, k1);
        Satir(s3, k3);
        Satir(SahaCeki("GD-S4"), k8);
        await db.SaveChangesAsync();

        return new Veri(aktor.Id, deneme.Id, kayitli.Id, revizyon.Id, p.ToDictionary(x => x.Key, x => x.Value.Id));
    }

    private static readonly DateTime TurkeyTimeSabit = new(2026, 1, 1, 9, 0, 0);

    /// <summary>"ÇEKİ LİSTESİ (1)" sayfasına gerçek düzenle (B9 etiket, F9 ':', G9 ad) müdür yazar; ad boşsa etiket yalnız kalır.</summary>
    internal static void CekiKitabiYaz(string yol, string? mudur)
    {
        using var kitap = new XLWorkbook();
        kitap.AddWorksheet("ÇIKTI SAYFASI").Cell(1, 1).Value = "FB NO";
        var liste = kitap.AddWorksheet("ÇEKİ LİSTESİ (1)");
        liste.Cell(9, 2).Value = "Project Manager";
        liste.Cell(9, 6).Value = ":";
        if (mudur is not null)
            liste.Cell(9, 7).Value = mudur;
        kitap.SaveAs(yol);
    }

    /// <summary>Sevk kilidi açık bağlam: koşullu UPDATE'in kilit denetiminden bağımsız olduğu gerçek yapılandırmayla sınanır.</summary>
    private static AppDbContext Baglam(DbContextOptions<AppDbContext> options) =>
        new(new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(new ProjectLockInterceptor()).Options);

    private ProjeMuduruGecmisDoldurmaService Servis(AppDbContext db) =>
        AraIslemliServis(db, null);

    private ProjeMuduruGecmisDoldurmaService AraIslemliServis(AppDbContext db, AraIslemYapan? araIslem)
    {
        var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
        IProjeMuduruService mudur = new ProjeMuduruService(db, uow);
        return new(db, uow, araIslem?.Sar(mudur) ?? mudur, onbellek, kilit,
            NullLogger<ProjeMuduruGecmisDoldurmaService>.Instance, Uploads);
    }

    /// <summary>Proje müdürü bağları, ham adlar, güncelleme izleri, yazılışlar, kullanıcı ve hareket sayısı (karşılaştırma için).</summary>
    private static async Task<string> AnlikGoruntuAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        var projeler = await db.Projeler.AsNoTracking().OrderBy(p => p.Id)
            .Select(p => $"{p.Id}|{p.ProjeMuduruKullaniciId}|{p.ProjeMuduru}|{p.UpdatedDate}|{p.UpdatedBy}|{p.DurumId}").ToListAsync();
        var yazilislar = await db.ProjeMuduruYazilislari.AsNoTracking().OrderBy(y => y.Id)
            .Select(y => $"{y.Id}|{y.AdAnahtari}|{y.KullaniciId}").ToListAsync();
        var kullanici = await db.Kullanicilar.CountAsync();
        var hareket = await db.HareketGecmisleri.CountAsync();
        return string.Join("\n", projeler) + "\n#\n" + string.Join("\n", yazilislar) + $"\n#{kullanici}#{hareket}";
    }

    /// <summary>
    /// Plan yeniden değerlendirilirken (proje adayları okunup eşleşme kuralı kurulduktan sonra, bağlardan önce) ayrı
    /// bağlantıdan bir kez SQL çalıştırır: araya giren elle atama ya da kullanıcı silme.
    /// </summary>
    private sealed class AraIslemYapan(DbContextOptions<AppDbContext> options, string sql)
    {
        public bool Yapildi { get; private set; }

        public IProjeMuduruService Sar(IProjeMuduruService ic) => new Sarici(this, ic);

        private async Task CalistirAsync()
        {
            if (Yapildi)
                return;
            await using var db = new AppDbContext(options);
            await db.Database.ExecuteSqlRawAsync(sql);
            Yapildi = true;
        }

        private sealed class Sarici(AraIslemYapan sahip, IProjeMuduruService ic) : IProjeMuduruService
        {
            public async Task<ProjeMuduruEslesmeKurali> EslesmeKuraliAsync(CancellationToken cancellationToken = default)
            {
                var kural = await ic.EslesmeKuraliAsync(cancellationToken);
                await sahip.CalistirAsync();
                return kural;
            }

            public Task<ProjeMuduruAtamaSonucu> ProjeyeAtaAsync(int projeId, int? kullaniciId, int aktorKullaniciId,
                CancellationToken cancellationToken) => ic.ProjeyeAtaAsync(projeId, kullaniciId, aktorKullaniciId, cancellationToken);

            public Task<IReadOnlyList<ProjeMuduruSecenegi>> SecenekleriAsync(int? projeTipiId, bool? isSevkEdilen,
                ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken) =>
                ic.SecenekleriAsync(projeTipiId, isSevkEdilen, kapsam, cancellationToken);

            public Task<IReadOnlyList<ProjeMuduruAdayi>> AdaylariAsync(string? arama, CancellationToken cancellationToken) =>
                ic.AdaylariAsync(arama, cancellationToken);
        }
    }
}
