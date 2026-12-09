using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit.Abstractions;
using _3K.Application.Common;
using _3K.Application.Features.CekiIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.UcKIslemleri.Commands;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.GridNakliye;

namespace _3K.Application.Tests;

/// <summary>
/// Grid Nakliye, gerçek PostgreSQL şemasıyla, gerçek Grid/3K handler'larıyla ve üretimdeki interceptor zinciriyle
/// (<c>SandikDurumOlay</c> → <c>GridSevkKaydi</c> → <c>Audit</c> → <c>ProjectLock</c>). Faz 5: sefer = irsaliye; seferli kayıt
/// yalnız Grid Sahası irsaliye komutunun kendi transaction'ında yazılır, Grid ürünler ekranının tekil/toplu sevki sefersiz
/// kayıt bırakır (iş commit'inden SONRA, ayrı bağlantıda uzlaştırılır; iş transaction'ı kayıt tablosuna dokunmaz). Kayıtlar
/// sayaçların girdisi değildir: irsaliyeyle sevk edilen satır, aynı mutlak miktarları tekil Grid sevkiyle alan ikiz satırla
/// aynı sayaçları ve aynı hareket açıklamasını üretir. Eşzamanlı Grid/3K işlemlerinde bu değişiklik kaynaklı 409 olmadığı,
/// ters sırada koşan uzlaştırmanın ve kayıt tablosu yokken Grid/3K işlemlerinin bozulmadığı ölçülür. Uygulama veritabanı
/// kullanılmaz.
/// </summary>
public sealed partial class GridSeferleriPostgresTests(ITestOutputHelper cikti)
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const int ProjeA = 500, ProjeB = 501, SahaProje = 502;
    private static readonly OrtakUser Kullanici = new(7);
    private static readonly IReadOnlyCollection<int> TumTipler = [(int)ProjeTipi.Normal, (int)ProjeTipi.Saha, (int)ProjeTipi.Yedek];

    /// <summary>Bütün projeleri gören kapsamda (Y-21 sınırı yok) verilen tiplerin kalem görünürlüğü.</summary>
    private static GridKalemGorunurlugu Tipler(params int[] tipler) => new(tipler, ProjeGorunurlukKapsami.Tumu);

    private static readonly GridKalemGorunurlugu TumKalemler = Tipler([.. TumTipler]);

    /// <summary>
    /// Aynı satıra iki irsaliye (6 + 4; ikincisi aynı partiye ek, G-031 mutlak 10), 3K Eksik Geldi 7 FIFO teslim, yeniden
    /// sevk partisi üçüncü irsaliyeyle. Her adımda sayaçlar ve hareket açıklaması aynı mutlak miktarları tekil Grid sevkiyle
    /// alan ikiz satırla aynıdır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IkiIrsaliyeAltiArtiDort_3KFifo_YenidenSevkPartisi_SayaclarVeHareketTekilIkizleAyni()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var yil = TurkeyTime.Now.Year;
            var s2 = await SatirAsync(options, ProjeA, 3);
            var ikiz2 = await SatirAsync(options, ProjeB, 3);
            Basarili(await GridDurumAsync(options, s2, GridDurum.TamGeldi));
            Basarili(await GridDurumAsync(options, ikiz2, GridDurum.TamGeldi));

            // İrsaliye A: 6. İrsaliye B: aynı partiye 4 (mutlak 10) → 6 A + 4 B, aynı parti.
            var a = await IrsaliyeIdAsync(options, aracId, soforId, (s2, 6m));
            Basarili(await TekilSevkAsync(options, ikiz2, 6m));
            var b = await IrsaliyeIdAsync(options, aracId, soforId, (s2, 4m));
            Basarili(await TekilSevkAsync(options, ikiz2, 10m));
            Assert.Equal([(1, 6m, (int?)a, GridSevkKaydiDurum.Yolda, (int?)0, false), (1, 4m, b, GridSevkKaydiDurum.Yolda, 0, false)],
                (await KayitlarAsync(options, s2.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.GridSeferiId, k.Durum, k.EklendigiRevizyonNo, k.IrsaliyeSonrasiEklendi)));
            Assert.Equal(await SayaclarAsync(options, ikiz2.SatirId), await SayaclarAsync(options, s2.SatirId));
            Assert.Equal(await HareketlerAsync(options, ikiz2.SatirId), await HareketlerAsync(options, s2.SatirId));
            // İkizin (Grid ürünler ekranı) kayıtları sefersiz.
            Assert.All(await KayitlarAsync(options, ikiz2.SatirId), k => Assert.Null(k.GridSeferiId));

            // Ürün listeleri satırın aktif partisinin kayıtlarını gösterir (iki liste de aynı).
            var gridListesi = await GridUrunleriAsync(options, ProjeA);
            Assert.Equal([("GS", "34 ABC 123", 6m), ("GS", "34 ABC 123", 4m)],
                gridListesi.Single(u => u.CekiSatiriId == s2.SatirId).AktifSevkSeferleri.Select(x => (x.SeferNo![..2], x.AracPlaka!, x.Miktar)));
            Assert.Equal([a, b], (await UcKUrunleriAsync(options, ProjeA)).Single(u => u.CekiSatiriId == s2.SatirId)
                .AktifSevkSeferleri.Select(x => x.SeferId!.Value));

            // 3K Eksik Geldi 7: FIFO → A 6 Teslim Alındı, B 1/4 Eksik Teslim.
            Basarili(await UcKAsync(options, s2, UcKDurum.EksikGeldi, 7m));
            Basarili(await UcKAsync(options, ikiz2, UcKDurum.EksikGeldi, 7m));
            Assert.Equal([(6m, 6m, GridSevkKaydiDurum.TeslimAlindi), (4m, 1m, GridSevkKaydiDurum.EksikTeslim)],
                (await KayitlarAsync(options, s2.SatirId)).Select(k => (k.Miktar, k.TeslimAlinanMiktar, k.Durum)));
            Assert.Equal(await SayaclarAsync(options, ikiz2.SatirId), await SayaclarAsync(options, s2.SatirId));

            // Yeniden sevk partisi üçüncü irsaliyeyle: yeni parti numarası, eski parti son hâlinde kapanır.
            Assert.Equal(GridSevkPartiTuru.YenidenSevk, await DevamTuruAsync(options, s2));
            var c = await IrsaliyeIdAsync(options, aracId, soforId, (s2, 3m));
            Basarili(await TekilSevkAsync(options, ikiz2, 3m));
            Assert.Equal(
                [(1, 6m, GridSevkKaydiDurum.TeslimAlindi, (int?)a, GridSevkPartiTuru.IlkSevk, true),
                 (1, 4m, GridSevkKaydiDurum.EksikTeslim, b, GridSevkPartiTuru.IlkSevk, true),
                 (2, 3m, GridSevkKaydiDurum.Yolda, c, GridSevkPartiTuru.YenidenSevk, false)],
                (await KayitlarAsync(options, s2.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.Durum, k.GridSeferiId, k.PartiTuru, k.PartiKapandi)));
            Assert.Equal(await SayaclarAsync(options, ikiz2.SatirId), await SayaclarAsync(options, s2.SatirId));
            Assert.Equal(await HareketlerAsync(options, ikiz2.SatirId), await HareketlerAsync(options, s2.SatirId));

            // Sefer = irsaliye: numaralar aynı işlemde, yolda, revizyon 0; özetler etkin kayıtlardan.
            await using var db = new AppDbContext(options);
            var a1 = await SeferServisi(db).DetayAsync(a, TumKalemler, Ct);
            Assert.Equal((GridSeferKurali.SeferNo(yil, 1), GridIrsaliyeKurali.IrsaliyeNo(yil, 1), GridSeferDurum.Yolda, 0, a1.CikisTarihi),
                (a1.SeferNo, a1.IrsaliyeNo, a1.Durum, a1.IrsaliyeRevizyonNo, a1.IrsaliyeTarihi));
            Assert.Equal((1, 1, 6m, 6m, 0, 0), (a1.ProjeSayisi, a1.KalemSayisi, a1.ToplamMiktar, a1.TeslimAlinanMiktar, a1.YoldaKalemSayisi, a1.GizliKalemSayisi));
            Assert.Equal(GridIrsaliyeKurali.IrsaliyeNo(yil, 3), (await SeferServisi(db).DetayAsync(c, TumKalemler, Ct)).IrsaliyeNo);
            var kalem = Assert.Single((await SeferServisi(db).DetayAsync(c, TumKalemler, Ct)).Kayitlar);
            Assert.Equal((s2.SatirId, "PA-500", "Adet", GridSevkPartiTuru.YenidenSevk, "Test Kullanıcısı", (int?)0),
                (kalem.CekiSatiriId!.Value, kalem.ProjeNo, kalem.Birim, kalem.PartiTuru, kalem.SevkEden, kalem.EklendigiRevizyonNo));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_3KTamGeldiVeSifirlama_GridGelmediIptalSifirla_SahaUrunGuncellemesiTekPartide()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var s3 = await SatirAsync(options, ProjeA, 1);
            var gelmedi = await SatirAsync(options, ProjeA, 2);
            var iptal = await SatirAsync(options, ProjeA, 3);
            var sifirla = await SatirAsync(options, ProjeA, 4);
            var saha = await SatirAsync(options, SahaProje, 5);
            // Çok projeli tek irsaliye (normal ve saha).
            var seferA = await IrsaliyeIdAsync(options, aracId, soforId, (s3, 10m), (gelmedi, 5m), (iptal, 5m), (sifirla, 5m), (saha, 10m));

            // (d) 3K tam geldi → Teslim Alındı; 3K sıfırla → Yolda'ya döner.
            Basarili(await UcKAsync(options, s3, UcKDurum.TamGeldi, null));
            Assert.Equal([(10m, GridSevkKaydiDurum.TeslimAlindi)], (await KayitlarAsync(options, s3.SatirId)).Select(k => (k.TeslimAlinanMiktar, k.Durum)));
            Basarili(await UcKSifirlaAsync(options, s3));
            Assert.Equal([(0m, GridSevkKaydiDurum.Yolda)], (await KayitlarAsync(options, s3.SatirId)).Select(k => (k.TeslimAlinanMiktar, k.Durum)));

            // (e) Grid Gelmedi, İptal ve Grid sıfırla → karşılanmamış kayıt Geri Alındı, parti kapanır; kesilmiş irsaliye her
            // içerik değişikliğinde bir revizyon alır.
            Basarili(await GridDurumAsync(options, gelmedi, GridDurum.Gelmedi));
            Basarili(await GridDurumAsync(options, iptal, GridDurum.Iptal));
            Basarili(await GridSifirlaAsync(options, sifirla));
            foreach (var satir in new[] { gelmedi, iptal, sifirla })
                Assert.Equal([(5m, GridSevkKaydiDurum.GeriAlindi, true)],
                    (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Miktar, k.Durum, k.PartiKapandi)));
            await using (var db = new AppDbContext(options))
            {
                var ozet = await SeferServisi(db).DetayAsync(seferA, TumKalemler, Ct);
                Assert.Equal((2, 20m, 2, 5, 3), (ozet.KalemSayisi, ozet.ToplamMiktar, ozet.YoldaKalemSayisi, ozet.Kayitlar.Count, ozet.IrsaliyeRevizyonNo));
            }
            // Gelmedi sonrası yeniden mal kabul ve irsaliye yeni partidir (önceki parti temizlendi).
            Basarili(await GridDurumAsync(options, gelmedi, GridDurum.TamGeldi));
            var ikinci = await IrsaliyeIdAsync(options, aracId, soforId, (gelmedi, 5m));
            Assert.Equal([(1, GridSevkKaydiDurum.GeriAlindi, (int?)seferA), (2, GridSevkKaydiDurum.Yolda, ikinci)],
                (await KayitlarAsync(options, gelmedi.SatirId)).Select(k => (k.PartiNo, k.Durum, k.GridSeferiId)));

            // (i) Sevk dışı yol: saha ürün güncellemesi aktif sevki konulan adede çeker; ardışık iki düzenleme tek partide kalır.
            Basarili(await SahaUrunGuncelleAsync(options, saha, konulan: 6));
            Basarili(await SahaUrunGuncelleAsync(options, saha, konulan: 8));
            var sayac = await SayaclarAsync(options, saha.SatirId);
            Assert.Equal((8m, 8m), (sayac.GridSevkMiktari, sayac.Karsilanan));
            var sahaKayitlari = await KayitlarAsync(options, saha.SatirId);
            Assert.Equal([(1, 6m, 6m, GridSevkKaydiDurum.TeslimAlindi, (int?)seferA), (1, 2m, 2m, GridSevkKaydiDurum.TeslimAlindi, null)],
                sahaKayitlari.Select(k => (k.PartiNo, k.Miktar, k.TeslimAlinanMiktar, k.Durum, k.GridSeferiId)));
            // Değişmez: etkin parti için etkin kayıtların toplamı = aktif sevk; teslim alınan = karşılanan.
            Assert.Equal(sayac.GridSevkMiktari, sahaKayitlari.Where(GridSevkKaydiKurali.Etkin).Sum(k => k.Miktar));
            Assert.Equal(sayac.Karsilanan, sahaKayitlari.Sum(k => k.TeslimAlinanMiktar));
        });
    }

    /// <summary>
    /// Grid ürünler ekranının toplu sevki Faz 1 öncesindeki gibidir (sefersiz kayıt; sonuç, sayaçlar ve toplu hareket kayıtsız
    /// ikizle aynı). Bu irsaliyesiz kayıtlar Grid Sahası'nda listelenir ve iki projeden tek irsaliyeye bağlanır: yalnız sefer
    /// bağı ve iz yazılır, miktar/durum/teslim ve satır sayaçları değişmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_TopluSevk_SefersizIkizleAyni_IrsaliyesizKayitlarIrsaliyeyeBaglanir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var p1 = await SatirAsync(options, ProjeA, 1);
            var p2 = await SatirAsync(options, ProjeA, 2);
            var q1 = await SatirAsync(options, ProjeB, 3);
            var sefersiz = await SatirAsync(options, ProjeA, 5);
            var ikiz = await SatirAsync(options, ProjeB, 5);

            var sonuc = await TopluSevkAsync(options, ProjeA, [sefersiz.SatirId]);
            var ikizSonuc = await TopluSevkAsync(options, ProjeB, [ikiz.SatirId], kayitli: false);
            Assert.Equal((true, ikizSonuc.StatusCode), (sonuc.IsSuccess, sonuc.StatusCode));
            Assert.Equal(await SayaclarAsync(options, ikiz.SatirId), await SayaclarAsync(options, sefersiz.SatirId));
            Assert.Equal(await TopluHareketAsync(options, ProjeB), await TopluHareketAsync(options, ProjeA));
            Assert.Equal([(10m, (int?)null)], (await KayitlarAsync(options, sefersiz.SatirId)).Select(k => (k.Miktar, k.GridSeferiId)));

            Basarili(await TopluSevkAsync(options, ProjeA, [p1.SatirId, p2.SatirId]));
            Basarili(await TopluSevkAsync(options, ProjeB, [q1.SatirId]));
            var kayitIdler = new List<int>();
            foreach (var satir in new[] { p1, p2, q1 })
                kayitIdler.Add(Assert.Single(await KayitlarAsync(options, satir.SatirId)).Id);
            await using (var db = new AppDbContext(options))
            {
                // Grid Sahası irsaliyesiz listesi: en yeni sevk önce; arama barkodda.
                var liste = await SeferServisi(db).IrsaliyesizSevklerAsync(null, null, null, ProjeGorunurlukKapsami.Tumu, Ct);
                Assert.Equal(4, liste.TotalCount);
                Assert.Equal([kayitIdler[2]], (await SeferServisi(db).IrsaliyesizSevklerAsync("b-3", null, null, ProjeGorunurlukKapsami.Tumu, Ct)).Items.Select(k => k.Id));
            }
            var sayacOnce = await SayaclarAsync(options, p1.SatirId);

            var sefer = await IrsaliyeIdAsync(options, aracId, soforId, kayitIdler: kayitIdler);
            foreach (var satir in new[] { p1, p2, q1 })
                Assert.Equal([(10m, (int?)sefer, GridSevkPartiTuru.IlkSevk, GridSevkKaydiDurum.Yolda, (int?)0, false)],
                    (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Miktar, k.GridSeferiId, k.PartiTuru, k.Durum, k.EklendigiRevizyonNo, k.IrsaliyeSonrasiEklendi)));
            Assert.Equal(sayacOnce, await SayaclarAsync(options, p1.SatirId));
            await using (var db = new AppDbContext(options))
            {
                var detay = await SeferServisi(db).DetayAsync(sefer, TumKalemler, Ct);
                Assert.Equal((2, 3, 30m, 3), (detay.ProjeSayisi, detay.KalemSayisi, detay.ToplamMiktar, detay.YoldaKalemSayisi));
                Assert.Equal(["PA-500", "PA-500", "PA-501"], detay.Kayitlar.Select(k => k.ProjeNo));
                // Bağlanan kaydın sefere eklenme anı ve ekleyeni yazılır.
                Assert.All(detay.Kayitlar, k => Assert.Equal("Test Kullanıcısı", k.SefereEkleyen));
                Assert.Equal([kayitIdler.Count], new[] { detay.Kayitlar.Count(k => k.SefereEklenmeTarihi != null) });
                Assert.Equal(1, (await SeferServisi(db).IrsaliyesizSevklerAsync(null, null, null, ProjeGorunurlukKapsami.Tumu, Ct)).TotalCount);
            }
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SeferKurallari_IrsaliyeDenetimi_DuzenlemeRevizyonu_Iptal_Liste_ProjeTipiSiniri()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            var sahaSatiri = await SatirAsync(options, SahaProje, 2);
            Basarili(await GridDurumAsync(options, satir, GridDurum.TamGeldi));
            Basarili(await GridDurumAsync(options, sahaSatiri, GridDurum.TamGeldi));

            int pasifAracId, kimliksizSoforId, ikinciAracId;
            await using (var db = new AppDbContext(options))
            {
                var pasifArac = new Arac { Plaka = "06XY4567", AracTipi = AracTipi.Kamyon, Aktif = false };
                var ikinciArac = new Arac { Plaka = "35KL789", AracTipi = AracTipi.Kamyon };
                var kimliksiz = new Sofor { AdSoyad = "Kimliksiz Şoför", Aktif = true };
                db.AddRange(pasifArac, ikinciArac, kimliksiz);
                await db.SaveChangesAsync();
                (pasifAracId, kimliksizSoforId, ikinciAracId) = (pasifArac.Id, kimliksiz.Id, ikinciArac.Id);
                // Pencerenin seçenekleri: yalnız aktif araçlar ve aktif, kimlikli şoförler.
                var secenekler = await SeferServisi(db).SeceneklerAsync(Ct);
                Assert.Equal(["34 ABC 123", "35 KL 789"], secenekler.Araclar.Select(a => a.PlakaGosterim));
                Assert.Equal(["Deneme Şoför"], secenekler.Soforler.Select(s => s.AdSoyad));
            }

            // Pasif araç ve kimliksiz şoför 400; hiçbir şey yazılmaz (sefer yok, satır ve kayıt değişmez).
            var once = await SayaclarAsync(options, satir.SatirId);
            Assert.Equal((400, GridSeferKurali.AracGecersizMesaji),
                Hata(await Assert.ThrowsAsync<IsKuraliException>(() => IrsaliyeAsync(options, pasifAracId, soforId, [(satir, 10m)]))));
            Assert.Equal((400, GridSeferKurali.SoforKimliksizMesaji),
                Hata(await Assert.ThrowsAsync<IsKuraliException>(() => IrsaliyeAsync(options, aracId, kimliksizSoforId, [(satir, 10m)]))));
            Assert.Equal(once, await SayaclarAsync(options, satir.SatirId));
            Assert.Empty(await KayitlarAsync(options, satir.SatirId));
            Assert.Equal(0, await SeferSayisiAsync(options));

            var sefer = Assert.IsType<GridSeferDetayi>((await IrsaliyeAsync(options, aracId, soforId, [(satir, 10m), (sahaSatiri, 4m)],
                aciklama: "  ilk sefer ")).Value);
            Assert.Equal((GridSeferKurali.SeferNo(TurkeyTime.Now.Year, 1), GridSeferDurum.Yolda, "34 ABC 123", "Deneme Şoför", "ilk sefer",
                    "Test Kullanıcısı", "Test Kullanıcısı"),
                (sefer.SeferNo, sefer.Durum, sefer.AracPlaka, sefer.SoforAdSoyad, sefer.Aciklama, sefer.Olusturan, sefer.Cikaran));

            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                // Araç sonradan pasife alınsa da araç/şoför değişmeden açıklama düzeltilebilir; açıklama irsaliyede yoktur:
                // revizyon artmaz (sürüm değişir).
                await db.Araclar.Where(a => a.Id == aracId).ExecuteUpdateAsync(x => x.SetProperty(a => a.Aktif, false));
                var duzenli = await servis.GuncelleAsync(sefer.Id, aracId, soforId, "düzenlendi", sefer.Version, TumKalemler, Ct);
                Assert.Equal(("düzenlendi", "34 ABC 123", 0), (duzenli.Aciklama, duzenli.AracPlaka, duzenli.IrsaliyeRevizyonNo));
                Assert.NotEqual(sefer.Version, duzenli.Version);
                // Hiçbir şey değişmezse yazılmaz: revizyon ve sürüm aynı kalır.
                var ayni = await servis.GuncelleAsync(sefer.Id, aracId, soforId, " düzenlendi ", duzenli.Version, TumKalemler, Ct);
                Assert.Equal((0, duzenli.Version), (ayni.IrsaliyeRevizyonNo, ayni.Version));
                // Araç değişirse yenisi denetlenir.
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() =>
                    servis.GuncelleAsync(sefer.Id, pasifAracId, soforId, null, duzenli.Version, TumKalemler, Ct))).StatusCode);
                await db.Araclar.Where(a => a.Id == aracId).ExecuteUpdateAsync(x => x.SetProperty(a => a.Aktif, true));
                Assert.Equal((409, NakliyeTanimKurali.KayitDegistiMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.GuncelleAsync(sefer.Id, aracId, soforId, null, sefer.Version, TumKalemler, Ct))));
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() => servis.IptalAsync(sefer.Id, "kısa", duzenli.Version, TumKalemler, Ct))).StatusCode);
                var aracDegisti = await servis.GuncelleAsync(sefer.Id, ikinciAracId, soforId, "düzenlendi", duzenli.Version, TumKalemler, Ct);
                // Araç değişti (irsaliyede yazar): revizyon 1.
                Assert.Equal(("35 KL 789", 1), (aracDegisti.AracPlaka, aracDegisti.IrsaliyeRevizyonNo));
                sefer = aracDegisti;

                // Proje tipi sınırı: yalnız Normal projelerin Grid R'si olan kullanıcı saha kaydını detayda görmez; özet sayılar
                // araç yükünün tamamıdır.
                var yalnizNormal = await servis.DetayAsync(sefer.Id, Tipler((int)ProjeTipi.Normal), Ct);
                Assert.Equal((2, 14m, 1, 1), (yalnizNormal.KalemSayisi, yalnizNormal.ToplamMiktar, yalnizNormal.Kayitlar.Count, yalnizNormal.GizliKalemSayisi));
                Assert.Equal("PA-500", Assert.Single(yalnizNormal.Kayitlar).ProjeNo);
                Assert.Empty((await servis.ListeleAsync(new(null, null, null, "saha", null, null), Tipler((int)ProjeTipi.Normal), Ct)).Items);
                Assert.Equal([sefer.Id], (await servis.ListeleAsync(new(null, null, null, "saha", null, null), TumKalemler, Ct)).Items.Select(s => s.Id));
                // Liste irsaliye numarasıyla da aranır (sefer = irsaliye).
                Assert.Equal([sefer.Id], (await servis.ListeleAsync(new(null, null, null, sefer.IrsaliyeNo, null, null), TumKalemler, Ct)).Items.Select(s => s.Id));

                // Etkin kaydı olan sefer iptal edilemez.
                Assert.Equal((409, GridSeferKurali.IptalKayitVarMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.IptalAsync(sefer.Id, "Araç arızalandı", yalnizNormal.Version, TumKalemler, Ct))));
            }

            // Kayıtlar geri alınınca iptal edilebilir; verilmiş irsaliye numarası kalır. İptal edilen sefer düzenlenmez, yeniden
            // iptal edilmez ve irsaliyeye ek almaz.
            Basarili(await GridSifirlaAsync(options, satir));
            Basarili(await GridSifirlaAsync(options, sahaSatiri));
            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                var guncel = await servis.DetayAsync(sefer.Id, TumKalemler, Ct);
                var iptalEdilen = await servis.IptalAsync(sefer.Id, "  Araç arızalandı ", guncel.Version, TumKalemler, Ct);
                Assert.Equal((GridSeferDurum.Iptal, "Araç arızalandı", 0, sefer.IrsaliyeNo),
                    (iptalEdilen.Durum, iptalEdilen.IptalGerekcesi, iptalEdilen.KalemSayisi, iptalEdilen.IrsaliyeNo));
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => servis.GuncelleAsync(sefer.Id, aracId, soforId, null, iptalEdilen.Version, TumKalemler, Ct))).StatusCode);
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => servis.IptalAsync(sefer.Id, "tekrar iptal", iptalEdilen.Version, TumKalemler, Ct))).StatusCode);
                Basarili(await GridDurumAsync(options, satir, GridDurum.TamGeldi));
                Assert.Equal((409, GridIrsaliyeKurali.IptalSevkMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => EkleAsync(options, sefer.Id, iptalEdilen.Version, [(satir, 10m)]))));
            }

            // Liste: en yeni önce, durum, tarih ve arama veritabanında; sayfalama.
            var ikinci = await IrsaliyeIdAsync(options, aracId, soforId, (satir, 10m));
            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                Assert.Equal([ikinci, sefer.Id], (await servis.ListeleAsync(new(null, null, null, null, null, null), TumKalemler, Ct)).Items.Select(s => s.Id));
                Assert.Equal([sefer.Id], (await servis.ListeleAsync(new(GridSeferDurum.Iptal, null, null, null, null, null), TumKalemler, Ct)).Items.Select(s => s.Id));
                Assert.Empty((await servis.ListeleAsync(new(null, null, null, "%", null, null), TumKalemler, Ct)).Items);
                var sayfa = await servis.ListeleAsync(new(null, null, null, null, 2, 1), TumKalemler, Ct);
                Assert.Equal([sefer.Id], sayfa.Items.Select(s => s.Id));
                var bugun = TurkeyTime.Now.Date;
                Assert.Equal(2, (await servis.ListeleAsync(new(null, bugun, bugun, null, null, null), TumKalemler, Ct)).TotalCount);
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() =>
                    servis.ListeleAsync(new(null, bugun, bugun.AddDays(-1), null, null, null), TumKalemler, Ct))).StatusCode);
            }
        });
    }

    /// <summary>
    /// Devam türleri uçtan uca: Parçalı devam irsaliyeyle; Eksik tamamlama (Grid'e geleni yükseltir) ve Grid'de bekleyeni
    /// olmayan Transfer telafisi irsaliyeye kalem olarak giremez, Grid ürünler ekranından sevk edilip irsaliyesiz kayıt olarak
    /// eklenir. Hepsi yeni parti numarasıyla kayda girer.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_DevamTurleri_ParcaliEksikTamamlamaTransferTelafi()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);

            // Parçalı devam: Tam Geldi 10, ilk parti 6, 3K tam geldi → kalan 4 parçalı devamla.
            var parcali = await SatirAsync(options, ProjeA, 1);
            var seferA = await IrsaliyeIdAsync(options, aracId, soforId, (parcali, 6m));
            Basarili(await UcKAsync(options, parcali, UcKDurum.TamGeldi, null));
            Assert.Equal(GridSevkPartiTuru.ParcaliDevam, await DevamTuruAsync(options, parcali));
            var seferB = await IrsaliyeIdAsync(options, aracId, soforId, (parcali, 4m));
            Assert.Equal([(1, 6m, GridSevkKaydiDurum.TeslimAlindi, (int?)seferA, true), (2, 4m, GridSevkKaydiDurum.Yolda, seferB, false)],
                (await KayitlarAsync(options, parcali.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.Durum, k.GridSeferiId, k.PartiKapandi)));
            Assert.Equal(GridSevkPartiTuru.ParcaliDevam, (await KayitlarAsync(options, parcali.SatirId))[1].PartiTuru);

            // Eksik tamamlama: Grid Eksik Geldi 6, parti 6, 3K tam geldi → kalan 4 tamamlama partisiyle.
            var eksik = await SatirAsync(options, ProjeA, 2);
            Basarili(await GridDurumAsync(options, eksik, GridDurum.EksikGeldi, gridGelen: 6m));
            await IrsaliyeIdAsync(options, aracId, soforId, (eksik, 6m));
            Basarili(await UcKAsync(options, eksik, UcKDurum.TamGeldi, null));
            Assert.Equal(GridSevkPartiTuru.EksikTamamlama, await DevamTuruAsync(options, eksik));
            var eksikRed = await IrsaliyeAsync(options, aracId, soforId, [(eksik, 4m)]);
            Assert.Equal((409, GridIrsaliyeGirebilirKurali.EksikTamamlamaMesaji),
                (eksikRed.StatusCode, Assert.Single(Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(eksikRed.Error!.Issues)).Mesaj));
            Basarili(await TekilSevkAsync(options, eksik, 4m));
            var eksikKaydi = (await KayitlarAsync(options, eksik.SatirId))[^1].Id;
            var eksikSefer = await IrsaliyeIdAsync(options, aracId, soforId, kayitIdler: [eksikKaydi]);
            Assert.Equal([(1, GridSevkPartiTuru.IlkSevk), (2, GridSevkPartiTuru.EksikTamamlama)],
                (await KayitlarAsync(options, eksik.SatirId)).Select(k => (k.PartiNo, k.PartiTuru)));
            Assert.Equal((int?)eksikSefer, (await KayitlarAsync(options, eksik.SatirId))[^1].GridSeferiId);

            // Transfer: teslim alınmış satırdan başka projeye 3 verilir. Bugünkü akış kaynağın kalanını yeniden sevk borcu
            // yapar (U-120), bu yüzden devam türü Yeniden Sevk'tir.
            var kaynak = await SatirAsync(options, ProjeA, 3);
            var hedef = await SatirAsync(options, ProjeB, 3);
            await IrsaliyeIdAsync(options, aracId, soforId, (kaynak, 10m));
            Basarili(await UcKAsync(options, kaynak, UcKDurum.TamGeldi, null));
            Basarili(await GridDurumAsync(options, hedef, GridDurum.Gelmedi));
            Basarili(await UcKAsync(options, hedef, UcKDurum.ProjedenKarsilandi, 3m, kaynakSatirId: kaynak.SatirId, kaynakProjeNo: "PA-500"));
            Assert.Equal(GridSevkPartiTuru.YenidenSevk, await DevamTuruAsync(options, kaynak));
            // Transfer telafisi borcu olmayan (eski kayıt ya da borcu başka yoldan kapanmış) satırda devam türüdür: durum
            // doğrudan kurulur (borç 0, Sevk Edildi).
            await using (var db = new AppDbContext(options))
                await db.CekiSatirlari.Where(x => x.Id == kaynak.SatirId).ExecuteUpdateAsync(x => x
                    .SetProperty(c => c.YenidenSevkGerekliAdet, 0m)
                    .SetProperty(c => c.GridSevkDurumuId, (int)GridSevkDurum.SevkEdildi));
            Assert.Equal(GridSevkPartiTuru.TransferTelafi, await DevamTuruAsync(options, kaynak));
            // Grid'de bekleyen yok (gelen 10'un tamamı 3K'da): irsaliyeye kalem olarak giremez (girebilir 0).
            Assert.Equal(409, (await IrsaliyeAsync(options, aracId, soforId, [(kaynak, 3m)])).StatusCode);
            Basarili(await TekilSevkAsync(options, kaynak, 3m));
            await IrsaliyeIdAsync(options, aracId, soforId, kayitIdler: [(await KayitlarAsync(options, kaynak.SatirId))[^1].Id]);
            Assert.Equal([(1, 10m, GridSevkPartiTuru.IlkSevk, true), (2, 3m, GridSevkPartiTuru.TransferTelafi, false)],
                (await KayitlarAsync(options, kaynak.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.PartiTuru, k.PartiKapandi)));
        });
    }

    /// <summary>Satır ve proje silme: kayıtlar silinmez, kapanır (teslimsiz Geri Alındı); bağ boşalır; sefer iptal edilebilir.</summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SatirVeProjeSilme_KayitlariKapatir_SeferIptalEdilebilir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var silinecek = await SatirAsync(options, ProjeA, 1);
            var kismi = await SatirAsync(options, ProjeA, 2);
            var projeSatiri = await SatirAsync(options, ProjeB, 3);
            var seferA = await IrsaliyeIdAsync(options, aracId, soforId, (silinecek, 10m));
            var seferK = await IrsaliyeIdAsync(options, aracId, soforId, (kismi, 10m));
            // Kısmen alınmış açık kayıt: son uzlaştırılan teslim 4 (doğrudan kurulur; 3K işlemi satır silmeyi engellemesin).
            await using (var db = new AppDbContext(options))
                await db.GridSevkKayitlari.Where(k => k.CekiSatiriId == kismi.SatirId).ExecuteUpdateAsync(x => x.SetProperty(k => k.TeslimAlinanMiktar, 4m));

            Basarili(await CekiSatirSilAsync(options, [silinecek.SatirId, kismi.SatirId]));
            await using (var db = new AppDbContext(options))
            {
                var kayitlar = await db.GridSevkKayitlari.AsNoTracking().Where(k => k.GridSeferiId == seferA || k.GridSeferiId == seferK)
                    .OrderBy(k => k.Id).ToListAsync();
                Assert.Equal([(GridSevkKaydiDurum.GeriAlindi, (int?)null, "B-1", true), (GridSevkKaydiDurum.EksikTeslim, null, "B-2", true)],
                    kayitlar.Select(k => (k.Durum, k.CekiSatiriId, k.BarkodNo, k.PartiKapandi)));
                // Kısmen teslim alınmış yük seferde kalır: o sefer iptal edilemez.
                var k1 = await SeferServisi(db).DetayAsync(seferK, TumKalemler, Ct);
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => SeferServisi(db).IptalAsync(seferK, "Satır silindi", k1.Version, TumKalemler, Ct))).StatusCode);
            }

            var seferB = await IrsaliyeIdAsync(options, aracId, soforId, (projeSatiri, 10m));
            await using (var db = new AppDbContext(options))
            {
                var silme = new ProjeSilmeService(db, new SahaTamamlamaService(db), new SahaAktarimSilmeKorumaService(db),
                    new SessizBildirim(), NullLogger<ProjeSilmeService>.Instance, Kullanici);
                Assert.True(await silme.SilAsync(ProjeB, Ct));
            }
            await using (var db = new AppDbContext(options))
            {
                var kayit = await db.GridSevkKayitlari.AsNoTracking().SingleAsync(k => k.GridSeferiId == seferB);
                Assert.Equal((GridSevkKaydiDurum.GeriAlindi, (int?)null, (int?)null, "PA-501", (int)ProjeTipi.Normal),
                    (kayit.Durum, kayit.CekiSatiriId, kayit.ProjeId, kayit.ProjeNo, kayit.ProjeTipiId));
                var servis = SeferServisi(db);
                foreach (var sefer in new[] { seferA, seferB })
                {
                    var detay = await servis.DetayAsync(sefer, TumKalemler, Ct);
                    var iptal = await servis.IptalAsync(sefer, "Satırlar silindi", detay.Version, TumKalemler, Ct);
                    Assert.Equal((GridSeferDurum.Iptal, detay.IrsaliyeNo), (iptal.Durum, iptal.IrsaliyeNo));
                }
            }
        });
    }

    /// <summary>
    /// Kayıt tablosu yokken (betik 41 uygulanmamış) Grid sevki ve 3K işlemi başarılıdır, sayaçlar ikizle aynıdır;
    /// commit sonrası uzlaştırma Error loglar; ürün listesi sefer bilgisi olmadan döner ve uyarı loglar.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KayitTablosuYokken_GridVe3KBozulmaz_ListeBosDoner()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            var ikiz = await SatirAsync(options, ProjeB, 1);
            await using (var db = new AppDbContext(options))
            {
                await db.Database.ExecuteSqlRawAsync("DROP TABLE \"GridIrsaliyeEkleri\"");
                await db.Database.ExecuteSqlRawAsync("DROP TABLE \"GridSevkKayitlari\"");
            }

            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();
            Basarili(await TekilSevkAsync(options, satir, 10m, logger: logger));
            Basarili(await UcKAsync(options, satir, UcKDurum.TamGeldi, null, logger: logger));
            Basarili(await TekilSevkAsync(options, ikiz, 10m, kayitli: false));
            Basarili(await UcKAsync(options, ikiz, UcKDurum.TamGeldi, null, kayitli: false));
            Assert.Equal(await SayaclarAsync(options, ikiz.SatirId), await SayaclarAsync(options, satir.SatirId));
            Assert.True(logger.Kayitlar.Count(k => k.Seviye == LogLevel.Error) >= 2);

            var listeLogu = new ToplayanLogger<GridSatirSeferOkuyucu>();
            var liste = await GridUrunleriAsync(options, ProjeA, listeLogu);
            Assert.Empty(liste.Single(u => u.CekiSatiriId == satir.SatirId).AktifSevkSeferleri);
            Assert.Single(listeLogu.Kayitlar, k => k.Seviye == LogLevel.Warning);
        });
    }

    /// <summary>
    /// Commit sonrası uzlaştırmanın sırası (gerçek iki commit, uzlaştırmalar doğrudan çağrılır). Normal sıra, uzlaştırma
    /// sürerken sonraki commit: T1 (sevk 6) commit; T2'nin ipucu yakalanır; R1 satır henüz 6 iken koşar; T2 (10'a düzeltme)
    /// commit; R2 koşar → 6 + 4 (saat kullanılmaz; fark kaybolmaz). Ters sıra: R2 önce, R1 sonra → tek kayıt 10; R1'in eskimiş
    /// ipucu ikinci parti açmaz. Faz 5: commit sonrası yazılan kayıt ipucunda sefer olsa da sefersizdir. Tekrar çalıştırma bir
    /// şey yazmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UzlastirmaSirasi_NormalSiradaFarkKaybolmaz_TersSiradaTekParti_SefersizYazar_TekrarYazmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await TohumAsync(options);
            string baglanti;
            await using (var db = new AppDbContext(options))
                baglanti = db.Database.GetConnectionString()!;
            var bekliyor = (int)UcKDurum.Bekliyor;
            // İpucundaki sefer (artık yalnız irsaliye komutu sefere yazar) uzlaştırmada yok sayılır.
            var birinci = GridSevkIpucu.Yakala(new(null, null, null, bekliyor, 0m), new(6m, 0m, false, bekliyor, 0m), GridSevkPartiTuru.IlkSevk, 777);
            var ikinci = GridSevkIpucu.Yakala(new(6m, 0m, false, bekliyor, 0m), new(10m, 0m, false, bekliyor, 0m), GridSevkPartiTuru.IlkSevk, 778);
            Task UzlastirAsync(int satirId, GridSevkIpucu ipucu) => GridSevkKaydiUzlastirici.UzlastirAsync(
                baglanti, new Dictionary<int, GridSevkIpucu> { [satirId] = ipucu }, Kullanici, NullLogger.Instance, Ct);

            // Normal sıra, R1 T2'den önce (T2'nin ipucu zaten yakalanmışken).
            var normal = await SatirAsync(options, ProjeA, 1);
            Basarili(await TekilSevkAsync(options, normal, 6m, kayitli: false));
            await UzlastirAsync(normal.SatirId, birinci);
            Basarili(await TekilSevkAsync(options, normal, 10m, kayitli: false));
            await UzlastirAsync(normal.SatirId, ikinci);
            Assert.Equal([(1, 6m, (int?)null), (1, 4m, null)],
                (await KayitlarAsync(options, normal.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.GridSeferiId)));

            // Ters sıra.
            var ters = await SatirAsync(options, ProjeA, 2);
            Basarili(await TekilSevkAsync(options, ters, 6m, kayitli: false));
            Basarili(await TekilSevkAsync(options, ters, 10m, kayitli: false));
            await UzlastirAsync(ters.SatirId, ikinci);
            await UzlastirAsync(ters.SatirId, birinci);
            var kayitlar = await KayitlarAsync(options, ters.SatirId);
            Assert.Equal([(1, 10m, GridSevkKaydiDurum.Yolda, (int?)null, false)],
                kayitlar.Select(k => (k.PartiNo, k.Miktar, k.Durum, k.GridSeferiId, k.PartiKapandi)));

            // İpuçsuz (yalnız güncel durum) tekrar: değişiklik yok.
            var surumOnce = kayitlar.Select(k => (k.Id, k.UpdatedDate)).ToList();
            await UzlastirAsync(ters.SatirId, GridSevkIpucu.Degismedi(new(10m, 0m, false, bekliyor, 0m)));
            Assert.Equal(surumOnce, (await KayitlarAsync(options, ters.SatirId)).Select(k => (k.Id, k.UpdatedDate)));
        });
    }

    /// <summary>
    /// <c>ExecuteAtomicAsync</c> başarısız <c>Result</c> döndürünce iş geri alınır ve uzlaştırma koşmaz: kayıt yazılmaz,
    /// sonraki transaction'sız kaydetme de geri alınan işin ipucunu taşımaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_AtomikIslemGeriAlininca_UzlastirmaKosmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            var once = await SayaclarAsync(options, satir.SatirId);
            await using (var k = new Kapsam(options, true, null))
            {
                var sonuc = await k.Uow.ExecuteAtomicAsync(async ct =>
                {
                    var cs = await k.Db.CekiSatirlari.SingleAsync(x => x.Id == satir.SatirId, ct);
                    cs.GridSevkMiktari = 5m;
                    cs.GridSevkDurumuId = (int)GridSevkDurum.SevkEdildi;
                    await k.Uow.SaveChangesAsync(ct);
                    return Result.Failure("Geri alınacak.", 400);
                }, Ct);
                Assert.False(sonuc.IsSuccess);
                k.Db.ChangeTracker.Clear();
                // Transaction'sız bir sonraki kaydetme (başka kayıt) geri alınan işin ipucunu uzlaştırmaz.
                var kullanici = await k.Db.Kullanicilar.SingleAsync(x => x.Id == 7);
                kullanici.BasHarf = "TK";
                await k.Db.SaveChangesAsync();
            }
            Assert.Equal(once, await SayaclarAsync(options, satir.SatirId));
            Assert.Empty(await KayitlarAsync(options, satir.SatirId));
        });
    }

    /// <summary>
    /// Ölçüm: aynı projede farklı satırlarda iki eşzamanlı Serializable Grid/3K işlemi (Grid tekil sevk + 3K tam geldi; iki
    /// Grid sevki), her çift 20 tur; planlayıcının sıralı taraması açık (küçük test tablosu) ve kapalı (büyük tablodaki indeks
    /// taramasına yakın) iki ayrı koşu. Kayıt interceptor'ı kapalıyken (taban çizgisi) ve açıkken 409 sayıları
    /// karşılaştırılır. Belirlenimci kanıt: kayıt açıkken hiçbir iş transaction'ı kayıt tablosuna komut göndermez; uzlaştırma
    /// hatası yoktur ve başarılı her sevkin kaydı yazılmıştır. (Faz 5: tekil/toplu sevkte sefer yoktur; seferli çiftler
    /// kaldırıldı. Kayıt tablosuna kendi transaction'ında yazan tek komut Grid Sahası irsaliyesidir.)
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Olcum_EsZamanliGridVe3KIslemleri_KayitKaynakli409Yok()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await TohumAsync(options);
            const int Tur = 20;
            var sonuclar = new List<string>();
            var sira = 1000;
            IsTransactionindaKayitSql.Clear();
            string baglanti;
            await using (var db = new AppDbContext(options))
                baglanti = db.Database.GetConnectionString()!;
            var planlar = new[]
            {
                ("sıralı tarama açık", baglanti),
                ("sıralı tarama kapalı", new NpgsqlConnectionStringBuilder(baglanti) { Options = "-c enable_seqscan=off" }.ConnectionString)
            };
            string[] ciftler = ["GridSevk+3KTamGeldi", "GridSevk+GridSevk"];

            foreach (var (planAdi, planBaglantisi) in planlar)
            {
                var planOptions = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(planBaglantisi).Options;
                // Isınma turu (sayılmaz): ilk bağlantı ve model kurulumunun gecikmesi ilk eşzamanlı turu bozmasın.
                foreach (var kayitli in new[] { false, true })
                    foreach (var cift in ciftler)
                        await TurAsync(planOptions, cift, kayitli, new ToplayanLogger<GridSevkKaydiInterceptor>());

                var taban409 = new Dictionary<string, int>();
                foreach (var kayitli in new[] { false, true })
                {
                    var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();
                    var basariliSevkler = new List<int>();
                    foreach (var cift in ciftler)
                    {
                        var (h409, diger, basarili) = (0, 0, 0);
                        for (var i = 0; i < Tur; i++)
                        {
                            var (kodlar, sevkSatiri) = await TurAsync(planOptions, cift, kayitli, logger);
                            foreach (var kod in kodlar)
                            {
                                if (kod is null) basarili++;
                                else if (kod == 409) h409++;
                                else diger++;
                            }
                            if (kodlar[0] is null)
                                basariliSevkler.Add(sevkSatiri);
                        }
                        sonuclar.Add($"{planAdi}, {(kayitli ? "kayıt açık" : "taban (kayıt kapalı)")}, {cift}: {Tur} tur, başarılı {basarili}, 409 {h409}, diğer {diger}");
                        Assert.Equal(0, diger);
                        if (!kayitli)
                            taban409[cift] = h409;
                        else
                            // Zamanlamadan kaynaklı küçük oynama payı (%10); belirlenimci kanıt aşağıdaki SQL denetimidir.
                            Assert.True(h409 <= taban409[cift] + Tur / 10, string.Join(Environment.NewLine, sonuclar));
                    }

                    if (kayitli)
                    {
                        // Uzlaştırma hatası yok; başarılı her Grid sevkinin kaydı yazılmış (sefersiz).
                        Assert.DoesNotContain(logger.Kayitlar, k => k.Seviye == LogLevel.Error);
                        foreach (var satirId in basariliSevkler)
                            Assert.Equal(10m, (await KayitlarAsync(planOptions, satirId)).Where(GridSevkKaydiKurali.Etkin).Sum(k => k.Miktar));
                    }
                }
            }

            // Belirlenimci kanıt: kayıt açıkken bütün iş transaction'larında kayıt tablosuna giden tek bir komut yok.
            Assert.Empty(IsTransactionindaKayitSql);
            foreach (var satir in sonuclar)
                cikti.WriteLine(satir);

            // Bir tur: iki taze satır, çifte göre hazırlık, iki işlem eşzamanlı (ayrı bağlam ve bağlantılarla).
            async Task<(int?[] Kodlar, int SevkSatiri)> TurAsync(
                DbContextOptions<AppDbContext> planOptions, string cift, bool kayitli, ToplayanLogger<GridSevkKaydiInterceptor> logger)
            {
                var x = await SatirAsync(planOptions, ProjeA, sira++);
                var y = await SatirAsync(planOptions, ProjeA, sira++);
                if (cift == "GridSevk+3KTamGeldi")
                    Basarili(await TekilSevkAsync(planOptions, y, 10m, kayitli: kayitli, logger: logger));

                Func<Task<Result>> ilk = () => TekilSevkAsync(planOptions, x, 10m, kayitli: kayitli, logger: logger);
                Func<Task<Result>> ikinci = cift == "GridSevk+3KTamGeldi"
                    ? () => UcKAsync(planOptions, y, UcKDurum.TamGeldi, null, kayitli: kayitli, logger: logger)
                    : () => TekilSevkAsync(planOptions, y, 10m, kayitli: kayitli, logger: logger);
                var kodlar = await Task.WhenAll(HataKoduAsync(ilk), HataKoduAsync(ikinci));
                return (kodlar, x.SatirId);
            }
        });
    }

    /// <summary>Kayıt açık kapsamlarda iş transaction'ı içinde çalışan ve kayıt tablosuna giden komutlar (boş olmalı).</summary>
    private static readonly ConcurrentQueue<string> IsTransactionindaKayitSql = new();

    /// <summary>İş bağlamının komutlarını izler: transaction içindeki komut kayıt tablosuna giderse not edilir.</summary>
    private sealed class IsTransactionSqlDenetimi : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        private static void Denetle(System.Data.Common.DbCommand komut)
        {
            if (komut.Transaction is not null && komut.CommandText.Contains("GridSevkKayitlari", StringComparison.Ordinal))
                IsTransactionindaKayitSql.Enqueue(komut.CommandText);
        }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Denetle(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Denetle(command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<object>> ScalarExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Denetle(command);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    // ===================== Kurulum ve yardımcılar =====================

    private sealed record SatirBilgisi(int SatirId, int ProjeId, int SandikId, int IcerikId);

    private sealed record Sayaclar(
        decimal? GridSevkMiktari, decimal? Karsilanan, bool? Erken, decimal GelenMiktar, decimal YenidenSevk, int GridDurumu,
        int GridSevkDurumu, int UcKDurumu, decimal GridGelen, decimal IcerikKarsilanan, decimal IcerikKonulan);

    private static (int Status, string Mesaj) Hata(IsKuraliException hata) => (hata.StatusCode, hata.Message);

    private static void Basarili(Result sonuc) => Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);

    /// <summary>Başarıda null; reddedilen istekte durum kodu (eşzamanlılık çakışması 409).</summary>
    private static async Task<int?> HataKoduAsync(Func<Task<Result>> islem)
    {
        try
        {
            var sonuc = await islem();
            return sonuc.IsSuccess ? null : sonuc.StatusCode;
        }
        catch (ConcurrencyConflictException)
        {
            return 409;
        }
        catch (IsKuraliException ex)
        {
            return ex.StatusCode;
        }
    }

    private static async Task<(int AracId, int SoforId)> TohumAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        db.Kullanicilar.Add(new Kullanici { Id = 7, AdSoyad = "Test Kullanıcısı", BasHarf = "T", Email = "k7@ornek.local", SifreHash = "x", RolId = 3 });
        db.Projeler.AddRange(
            new Proje { Id = ProjeA, ProjeNo = "PA-500", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal },
            new Proje { Id = ProjeB, ProjeNo = "PA-501", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal },
            new Proje { Id = SahaProje, ProjeNo = "PA-500-SAHA", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Saha });
        db.Cekiler.AddRange(new Ceki { Id = ProjeA, ProjeId = ProjeA }, new Ceki { Id = ProjeB, ProjeId = ProjeB }, new Ceki { Id = SahaProje, ProjeId = SahaProje });
        var arac = new Arac { Plaka = "34ABC123", AracTipi = AracTipi.Cekici };
        // Kimlik yalnız varlığıyla denetlenir; değer uydurmadır (şifre çözülmez).
        var sofor = new Sofor { AdSoyad = "Deneme Şoför", TcKimlikNoSifreli = "sifreli", TcKimlikNoSonIki = "46" };
        db.AddRange(arac, sofor);
        await db.SaveChangesAsync();
        return (arac.Id, sofor.Id);
    }

    /// <summary>İstenen 10, Grid Bekliyor; kendi sandığında 10 tahsisli tek içerik. Aynı <paramref name="no"/> ikiz satırı verir.</summary>
    private static async Task<SatirBilgisi> SatirAsync(DbContextOptions<AppDbContext> options, int projeId, int no)
    {
        await using var db = new AppDbContext(options);
        var satir = new CekiSatiri
        {
            CekiId = projeId, SiraNo = no, BarkodNo = "B-" + no, Aciklama = "Ürün " + no, CekideGecenSandikNo = no.ToString(),
            IstenenAdet = 10, BirimId = (int)Birim.Adet
        };
        var sandik = new Sandik { ProjeId = projeId, SandikNo = no.ToString(), DurumId = (int)SandikDurum.Hazirlaniyor };
        db.AddRange(satir, sandik);
        await db.SaveChangesAsync();
        var icerik = new SandikIcerik { SandikId = sandik.Id, CekiSatiriId = satir.Id, TahsisMiktari = 10 };
        db.SandikIcerikleri.Add(icerik);
        await db.SaveChangesAsync();
        return new SatirBilgisi(satir.Id, projeId, sandik.Id, icerik.Id);
    }

    private static async Task<int> SeferSayisiAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        return await db.GridSeferleri.CountAsync();
    }

    private static GridSeferService SeferServisi(AppDbContext db) =>
        new(db, new UnitOfWork(db, NullLogger<UnitOfWork>.Instance), Kullanici, NullLogger<GridSeferService>.Instance);

    /// <summary>
    /// Üretimdeki interceptor zinciriyle bir işlem kapsamı (SandikDurumOlay → GridSevkKaydi → Audit → ProjectLock).
    /// <paramref name="kayitli"/> false ise kayıt interceptor'ı yoktur (özellikten önceki davranış: ikiz karşılaştırması).
    /// </summary>
    private sealed class Kapsam : IAsyncDisposable
    {
        public Kapsam(DbContextOptions<AppDbContext> options, bool kayitli, ILogger<GridSevkKaydiInterceptor>? logger)
        {
            Durum = new GridSevkBaglamDurumu();
            var zincir = new List<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor> { new SandikDurumOlayInterceptor(Kullanici) };
            if (kayitli)
                zincir.Add(new GridSevkKaydiInterceptor(Durum, Kullanici, logger ?? NullLogger<GridSevkKaydiInterceptor>.Instance));
            zincir.Add(new AuditInterceptor(Kullanici));
            zincir.Add(new ProjectLockInterceptor());
            if (kayitli)
                zincir.Add(new IsTransactionSqlDenetimi());
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(zincir).Options);
            Uow = new UnitOfWork(Db, NullLogger<UnitOfWork>.Instance);
            Baglam = new GridSevkBaglami(Durum);
            Hareket = new HareketService(Uow, Db);
        }

        public AppDbContext Db { get; }
        public UnitOfWork Uow { get; }
        public GridSevkBaglamDurumu Durum { get; }
        public IGridSevkBaglami Baglam { get; }
        public HareketService Hareket { get; }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    /// <summary>
    /// Üretim zinciriyle irsaliye komutları (kayıt interceptor'ı açık; irsaliye transaction'ı kayıt tablosuna yazar, bu yüzden
    /// iş transaction'ı SQL denetimi eklenmez). Kullanıcı bütün tiplerin Grid R'sine sahiptir.
    /// </summary>
    private sealed class IrsaliyeKapsami : IAsyncDisposable
    {
        public IrsaliyeKapsami(DbContextOptions<AppDbContext> options, ILogger<GridSevkKaydiInterceptor>? logger = null,
            IProjeGorunurlukService? gorunurluk = null)
        {
            Durum = new GridSevkBaglamDurumu();
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(
                new SandikDurumOlayInterceptor(Kullanici),
                new GridSevkKaydiInterceptor(Durum, Kullanici, logger ?? NullLogger<GridSevkKaydiInterceptor>.Instance),
                new AuditInterceptor(Kullanici), new ProjectLockInterceptor()).Options);
            Uow = new UnitOfWork(Db, NullLogger<UnitOfWork>.Instance);
            Handler = new GridIrsaliyeCommandHandlers(
                Uow,
                new GridIrsaliyeKayitService(Db, Uow, Durum, Kullanici, NullLogger<GridIrsaliyeKayitService>.Instance),
                new GridSeferService(Db, Uow, Kullanici, NullLogger<GridSeferService>.Instance),
                Kullanici, new DurumHesaplaService(), new HareketService(Uow, Db), new Lookup(), new OrtakSaha(), new GridSevkBaglami(Durum),
                OrtakRoller.TumIzinler(), gorunurluk ?? SabitGorunurluk.Tumu);
        }

        public AppDbContext Db { get; }
        public UnitOfWork Uow { get; }
        public GridSevkBaglamDurumu Durum { get; }
        public GridIrsaliyeCommandHandlers Handler { get; }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    /// <summary>Grid Sahası'ndan irsaliye oluşturur (komutun kendisi; hata Result ya da istisna olarak döner).</summary>
    private static async Task<Result<GridSeferDetayi>> IrsaliyeAsync(
        DbContextOptions<AppDbContext> options, int aracId, int soforId, IEnumerable<(SatirBilgisi Satir, decimal Miktar)> kalemler,
        IEnumerable<int>? kayitIdler = null, Guid? anahtar = null, string? aciklama = null, ILogger<GridSevkKaydiInterceptor>? logger = null)
    {
        await using var k = new IrsaliyeKapsami(options, logger);
        return await k.Handler.Handle(new GridIrsaliyeOlusturCommand
        {
            IslemAnahtari = anahtar ?? Guid.NewGuid(), AracId = aracId, SoforId = soforId, Aciklama = aciklama,
            Kalemler = kalemler.Select(x => new GridIrsaliyeKalemi(x.Satir.SatirId, x.Miktar)).ToList(),
            KayitIdler = kayitIdler?.ToList() ?? []
        }, Ct);
    }

    /// <summary>
    /// Bekliyor satırları önce Grid'de Tam Geldi yapar (mal kabul, sevksiz), sonra irsaliye oluşturur ve sefer kimliğini döndürür.
    /// </summary>
    private static async Task<int> IrsaliyeIdAsync(
        DbContextOptions<AppDbContext> options, int aracId, int soforId, params (SatirBilgisi Satir, decimal Miktar)[] kalemler) =>
        await IrsaliyeIdAsync(options, aracId, soforId, kalemler, null);

    private static async Task<int> IrsaliyeIdAsync(
        DbContextOptions<AppDbContext> options, int aracId, int soforId, (SatirBilgisi Satir, decimal Miktar)[]? kalemler = null,
        IEnumerable<int>? kayitIdler = null)
    {
        kalemler ??= [];
        await using (var db = new AppDbContext(options))
        {
            var idler = kalemler.Select(x => x.Satir.SatirId).ToList();
            var bekleyenler = await db.CekiSatirlari.AsNoTracking()
                .Where(s => idler.Contains(s.Id) && s.GridDurumuId == (int)GridDurum.Bekliyor).Select(s => s.Id).ToListAsync();
            foreach (var (satir, _) in kalemler.Where(x => bekleyenler.Contains(x.Satir.SatirId)))
                Basarili(await GridDurumAsync(options, satir, GridDurum.TamGeldi));
        }
        var sonuc = await IrsaliyeAsync(options, aracId, soforId, kalemler, kayitIdler);
        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        return sonuc.Value!.Id;
    }

    /// <summary>Mevcut irsaliyeye ek (komutun kendisi).</summary>
    private static async Task<Result<GridSeferDetayi>> EkleAsync(
        DbContextOptions<AppDbContext> options, int seferId, uint version, IEnumerable<(SatirBilgisi Satir, decimal Miktar)> kalemler,
        IEnumerable<int>? kayitIdler = null, Guid? anahtar = null, IProjeGorunurlukService? gorunurluk = null)
    {
        await using var k = new IrsaliyeKapsami(options, gorunurluk: gorunurluk);
        return await k.Handler.Handle(new GridIrsaliyeyeEkleCommand
        {
            Id = seferId, Version = version, IslemAnahtari = anahtar ?? Guid.NewGuid(),
            Kalemler = kalemler.Select(x => new GridIrsaliyeKalemi(x.Satir.SatirId, x.Miktar)).ToList(),
            KayitIdler = kayitIdler?.ToList() ?? []
        }, Ct);
    }

    /// <summary>Grid ürünler ekranının tekil sevki (sefersiz; Faz 1 öncesi gövde).</summary>
    private static async Task<Result> TekilSevkAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir, decimal miktar,
        bool kayitli = true, GridDurum durum = GridDurum.TamGeldi, decimal? gridGelen = null, decimal? trafo = null,
        ILogger<GridSevkKaydiInterceptor>? logger = null)
    {
        await using var k = new Kapsam(options, kayitli, logger);
        return await new GridDurumGuncelleCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new Lookup(), new OrtakSaha(), k.Baglam)
            .Handle(new GridDurumGuncelleCommand
            {
                CekiSatiriId = satir.SatirId, ProjeId = satir.ProjeId, YeniDurumId = (int)durum, GridGelenAdet = gridGelen,
                TrafoSevkAdet = trafo, GridSevkDurumuId = (int)GridSevkDurum.SevkEdildi, SevkMiktari = miktar
            }, Ct);
    }

    /// <summary>Grid durumu (sevksiz): mal kabul (Tam/Eksik Geldi, Trafo Sevk, Grid Kapandı) ya da Gelmedi/İptal.</summary>
    private static async Task<Result> GridDurumAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir, GridDurum durum,
        decimal? gridGelen = null, decimal? trafo = null)
    {
        await using var k = new Kapsam(options, true, null);
        return await new GridDurumGuncelleCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new Lookup(), new OrtakSaha(), k.Baglam)
            .Handle(new GridDurumGuncelleCommand
            {
                CekiSatiriId = satir.SatirId, ProjeId = satir.ProjeId, YeniDurumId = (int)durum, GridGelenAdet = gridGelen, TrafoSevkAdet = trafo
            }, Ct);
    }

    private static async Task<Result> GridSifirlaAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir)
    {
        await using var k = new Kapsam(options, true, null);
        return await new GridDurumSifirlaCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new OrtakSaha())
            .Handle(new GridDurumSifirlaCommand { CekiSatiriId = satir.SatirId, ProjeId = satir.ProjeId }, Ct);
    }

    private static async Task<Result> TopluSevkAsync(DbContextOptions<AppDbContext> options, int projeId, List<int> satirlar,
        bool kayitli = true, ILogger<GridSevkKaydiInterceptor>? logger = null)
    {
        await using var k = new Kapsam(options, kayitli, logger);
        return await new GridTopluSevkCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new Lookup(), new OrtakSaha(), k.Baglam)
            .Handle(new GridTopluSevkCommand { ProjeId = projeId, CekiSatiriIdler = satirlar }, Ct);
    }

    private static async Task<Result> UcKAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir, UcKDurum tip, decimal? adet,
        bool kayitli = true, int? kaynakSatirId = null, string? kaynakProjeNo = null, ILogger<GridSevkKaydiInterceptor>? logger = null)
    {
        await using var k = new Kapsam(options, kayitli, logger);
        return await new UcKDurumGuncelleCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new Lookup(), new OrtakSaha())
            .Handle(new UcKDurumGuncelleCommand
            {
                CekiSatiriId = satir.SatirId, SandikIcerikId = satir.IcerikId, ProjeId = satir.ProjeId, KarsilamaTipiId = (int)tip, GelenAdet = adet,
                KaynakCekiSatiriId = kaynakSatirId, KaynakHedefProjeNo = kaynakProjeNo
            }, Ct);
    }

    private static async Task<Result> UcKSifirlaAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir)
    {
        await using var k = new Kapsam(options, true, null);
        return await new UcKDurumSifirlaCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new OrtakSaha())
            .Handle(new UcKDurumSifirlaCommand { CekiSatiriId = satir.SatirId, SandikIcerikId = satir.IcerikId, ProjeId = satir.ProjeId }, Ct);
    }

    private static async Task<Result> SahaUrunGuncelleAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir, int konulan)
    {
        await using var k = new Kapsam(options, true, null);
        return await new UrunGuncelleCommandHandler(k.Uow, k.Hareket, new OrtakSaha())
            .Handle(new UrunGuncelleCommand
            {
                CekiSatiriId = satir.SatirId, SandikId = satir.SandikId, SandikIcerikId = satir.IcerikId, ProjeId = satir.ProjeId,
                KonulanAdet = konulan, KullaniciId = 7
            }, Ct);
    }

    private static async Task<Result> CekiSatirSilAsync(DbContextOptions<AppDbContext> options, List<int> satirlar)
    {
        await using var k = new Kapsam(options, true, null);
        var sonuc = await new CekiSatirlariSilCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(),
                new SahaAktarimSilmeKorumaService(k.Db), new GridSevkKaydiKapatici(k.Db, Kullanici, NullLogger<GridSevkKaydiKapatici>.Instance))
            .Handle(new CekiSatirlariSilCommand { CekiSatiriIds = satirlar }, Ct);
        return sonuc.IsSuccess ? Result.Success() : Result.Failure(sonuc.Error!.Message, sonuc.StatusCode);
    }

    /// <summary>Satırın bugünkü devam kararının parti türü (sevk komutunun bağlama yazacağı tür).</summary>
    private static async Task<GridSevkPartiTuru> DevamTuruAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir)
    {
        await using var db = new AppDbContext(options);
        return GridUcKSevkPartisiKurali.DevamSevkiniDegerlendir(await db.CekiSatirlari.AsNoTracking().SingleAsync(s => s.Id == satir.SatirId)).SevkPartiTuru;
    }

    private static async Task<List<_3K.Application.Features.GridIslemleri.DTOs.GridUrunDto>> GridUrunleriAsync(
        DbContextOptions<AppDbContext> options, int projeId, ILogger<GridSatirSeferOkuyucu>? logger = null)
    {
        await using var db = new AppDbContext(options);
        var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
        var sonuc = await new GetGridUrunlerQueryHandler(uow, new Lookup(), new OrtakSaha(),
                new GridSatirSeferOkuyucu(db, logger ?? NullLogger<GridSatirSeferOkuyucu>.Instance))
            .Handle(new GetGridUrunlerQuery { ProjeId = projeId }, Ct);
        return sonuc.Value!;
    }

    private static async Task<List<_3K.Application.Features.UcKIslemleri.DTOs.UcKUrunDto>> UcKUrunleriAsync(DbContextOptions<AppDbContext> options, int projeId)
    {
        await using var db = new AppDbContext(options);
        var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
        var sonuc = await new GetUcKUrunlerQueryHandler(uow, new Lookup(), new OrtakSaha(),
                new GridSatirSeferOkuyucu(db, NullLogger<GridSatirSeferOkuyucu>.Instance))
            .Handle(new GetUcKUrunlerQuery { ProjeId = projeId }, Ct);
        return sonuc.Value!;
    }

    private static async Task<List<GridSevkKaydi>> KayitlarAsync(DbContextOptions<AppDbContext> options, int satirId)
    {
        await using var db = new AppDbContext(options);
        return await db.GridSevkKayitlari.AsNoTracking().Where(k => k.CekiSatiriId == satirId)
            .OrderBy(k => k.PartiNo).ThenBy(k => k.Id).ToListAsync();
    }

    /// <summary>Satırın Grid hareketleri (işlem, eski/yeni değer, açıklama), tarih sırasıyla.</summary>
    private static async Task<List<(string Islem, string? Eski, string? Yeni, string? Aciklama)>> HareketlerAsync(
        DbContextOptions<AppDbContext> options, int satirId)
    {
        await using var db = new AppDbContext(options);
        var referans = satirId.ToString();
        return (await db.HareketGecmisleri.AsNoTracking()
                .Where(h => h.ReferansTipi == GridHareketSabitleri.CekiSatiriReferansi && h.ReferansId == referans)
                .OrderBy(h => h.Id)
                .Select(h => new { h.Islem, h.EskiDeger, h.YeniDeger, h.Aciklama })
                .ToListAsync())
            .Select(h => (h.Islem, h.EskiDeger, h.YeniDeger, h.Aciklama)).ToList();
    }

    /// <summary>Projenin toplu sevk hareketlerinin açıklamaları.</summary>
    private static async Task<List<string?>> TopluHareketAsync(DbContextOptions<AppDbContext> options, int projeId)
    {
        await using var db = new AppDbContext(options);
        return await db.HareketGecmisleri.AsNoTracking()
            .Where(h => h.ProjeId == projeId && h.ReferansTipi == GridHareketSabitleri.TopluSevkReferansi)
            .OrderBy(h => h.Id).Select(h => h.Aciklama).ToListAsync();
    }

    private static async Task<Sayaclar> SayaclarAsync(DbContextOptions<AppDbContext> options, int satirId)
    {
        await using var db = new AppDbContext(options);
        var s = await db.CekiSatirlari.AsNoTracking().SingleAsync(x => x.Id == satirId);
        var i = await db.SandikIcerikleri.AsNoTracking().SingleAsync(x => x.CekiSatiriId == satirId);
        return new Sayaclar(s.GridSevkMiktari, s.AktifGridSevkKarsilananMiktari, s.AktifGridSevkPartisiErkenSonuclandirildiMi,
            s.GelenMiktar, s.YenidenSevkGerekliAdet, s.GridDurumuId, s.GridSevkDurumuId, s.UcKDurumuId, s.GridGelenAdet,
            i.AktifGridSevkKarsilananMiktari ?? -1m, i.KonulanAdet);
    }

    private sealed class Lookup : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase => "?";
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }

    private sealed class SessizBildirim : ISseNotifier
    {
        public Task BroadcastApprovalUpdateAsync() => Task.CompletedTask;
        public Task SubscribeAsync(object context, int userId) => throw new NotSupportedException();
        public Task NotifyUsersAsync(IEnumerable<int> users, string name, string data = "refresh") => Task.CompletedTask;
    }

    private sealed class ToplayanLogger<T> : ILogger<T>
    {
        public ConcurrentQueue<(LogLevel Seviye, string Mesaj)> Kayitlar { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Kayitlar.Enqueue((logLevel, formatter(state, exception)));
    }
}
