using System.Text;
using ClosedXML.Excel;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Behaviors;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K.Core.Constants;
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
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// Grid Nakliye Faz 5 (sefer = irsaliye, Grid Sahası'ndan), gerçek PostgreSQL şemasıyla: çok projeli irsaliye (tam, kısmi,
/// Eksik Geldi, Trafo, ondalık, irsaliyesiz kaydın bağlanması), satır bazında engel listesiyle hepsi ya da hiçbiri, tekrar
/// anahtarı, mevcut irsaliyeye ek (revizyon, eklendiği revizyon, 30 gün, iptal, sürüm), kayıtların komut transaction'ında tek
/// kez yazılması (commit sonrası uzlaştırma çakışmaz), Grid Sahası okuması, irsaliye Excel'i, yetki (sefer W ve tipin Grid
/// W'si) ve belgeler (irsaliye TC'si, sefer raporu, dönem raporu). Veriler uydurmadır; uygulama veritabanı kullanılmaz.
/// </summary>
public sealed partial class GridSeferleriPostgresTests
{
    /// <summary>Uydurma, denetim haneleri geçerli TC kimlik numarası (gerçek kişiye ait değildir).</summary>
    private const string OrnekTc = "10000000146";

    private static readonly SoforKimlikKoruyucu Koruyucu = new(new EphemeralDataProtectionProvider());

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IrsaliyeOlustur_CokProjeliKismiEksikTrafoOndalikBaglama_EngeldeHicbirSeyYazilmaz_TekrarAnahtari()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var yil = TurkeyTime.Now.Year;
            var tam = await SatirAsync(options, ProjeA, 1);
            var kismi = await SatirAsync(options, ProjeB, 2);
            var trafo = await SatirAsync(options, ProjeA, 3);
            var saha = await SatirAsync(options, SahaProje, 4);
            var bagli = await SatirAsync(options, ProjeA, 5);
            var sevkli = await SatirAsync(options, ProjeA, 6);
            var kapandi = await SatirAsync(options, ProjeA, 7);
            var ondalik = await SatirAsync(options, ProjeA, 8);
            var (tamIkiz, kismiIkiz, trafoIkiz) = (await SatirAsync(options, ProjeB, 1), await SatirAsync(options, ProjeA, 2), await SatirAsync(options, ProjeB, 3));
            foreach (var s in new[] { tam, saha, bagli, sevkli, kapandi, ondalik, tamIkiz })
                Basarili(await GridDurumAsync(options, s, GridDurum.TamGeldi));
            Basarili(await GridDurumAsync(options, kismi, GridDurum.EksikGeldi, gridGelen: 6m));
            Basarili(await GridDurumAsync(options, kismiIkiz, GridDurum.EksikGeldi, gridGelen: 6m));
            Basarili(await GridDurumAsync(options, trafo, GridDurum.TrafoSevk, gridGelen: 7m, trafo: 3m));
            Basarili(await GridDurumAsync(options, trafoIkiz, GridDurum.TrafoSevk, gridGelen: 7m, trafo: 3m));
            Basarili(await GridDurumAsync(options, kapandi, GridDurum.GridKapandi));
            // Trafo Sevk mal kabulü sandığı kapattı (G-030); sandıklar yeniden açık: tekil sevk Trafo'da sandığı yine kapatır,
            // irsaliye kalemi kapatmaz (satırın Grid durumu değişmez, yalnız sevk edilir).
            await using (var db = new AppDbContext(options))
                await db.Sandiklar.Where(s => s.Id == trafo.SandikId || s.Id == trafoIkiz.SandikId)
                    .ExecuteUpdateAsync(x => x.SetProperty(s => s.DurumId, (int)SandikDurum.Hazirlaniyor));
            // Grid ürünler ekranından irsaliyesiz sevk (sefersiz kayıt).
            Basarili(await TekilSevkAsync(options, bagli, 10m));
            var bagliKaydi = Assert.Single(await KayitlarAsync(options, bagli.SatirId)).Id;
            // Sevk edilmiş sandıktaki ürün (G-013).
            await using (var db = new AppDbContext(options))
                await db.Sandiklar.Where(s => s.Id == sevkli.SandikId).ExecuteUpdateAsync(x => x.SetProperty(s => s.DurumId, (int)SandikDurum.Sevkedildi));

            // Engel: fazla miktar (Eksik Geldi 6'dan 7), sevkli sandık, Grid Kapandı, olmayan kayıt. Hiçbir şey yazılmaz.
            var hareketOnce = await HareketlerAsync(options, tam.SatirId);
            var tamOnce = await SayaclarAsync(options, tam.SatirId);
            var red = await IrsaliyeAsync(options, aracId, soforId, [(tam, 10m), (kismi, 7m), (sevkli, 10m), (kapandi, 10m)], [bagliKaydi, 999_999]);
            Assert.Equal((false, 409, GridIrsaliyeKurali.EngelMesaji), (red.IsSuccess, red.StatusCode, red.Error!.Message));
            var engeller = Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(red.Error.Issues).ToList();
            Assert.Equal(
                [((int?)kismi.SatirId, (int?)null, GridIrsaliyeGirebilirKurali.FazlaMiktarMesaji(6m)),
                 (sevkli.SatirId, null, GridIrsaliyeGirebilirKurali.SevkliSandikMesaji),
                 (kapandi.SatirId, null, GridIrsaliyeGirebilirKurali.GridDurumuMesaji),
                 (null, 999_999, GridIrsaliyeKurali.KayitBulunamadiMesaji)],
                engeller.Select(e => (e.CekiSatiriId, e.KayitId, e.Mesaj)).OrderBy(x => x.Item2 ?? 0).ThenBy(x => x.Item1));
            Assert.Equal(tamOnce, await SayaclarAsync(options, tam.SatirId));
            Assert.Equal(hareketOnce, await HareketlerAsync(options, tam.SatirId));
            Assert.Empty(await KayitlarAsync(options, tam.SatirId));
            Assert.Null(Assert.Single(await KayitlarAsync(options, bagli.SatirId)).GridSeferiId);
            Assert.Equal(0, await SeferSayisiAsync(options));

            // Başarılı irsaliye: üç proje (normal, normal, saha), tam / kısmi Eksik Geldi / Trafo / ondalık ve bağlanan kayıt.
            var anahtar = Guid.NewGuid();
            var kalemler = new (SatirBilgisi, decimal)[] { (tam, 10m), (kismi, 4m), (trafo, 7m), (saha, 10m), (ondalik, 2.5m) };
            var sonuc = await IrsaliyeAsync(options, aracId, soforId, kalemler, [bagliKaydi], anahtar, "Sabah seferi");
            Basarili(sonuc);
            var sefer = sonuc.Value!;
            Assert.Equal((GridIrsaliyeKurali.IrsaliyeNo(yil, 1), GridSeferDurum.Yolda, 0, 3, 6, 43.5m, "Sabah seferi"),
                (sefer.IrsaliyeNo, sefer.Durum, sefer.IrsaliyeRevizyonNo, sefer.ProjeSayisi, sefer.KalemSayisi, sefer.ToplamMiktar, sefer.Aciklama));
            foreach (var (satir, miktar) in kalemler.Append((bagli, 10m)))
                Assert.Equal([(miktar, (int?)sefer.Id, (int?)0, false)],
                    (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Miktar, k.GridSeferiId, k.EklendigiRevizyonNo, k.IrsaliyeSonrasiEklendi)));
            Assert.Equal(2.5m, (await SayaclarAsync(options, ondalik.SatirId)).GridSevkMiktari);
            // Sayaçlar ve hareket açıklaması aynı miktarları tekil Grid sevkiyle alan ikizle aynı (Grid/3K kuralları değişmez).
            Basarili(await TekilSevkAsync(options, tamIkiz, 10m));
            Basarili(await TekilSevkAsync(options, kismiIkiz, 4m, durum: GridDurum.EksikGeldi, gridGelen: 6m));
            Basarili(await TekilSevkAsync(options, trafoIkiz, 7m, durum: GridDurum.TrafoSevk, gridGelen: 7m, trafo: 3m));
            foreach (var (satir, ikiz) in new[] { (tam, tamIkiz), (kismi, kismiIkiz), (trafo, trafoIkiz) })
            {
                Assert.Equal(await SayaclarAsync(options, ikiz.SatirId), await SayaclarAsync(options, satir.SatirId));
                Assert.Equal(await HareketlerAsync(options, ikiz.SatirId), await HareketlerAsync(options, satir.SatirId));
            }
            await using (var db = new AppDbContext(options))
            {
                var durumlar = await db.Sandiklar.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.DurumId);
                Assert.Equal(((int)SandikDurum.Hazirlaniyor, (int)SandikDurum.Kapandi), (durumlar[trafo.SandikId], durumlar[trafoIkiz.SandikId]));
            }

            // Tekrar anahtarı: aynı gövde ikinci sefer açmaz (aynı sefer döner, kayıtlar değişmez); farklı gövde 409.
            var kayitSayisi = (await TumKayitlarAsync(options)).Count;
            var tekrar = await IrsaliyeAsync(options, aracId, soforId, kalemler, [bagliKaydi], anahtar, "Sabah seferi");
            Assert.Equal((true, sefer.Id), (tekrar.IsSuccess, tekrar.Value!.Id));
            Assert.Equal((1, kayitSayisi), (await SeferSayisiAsync(options), (await TumKayitlarAsync(options)).Count));
            var farkli = await IrsaliyeAsync(options, aracId, soforId, [(tam, 9m)], null, anahtar);
            Assert.Equal((409, GridIrsaliyeKurali.TekrarFarkliMesaji), (farkli.StatusCode, farkli.Error!.Message));

            // Kısmi satırın kalanı (6 − 4 = 2) aynı partiye ikinci irsaliyeyle (mutlak 6); bağlı kayıt ikinci kez bağlanmaz.
            var ikinci = await IrsaliyeIdAsync(options, aracId, soforId, (kismi, 2m));
            Assert.Equal([(4m, (int?)sefer.Id), (2m, ikinci)], (await KayitlarAsync(options, kismi.SatirId)).Select(k => (k.Miktar, k.GridSeferiId)));
            Assert.Equal(6m, (await SayaclarAsync(options, kismi.SatirId)).GridSevkMiktari);
            var bagliTekrar = await IrsaliyeAsync(options, aracId, soforId, [], [bagliKaydi]);
            Assert.Equal((409, GridIrsaliyeKurali.KayitBaglanmisMesaji),
                (bagliTekrar.StatusCode, Assert.Single(Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(bagliTekrar.Error!.Issues)).Mesaj));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IrsaliyeyeEk_RevizyonVeEklendigiRevizyon_TekrarSurum_OtuzGun_Iptal_Eklenebilirler_Excel()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var s1 = await SatirAsync(options, ProjeA, 1);
            var s2 = await SatirAsync(options, ProjeA, 2);
            var s3 = await SatirAsync(options, ProjeA, 3);
            var s4 = await SatirAsync(options, ProjeA, 4);
            var s5 = await SatirAsync(options, ProjeA, 5);
            var seferId = await IrsaliyeIdAsync(options, aracId, soforId, (s1, 10m));
            var ilk = await DetayAsync(options, seferId);
            foreach (var s in new[] { s2, s4, s5 })
                Basarili(await GridDurumAsync(options, s, GridDurum.TamGeldi));
            Basarili(await TekilSevkAsync(options, s3, 10m));
            var s3Kaydi = Assert.Single(await KayitlarAsync(options, s3.SatirId)).Id;

            // Ek: yeni sevk ve irsaliyesiz kayıt; numara aynı, revizyon 1; eklenenler sonradan eklendi ve eklendiği revizyon 1.
            var anahtar = Guid.NewGuid();
            var ek = await EkleAsync(options, seferId, ilk.Version, [(s2, 10m)], [s3Kaydi], anahtar);
            Basarili(ek);
            Assert.Equal((ilk.IrsaliyeNo, 1, 3), (ek.Value!.IrsaliyeNo, ek.Value.IrsaliyeRevizyonNo, ek.Value.KalemSayisi));
            foreach (var satir in new[] { s2, s3 })
            {
                var kayit = Assert.Single(await KayitlarAsync(options, satir.SatirId));
                Assert.Equal(((int?)seferId, true, (int?)1, (int?)7), (kayit.GridSeferiId, kayit.IrsaliyeSonrasiEklendi, kayit.EklendigiRevizyonNo, kayit.SefereEkleyenKullaniciId));
                Assert.NotNull(kayit.SefereEklenmeTarihi);
            }
            Assert.Equal((int?)0, Assert.Single(await KayitlarAsync(options, s1.SatirId)).EklendigiRevizyonNo);
            // Tekrar: aynı anahtar ve gövde ikinci kez eklemez (revizyon 1 kalır).
            var tekrar = await EkleAsync(options, seferId, ilk.Version, [(s2, 10m)], [s3Kaydi], anahtar);
            Assert.Equal((true, 1), (tekrar.IsSuccess, tekrar.Value!.IrsaliyeRevizyonNo));
            await using (var db = new AppDbContext(options))
                Assert.Equal([(seferId, 1)], (await db.GridIrsaliyeEkleri.AsNoTracking().ToListAsync()).Select(e => (e.GridSeferiId, e.RevizyonNo)));

            // Eskimiş sürüm (ek revizyonu sürümü değiştirdi) 409; satır değişmez.
            var s4Once = await SayaclarAsync(options, s4.SatirId);
            Assert.Equal((409, NakliyeTanimKurali.KayitDegistiMesaji),
                Hata(await Assert.ThrowsAsync<IsKuraliException>(() => EkleAsync(options, seferId, ilk.Version, [(s4, 10m)]))));
            Assert.Equal(s4Once, await SayaclarAsync(options, s4.SatirId));
            Assert.Empty(await KayitlarAsync(options, s4.SatirId));
            // İkinci ek: revizyon 2.
            var ikinciEk = await EkleAsync(options, seferId, ek.Value.Version, [(s4, 10m)]);
            Assert.Equal(2, ikinciEk.Value!.IrsaliyeRevizyonNo);
            // Ek kalemi olan revizyonlar (artan): "Rev. N ekleri" Excel'i yalnız bunlar için alınır.
            Assert.Equal([1, 2], ikinciEk.Value.EkRevizyonlari);
            Assert.Empty(ilk.EkRevizyonlari);
            Assert.Equal((int?)2, Assert.Single(await KayitlarAsync(options, s4.SatirId)).EklendigiRevizyonNo);

            // Eklenebilir seferler: ek süresi içindeki yola çıkmış seferler, en yeni çıkış önce.
            var ikinciSefer = await IrsaliyeIdAsync(options, aracId, soforId, (s5, 3m));
            await using (var db = new AppDbContext(options))
            {
                var liste = await SeferServisi(db).EklenebilirSeferlerAsync(ProjeGorunurlukKapsami.Tumu,Ct);
                Assert.Equal([(ikinciSefer, 0), (seferId, 2)], liste.Select(s => (s.Id, s.IrsaliyeRevizyonNo)));
                Assert.Equal(("34 ABC 123", "Deneme Şoför"), (liste[1].AracPlaka, liste[1].SoforAdSoyad));
            }

            // İrsaliye kalemleri Excel'i: tümü (4 kalem, sandık sırası) ve "Rev. 1 ekleri" (2 kalem); olmayan revizyon 404.
            await using (var db = new AppDbContext(options))
            {
                var handler = new GridSeferRaporQueryHandlers(RaporServisi(db, NullLogger<GridSeferRaporService>.Instance),
                    new GridSeferRaporDosyaService(), OrtakRoller.TumIzinler(), Kullanici, SabitGorunurluk.Tumu);
                var tumu = (await handler.Handle(new GridIrsaliyeExcelQuery { Id = seferId }, Ct)).Value!;
                Assert.Matches($"^Irsaliye_Kalemleri_{ilk.IrsaliyeNo}_[0-9]{{8}}_[0-9]{{6}}\\.xlsx$", tumu.DosyaAdi);
                Assert.Equal(["PA-500 Ürün 1", "PA-500 Ürün 2", "PA-500 Ürün 3", "PA-500 Ürün 4"], ExcelMallari(tumu.Icerik));
                var rev1 = (await handler.Handle(new GridIrsaliyeExcelQuery { Id = seferId, Revizyon = 1 }, Ct)).Value!;
                Assert.StartsWith($"Irsaliye_Kalemleri_{ilk.IrsaliyeNo}_Rev1_", rev1.DosyaAdi);
                Assert.Equal(["PA-500 Ürün 2", "PA-500 Ürün 3"], ExcelMallari(rev1.Icerik));
                await Assert.ThrowsAsync<KayitBulunamadiException>(() => handler.Handle(new GridIrsaliyeExcelQuery { Id = seferId, Revizyon = 3 }, Ct));
                // Görünmeyen tipte kalem varsa eksik irsaliye üretilmez (409).
                var sinirli = new GridSeferRaporQueryHandlers(RaporServisi(db, NullLogger<GridSeferRaporService>.Instance),
                    new GridSeferRaporDosyaService(), OrtakRoller.Yalniz(YetkiKodlari.Saha.GridModulu), Kullanici, SabitGorunurluk.Tumu);
                Assert.Equal((409, GridIrsaliyeKurali.GizliKalemExcelMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => sinirli.Handle(new GridIrsaliyeExcelQuery { Id = seferId }, Ct))));
            }

            // 30 günden eski irsaliyeye ek yok (409); listeden de düşer; satır değişmez.
            await using (var db = new AppDbContext(options))
                await db.GridSeferleri.Where(s => s.Id == seferId).ExecuteUpdateAsync(x => x.SetProperty(s => s.CikisTarihi, TurkeyTime.Now.AddDays(-30).AddMinutes(-5)));
            var eski = await DetayAsync(options, seferId);
            var s6 = await SatirAsync(options, ProjeA, 6);
            Basarili(await GridDurumAsync(options, s6, GridDurum.TamGeldi));
            var s6Once = await SayaclarAsync(options, s6.SatirId);
            Assert.Equal((409, GridIrsaliyeKurali.IrsaliyeEskiMesaji),
                Hata(await Assert.ThrowsAsync<IsKuraliException>(() => EkleAsync(options, seferId, eski.Version, [(s6, 10m)]))));
            Assert.Equal(s6Once, await SayaclarAsync(options, s6.SatirId));
            Assert.Equal(2, (await DetayAsync(options, seferId)).IrsaliyeRevizyonNo);
            await using (var db = new AppDbContext(options))
                Assert.Equal([ikinciSefer], (await SeferServisi(db).EklenebilirSeferlerAsync(ProjeGorunurlukKapsami.Tumu,Ct)).Select(s => s.Id));
            // Olmayan sefer 404.
            var olmayan = await Assert.ThrowsAsync<KayitBulunamadiException>(() => EkleAsync(options, 999_999, 1, [(s6, 10m)]));

            // Y-21: kapsamında hiç kalemi olmayan sefer sınırlı kullanıcı için yoktur. Yanlış sürümle bile var olmayanla aynı
            // 404 döner (sürüm karşılaştırmasından önce denetlenir; görünmeyen seferin varlığı ve sürümü sızmaz) ve revizyon
            // değişmez. Bütün projeleri gören kullanıcıya aynı istek 409'dur.
            var gorunmeyen = await Assert.ThrowsAsync<KayitBulunamadiException>(() =>
                EkleAsync(options, seferId, eski.Version + 1, [(s6, 10m)], gorunurluk: SabitGorunurluk.Mudur(999_999)));
            Assert.Equal(olmayan.Message, gorunmeyen.Message);
            Assert.Equal(409, Hata(await Assert.ThrowsAsync<IsKuraliException>(() =>
                EkleAsync(options, seferId, eski.Version + 1, [(s6, 10m)]))).Status);
            Assert.Equal(s6Once, await SayaclarAsync(options, s6.SatirId));
            Assert.Equal(2, (await DetayAsync(options, seferId)).IrsaliyeRevizyonNo);
        });
    }

    /// <summary>
    /// Kayıtlar irsaliye komutunun transaction'ında tek kez yazılır; commit sonrası uzlaştırma (interceptor'ın kuyruğa
    /// koyduğu) aynı satırları tutarlı bulur ve hiçbir şey yazmaz; elle tekrar çalıştırılsa da yazmaz. Aynı açık partide
    /// irsaliyesiz kayıt varken ek yalnız farkı irsaliyeye yazar; kaydı olmayan eski (Faz 2 öncesi) açık partide önceki yük
    /// sefersiz kayda alınır, irsaliyeye yalnız eklenen girer.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IrsaliyeKayitlari_IslemdeTekKezYazilir_UzlastiriciylaCakismaz_EskiPartiAyrilir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var tam = await SatirAsync(options, ProjeA, 1);
            var sefersizli = await SatirAsync(options, ProjeA, 2);
            var eskiParti = await SatirAsync(options, ProjeA, 3);
            Basarili(await GridDurumAsync(options, tam, GridDurum.TamGeldi));
            Basarili(await GridDurumAsync(options, sefersizli, GridDurum.TamGeldi));
            Basarili(await TekilSevkAsync(options, sefersizli, 6m));
            Basarili(await GridDurumAsync(options, eskiParti, GridDurum.TamGeldi));
            // Özellik öncesi açık parti: 5 yolda, kaydı yok.
            await using (var db = new AppDbContext(options))
                await db.CekiSatirlari.Where(s => s.Id == eskiParti.SatirId).ExecuteUpdateAsync(x => x
                    .SetProperty(s => s.GridSevkMiktari, 5m).SetProperty(s => s.GridSevkDurumuId, (int)GridSevkDurum.SevkEdildi)
                    .SetProperty(s => s.AktifGridSevkKarsilananMiktari, 0m).SetProperty(s => s.AktifGridSevkPartisiErkenSonuclandirildiMi, false));

            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();
            var sonuc = await IrsaliyeAsync(options, aracId, soforId, [(tam, 10m), (sefersizli, 4m), (eskiParti, 5m)], logger: logger);
            Basarili(sonuc);
            var sefer = sonuc.Value!.Id;
            Assert.DoesNotContain(logger.Kayitlar, k => k.Seviye >= LogLevel.Warning);
            Assert.Equal([(10m, (int?)sefer)], (await KayitlarAsync(options, tam.SatirId)).Select(k => (k.Miktar, k.GridSeferiId)));
            Assert.Equal([(6m, (int?)null, (int?)null), (4m, sefer, 0)],
                (await KayitlarAsync(options, sefersizli.SatirId)).Select(k => (k.Miktar, k.GridSeferiId, k.EklendigiRevizyonNo)));
            Assert.Equal([(1, 5m, (int?)null, GridSevkPartiTuru.IlkSevk), (1, 5m, sefer, GridSevkPartiTuru.IlkSevk)],
                (await KayitlarAsync(options, eskiParti.SatirId)).Select(k => (k.PartiNo, k.Miktar, k.GridSeferiId, k.PartiTuru)));
            Assert.Equal(10m, (await SayaclarAsync(options, eskiParti.SatirId)).GridSevkMiktari);
            Assert.Equal((3, 19m), ((await DetayAsync(options, sefer)).KalemSayisi, (await DetayAsync(options, sefer)).ToplamMiktar));

            // Commit sonrası uzlaştırma hiçbir kaydı değiştirmedi (güncelleme tarihi yok); elle tekrar da değiştirmez.
            var kayitlar = await TumKayitlarAsync(options);
            Assert.All(kayitlar.Where(k => k.GridSeferiId == sefer), k => Assert.Null(k.UpdatedDate));
            var once = kayitlar.Select(k => (k.Id, k.Miktar, k.Durum, k.UpdatedDate)).ToList();
            string baglanti;
            await using (var db = new AppDbContext(options))
                baglanti = db.Database.GetConnectionString()!;
            await using (var db = new AppDbContext(options))
            {
                var guncel = await db.CekiSatirlari.AsNoTracking().Where(s => s.Id == tam.SatirId || s.Id == sefersizli.SatirId || s.Id == eskiParti.SatirId)
                    .ToListAsync();
                await GridSevkKaydiUzlastirici.UzlastirAsync(baglanti,
                    guncel.ToDictionary(s => s.Id, s => GridSevkIpucu.Degismedi(GridSevkPartiDegerleri.Satirdan(s))), Kullanici, NullLogger.Instance, Ct);
            }
            Assert.Equal(once, (await TumKayitlarAsync(options)).Select(k => (k.Id, k.Miktar, k.Durum, k.UpdatedDate)));
        });
    }

    /// <summary>
    /// Yetki: irsaliye oluşturma sefer ekranının yazma izni VE her satırın (bağlanan kaydın) gerçek proje tipinin Grid W'si
    /// (tip veritabanından). Biri eksikse 403 ve hiçbir şey yazılmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IrsaliyeYetkisi_SeferWVeTipGridW_EksikseHicbirSeyYazilmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var normal = await SatirAsync(options, ProjeA, 1);
            var saha = await SatirAsync(options, SahaProje, 2);
            Basarili(await GridDurumAsync(options, normal, GridDurum.TamGeldi));
            Basarili(await GridDurumAsync(options, saha, GridDurum.TamGeldi));
            var sahaKaydi = await SahaKaydiAsync();

            async Task<Result<GridSeferDetayi>> YetkiyleAsync(OrtakRoller roller, List<GridIrsaliyeKalemi> kalemler, List<int> kayitlar)
            {
                await using var k = new IrsaliyeKapsami(options);
                var komut = new GridIrsaliyeOlusturCommand
                {
                    IslemAnahtari = Guid.NewGuid(), AracId = aracId, SoforId = soforId, Kalemler = kalemler, KayitIdler = kayitlar
                };
                var cozumleyici = new RequestMenuPermissionResolver(k.Uow, new EntityFrameworkReadQueryExecutor(), Kullanici);
                return await new AuthorizationBehavior<GridIrsaliyeOlusturCommand, Result<GridSeferDetayi>>(Kullanici, roller, cozumleyici)
                    .Handle(komut, () => k.Handler.Handle(komut, Ct), Ct);
            }

            var seferW = YetkiKodlari.GridNakliye.GridSeferleri;
            // Saha tipinin Grid W'si yok: 403, hiçbir şey yazılmaz.
            var eksikTip = await YetkiyleAsync(OrtakRoller.Yalniz(seferW, YetkiKodlari.Sandik.GridModulu),
                [new(normal.SatirId, 10m), new(saha.SatirId, 3m)], []);
            Assert.Equal(403, eksikTip.StatusCode);
            // Sefer ekranı yazma izni yok: 403.
            Assert.Equal(403, (await YetkiyleAsync(OrtakRoller.Yalniz(YetkiKodlari.Sandik.GridModulu), [new(normal.SatirId, 10m)], [])).StatusCode);
            // Bağlanan kaydın tipi (saha) de denetlenir.
            Assert.Equal(403, (await YetkiyleAsync(OrtakRoller.Yalniz(seferW, YetkiKodlari.Sandik.GridModulu),
                [new(normal.SatirId, 10m)], [sahaKaydi])).StatusCode);
            Assert.Equal(0, await SeferSayisiAsync(options));
            Assert.Empty(await KayitlarAsync(options, normal.SatirId));
            Assert.Null((await SayaclarAsync(options, normal.SatirId)).GridSevkMiktari);
            // İkisi de varsa irsaliye oluşur.
            Basarili(await YetkiyleAsync(OrtakRoller.Yalniz(seferW, YetkiKodlari.Sandik.GridModulu, YetkiKodlari.Saha.GridModulu),
                [new(normal.SatirId, 10m), new(saha.SatirId, 3m)], [sahaKaydi]));
            Assert.Equal(1, await SeferSayisiAsync(options));

            async Task<int> SahaKaydiAsync()
            {
                var ek = await SatirAsync(options, SahaProje, 3);
                Basarili(await TekilSevkAsync(options, ek, 10m));
                return Assert.Single(await KayitlarAsync(options, ek.SatirId)).Id;
            }
        });
    }

    /// <summary>
    /// Grid Sahası okuması: her satırda irsaliyeye girebilir miktar (engel yoksa "Grid'de bekleyen" ile aynı), engel nedeni,
    /// irsaliyesiz miktar ve aktif partinin kayıtları; "irsaliyesiz" kapsamı ve özet sayısı. 3K'ya kısmen ulaşmış açık parti
    /// kaydı irsaliyesiz sayılmaz (kapsam ve özet dışında, irsaliyeye eklenemez). Gerçek 3K Eksik Geldi sonrası yeniden sevk
    /// kalem olarak girer, eski kayıt irsaliyesiz değildir. Yeni sevki engelli satır yalnız yoldaki irsaliyesiz kaydıyla girer.
    /// Okuma durum değiştirmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_GridSaha_GirebilirMiktarEngelIrsaliyesiz_KapsamVeOzet()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var bos = await SatirAsync(options, ProjeA, 1);
            var yarim = await SatirAsync(options, ProjeA, 2);
            var islemde = await SatirAsync(options, ProjeA, 3);
            var eksik = await SatirAsync(options, ProjeB, 4);
            var gercekEksik = await SatirAsync(options, ProjeB, 5);
            var sevkli = await SatirAsync(options, ProjeB, 6);
            Basarili(await GridDurumAsync(options, bos, GridDurum.TamGeldi));
            Basarili(await GridDurumAsync(options, yarim, GridDurum.TamGeldi));
            Basarili(await TekilSevkAsync(options, yarim, 6m));
            Basarili(await TekilSevkAsync(options, islemde, 10m));
            Basarili(await UcKAsync(options, islemde, UcKDurum.EksikGeldi, 4m));
            // 3K'nın eksik teslimi 3K'da sürüyor: yeniden sevk değil, parti işlemde (erken sonuç geri alınmış gibi kurulur).
            await using (var db = new AppDbContext(options))
                await db.CekiSatirlari.Where(s => s.Id == islemde.SatirId).ExecuteUpdateAsync(x => x
                    .SetProperty(s => s.AktifGridSevkPartisiErkenSonuclandirildiMi, false).SetProperty(s => s.YenidenSevkGerekliAdet, 0m)
                    .SetProperty(s => s.GridSevkDurumuId, (int)GridSevkDurum.SevkEdildi));
            // Parti yeniden açılınca uzlaştırıcı kaydı Yolda'ya döndürür; doğrudan güncelleme uzlaştırmadan geçmediği için
            // kayıt da aynı duruma elle getirilir.
            await using (var db = new AppDbContext(options))
                await db.GridSevkKayitlari.Where(k => k.CekiSatiriId == islemde.SatirId)
                    .ExecuteUpdateAsync(x => x.SetProperty(k => k.Durum, GridSevkKaydiDurum.Yolda));
            Basarili(await GridDurumAsync(options, eksik, GridDurum.EksikGeldi, gridGelen: 6m));
            // Gerçek akış: 10 sevk edildi, 3K 4 aldı ve Eksik Geldi dedi (parti erken sonuçlandı, 6 yeniden sevk bekler).
            Basarili(await TekilSevkAsync(options, gercekEksik, 10m));
            Basarili(await UcKAsync(options, gercekEksik, UcKDurum.EksikGeldi, 4m));
            // Yolda, 3K'nın hiç almadığı kayıt (aşağıda sandığı sevk edilip yeni sevki engellenir).
            Basarili(await TekilSevkAsync(options, sevkli, 10m));

            await using var oku = new AppDbContext(options);
            var handler = new GetGridSahaUrunleriQueryHandler(new UnitOfWork(oku, NullLogger<UnitOfWork>.Instance),
                new EntityFrameworkReadQueryExecutor(), new Lookup(), new OrtakSaha(), new GridHareketOkuyucu(oku),
                new GridSatirSeferOkuyucu(oku, NullLogger<GridSatirSeferOkuyucu>.Instance), SabitGorunurluk.Tumu);
            var tumu = (await handler.Handle(new GetGridSahaUrunleriQuery { Kapsam = GridSahaKapsami.Tumu, PageSize = 50 }, Ct)).Value!;
            var satirlar = tumu.Liste.Items.ToDictionary(x => x.CekiSatiriId);
            Assert.Equal((10m, (string?)null, 0m), (satirlar[bos.SatirId].IrsaliyeyeGirebilirMiktar, satirlar[bos.SatirId].IrsaliyeEngeli, satirlar[bos.SatirId].IrsaliyesizYoldaMiktar));
            Assert.Equal((4m, (string?)null, 6m), (satirlar[yarim.SatirId].IrsaliyeyeGirebilirMiktar, satirlar[yarim.SatirId].IrsaliyeEngeli, satirlar[yarim.SatirId].IrsaliyesizYoldaMiktar));
            Assert.Equal([((int?)null, 6m)], satirlar[yarim.SatirId].AktifSevkSeferleri.Select(x => (x.SeferId, x.Miktar)));
            Assert.Equal((0m, GridIrsaliyeGirebilirKurali.UcKIslemdeMesaji), (satirlar[islemde.SatirId].IrsaliyeyeGirebilirMiktar, satirlar[islemde.SatirId].IrsaliyeEngeli));
            // İrsaliyesiz kayıt kimlikleri (irsaliye isteğinin kayitIdler'i); kaydı olmayan satırda boş.
            var yarimKaydi = Assert.Single(await KayitlarAsync(options, yarim.SatirId)).Id;
            var islemdeKaydi = Assert.Single(await KayitlarAsync(options, islemde.SatirId));
            var sevkliKaydi = Assert.Single(await KayitlarAsync(options, sevkli.SatirId)).Id;
            Assert.Equal([yarimKaydi], satirlar[yarim.SatirId].IrsaliyesizKayitIdler);
            // 3K'ya kısmen ulaşmış (4 teslim alındı) açık parti kaydı Yolda olsa da irsaliyesiz değildir.
            Assert.Equal((GridSevkKaydiDurum.Yolda, false, 4m), (islemdeKaydi.Durum, islemdeKaydi.PartiKapandi, islemdeKaydi.TeslimAlinanMiktar));
            Assert.Empty(satirlar[islemde.SatirId].IrsaliyesizKayitIdler);
            Assert.Equal(0m, satirlar[islemde.SatirId].IrsaliyesizYoldaMiktar);
            Assert.Empty(satirlar[bos.SatirId].IrsaliyesizKayitIdler);
            Assert.Equal(6m, satirlar[eksik.SatirId].IrsaliyeyeGirebilirMiktar);
            Assert.Equal((6m, (string?)null), (satirlar[gercekEksik.SatirId].IrsaliyeyeGirebilirMiktar, satirlar[gercekEksik.SatirId].IrsaliyeEngeli));
            Assert.Empty(satirlar[gercekEksik.SatirId].IrsaliyesizKayitIdler);
            Assert.Equal((0m, (string?)null, 10m),
                (satirlar[sevkli.SatirId].IrsaliyeyeGirebilirMiktar, satirlar[sevkli.SatirId].IrsaliyeEngeli, satirlar[sevkli.SatirId].IrsaliyesizYoldaMiktar));
            Assert.Equal([sevkliKaydi], satirlar[sevkli.SatirId].IrsaliyesizKayitIdler);
            // Engel yoksa girebilir miktar Grid'de bekleyenle aynıdır.
            Assert.All(tumu.Liste.Items.Where(x => x.IrsaliyeEngeli is null), x => Assert.Equal(x.GriddeBekleyenMiktar, x.IrsaliyeyeGirebilirMiktar));

            var irsaliyesiz = (await handler.Handle(new GetGridSahaUrunleriQuery { Kapsam = GridSahaKapsami.Irsaliyesiz, PageSize = 50 }, Ct)).Value!;
            Assert.Equal(new[] { sevkli.SatirId, yarim.SatirId }.Order(), irsaliyesiz.Liste.Items.Select(x => x.CekiSatiriId).Order());
            Assert.Equal(2, irsaliyesiz.Ozet.IrsaliyesizSevkSayisi);
            Assert.False(GridSahaKapsami.Gecerli("yanlis"));
            Assert.True(GridSahaKapsami.Gecerli("IRSALIYESIZ"));

            // Kısmen teslim alınmış kayıt irsaliyeye eklenemez; satır da kalem olarak giremez (3K işlemde). Hiçbir şey yazılmaz.
            var islemdeOnce = await SayaclarAsync(options, islemde.SatirId);
            var kismiRed = await IrsaliyeAsync(options, aracId, soforId, [(islemde, 1m)], [islemdeKaydi.Id]);
            Assert.Equal((409, GridIrsaliyeKurali.EngelMesaji), (kismiRed.StatusCode, kismiRed.Error!.Message));
            Assert.Equal(
                [((int?)islemde.SatirId, (int?)null, GridIrsaliyeGirebilirKurali.UcKIslemdeMesaji),
                 (null, islemdeKaydi.Id, GridIrsaliyeKurali.KayitBaglanmisMesaji)],
                Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(kismiRed.Error.Issues)
                    .Select(e => (e.CekiSatiriId, e.KayitId, e.Mesaj)).OrderBy(x => x.KayitId ?? 0));
            Assert.Null(Assert.Single(await KayitlarAsync(options, islemde.SatirId)).GridSeferiId);
            Assert.Equal(islemdeOnce, await SayaclarAsync(options, islemde.SatirId));
            Assert.Equal(0, await SeferSayisiAsync(options));

            // Yeni sevki engelli satır (sevkli sandık; Grid Sahası listesinde görünmez) irsaliyeye yalnız irsaliyesiz kaydıyla
            // girer; kalem olarak gelirse engel.
            await using (var db = new AppDbContext(options))
                await db.Sandiklar.Where(s => s.Id == sevkli.SandikId).ExecuteUpdateAsync(x => x.SetProperty(s => s.DurumId, (int)SandikDurum.Sevkedildi));
            var engelli = await IrsaliyeAsync(options, aracId, soforId, [(sevkli, 1m)], [sevkliKaydi]);
            Assert.Equal((409, GridIrsaliyeGirebilirKurali.SevkliSandikMesaji),
                (engelli.StatusCode, Assert.Single(Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(engelli.Error!.Issues)).Mesaj));
            var sayacOnce = await SayaclarAsync(options, sevkli.SatirId);
            var yalnizKayit = await IrsaliyeAsync(options, aracId, soforId, [], [sevkliKaydi]);
            Basarili(yalnizKayit);
            Assert.Equal((int?)yalnizKayit.Value!.Id, Assert.Single(await KayitlarAsync(options, sevkli.SatirId)).GridSeferiId);
            Assert.Equal(sayacOnce, await SayaclarAsync(options, sevkli.SatirId));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Irsaliye_YalnizYolda_TcYalnizBurada_KimlikSilinmisKayitliDegil_GeriAlinanlar_EkIsareti()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            await using (var db = new AppDbContext(options))
                await db.Soforler.Where(s => s.Id == soforId).ExecuteUpdateAsync(x => x
                    .SetProperty(s => s.TcKimlikNoSifreli, Koruyucu.Sifrele(OrnekTc)).SetProperty(s => s.TcKimlikNoSonIki, OrnekTc[^2..]));
            var s10 = await SatirAsync(options, ProjeA, 10);
            var s2 = await SatirAsync(options, ProjeA, 2);
            var geri = await SatirAsync(options, ProjeA, 3);
            var sahaSatiri = await SatirAsync(options, SahaProje, 4);
            var sefer = await IrsaliyeIdAsync(options, aracId, soforId, (s10, 10m), (s2, 10m), (geri, 10m), (sahaSatiri, 10m));
            // Kesimden sonra geri alınan kalem (irsaliyeyle aynı işlemde yazılmış, revizyon 0) geri alınanlar bölümüne girer.
            Basarili(await GridSifirlaAsync(options, geri));
            var ek = await SatirAsync(options, ProjeA, 5);
            Basarili(await GridDurumAsync(options, ek, GridDurum.TamGeldi));
            var cikis = await DetayAsync(options, sefer);
            Basarili(await EkleAsync(options, sefer, cikis.Version, [(ek, 3m)]));

            var logger = new ToplayanLogger<GridSeferRaporService>();
            GridSeferBelgesi belge;
            uint surumOnce;
            await using (var db = new AppDbContext(options))
            {
                await Assert.ThrowsAsync<KayitBulunamadiException>(() => RaporServisi(db, logger).IrsaliyeAsync(999_999, ProjeGorunurlukKapsami.Tumu, Ct));
                surumOnce = (await db.GridSeferleri.AsNoTracking().SingleAsync(s => s.Id == sefer)).Version;
                belge = await RaporServisi(db, logger).IrsaliyeAsync(sefer, ProjeGorunurlukKapsami.Tumu, Ct);
                Assert.Equal(surumOnce, (await db.GridSeferleri.AsNoTracking().SingleAsync(s => s.Id == sefer)).Version);
            }
            Assert.Equal((cikis.IrsaliyeNo, 2, "34 ABC 123", "Deneme Şoför", OrnekTc), (belge.IrsaliyeNo, belge.IrsaliyeRevizyonNo, belge.AracPlaka, belge.SoforAdSoyad, belge.SoforTcKimlikNo));
            // Aracın tamamı (saha projesi dahil, proje tipi sınırı yok); sandık no doğal sırada (2, 5, 10).
            Assert.Equal(["PA-500", "PA-500-SAHA"], belge.Projeler.Select(p => p.ProjeNo));
            Assert.Equal("M", belge.Projeler[0].Musteri);
            Assert.Equal(["2", "5", "10"], belge.Projeler[0].Kalemler.Select(k => k.SandikNo));
            Assert.Equal(["B-3"], belge.GeriAlinanlar.Select(k => k.BarkodNo));
            Assert.DoesNotContain(belge.Kalemler, k => k.Durum == GridSevkKaydiDurum.GeriAlindi);
            var ekKalem = belge.Kalemler.Single(k => k.CekiSatiriId == ek.SatirId);
            Assert.StartsWith("Sonradan eklendi ", ekKalem.EkIsareti);
            Assert.All(belge.Kalemler.Where(k => k.CekiSatiriId != ek.SatirId), k => Assert.Null(k.EkIsareti));
            Assert.Equal(["1", "B-2", "Ürün 2", "2", "10", "Adet"], belge.Projeler[0].Kalemler[0].IrsaliyeHucreleri(1));
            Assert.Equal([("Adet", 4, 33m)], belge.Toplamlar.Select(t => (t.Birim, t.KalemSayisi, t.Miktar)));
            // Her irsaliye numarasız tek uyarı: sefer ve kullanıcı var, TC kimlik numarası yok.
            var uyari = Assert.Single(logger.Kayitlar, k => k.Seviye == LogLevel.Warning);
            Assert.DoesNotContain(OrnekTc, uyari.Mesaj);
            Assert.Contains(sefer.ToString(), uyari.Mesaj);

            await using (var db = new AppDbContext(options))
            {
                var handler = new GridSeferRaporQueryHandlers(RaporServisi(db, logger), new GridSeferRaporDosyaService(),
                    new TipRolleri(TumTipler), Kullanici, SabitGorunurluk.Tumu);
                var dosya = (await handler.Handle(new GridSeferIrsaliyeQuery { Id = sefer }, Ct)).Value!;
                Assert.StartsWith($"Irsaliye_{cikis.IrsaliyeNo}_", dosya.DosyaAdi);
                Assert.Equal((DosyaIcerigi.PdfTuru, "%PDF"), (dosya.IcerikTuru, Encoding.ASCII.GetString(dosya.Icerik, 0, 4)));
                var rapor = await RaporServisi(db, logger).SeferRaporuAsync(sefer, Tipler((int)ProjeTipi.Normal), Ct);
                Assert.Null(rapor.SoforTcKimlikNo);
                Assert.Equal((1, "PA-500", 1), (rapor.GizliKalemSayisi, Assert.Single(rapor.Projeler).ProjeNo, rapor.GeriAlinanlar.Count));
                Assert.Equal("Geri Alındı", rapor.GeriAlinanlar[0].RaporHucreleri(1)[7]);
                Assert.StartsWith("Grid_Sefer_", (await handler.Handle(new GridSeferRaporuQuery { Id = sefer }, Ct)).Value!.DosyaAdi);
            }

            // Kimliği silinmiş şoför: "Kayıtlı değil"; çözülemeyen değer: "Okunamadı".
            await using (var db = new AppDbContext(options))
            {
                await db.Soforler.Where(s => s.Id == soforId).ExecuteUpdateAsync(x => x
                    .SetProperty(s => s.TcKimlikNoSifreli, (string?)null).SetProperty(s => s.TcKimlikNoSonIki, (string?)null));
                Assert.Equal(GridIrsaliyeKurali.KimlikKayitliDegil, (await RaporServisi(db, logger).IrsaliyeAsync(sefer, ProjeGorunurlukKapsami.Tumu, Ct)).SoforTcKimlikNo);
                await db.Soforler.Where(s => s.Id == soforId).ExecuteUpdateAsync(x => x
                    .SetProperty(s => s.TcKimlikNoSifreli, "bozuk").SetProperty(s => s.TcKimlikNoSonIki, "46"));
                Assert.Equal(GridIrsaliyeKurali.KimlikOkunamadi, (await RaporServisi(db, logger).IrsaliyeAsync(sefer, ProjeGorunurlukKapsami.Tumu, Ct)).SoforTcKimlikNo);
            }
            Assert.All(logger.Kayitlar, k => Assert.DoesNotContain(OrnekTc, k.Mesaj));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_DonemRaporu_SuzgecGorunurluk_ProjelerSayfasi_PdfExcel_1000Siniri()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var seferA = await IrsaliyeIdAsync(options, aracId, soforId,
                (await SatirAsync(options, ProjeA, 1), 10m), (await SatirAsync(options, SahaProje, 2), 4m));
            var seferB = await IrsaliyeIdAsync(options, aracId, soforId, (await SatirAsync(options, ProjeB, 3), 5m));
            var yalnizNormal = Tipler((int)ProjeTipi.Normal);

            await using (var db = new AppDbContext(options))
            {
                var servis = RaporServisi(db, NullLogger<GridSeferRaporService>.Instance);
                var rapor = await servis.DonemRaporuAsync(new(null, null, null, null, null, null), yalnizNormal, true, Ct);
                // En yeni önce; sayılar araç yükünün tamamı (saha dahil), kalem dökümü yalnız görünür tipler.
                Assert.Equal([seferB, seferA], rapor.Seferler.Select(s => s.Id));
                var a = rapor.Seferler[1];
                Assert.Equal((2, 14m, 1, "PA-500"), (a.KalemSayisi, a.ToplamMiktar, a.GizliKalemSayisi, Assert.Single(a.Kalemler).ProjeNo));
                Assert.Equal((1, 1), (rapor.AracOzetleri().Count, rapor.SoforOzetleri().Count));
                Assert.Equal((3, 19m), (rapor.KalemSayisi, rapor.ToplamMiktar));
                // Projeler: görünür kalemlerden proje başına (müşteri, sefer, kalem, miktar).
                Assert.Equal([("PA-500", "M", 1, 1, 10m), ("PA-501", "M", 1, 1, 5m)],
                    rapor.Projeler.Select(p => (p.ProjeNo, p.Musteri, p.SeferSayisi, p.KalemSayisi, p.ToplamMiktar)));
                Assert.Equal([seferA], (await servis.DonemRaporuAsync(new(null, null, null, "SAHA", null, null), TumKalemler, true, Ct)).Seferler.Select(s => s.Id));
                await Assert.ThrowsAsync<KayitBulunamadiException>(() => servis.DonemRaporuAsync(new(null, null, null, "SAHA", null, null), yalnizNormal, true, Ct));

                var dosyalar = new GridSeferRaporDosyaService();
                using var kitap = new XLWorkbook(new MemoryStream(dosyalar.DonemExcel(rapor)));
                Assert.Equal(["Seferler", "Projeler", "Araçlar", "Şoförler", "Kalemler"], kitap.Worksheets.Select(w => w.Name));
                var kalemler = kitap.Worksheet("Kalemler");
                Assert.Equal(GridSeferRaporDosyaService.KalemlerBasliklari, Enumerable.Range(1, GridSeferRaporDosyaService.KalemlerBasliklari.Length).Select(c => kalemler.Cell(5, c).GetString()));
                Assert.Equal(["PA-501", "PA-500"], new[] { kalemler.Cell(6, 4).GetString(), kalemler.Cell(7, 4).GetString() });
                Assert.Equal(("Yolda", "0"), (kalemler.Cell(6, 12).GetString(), kalemler.Cell(6, 14).GetString()));
                Assert.True(kalemler.Row(8).IsEmpty());
                Assert.Equal(a.IrsaliyeNo, kitap.Worksheet("Seferler").Cell(7, 2).GetString());
                Assert.Equal("PA-500", kitap.Worksheet("Projeler").Cell(6, 1).GetString());
                Assert.StartsWith("%PDF", Encoding.ASCII.GetString(dosyalar.DonemPdf(rapor), 0, 4));
            }

            // 1000 sınırı: 1001 sefer → 400 "Süzgeci daraltın"; 1000 sefer rapor verir.
            await using (var db = new AppDbContext(options))
            {
                await EskiSeferlerEkleAsync(db, aracId, soforId, 998);
                var servis = RaporServisi(db, NullLogger<GridSeferRaporService>.Instance);
                Assert.Equal(GridIrsaliyeKurali.RaporEnFazlaSefer, (await servis.DonemRaporuAsync(new(null, null, null, null, null, null), TumKalemler, true, Ct)).Seferler.Count);
                await EskiSeferlerEkleAsync(db, aracId, soforId, 1, baslangic: 999);
                var hata = await Assert.ThrowsAsync<IsKuraliException>(() => servis.DonemRaporuAsync(new(null, null, null, null, null, null), TumKalemler, true, Ct));
                Assert.Equal((400, GridIrsaliyeKurali.RaporSiniriMesaji(1001)), Hata(hata));
                Assert.EndsWith("Süzgeci daraltın.", hata.Message);
            }

            // Excel kalem dökümü en çok 50.000 satır; PDF yolu kalem okumaz (yalnız sayılar).
            await using (var db = new AppDbContext(options))
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "GridSevkKayitlari" ("GridSeferiId", "ProjeNo", "ProjeTipiId", "BarkodNo", "UrunAciklama", "SandikNo", "BirimId",
                        "PartiNo", "PartiTuru", "Miktar", "TeslimAlinanMiktar", "Durum", "SevkTarihi", "CreatedDate")
                    SELECT {seferB}, 'PA-TOPLU', 1, 'B-' || g, 'Ürün', g::text, 1, 1, 1, 1, 0, 1, now(), now()
                    FROM generate_series(1, {GridIrsaliyeKurali.RaporEnFazlaKalem}) g
                    """);
                await db.Database.ExecuteSqlRawAsync("""DELETE FROM "GridSeferleri" WHERE "SeferNo" LIKE 'GS-1999-%'""");
                var servis = RaporServisi(db, NullLogger<GridSeferRaporService>.Instance);
                var excel = await servis.DonemRaporuAsync(new(null, null, null, null, null, null), TumKalemler, true, Ct);
                Assert.Equal((GridIrsaliyeKurali.RaporEnFazlaKalem, true), (excel.Seferler.Sum(s => s.Kalemler.Count), excel.KalemlerKisaltildi));
                var pdf = await servis.DonemRaporuAsync(new(null, null, null, null, null, null), Tipler((int)ProjeTipi.Normal), false, Ct);
                Assert.Equal((0, false), (pdf.Seferler.Sum(s => s.Kalemler.Count), pdf.KalemlerKisaltildi));
                Assert.Equal(1, pdf.Seferler.Single(s => s.Id == seferA).GizliKalemSayisi);
            }
        });
    }

    // ===================== Yardımcılar =====================

    private static GridSeferRaporService RaporServisi(AppDbContext db, ILogger<GridSeferRaporService> logger) =>
        new(db, Koruyucu, Kullanici, logger);

    private static async Task<GridSeferDetayi> DetayAsync(DbContextOptions<AppDbContext> options, int sefer)
    {
        await using var db = new AppDbContext(options);
        return await SeferServisi(db).DetayAsync(sefer, TumKalemler, Ct);
    }

    private static async Task<List<GridSevkKaydi>> TumKayitlarAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        return await db.GridSevkKayitlari.AsNoTracking().OrderBy(k => k.Id).ToListAsync();
    }

    /// <summary>Doğrudan SQL ile irsaliyesiz eski (Faz 5 öncesi, yükleniyor) seferler: rapor sınırı denemeleri için.</summary>
    private static Task EskiSeferlerEkleAsync(AppDbContext db, int aracId, int soforId, int adet, int baslangic = 1) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "GridSeferleri" ("SeferNo", "Durum", "AracId", "SoforId", "AracPlaka", "SoforAdSoyad", "CreatedDate")
            SELECT 'GS-1999-' || lpad(g::text, 6, '0'), 1, {aracId}, {soforId}, '34ABC123', 'Deneme Şoför', now()
            FROM generate_series({baslangic}, {baslangic + adet - 1}) g
            """);

    /// <summary>İrsaliye Excel'inin MAL sütunu (KALEMLER sayfası, 2. satırdan).</summary>
    private static List<string> ExcelMallari(byte[] icerik)
    {
        using var kitap = new XLWorkbook(new MemoryStream(icerik));
        var sayfa = kitap.Worksheet(GridSeferRaporDosyaService.IrsaliyeKalemSayfasi);
        var son = sayfa.LastRowUsed()!.RowNumber();
        return Enumerable.Range(2, son - 1).Select(r => sayfa.Cell(r, 2).GetString()).ToList();
    }

    /// <summary>Verilen proje tiplerinin Grid R'si olan kullanıcı (görünürlük kuralı için).</summary>
    private sealed class TipRolleri(IReadOnlyCollection<int> tipler) : IRolService
    {
        public Task<bool> HasUserPermissionAsync(int user, string menu, YetkiTipi required, CancellationToken ct = default) =>
            Task.FromResult(tipler.Any(t => ProjeTipiYetkiKodlari.Getir(t)?.GridModulu == menu));
        public Task<List<MenuTanimi>> GetMenuAgaciAsync(CancellationToken ct = default) => Task.FromResult(new List<MenuTanimi>());
        public Task<List<RolYetki>> GetRolYetkileriAsync(int rolId, CancellationToken ct = default) => Task.FromResult(new List<RolYetki>());
        public Task YetkileriGuncelleAsync(int rolId, List<RolYetki> yetkiler, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
