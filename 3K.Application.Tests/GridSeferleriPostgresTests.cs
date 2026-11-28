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
/// Grid Nakliye Faz 2, gerçek PostgreSQL şemasıyla, gerçek Grid/3K handler'larıyla ve üretimdeki interceptor zinciriyle
/// (<c>SandikDurumOlay</c> → <c>GridSevkKaydi</c> → <c>Audit</c> → <c>ProjectLock</c>): sevk kayıtları iş commit'inden
/// SONRA ayrı bağlantıda uzlaştırılır; iş transaction'ı kayıt tablosuna dokunmaz. Kayıtlar sayaçların girdisi değildir:
/// aynı komutlar kayıt interceptor'ı olmadan koşan ikiz satırla aynı sayaçları, aynı sonucu ve aynı hareket açıklamasını
/// üretir. Eşzamanlı Grid/3K işlemlerinde bu değişiklik kaynaklı 409 olmadığı, ters sırada koşan uzlaştırmanın ve
/// kayıt tablosu yokken Grid/3K işlemlerinin bozulmadığı ölçülür. Uygulama veritabanı kullanılmaz.
/// </summary>
public sealed partial class GridSeferleriPostgresTests(ITestOutputHelper cikti)
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const int ProjeA = 500, ProjeB = 501, SahaProje = 502;
    private static readonly OrtakUser Kullanici = new(7);
    private static readonly IReadOnlyCollection<int> TumTipler = [(int)ProjeTipi.Normal, (int)ProjeTipi.Saha, (int)ProjeTipi.Yedek];

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_TekilSevk_SefersizVeIkiSefereBolunur_3KFifo_DevamPartisi_SayaclarVeHareketDegismez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var s1 = await SatirAsync(options, ProjeA, 1);
            var ikiz1 = await SatirAsync(options, ProjeB, 1);
            var s2 = await SatirAsync(options, ProjeA, 3);
            var ikiz2 = await SatirAsync(options, ProjeB, 3);
            var seferA = await SeferAcAsync(options, aracId, soforId);
            var seferB = await SeferAcAsync(options, aracId, soforId);
            var seferC = await SeferAcAsync(options, aracId, soforId);

            // (a) Sefersiz tekil sevk: bir kayıt; sayaçlar, sonuç ve hareket açıklaması kayıtsız ikizle aynı.
            var sonuc = await TekilSevkAsync(options, s1, 10m, sefer: null);
            var ikizSonuc = await TekilSevkAsync(options, ikiz1, 10m, sefer: null, kayitli: false);
            Assert.Equal((true, ikizSonuc.StatusCode), (sonuc.IsSuccess, sonuc.StatusCode));
            var a = Assert.Single(await KayitlarAsync(options, s1.SatirId));
            Assert.Equal((1, GridSevkPartiTuru.IlkSevk, 10m, 0m, GridSevkKaydiDurum.Yolda, (int?)null, "PA-500", "B-1", "1", "7"),
                (a.PartiNo, a.PartiTuru, a.Miktar, a.TeslimAlinanMiktar, a.Durum, a.GridSeferiId, a.ProjeNo, a.BarkodNo, a.SandikNo, a.CreatedBy));
            Assert.Equal(await SayaclarAsync(options, ikiz1.SatirId), await SayaclarAsync(options, s1.SatirId));
            Assert.Equal(await HareketlerAsync(options, ikiz1.SatirId), await HareketlerAsync(options, s1.SatirId));
            Assert.Empty(await KayitlarAsync(options, ikiz1.SatirId));

            // (b) 10'un 6'sı sefer A; 3K almadan 10'a düzeltme sefer B → 6 A + 4 B, aktif sevk 10 (mutlak, G-031).
            Basarili(await TekilSevkAsync(options, s2, 6m, seferA));
            Basarili(await TekilSevkAsync(options, s2, 10m, seferB));
            Basarili(await TekilSevkAsync(options, ikiz2, 6m, null, kayitli: false));
            Basarili(await TekilSevkAsync(options, ikiz2, 10m, null, kayitli: false));
            Assert.Equal([(1, 6m, (int?)seferA, GridSevkKaydiDurum.Yolda), (1, 4m, seferB, GridSevkKaydiDurum.Yolda)],
                (await KayitlarAsync(options, s2.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.GridSeferiId, k.Durum)));
            Assert.Equal(await SayaclarAsync(options, ikiz2.SatirId), await SayaclarAsync(options, s2.SatirId));
            Assert.Equal(await HareketlerAsync(options, ikiz2.SatirId), await HareketlerAsync(options, s2.SatirId));

            // Ürün listeleri satırın aktif partisinin kayıtlarını gösterir (iki liste de aynı).
            var gridListesi = await GridUrunleriAsync(options, ProjeA);
            Assert.Equal([("GS", "34 ABC 123", 6m), ("GS", "34 ABC 123", 4m)],
                gridListesi.Single(u => u.CekiSatiriId == s2.SatirId).AktifSevkSeferleri.Select(x => (x.SeferNo![..2], x.AracPlaka!, x.Miktar)));
            Assert.Equal([(int?)null], gridListesi.Single(u => u.CekiSatiriId == s1.SatirId).AktifSevkSeferleri.Select(x => x.SeferId));
            Assert.Empty((await GridUrunleriAsync(options, ProjeB)).Single(u => u.CekiSatiriId == ikiz1.SatirId).AktifSevkSeferleri);
            var uckListesi = await UcKUrunleriAsync(options, ProjeA);
            Assert.Equal([seferA, seferB], uckListesi.Single(u => u.CekiSatiriId == s2.SatirId).AktifSevkSeferleri.Select(x => x.SeferId!.Value));

            // (c) 3K Eksik Geldi 7: FIFO → A 6 Teslim Alındı, B 1/4 Eksik Teslim.
            Basarili(await UcKAsync(options, s2, UcKDurum.EksikGeldi, 7m));
            Basarili(await UcKAsync(options, ikiz2, UcKDurum.EksikGeldi, 7m, kayitli: false));
            Assert.Equal([(6m, 6m, GridSevkKaydiDurum.TeslimAlindi), (4m, 1m, GridSevkKaydiDurum.EksikTeslim)],
                (await KayitlarAsync(options, s2.SatirId)).Select(k => (k.Miktar, k.TeslimAlinanMiktar, k.Durum)));
            Assert.Equal(await SayaclarAsync(options, ikiz2.SatirId), await SayaclarAsync(options, s2.SatirId));

            // Yeniden sevk partisi sefer C: yeni parti numarası, eski parti son hâlinde kapanır.
            Basarili(await TekilSevkAsync(options, s2, 3m, seferC));
            Basarili(await TekilSevkAsync(options, ikiz2, 3m, null, kayitli: false));
            Assert.Equal(
                [(1, 6m, GridSevkKaydiDurum.TeslimAlindi, (int?)seferA, GridSevkPartiTuru.IlkSevk, true),
                 (1, 4m, GridSevkKaydiDurum.EksikTeslim, seferB, GridSevkPartiTuru.IlkSevk, true),
                 (2, 3m, GridSevkKaydiDurum.Yolda, seferC, GridSevkPartiTuru.YenidenSevk, false)],
                (await KayitlarAsync(options, s2.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.Durum, k.GridSeferiId, k.PartiTuru, k.PartiKapandi)));
            Assert.Equal(await SayaclarAsync(options, ikiz2.SatirId), await SayaclarAsync(options, s2.SatirId));
            Assert.Equal(await HareketlerAsync(options, ikiz2.SatirId), await HareketlerAsync(options, s2.SatirId));
            Assert.Equal([seferC], (await GridUrunleriAsync(options, ProjeA)).Single(u => u.CekiSatiriId == s2.SatirId)
                .AktifSevkSeferleri.Select(x => x.SeferId!.Value));

            // Sefer özetleri etkin kayıtlardandır.
            await using var db = new AppDbContext(options);
            var a1 = await SeferServisi(db).DetayAsync(seferA, TumTipler, Ct);
            Assert.Equal((1, 1, 6m, 6m, 0, 0), (a1.ProjeSayisi, a1.KalemSayisi, a1.ToplamMiktar, a1.TeslimAlinanMiktar, a1.YoldaKalemSayisi, a1.GizliKalemSayisi));
            var c1 = await SeferServisi(db).DetayAsync(seferC, TumTipler, Ct);
            var kalem = Assert.Single(c1.Kayitlar);
            Assert.Equal((s2.SatirId, "PA-500", "Adet", GridSevkPartiTuru.YenidenSevk, "Test Kullanıcısı"),
                (kalem.CekiSatiriId!.Value, kalem.ProjeNo, kalem.Birim, kalem.PartiTuru, kalem.SevkEden));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_3KTamGeldiVeSifirlama_GridGelmediIptalSifirla_SahaUrunGuncellemesiTekPartide()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var seferA = await SeferAcAsync(options, aracId, soforId);
            var s3 = await SatirAsync(options, ProjeA, 1);
            var gelmedi = await SatirAsync(options, ProjeA, 2);
            var iptal = await SatirAsync(options, ProjeA, 3);
            var sifirla = await SatirAsync(options, ProjeA, 4);
            var saha = await SatirAsync(options, SahaProje, 5);

            // (d) 3K tam geldi → Teslim Alındı; 3K sıfırla → Yolda'ya döner.
            Basarili(await TekilSevkAsync(options, s3, 10m, seferA));
            Basarili(await UcKAsync(options, s3, UcKDurum.TamGeldi, null));
            Assert.Equal([(10m, GridSevkKaydiDurum.TeslimAlindi)], (await KayitlarAsync(options, s3.SatirId)).Select(k => (k.TeslimAlinanMiktar, k.Durum)));
            Basarili(await UcKSifirlaAsync(options, s3));
            Assert.Equal([(0m, GridSevkKaydiDurum.Yolda)], (await KayitlarAsync(options, s3.SatirId)).Select(k => (k.TeslimAlinanMiktar, k.Durum)));

            // (e) Grid Gelmedi, İptal ve Grid sıfırla → karşılanmamış kayıt Geri Alındı, parti kapanır.
            foreach (var satir in new[] { gelmedi, iptal, sifirla })
                Basarili(await TekilSevkAsync(options, satir, 5m, seferA));
            Basarili(await GridDurumAsync(options, gelmedi, GridDurum.Gelmedi));
            Basarili(await GridDurumAsync(options, iptal, GridDurum.Iptal));
            Basarili(await GridSifirlaAsync(options, sifirla));
            foreach (var satir in new[] { gelmedi, iptal, sifirla })
                Assert.Equal([(5m, GridSevkKaydiDurum.GeriAlindi, true)],
                    (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Miktar, k.Durum, k.PartiKapandi)));
            await using (var db = new AppDbContext(options))
            {
                var ozet = await SeferServisi(db).DetayAsync(seferA, TumTipler, Ct);
                Assert.Equal((1, 10m, 1, 4), (ozet.KalemSayisi, ozet.ToplamMiktar, ozet.YoldaKalemSayisi, ozet.Kayitlar.Count));
            }
            // Gelmedi sonrası yeniden sevk yeni partidir (önceki parti temizlendi).
            Basarili(await TekilSevkAsync(options, gelmedi, 5m, seferA));
            Assert.Equal([(1, GridSevkKaydiDurum.GeriAlindi), (2, GridSevkKaydiDurum.Yolda)],
                (await KayitlarAsync(options, gelmedi.SatirId)).Select(k => (k.PartiNo, k.Durum)));

            // (i) Sevk dışı yol: saha ürün güncellemesi aktif sevki konulan adede çeker; ardışık iki düzenleme tek partide kalır.
            Basarili(await TekilSevkAsync(options, saha, 10m, seferA));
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

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_TopluSevk_SefersizIkizleAyni_SeferleBirdenCokProje_OlmayanSefer404_SevkDisiSeferYokSayilir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var seferB = await SeferAcAsync(options, aracId, soforId);
            var p1 = await SatirAsync(options, ProjeA, 1);
            var p2 = await SatirAsync(options, ProjeA, 2);
            var q1 = await SatirAsync(options, ProjeB, 3);
            var bekleyen = await SatirAsync(options, ProjeB, 4);
            var sefersiz = await SatirAsync(options, ProjeA, 5);
            var ikiz = await SatirAsync(options, ProjeB, 5);

            // Sefersiz toplu sevk: sonuç, sayaçlar ve toplu hareket açıklaması kayıtsız ikizle aynı.
            var sonuc = await TopluSevkAsync(options, ProjeA, [sefersiz.SatirId], null);
            var ikizSonuc = await TopluSevkAsync(options, ProjeB, [ikiz.SatirId], null, kayitli: false);
            Assert.Equal((true, ikizSonuc.StatusCode), (sonuc.IsSuccess, sonuc.StatusCode));
            Assert.Equal(await SayaclarAsync(options, ikiz.SatirId), await SayaclarAsync(options, sefersiz.SatirId));
            Assert.Equal(await TopluHareketAsync(options, ProjeB), await TopluHareketAsync(options, ProjeA));
            Assert.Equal([(10m, (int?)null)], (await KayitlarAsync(options, sefersiz.SatirId)).Select(k => (k.Miktar, k.GridSeferiId)));

            // (f) Toplu sevk aynı seferle iki projeden.
            Basarili(await TopluSevkAsync(options, ProjeA, [p1.SatirId, p2.SatirId], seferB));
            Basarili(await TopluSevkAsync(options, ProjeB, [q1.SatirId], seferB));
            foreach (var satir in new[] { p1, p2, q1 })
                Assert.Equal([(10m, (int?)seferB, GridSevkPartiTuru.IlkSevk)],
                    (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Miktar, k.GridSeferiId, k.PartiTuru)));
            GridSeferDetayi detay;
            await using (var db = new AppDbContext(options))
            {
                detay = await SeferServisi(db).DetayAsync(seferB, TumTipler, Ct);
                Assert.Equal((2, 3, 30m, 3), (detay.ProjeSayisi, detay.KalemSayisi, detay.ToplamMiktar, detay.YoldaKalemSayisi));
                Assert.Equal(["PA-500", "PA-500", "PA-501"], detay.Kayitlar.Select(k => k.ProjeNo));
                Assert.Equal((seferB, 3), (Assert.Single(await SeferServisi(db).AcikSeferlerAsync(Ct)).Id, detay.KalemSayisi));
            }

            // (g) Olmayan sefer 404; satır ve kayıtlar değişmez. Yola çıkmış sefere ek (Faz 3) ve iptal/eski sefere 409
            // GridSeferleriPostgresTests.Irsaliye testlerindedir.
            await using (var db = new AppDbContext(options))
            {
                var yolda = await SeferServisi(db).YolaCiktiAsync(seferB, detay.Version, detay.KalemSayisi, detay.ToplamMiktar, TumTipler, Ct);
                Assert.Equal((GridSeferDurum.Yolda, "Test Kullanıcısı"), (yolda.Durum, yolda.Cikaran));
            }
            var once = await SayaclarAsync(options, bekleyen.SatirId);
            await Assert.ThrowsAsync<KayitBulunamadiException>(() => TekilSevkAsync(options, bekleyen, 10m, 999_999));
            await Assert.ThrowsAsync<KayitBulunamadiException>(() => TopluSevkAsync(options, ProjeB, [bekleyen.SatirId], 999_999));
            Assert.Equal(once, await SayaclarAsync(options, bekleyen.SatirId));
            Assert.Empty(await KayitlarAsync(options, bekleyen.SatirId));

            // gridSeferiId yalnız gerçek sevkte işlenir: sevk olmayan istekte (Grid Gelmedi) yola çıkmış sefer yok sayılır.
            Basarili(await GridDurumAsync(options, bekleyen, GridDurum.Gelmedi, sefer: seferB));
            Assert.Empty(await KayitlarAsync(options, bekleyen.SatirId));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SeferKurallari_YolaCiktiIptalSurumYuk_Secenekler_ProjeTipiSiniri()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            var sahaSatiri = await SatirAsync(options, SahaProje, 2);

            int pasifAracId, kimliksizSoforId, ikinciAracId;
            await using (var db = new AppDbContext(options))
            {
                var pasifArac = new Arac { Plaka = "06XY4567", AracTipi = AracTipi.Kamyon, Aktif = false };
                var ikinciArac = new Arac { Plaka = "35KL789", AracTipi = AracTipi.Kamyon };
                var kimliksiz = new Sofor { AdSoyad = "Kimliksiz Şoför", Aktif = true };
                db.AddRange(pasifArac, ikinciArac, kimliksiz);
                await db.SaveChangesAsync();
                (pasifAracId, kimliksizSoforId, ikinciAracId) = (pasifArac.Id, kimliksiz.Id, ikinciArac.Id);
            }

            GridSeferDetayi sefer;
            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                // Sefer penceresinin seçenekleri: yalnız aktif araçlar ve aktif, kimlikli şoförler.
                var secenekler = await servis.SeceneklerAsync(Ct);
                Assert.Equal(["34 ABC 123", "35 KL 789"], secenekler.Araclar.Select(a => a.PlakaGosterim));
                Assert.Equal(["Deneme Şoför"], secenekler.Soforler.Select(s => s.AdSoyad));
                Assert.Equal((400, GridSeferKurali.AracGecersizMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.OlusturAsync(pasifAracId, soforId, null, TumTipler, Ct))));
                Assert.Equal((400, GridSeferKurali.SoforKimliksizMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.OlusturAsync(aracId, kimliksizSoforId, null, TumTipler, Ct))));
                sefer = await servis.OlusturAsync(aracId, soforId, "  ilk sefer ", TumTipler, Ct);
            }
            Assert.Equal((GridSeferKurali.SeferNo(TurkeyTime.Now.Year, 1), GridSeferDurum.Yukleniyor, "34 ABC 123", "Deneme Şoför", "ilk sefer", "Test Kullanıcısı"),
                (sefer.SeferNo, sefer.Durum, sefer.AracPlaka, sefer.SoforAdSoyad, sefer.Aciklama, sefer.Olusturan));

            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                Assert.Equal((409, GridSeferKurali.YolaCikamazBosMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.YolaCiktiAsync(sefer.Id, sefer.Version, 0, 0m, TumTipler, Ct))));
                // Araç sonradan pasife alınsa da araç/şoför değişmeden yalnız açıklama düzeltilebilir.
                await db.Araclar.Where(a => a.Id == aracId).ExecuteUpdateAsync(x => x.SetProperty(a => a.Aktif, false));
                var duzenli = await servis.GuncelleAsync(sefer.Id, aracId, soforId, "düzenlendi", sefer.Version, TumTipler, Ct);
                Assert.Equal(("düzenlendi", "34 ABC 123"), (duzenli.Aciklama, duzenli.AracPlaka));
                // Araç değişirse yenisi denetlenir.
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() =>
                    servis.GuncelleAsync(sefer.Id, pasifAracId, soforId, null, duzenli.Version, TumTipler, Ct))).StatusCode);
                await db.Araclar.Where(a => a.Id == aracId).ExecuteUpdateAsync(x => x.SetProperty(a => a.Aktif, true));
                Assert.Equal((409, NakliyeTanimKurali.KayitDegistiMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.GuncelleAsync(sefer.Id, aracId, soforId, null, sefer.Version, TumTipler, Ct))));
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() => servis.IptalAsync(sefer.Id, "kısa", duzenli.Version, TumTipler, Ct))).StatusCode);
                var aracDegisti = await servis.GuncelleAsync(sefer.Id, ikinciAracId, soforId, "düzenlendi", duzenli.Version, TumTipler, Ct);
                Assert.Equal("35 KL 789", aracDegisti.AracPlaka);
                sefer = aracDegisti;
            }

            // Proje tipi sınırı: kullanıcı yalnız Normal projelerin Grid R'sine sahipse saha kaydı detayda görünmez;
            // özet sayılar ve yola çıkış karşılaştırması araç yükünün tamamıdır.
            Basarili(await TekilSevkAsync(options, satir, 10m, sefer.Id));
            Basarili(await TekilSevkAsync(options, sahaSatiri, 4m, sefer.Id));
            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                var yalnizNormal = await servis.DetayAsync(sefer.Id, [(int)ProjeTipi.Normal], Ct);
                Assert.Equal((2, 14m, 1, 1), (yalnizNormal.KalemSayisi, yalnizNormal.ToplamMiktar, yalnizNormal.Kayitlar.Count, yalnizNormal.GizliKalemSayisi));
                Assert.Equal("PA-500", Assert.Single(yalnizNormal.Kayitlar).ProjeNo);
                Assert.Empty((await servis.ListeleAsync(new(null, null, null, "saha", null, null), [(int)ProjeTipi.Normal], Ct)).Items);
                Assert.Equal([sefer.Id], (await servis.ListeleAsync(new(null, null, null, "saha", null, null), TumTipler, Ct)).Items.Select(s => s.Id));

                // Etkin kaydı olan sefer iptal edilemez.
                Assert.Equal((409, GridSeferKurali.IptalKayitVarMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.IptalAsync(sefer.Id, "Araç arızalandı", yalnizNormal.Version, TumTipler, Ct))));
                // Ekranda görülen yük seferinkinden farklıysa (arada kalem eklendi) yola çıkılmaz.
                Assert.Equal((409, GridSeferKurali.YolaCikisUyusmazlikMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.YolaCiktiAsync(sefer.Id, yalnizNormal.Version, 1, 10m, TumTipler, Ct))));
            }

            // Kayıtlar geri alınınca iptal edilebilir; iptal edilen sefer yola çıkmaz, düzenlenmez, sevk almaz.
            Basarili(await GridSifirlaAsync(options, satir));
            Basarili(await GridSifirlaAsync(options, sahaSatiri));
            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                var guncel = await servis.DetayAsync(sefer.Id, TumTipler, Ct);
                var iptalEdilen = await servis.IptalAsync(sefer.Id, "  Araç arızalandı ", guncel.Version, TumTipler, Ct);
                Assert.Equal((GridSeferDurum.Iptal, "Araç arızalandı", 0), (iptalEdilen.Durum, iptalEdilen.IptalGerekcesi, iptalEdilen.KalemSayisi));
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => servis.YolaCiktiAsync(sefer.Id, iptalEdilen.Version, 0, 0m, TumTipler, Ct))).StatusCode);
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => servis.GuncelleAsync(sefer.Id, aracId, soforId, null, iptalEdilen.Version, TumTipler, Ct))).StatusCode);
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => servis.IptalAsync(sefer.Id, "tekrar iptal", iptalEdilen.Version, TumTipler, Ct))).StatusCode);
            }
            Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => TekilSevkAsync(options, satir, 10m, sefer.Id))).StatusCode);

            // Liste: en yeni önce, durum, tarih ve arama veritabanında; sayfalama; yola çıkış görülen yükle.
            var ikinci = await SeferAcAsync(options, aracId, soforId);
            Basarili(await TekilSevkAsync(options, satir, 10m, ikinci));
            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                Assert.Equal([ikinci, sefer.Id], (await servis.ListeleAsync(new(null, null, null, null, null, null), TumTipler, Ct)).Items.Select(s => s.Id));
                Assert.Equal([sefer.Id], (await servis.ListeleAsync(new(GridSeferDurum.Iptal, null, null, null, null, null), TumTipler, Ct)).Items.Select(s => s.Id));
                Assert.Empty((await servis.ListeleAsync(new(null, null, null, "%", null, null), TumTipler, Ct)).Items);
                var sayfa = await servis.ListeleAsync(new(null, null, null, null, 2, 1), TumTipler, Ct);
                Assert.Equal([sefer.Id], sayfa.Items.Select(s => s.Id));
                var bugun = TurkeyTime.Now.Date;
                Assert.Equal(2, (await servis.ListeleAsync(new(null, bugun, bugun, null, null, null), TumTipler, Ct)).TotalCount);
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() =>
                    servis.ListeleAsync(new(null, bugun, bugun.AddDays(-1), null, null, null), TumTipler, Ct))).StatusCode);
                var ikinciDetay = await servis.DetayAsync(ikinci, TumTipler, Ct);
                var yolda = await servis.YolaCiktiAsync(ikinci, ikinciDetay.Version, 1, 10m, TumTipler, Ct);
                Assert.Equal(GridSeferDurum.Yolda, yolda.Durum);
            }
        });
    }

    /// <summary>Devam türleri uçtan uca: Parçalı devam, Eksik tamamlama ve Transfer telafisi yeni parti numarasıyla kayda girer.</summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_DevamTurleri_ParcaliEksikTamamlamaTransferTelafi()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var seferA = await SeferAcAsync(options, aracId, soforId);
            var seferB = await SeferAcAsync(options, aracId, soforId);

            // Parçalı devam: Tam Geldi 10, ilk parti 6, 3K tam geldi → kalan 4 parçalı devamla.
            var parcali = await SatirAsync(options, ProjeA, 1);
            Basarili(await TekilSevkAsync(options, parcali, 6m, seferA));
            Basarili(await UcKAsync(options, parcali, UcKDurum.TamGeldi, null));
            Assert.Equal(GridSevkPartiTuru.ParcaliDevam, await DevamTuruAsync(options, parcali));
            Basarili(await TekilSevkAsync(options, parcali, 4m, seferB));
            Assert.Equal([(1, 6m, GridSevkKaydiDurum.TeslimAlindi, (int?)seferA, true), (2, 4m, GridSevkKaydiDurum.Yolda, seferB, false)],
                (await KayitlarAsync(options, parcali.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.Durum, k.GridSeferiId, k.PartiKapandi)));
            Assert.Equal(GridSevkPartiTuru.ParcaliDevam, (await KayitlarAsync(options, parcali.SatirId))[1].PartiTuru);

            // Eksik tamamlama: Grid Eksik Geldi 6, parti 6, 3K tam geldi → kalan 4 tamamlama partisiyle.
            var eksik = await SatirAsync(options, ProjeA, 2);
            Basarili(await TekilSevkAsync(options, eksik, 6m, seferA, durum: GridDurum.EksikGeldi, gridGelen: 6m));
            Basarili(await UcKAsync(options, eksik, UcKDurum.TamGeldi, null));
            Assert.Equal(GridSevkPartiTuru.EksikTamamlama, await DevamTuruAsync(options, eksik));
            Basarili(await TekilSevkAsync(options, eksik, 4m, seferB));
            Assert.Equal([(1, GridSevkPartiTuru.IlkSevk), (2, GridSevkPartiTuru.EksikTamamlama)],
                (await KayitlarAsync(options, eksik.SatirId)).Select(k => (k.PartiNo, k.PartiTuru)));

            // Transfer: teslim alınmış satırdan başka projeye 3 verilir. Bugünkü akış kaynağın kalanını yeniden sevk borcu
            // yapar (U-120), bu yüzden devam türü Yeniden Sevk'tir.
            var kaynak = await SatirAsync(options, ProjeA, 3);
            var hedef = await SatirAsync(options, ProjeB, 3);
            Basarili(await TekilSevkAsync(options, kaynak, 10m, seferA));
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
            Basarili(await TekilSevkAsync(options, kaynak, 3m, seferB));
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
            var seferA = await SeferAcAsync(options, aracId, soforId);
            var seferB = await SeferAcAsync(options, aracId, soforId);
            var seferK = await SeferAcAsync(options, aracId, soforId);
            var silinecek = await SatirAsync(options, ProjeA, 1);
            var kismi = await SatirAsync(options, ProjeA, 2);
            var projeSatiri = await SatirAsync(options, ProjeB, 3);

            Basarili(await TekilSevkAsync(options, silinecek, 10m, seferA));
            Basarili(await TekilSevkAsync(options, kismi, 10m, seferK));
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
                var k1 = await SeferServisi(db).DetayAsync(seferK, TumTipler, Ct);
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => SeferServisi(db).IptalAsync(seferK, "Satır silindi", k1.Version, TumTipler, Ct))).StatusCode);
            }

            Basarili(await TekilSevkAsync(options, projeSatiri, 10m, seferB));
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
                    var detay = await servis.DetayAsync(sefer, TumTipler, Ct);
                    Assert.Equal(GridSeferDurum.Iptal, (await servis.IptalAsync(sefer, "Satırlar silindi", detay.Version, TumTipler, Ct)).Durum);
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
                await db.Database.ExecuteSqlRawAsync("DROP TABLE \"GridSevkKayitlari\"");

            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();
            Basarili(await TekilSevkAsync(options, satir, 10m, null, logger: logger));
            Basarili(await UcKAsync(options, satir, UcKDurum.TamGeldi, null, logger: logger));
            Basarili(await TekilSevkAsync(options, ikiz, 10m, null, kayitli: false));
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
    /// sürerken sonraki commit: T1 (sevk 6, sefer A) commit; T2'nin ipucu yakalanır; R1 satır henüz 6 iken koşar; T2 (10'a
    /// düzeltme, sefer B) commit; R2 koşar → 6 A + 4 B (saat kullanılmaz; R1'in kaydı T2'nin yakalanmasından sonra yazılsa
    /// da fark kaybolmaz). Ters sıra: R2 önce, R1 sonra → tek kayıt 10, sefer B (kabul edilen: ters sırada sefer dağılımı
    /// son sevkin seferine yazılabilir); R1'in eskimiş ipucu ikinci parti açmaz. Tekrar çalıştırma bir şey yazmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UzlastirmaSirasi_NormalSiradaFarkKaybolmaz_TersSiradaSonSevkinSeferi_TekrarYazmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var seferA = await SeferAcAsync(options, aracId, soforId);
            var seferB = await SeferAcAsync(options, aracId, soforId);
            string baglanti;
            await using (var db = new AppDbContext(options))
                baglanti = db.Database.GetConnectionString()!;
            var bekliyor = (int)UcKDurum.Bekliyor;
            var birinci = GridSevkIpucu.Yakala(new(null, null, null, bekliyor, 0m), new(6m, 0m, false, bekliyor, 0m), GridSevkPartiTuru.IlkSevk, seferA);
            var ikinci = GridSevkIpucu.Yakala(new(6m, 0m, false, bekliyor, 0m), new(10m, 0m, false, bekliyor, 0m), GridSevkPartiTuru.IlkSevk, seferB);
            Task UzlastirAsync(int satirId, GridSevkIpucu ipucu) => GridSevkKaydiUzlastirici.UzlastirAsync(
                baglanti, new Dictionary<int, GridSevkIpucu> { [satirId] = ipucu }, Kullanici, NullLogger.Instance, Ct);

            // Normal sıra, R1 T2'den önce (T2'nin ipucu zaten yakalanmışken).
            var normal = await SatirAsync(options, ProjeA, 1);
            Basarili(await TekilSevkAsync(options, normal, 6m, null, kayitli: false));
            await UzlastirAsync(normal.SatirId, birinci);
            Basarili(await TekilSevkAsync(options, normal, 10m, null, kayitli: false));
            await UzlastirAsync(normal.SatirId, ikinci);
            Assert.Equal([(1, 6m, (int?)seferA), (1, 4m, seferB)],
                (await KayitlarAsync(options, normal.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.GridSeferiId)));

            // Ters sıra.
            var ters = await SatirAsync(options, ProjeA, 2);
            Basarili(await TekilSevkAsync(options, ters, 6m, null, kayitli: false));
            Basarili(await TekilSevkAsync(options, ters, 10m, null, kayitli: false));
            await UzlastirAsync(ters.SatirId, ikinci);
            await UzlastirAsync(ters.SatirId, birinci);
            var kayitlar = await KayitlarAsync(options, ters.SatirId);
            Assert.Equal([(1, 10m, GridSevkKaydiDurum.Yolda, (int?)seferB, false)],
                kayitlar.Select(k => (k.PartiNo, k.Miktar, k.Durum, k.GridSeferiId, k.PartiKapandi)));

            // İpuçsuz (yalnız güncel durum) tekrar: değişiklik yok.
            var surumOnce = kayitlar.Select(k => (k.Id, k.UpdatedDate)).ToList();
            await UzlastirAsync(ters.SatirId, GridSevkIpucu.Degismedi(new(10m, 0m, false, bekliyor, 0m)));
            Assert.Equal(surumOnce, (await KayitlarAsync(options, ters.SatirId)).Select(k => (k.Id, k.UpdatedDate)));
        });
    }

    /// <summary>
    /// Sevk commit'i ile uzlaştırma arasında sefer iptal edilirse kayıt sefersiz yazılır ve uyarı loglanır. Yüklenmekte
    /// olan sefere kayıt yazan uzlaştırma sefer satırına dokunur: o arada seferi okumuş eşzamanlı Serializable iptal
    /// serileştirme hatası (40001 → 409) alır, eski sürümle yapılan iptal de 409 alır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Uzlastirma_IptalEdilenSefereYazmaz_YuklenenSefereDokunur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var iptalEdilen = await SeferAcAsync(options, aracId, soforId);
            var acik = await SeferAcAsync(options, aracId, soforId);
            string baglanti;
            await using (var db = new AppDbContext(options))
                baglanti = db.Database.GetConnectionString()!;
            var bekliyor = (int)UcKDurum.Bekliyor;
            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();

            // Sevk commit edildi (uzlaştırma henüz koşmadı); bu arada sefer iptal edildi.
            var s1 = await SatirAsync(options, ProjeA, 1);
            Basarili(await TekilSevkAsync(options, s1, 10m, iptalEdilen, kayitli: false));
            await using (var db = new AppDbContext(options))
            {
                var detay = await SeferServisi(db).DetayAsync(iptalEdilen, TumTipler, Ct);
                await SeferServisi(db).IptalAsync(iptalEdilen, "Araç arızalandı", detay.Version, TumTipler, Ct);
            }
            await GridSevkKaydiUzlastirici.UzlastirAsync(baglanti, new Dictionary<int, GridSevkIpucu>
            {
                [s1.SatirId] = GridSevkIpucu.Yakala(new(null, null, null, bekliyor, 0m), new(10m, 0m, false, bekliyor, 0m), GridSevkPartiTuru.IlkSevk, iptalEdilen)
            }, Kullanici, logger, Ct);
            Assert.Equal([(10m, (int?)null)], (await KayitlarAsync(options, s1.SatirId)).Select(k => (k.Miktar, k.GridSeferiId)));
            Assert.Single(logger.Kayitlar, k => k.Seviye == LogLevel.Warning);

            // Yüklenmekte olan sefer: iptal işlemi seferi ve kayıtları okumuşken uzlaştırma kayıt yazar.
            var s2 = await SatirAsync(options, ProjeA, 2);
            Basarili(await TekilSevkAsync(options, s2, 10m, acik, kayitli: false));
            uint eskiSurum;
            await using (var iptal = new AppDbContext(options))
            {
                await using var transaction = await iptal.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                var sefer = await iptal.GridSeferleri.SingleAsync(x => x.Id == acik);
                eskiSurum = sefer.Version;
                Assert.False(await iptal.GridSevkKayitlari.AnyAsync(k => k.GridSeferiId == acik && k.Durum != GridSevkKaydiDurum.GeriAlindi));

                await GridSevkKaydiUzlastirici.UzlastirAsync(baglanti, new Dictionary<int, GridSevkIpucu>
                {
                    [s2.SatirId] = GridSevkIpucu.Yakala(new(null, null, null, bekliyor, 0m), new(10m, 0m, false, bekliyor, 0m), GridSevkPartiTuru.IlkSevk, acik)
                }, Kullanici, logger, Ct);

                sefer.Durum = GridSeferDurum.Iptal;
                // Uygulamada UnitOfWork bunu ConcurrencyConflictException'a (409) çevirir.
                var hata = await Assert.ThrowsAnyAsync<Exception>(() => iptal.SaveChangesAsync());
                Assert.True(UnitOfWork.IsTransactionConcurrencyConflict(hata) || hata is DbUpdateConcurrencyException, hata.ToString());
            }
            await using (var db = new AppDbContext(options))
            {
                Assert.Equal([(10m, (int?)acik)], (await KayitlarAsync(options, s2.SatirId)).Select(k => (k.Miktar, k.GridSeferiId)));
                var sefer = await db.GridSeferleri.AsNoTracking().SingleAsync(x => x.Id == acik);
                Assert.Equal(GridSeferDurum.Yukleniyor, sefer.Durum);
                Assert.NotEqual(eskiSurum, sefer.Version);
                // Ekranda kalmış eski sürümle iptal de 409 (yük değişti).
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() =>
                    SeferServisi(db).IptalAsync(acik, "Araç arızalandı", eskiSurum, TumTipler, Ct))).StatusCode);
            }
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
    /// Ölçüm: aynı projede farklı satırlarda iki eşzamanlı Serializable Grid/3K işlemi (Grid tekil sevk + 3K tam geldi;
    /// iki Grid sevki; aynı açık sefere tekil + toplu seferli sevk; Faz 3: aynı yola çıkmış sefere irsaliyeye ek olarak
    /// tekil + toplu sevk), her çift 20 tur; planlayıcının sıralı taraması açık
    /// (küçük test tablosu) ve kapalı (büyük tablodaki indeks taramasına yakın) iki ayrı koşu. Kayıt interceptor'ı kapalıyken
    /// (taban çizgisi) ve açıkken 409 sayıları karşılaştırılır. Belirlenimci kanıt: kayıt açıkken hiçbir iş
    /// transaction'ı kayıt tablosuna komut göndermez; uzlaştırma hatası yoktur ve başarılı her sevkin kaydı yazılmıştır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Olcum_EsZamanliGridVe3KIslemleri_KayitKaynakli409Yok()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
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
            string[] ciftler = ["GridSevk+3KTamGeldi", "GridSevk+GridSevk", "AyniSefereTekil+Toplu", "YoldaSefereTekil+Toplu"];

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
                        // Uzlaştırma hatası yok; başarılı her Grid sevkinin kaydı yazılmış.
                        Assert.DoesNotContain(logger.Kayitlar, k => k.Seviye == LogLevel.Error);
                        foreach (var satirId in basariliSevkler)
                            Assert.Equal(10m, (await KayitlarAsync(planOptions, satirId)).Where(GridSevkKaydiKurali.Etkin).Sum(k => k.Miktar));
                        // Yola çıkmış sefere yazılan kayıtlar irsaliye eki olarak işaretlidir.
                        await using var kontrol = new AppDbContext(planOptions);
                        Assert.All(await kontrol.GridSevkKayitlari.AsNoTracking().Where(k => k.GridSeferi != null && k.GridSeferi.Durum == GridSeferDurum.Yolda).ToListAsync(),
                            k => Assert.True(k.IrsaliyeSonrasiEklendi));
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
                int? sefer = null;
                if (cift == "GridSevk+3KTamGeldi")
                    Basarili(await TekilSevkAsync(planOptions, y, 10m, null, kayitli: kayitli, logger: logger));
                if (cift is "AyniSefereTekil+Toplu" or "YoldaSefereTekil+Toplu")
                    sefer = await SeferAcAsync(planOptions, aracId, soforId);
                if (cift == "YoldaSefereTekil+Toplu")
                {
                    // Kesilmiş irsaliyeli sefer (taban turunda kayıt olmadığı için yola çıkış doğrudan kurulur).
                    await using var db = new AppDbContext(planOptions);
                    var simdi = TurkeyTime.Now;
                    await db.GridSeferleri.Where(s => s.Id == sefer).ExecuteUpdateAsync(u => u
                        .SetProperty(s => s.Durum, GridSeferDurum.Yolda).SetProperty(s => s.CikisTarihi, simdi)
                        .SetProperty(s => s.IrsaliyeNo, $"IRS-1999-{sefer:D6}").SetProperty(s => s.IrsaliyeTarihi, simdi));
                }
                bool? ekOnayi = cift == "YoldaSefereTekil+Toplu" ? true : null;

                Func<Task<Result>> ilk = () => TekilSevkAsync(planOptions, x, 10m, sefer, kayitli: kayitli, logger: logger, ekOnayi: ekOnayi);
                Func<Task<Result>> ikinci = cift switch
                {
                    "GridSevk+3KTamGeldi" => () => UcKAsync(planOptions, y, UcKDurum.TamGeldi, null, kayitli: kayitli, logger: logger),
                    "GridSevk+GridSevk" => () => TekilSevkAsync(planOptions, y, 10m, null, kayitli: kayitli, logger: logger),
                    _ => () => TopluSevkAsync(planOptions, ProjeA, [y.SatirId], sefer, kayitli: kayitli, logger: logger, ekOnayi: ekOnayi)
                };
                var kodlar = await Task.WhenAll(HataKoduAsync(ilk), HataKoduAsync(ikinci));
                if (cift == "YoldaSefereTekil+Toplu" && kayitli)
                {
                    // Aynı yola çıkmış sefere eşzamanlı iki ek: her başarılı sevkin uzlaştırması revizyonu bir artırır;
                    // kayıp güncelleme yok (iki başarılıda tam +2).
                    await using var db = new AppDbContext(planOptions);
                    Assert.Equal(kodlar.Count(k => k is null), (await db.GridSeferleri.AsNoTracking().SingleAsync(s => s.Id == sefer)).IrsaliyeRevizyonNo);
                }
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

    private static async Task<int> SeferAcAsync(DbContextOptions<AppDbContext> options, int aracId, int soforId)
    {
        await using var db = new AppDbContext(options);
        return (await SeferServisi(db).OlusturAsync(aracId, soforId, null, TumTipler, Ct)).Id;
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
            var durum = new GridSevkBaglamDurumu();
            var zincir = new List<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor> { new SandikDurumOlayInterceptor(Kullanici) };
            if (kayitli)
                zincir.Add(new GridSevkKaydiInterceptor(durum, Kullanici, logger ?? NullLogger<GridSevkKaydiInterceptor>.Instance));
            zincir.Add(new AuditInterceptor(Kullanici));
            zincir.Add(new ProjectLockInterceptor());
            if (kayitli)
                zincir.Add(new IsTransactionSqlDenetimi());
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(zincir).Options);
            Uow = new UnitOfWork(Db, NullLogger<UnitOfWork>.Instance);
            Baglam = new GridSevkBaglami(Db, durum);
            Hareket = new HareketService(Uow, Db);
        }

        public AppDbContext Db { get; }
        public UnitOfWork Uow { get; }
        public IGridSevkBaglami Baglam { get; }
        public HareketService Hareket { get; }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private static async Task<Result> TekilSevkAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir, decimal miktar, int? sefer,
        bool kayitli = true, GridDurum durum = GridDurum.TamGeldi, decimal? gridGelen = null, ILogger<GridSevkKaydiInterceptor>? logger = null,
        bool? ekOnayi = null)
    {
        await using var k = new Kapsam(options, kayitli, logger);
        return await new GridDurumGuncelleCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new Lookup(), new OrtakSaha(), k.Baglam)
            .Handle(new GridDurumGuncelleCommand
            {
                CekiSatiriId = satir.SatirId, ProjeId = satir.ProjeId, YeniDurumId = (int)durum, GridGelenAdet = gridGelen,
                GridSevkDurumuId = (int)GridSevkDurum.SevkEdildi, SevkMiktari = miktar, GridSeferiId = sefer, IrsaliyeyeEkOnayi = ekOnayi
            }, Ct);
    }

    private static async Task<Result> GridDurumAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir, GridDurum durum, int? sefer = null)
    {
        await using var k = new Kapsam(options, true, null);
        return await new GridDurumGuncelleCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new Lookup(), new OrtakSaha(), k.Baglam)
            .Handle(new GridDurumGuncelleCommand { CekiSatiriId = satir.SatirId, ProjeId = satir.ProjeId, YeniDurumId = (int)durum, GridSeferiId = sefer }, Ct);
    }

    private static async Task<Result> GridSifirlaAsync(DbContextOptions<AppDbContext> options, SatirBilgisi satir)
    {
        await using var k = new Kapsam(options, true, null);
        return await new GridDurumSifirlaCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new OrtakSaha())
            .Handle(new GridDurumSifirlaCommand { CekiSatiriId = satir.SatirId, ProjeId = satir.ProjeId }, Ct);
    }

    private static async Task<Result> TopluSevkAsync(DbContextOptions<AppDbContext> options, int projeId, List<int> satirlar, int? sefer,
        bool kayitli = true, ILogger<GridSevkKaydiInterceptor>? logger = null, bool? ekOnayi = null)
    {
        await using var k = new Kapsam(options, kayitli, logger);
        return await new GridTopluSevkCommandHandler(k.Uow, Kullanici, new DurumHesaplaService(), k.Hareket, new Lookup(), new OrtakSaha(), k.Baglam)
            .Handle(new GridTopluSevkCommand { ProjeId = projeId, CekiSatiriIdler = satirlar, GridSeferiId = sefer, IrsaliyeyeEkOnayi = ekOnayi }, Ct);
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
