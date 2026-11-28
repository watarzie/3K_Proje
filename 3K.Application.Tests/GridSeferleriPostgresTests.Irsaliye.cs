using System.Text;
using ClosedXML.Excel;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Services.GridNakliye;
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// Grid Nakliye Faz 3, gerçek PostgreSQL şemasıyla: yola çıkışta irsaliye numarası (eşzamanlı çıkışta benzersiz ya da
/// 409), kesilmiş irsaliyeye 30 gün içinde tekil/toplu sevkle ek (kayıt seferle, sonradan eklendi işaretli, revizyon
/// uzlaştırma başına bir artar; Grid/3K sayaçları kayıtsız ikizle aynı), eski ya da iptal sefere 409 (satır değişmez),
/// sefersiz kayıt bağlama (hepsi ya da hiçbiri, görünürlük, sürüm, sınır) ve belgeler (irsaliye TC'si, sefer raporu,
/// dönem raporu PDF/Excel, 1000 sınırı). Veriler uydurmadır; uygulama veritabanı kullanılmaz.
/// </summary>
public sealed partial class GridSeferleriPostgresTests
{
    /// <summary>Uydurma, denetim haneleri geçerli TC kimlik numarası (gerçek kişiye ait değildir).</summary>
    private const string OrnekTc = "10000000146";

    private static readonly SoforKimlikKoruyucu Koruyucu = new(new EphemeralDataProtectionProvider());

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_YolaCikis_IrsaliyeNoVerir_EsZamanliCikislarBenzersizYa409_AcikListeYoldaGrubu()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var yil = TurkeyTime.Now.Year;

            // İlk çıkış: numara yılın ilk sırası, tarih çıkış anı, revizyon 0; yüklenen seferde numara yok.
            var ilk = await SeferAcAsync(options, aracId, soforId);
            Basarili(await TekilSevkAsync(options, await SatirAsync(options, ProjeA, 1), 10m, ilk));
            var bekleyen = await SeferAcAsync(options, aracId, soforId);
            var detay = await YolaCikarAsync(options, ilk);
            Assert.Equal((GridIrsaliyeKurali.IrsaliyeNo(yil, 1), detay.CikisTarihi, 0), (detay.IrsaliyeNo, detay.IrsaliyeTarihi, detay.IrsaliyeRevizyonNo));
            await using (var db = new AppDbContext(options))
                Assert.Null((await SeferServisi(db).DetayAsync(bekleyen, TumTipler, Ct)).IrsaliyeNo);

            // Eşzamanlı çıkışlar (5 tur × 2 sefer): verilen numaralar benzersizdir; çakışan çıkış 409 alır ve sefer
            // yüklenmeye devam eder (numarasız).
            var sira = 100;
            var numaralar = new List<string> { detay.IrsaliyeNo! };
            var reddedilen = 0;
            for (var tur = 0; tur < 5; tur++)
            {
                var seferler = new List<(int Id, GridSeferDetayi Detay)>();
                for (var i = 0; i < 2; i++)
                {
                    var sefer = await SeferAcAsync(options, aracId, soforId);
                    Basarili(await TekilSevkAsync(options, await SatirAsync(options, ProjeA, sira++), 10m, sefer));
                    await using var db = new AppDbContext(options);
                    seferler.Add((sefer, await SeferServisi(db).DetayAsync(sefer, TumTipler, Ct)));
                }
                var sonuclar = await Task.WhenAll(seferler.Select(async s =>
                {
                    await using var db = new AppDbContext(options);
                    try
                    {
                        return (s.Id, Kod: (int?)null, (await SeferServisi(db).YolaCiktiAsync(s.Id, s.Detay.Version, s.Detay.KalemSayisi,
                            s.Detay.ToplamMiktar, TumTipler, Ct)).IrsaliyeNo);
                    }
                    catch (IsKuraliException ex)
                    {
                        return (s.Id, Kod: (int?)ex.StatusCode, IrsaliyeNo: (string?)null);
                    }
                    catch (ConcurrencyConflictException)
                    {
                        return (s.Id, Kod: (int?)409, IrsaliyeNo: (string?)null);
                    }
                }));
                Assert.Contains(sonuclar, x => x.Kod is null);
                foreach (var (id, kod, no) in sonuclar)
                {
                    if (kod is null)
                    {
                        numaralar.Add(no!);
                        continue;
                    }
                    Assert.Equal(409, kod);
                    reddedilen++;
                    await using var db = new AppDbContext(options);
                    var kalan = await db.GridSeferleri.AsNoTracking().SingleAsync(x => x.Id == id);
                    Assert.Equal((GridSeferDurum.Yukleniyor, (string?)null), (kalan.Durum, kalan.IrsaliyeNo));
                }
            }
            Assert.Equal(numaralar.Count, numaralar.Distinct().Count());
            Assert.All(numaralar, n => Assert.StartsWith(GridIrsaliyeKurali.YilOneki(yil), n));
            cikti.WriteLine($"Eşzamanlı yola çıkış: {numaralar.Count - 1} başarılı, {reddedilen} 409 (5 tur × 2).");

            // Sevk penceresi: önce yükleniyor (en yeni önce), sonra 30 gün içindeki Yolda (en yeni çıkış önce); eskisi yok.
            await using (var db = new AppDbContext(options))
            {
                var eski = numaralar.Count > 1 ? await db.GridSeferleri.AsNoTracking().Where(s => s.IrsaliyeNo == numaralar[1]).Select(s => s.Id).SingleAsync() : ilk;
                await db.GridSeferleri.Where(s => s.Id == eski).ExecuteUpdateAsync(x => x.SetProperty(s => s.CikisTarihi, TurkeyTime.Now.AddDays(-31)));
                await db.GridSeferleri.Where(s => s.Id == ilk && s.Id != eski).ExecuteUpdateAsync(x => x.SetProperty(s => s.CikisTarihi, TurkeyTime.Now.AddDays(-29)));
                var acik = await SeferServisi(db).AcikSeferlerAsync(Ct);
                var yukleniyor = acik.TakeWhile(s => s.Durum == GridSeferDurum.Yukleniyor).ToList();
                var yolda = acik.Skip(yukleniyor.Count).ToList();
                Assert.All(yolda, s => Assert.Equal(GridSeferDurum.Yolda, s.Durum));
                Assert.Equal(yukleniyor.Select(s => s.Id).OrderDescending(), yukleniyor.Select(s => s.Id));
                Assert.Equal(yolda.Select(s => s.CikisTarihi).OrderDescending(), yolda.Select(s => s.CikisTarihi));
                Assert.DoesNotContain(acik, s => s.Id == eski);
                Assert.Contains(yukleniyor, s => s.Id == bekleyen && s.IrsaliyeNo == null);
                if (eski != ilk)
                    Assert.Equal((ilk, GridIrsaliyeKurali.IrsaliyeNo(yil, 1), 1), (yolda[^1].Id, yolda[^1].IrsaliyeNo, yolda[^1].KalemSayisi));
            }
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_YoldaSefereTekilVeTopluSevk_IrsaliyeyeEk_RevizyonUzlastirmaBasinaBir_EskiVeIptalSefere409()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var sefer = await SeferAcAsync(options, aracId, soforId);
            Basarili(await TekilSevkAsync(options, await SatirAsync(options, ProjeA, 1), 10m, sefer));
            var cikis = await YolaCikarAsync(options, sefer);

            // Onaysız seçim (yükleniyor sanılan sefer yola çıkmış): tekil ve toplu 409, satır ve kayıt değişmez.
            var s2 = await SatirAsync(options, ProjeA, 2);
            var ikiz = await SatirAsync(options, ProjeB, 2);
            var onaysiz = await SayaclarAsync(options, s2.SatirId);
            foreach (var onay in new bool?[] { null, false })
            {
                Assert.Equal((409, GridIrsaliyeKurali.IrsaliyeyeEkOnayiMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => TekilSevkAsync(options, s2, 10m, sefer, ekOnayi: onay))));
                Assert.Equal((409, GridIrsaliyeKurali.IrsaliyeyeEkOnayiMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => TopluSevkAsync(options, ProjeA, [s2.SatirId], sefer, ekOnayi: onay))));
            }
            Assert.Equal(onaysiz, await SayaclarAsync(options, s2.SatirId));
            Assert.Empty(await KayitlarAsync(options, s2.SatirId));
            Assert.Equal(0, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);

            // Unutulmuş ürün aynı araçla gitmiş: onaylı tekil sevkle kesilmiş irsaliyeye eklenir. Sayaçlar, sonuç ve hareket
            // açıklaması kayıtsız ikizle aynıdır (Grid/3K kuralları değişmez); numara değişmez, revizyon 1.
            Basarili(await TekilSevkAsync(options, s2, 10m, sefer, ekOnayi: true));
            Basarili(await TekilSevkAsync(options, ikiz, 10m, null, kayitli: false));
            Assert.Equal(await SayaclarAsync(options, ikiz.SatirId), await SayaclarAsync(options, s2.SatirId));
            Assert.Equal(await HareketlerAsync(options, ikiz.SatirId), await HareketlerAsync(options, s2.SatirId));
            var ek = Assert.Single(await KayitlarAsync(options, s2.SatirId));
            Assert.Equal(((int?)sefer, true, (int?)7, GridSevkKaydiDurum.Yolda), (ek.GridSeferiId, ek.IrsaliyeSonrasiEklendi, ek.SefereEkleyenKullaniciId, ek.Durum));
            Assert.NotNull(ek.SefereEklenmeTarihi);
            var sonra = await DetayAsync(options, sefer);
            Assert.Equal((cikis.IrsaliyeNo, 1), (sonra.IrsaliyeNo, sonra.IrsaliyeRevizyonNo));
            Assert.NotEqual(cikis.Version, sonra.Version);

            // Toplu sevkle iki ürün aynı uzlaştırmada eklenir: revizyon yalnız bir artar.
            var s3 = await SatirAsync(options, ProjeA, 3);
            var s4 = await SatirAsync(options, ProjeA, 4);
            Basarili(await TopluSevkAsync(options, ProjeA, [s3.SatirId, s4.SatirId], sefer, ekOnayi: true));
            foreach (var satir in new[] { s3, s4 })
                Assert.Equal([((int?)sefer, true)], (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.GridSeferiId, k.IrsaliyeSonrasiEklendi)));
            var toplu = await DetayAsync(options, sefer);
            Assert.Equal((cikis.IrsaliyeNo, 2, 4), (toplu.IrsaliyeNo, toplu.IrsaliyeRevizyonNo, toplu.KalemSayisi));
            Assert.Equal([false, true, true, true], toplu.Kayitlar.Select(k => k.IrsaliyeSonrasiEklendi));
            Assert.All(toplu.Kayitlar.Skip(1), k => Assert.Equal("Test Kullanıcısı", k.SefereEkleyen));
            Assert.Null(toplu.Kayitlar[0].SefereEklenmeTarihi);

            // Aynı partide mutlak düzeltme (6 → 10) yolda sefere fark kaydı yazar: o da sonradan eklenir; her uzlaştırma bir
            // revizyon (2 → 4).
            var s8 = await SatirAsync(options, ProjeA, 8);
            Basarili(await TekilSevkAsync(options, s8, 6m, sefer, ekOnayi: true));
            Basarili(await TekilSevkAsync(options, s8, 10m, sefer, ekOnayi: true));
            Assert.Equal([(6m, true), (4m, true)], (await KayitlarAsync(options, s8.SatirId)).Select(k => (k.Miktar, k.IrsaliyeSonrasiEklendi)));
            Assert.Equal(4, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);

            // 30 günden eski irsaliyeye ek yok (tekil ve toplu 409); satır ve kayıt değişmez.
            await using (var db = new AppDbContext(options))
                await db.GridSeferleri.Where(s => s.Id == sefer).ExecuteUpdateAsync(x => x.SetProperty(s => s.CikisTarihi, TurkeyTime.Now.AddDays(-30).AddMinutes(-5)));
            var s5 = await SatirAsync(options, ProjeA, 5);
            var once = await SayaclarAsync(options, s5.SatirId);
            Assert.Equal((409, GridIrsaliyeKurali.IrsaliyeEskiMesaji),
                Hata(await Assert.ThrowsAsync<IsKuraliException>(() => TekilSevkAsync(options, s5, 10m, sefer, ekOnayi: true))));
            Assert.Equal((409, GridIrsaliyeKurali.IrsaliyeEskiMesaji),
                Hata(await Assert.ThrowsAsync<IsKuraliException>(() => TopluSevkAsync(options, ProjeA, [s5.SatirId], sefer, ekOnayi: true))));
            Assert.Equal(once, await SayaclarAsync(options, s5.SatirId));
            Assert.Empty(await KayitlarAsync(options, s5.SatirId));
            Assert.Equal(4, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);

            // Yükleniyor sefer seçiminde onay alanı yok sayılır (false da true da bugünkü gibi; irsaliye eki işareti yok).
            var acik = await SeferAcAsync(options, aracId, soforId);
            var s6 = await SatirAsync(options, ProjeA, 6);
            var s7 = await SatirAsync(options, ProjeA, 7);
            Basarili(await TekilSevkAsync(options, s6, 10m, acik, ekOnayi: false));
            Basarili(await TopluSevkAsync(options, ProjeA, [s7.SatirId], acik, ekOnayi: true));
            foreach (var satir in new[] { s6, s7 })
                Assert.Equal([((int?)acik, false, (DateTime?)null)],
                    (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.GridSeferiId, k.IrsaliyeSonrasiEklendi, k.SefereEklenmeTarihi)));

            // İptal edilmiş sefere sevk 409; satır değişmez.
            var iptal = await SeferAcAsync(options, aracId, soforId);
            await using (var db = new AppDbContext(options))
                await SeferServisi(db).IptalAsync(iptal, "Araç arızalandı", (await SeferServisi(db).DetayAsync(iptal, TumTipler, Ct)).Version, TumTipler, Ct);
            Assert.Equal((409, GridIrsaliyeKurali.IptalSevkMesaji),
                Hata(await Assert.ThrowsAsync<IsKuraliException>(() => TekilSevkAsync(options, s5, 10m, iptal, ekOnayi: true))));
            Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => TopluSevkAsync(options, ProjeA, [s5.SatirId], iptal))).StatusCode);
            Assert.Equal(once, await SayaclarAsync(options, s5.SatirId));
            Assert.Empty(await KayitlarAsync(options, s5.SatirId));

            // Sevk commit'i ile uzlaştırma arasında ek süresi dolarsa kayıt sefersiz yazılır (uyarı), revizyon artmaz.
            await using (var db = new AppDbContext(options))
                await db.GridSeferleri.Where(s => s.Id == sefer).ExecuteUpdateAsync(x => x.SetProperty(s => s.CikisTarihi, TurkeyTime.Now.AddDays(-31)));
            Basarili(await TekilSevkAsync(options, s5, 10m, null, kayitli: false));
            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();
            var bekliyor = (int)UcKDurum.Bekliyor;
            await GridSevkKaydiUzlastirici.UzlastirAsync(await BaglantiAsync(options), new Dictionary<int, GridSevkIpucu>
            {
                [s5.SatirId] = GridSevkIpucu.Yakala(new(null, null, null, bekliyor, 0m), new(10m, 0m, false, bekliyor, 0m), GridSevkPartiTuru.IlkSevk, sefer)
            }, Kullanici, logger, Ct);
            Assert.Equal([((int?)null, false)], (await KayitlarAsync(options, s5.SatirId)).Select(k => (k.GridSeferiId, k.IrsaliyeSonrasiEklendi)));
            Assert.Single(logger.Kayitlar, k => k.Seviye == LogLevel.Warning);
            Assert.Equal(4, (await DetayAsync(options, sefer)).IrsaliyeRevizyonNo);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KayitBagla_YukleniyorVeYolda_HepsiYaDaHicbiri_Gorunurluk_Surum_Sinir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var normal1 = await SatirAsync(options, ProjeA, 1);
            var normal2 = await SatirAsync(options, ProjeA, 2);
            var saha = await SatirAsync(options, SahaProje, 3);
            var bolunmus = await SatirAsync(options, ProjeB, 4);
            var geriAlinan = await SatirAsync(options, ProjeB, 5);
            foreach (var satir in new[] { normal1, normal2, saha, geriAlinan })
                Basarili(await TekilSevkAsync(options, satir, 10m, null));
            // Aynı partide iki sefersiz kayıt (6, sonra 10'a düzeltme): yalnız biri bağlanır, öteki etkilenmez.
            Basarili(await TekilSevkAsync(options, bolunmus, 6m, null));
            Basarili(await TekilSevkAsync(options, bolunmus, 10m, null));
            Basarili(await GridSifirlaAsync(options, geriAlinan));
            int K(SatirBilgisi s, int i = 0) => KayitlarAsync(options, s.SatirId).GetAwaiter().GetResult()[i].Id;
            var (k1, k2, kSaha, kBolunmus1, kBolunmus2, kGeri) = (K(normal1), K(normal2), K(saha), K(bolunmus), K(bolunmus, 1), K(geriAlinan));
            var yukleniyor = await SeferAcAsync(options, aracId, soforId);
            var yalnizNormal = new[] { (int)ProjeTipi.Normal };

            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                // Bağlanabilirler: sefersiz, geri alınmamış, yalnız görünür tip; en yeni sevk önce; arama ve sayfalama.
                var liste = await servis.BaglanabilirKayitlarAsync(yukleniyor, null, null, null, yalnizNormal, Ct);
                Assert.Equal([kBolunmus2, kBolunmus1, k2, k1], liste.Items.Select(k => k.Id));
                Assert.Contains(kSaha, (await servis.BaglanabilirKayitlarAsync(yukleniyor, null, null, null, TumTipler, Ct)).Items.Select(k => k.Id));
                Assert.Equal([k2], (await servis.BaglanabilirKayitlarAsync(yukleniyor, "b-2", null, null, yalnizNormal, Ct)).Items.Select(k => k.Id));
                var sayfa = await servis.BaglanabilirKayitlarAsync(yukleniyor, "PA-50", 2, 1, yalnizNormal, Ct);
                Assert.Equal((4, kBolunmus1), (sayfa.TotalCount, Assert.Single(sayfa.Items).Id));
                await Assert.ThrowsAsync<KayitBulunamadiException>(() => servis.BaglanabilirKayitlarAsync(999_999, null, null, null, TumTipler, Ct));
            }

            // Tarih sınırı: seferin açılışından bir günden fazla önce sevk edilmiş kayıt listede yok, bağlanamaz (409).
            var eskiSatir = await SatirAsync(options, ProjeA, 6);
            Basarili(await TekilSevkAsync(options, eskiSatir, 10m, null));
            var kEski = K(eskiSatir);
            await using (var db = new AppDbContext(options))
            {
                var acilis = await db.GridSeferleri.AsNoTracking().Where(s => s.Id == yukleniyor).Select(s => s.CreatedDate).SingleAsync();
                await db.GridSevkKayitlari.Where(k => k.Id == kEski).ExecuteUpdateAsync(x => x.SetProperty(k => k.SevkTarihi, acilis.AddDays(-1).AddMinutes(-1)));
                Assert.DoesNotContain(kEski, (await SeferServisi(db).BaglanabilirKayitlarAsync(yukleniyor, null, null, 100, TumTipler, Ct)).Items.Select(k => k.Id));
                var surumTarih = (await SeferServisi(db).DetayAsync(yukleniyor, TumTipler, Ct)).Version;
                Assert.Equal((409, GridIrsaliyeKurali.BaglamaTarihMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => SeferServisi(db).KayitBaglaAsync(yukleniyor, [k1, kEski], surumTarih, TumTipler, Ct))));
                // Sınırın hemen içi (açılıştan tam bir gün önce) listede görünür.
                await db.GridSevkKayitlari.Where(k => k.Id == kEski).ExecuteUpdateAsync(x => x.SetProperty(k => k.SevkTarihi, acilis.AddDays(-1)));
                Assert.Contains(kEski, (await SeferServisi(db).BaglanabilirKayitlarAsync(yukleniyor, null, null, 100, TumTipler, Ct)).Items.Select(k => k.Id));
                await db.GridSevkKayitlari.Where(k => k.Id == kEski).ExecuteUpdateAsync(x => x.SetProperty(k => k.SevkTarihi, acilis.AddDays(-3)));
            }

            // Görünmeyen tip, olmayan kayıt (400), geri alınmış (409), sınır (400): hiçbiri bağlanmaz.
            var surum = (await DetayAsync(options, yukleniyor)).Version;
            await using (var db = new AppDbContext(options))
            {
                var servis = SeferServisi(db);
                Assert.Equal((400, GridIrsaliyeKurali.BaglanamazKayitMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.KayitBaglaAsync(yukleniyor, [k1, kSaha], surum, yalnizNormal, Ct))));
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() => servis.KayitBaglaAsync(yukleniyor, [k1, 999_999], surum, TumTipler, Ct))).StatusCode);
                Assert.Equal((409, GridIrsaliyeKurali.BaglanmisKayitMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.KayitBaglaAsync(yukleniyor, [k1, kGeri], surum, TumTipler, Ct))));
                Assert.Equal(400, (await Assert.ThrowsAsync<IsKuraliException>(() =>
                    servis.KayitBaglaAsync(yukleniyor, [.. Enumerable.Range(1, GridIrsaliyeKurali.BaglamaEnFazla + 1)], surum, TumTipler, Ct))).StatusCode);
                Assert.Equal((409, NakliyeTanimKurali.KayitDegistiMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => servis.KayitBaglaAsync(yukleniyor, [k1], surum + 1, TumTipler, Ct))));
            }
            Assert.All(await TumKayitlarAsync(options), k => Assert.Null(k.GridSeferiId));

            // Yükleniyor sefere bağlama: yalnız sefer bağı ve iz; miktar/durum/teslim ve satır sayaçları değişmez; sürüm değişir.
            var sayacOnce = await SayaclarAsync(options, bolunmus.SatirId);
            var kayitOnce = (await KayitlarAsync(options, bolunmus.SatirId)).Select(k => (k.Miktar, k.Durum, k.TeslimAlinanMiktar)).ToList();
            GridSeferDetayi baglandi;
            await using (var db = new AppDbContext(options))
                baglandi = await SeferServisi(db).KayitBaglaAsync(yukleniyor, [k1, kBolunmus1], surum, yalnizNormal, Ct);
            Assert.Equal((2, 0, 16m), (baglandi.KalemSayisi, baglandi.IrsaliyeRevizyonNo, baglandi.ToplamMiktar));
            Assert.NotEqual(surum, baglandi.Version);
            var bolunmusKayitlar = await KayitlarAsync(options, bolunmus.SatirId);
            Assert.Equal([((int?)yukleniyor, false), (null, false)], bolunmusKayitlar.Select(k => (k.GridSeferiId, k.IrsaliyeSonrasiEklendi)));
            Assert.Equal(kayitOnce, bolunmusKayitlar.Select(k => (k.Miktar, k.Durum, k.TeslimAlinanMiktar)));
            Assert.Equal(sayacOnce, await SayaclarAsync(options, bolunmus.SatirId));
            Assert.NotNull(bolunmusKayitlar[0].SefereEklenmeTarihi);
            // Bağlı kayıt ikinci kez bağlanamaz (409); sonraki 3K işlemi bağı korur (FIFO teslim).
            await using (var db = new AppDbContext(options))
                Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() =>
                    SeferServisi(db).KayitBaglaAsync(yukleniyor, [k1], baglandi.Version, TumTipler, Ct))).StatusCode);
            Basarili(await UcKAsync(options, normal1, UcKDurum.TamGeldi, null));
            Assert.Equal([((int?)yukleniyor, GridSevkKaydiDurum.TeslimAlindi)], (await KayitlarAsync(options, normal1.SatirId)).Select(k => (k.GridSeferiId, k.Durum)));

            // Yolda sefere (30 gün içinde) bağlama: kesilmiş irsaliyeye sonradan ek; iki kayıt tek revizyon artışı.
            var yoldaSefer = await YolaCikarAsync(options, yukleniyor);
            await using (var db = new AppDbContext(options))
            {
                var yolda = await SeferServisi(db).KayitBaglaAsync(yukleniyor, [k2, kSaha], yoldaSefer.Version, TumTipler, Ct);
                Assert.Equal((yoldaSefer.IrsaliyeNo, 1, 4), (yolda.IrsaliyeNo, yolda.IrsaliyeRevizyonNo, yolda.KalemSayisi));
                Assert.Equal([true, true], yolda.Kayitlar.Where(k => k.Id == k2 || k.Id == kSaha).Select(k => k.IrsaliyeSonrasiEklendi));
                Assert.All(yolda.Kayitlar.Where(k => k.Id == k2 || k.Id == kSaha), k => Assert.Equal("Test Kullanıcısı", k.SefereEkleyen));
            }

            // 30 günden eski Yolda ve iptal sefere bağlama 409; kayıt sefersiz kalır.
            await using (var db = new AppDbContext(options))
            {
                await db.GridSeferleri.Where(s => s.Id == yukleniyor).ExecuteUpdateAsync(x => x.SetProperty(s => s.CikisTarihi, TurkeyTime.Now.AddDays(-31)));
                var eski = await SeferServisi(db).DetayAsync(yukleniyor, TumTipler, Ct);
                Assert.Equal((409, GridIrsaliyeKurali.IrsaliyeEskiMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => SeferServisi(db).KayitBaglaAsync(yukleniyor, [kBolunmus2], eski.Version, TumTipler, Ct))));
                var iptal = await SeferAcAsync(options, aracId, soforId);
                var iptalDetay = await SeferServisi(db).IptalAsync(iptal, "Araç arızalandı", (await SeferServisi(db).DetayAsync(iptal, TumTipler, Ct)).Version, TumTipler, Ct);
                Assert.Equal((409, GridIrsaliyeKurali.IptalSevkMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => SeferServisi(db).KayitBaglaAsync(iptal, [kBolunmus2], iptalDetay.Version, TumTipler, Ct))));
            }
            Assert.Null((await TumKayitlarAsync(options)).Single(k => k.Id == kBolunmus2).GridSeferiId);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Irsaliye_YalnizYolda_TcYalnizBurada_KimlikSilinmisKayitliDegil_GeriAlinanYok_EkIsareti()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            await using (var db = new AppDbContext(options))
                await db.Soforler.Where(s => s.Id == soforId).ExecuteUpdateAsync(x => x
                    .SetProperty(s => s.TcKimlikNoSifreli, Koruyucu.Sifrele(OrnekTc)).SetProperty(s => s.TcKimlikNoSonIki, OrnekTc[^2..]));
            var sefer = await SeferAcAsync(options, aracId, soforId);
            var s10 = await SatirAsync(options, ProjeA, 10);
            var s2 = await SatirAsync(options, ProjeA, 2);
            var geri = await SatirAsync(options, ProjeA, 3);
            var sahaSatiri = await SatirAsync(options, SahaProje, 4);
            foreach (var satir in new[] { s10, s2, geri, sahaSatiri })
                Basarili(await TekilSevkAsync(options, satir, 10m, sefer));
            Basarili(await GridSifirlaAsync(options, geri));

            var logger = new ToplayanLogger<GridSeferRaporService>();
            await using (var db = new AppDbContext(options))
            {
                // Yükleniyor seferin irsaliyesi yok (409); sefer yoksa 404. Sorgu durum değiştirmez.
                Assert.Equal((409, GridIrsaliyeKurali.IrsaliyeYokMesaji),
                    Hata(await Assert.ThrowsAsync<IsKuraliException>(() => RaporServisi(db, logger).IrsaliyeAsync(sefer, Ct))));
                await Assert.ThrowsAsync<KayitBulunamadiException>(() => RaporServisi(db, logger).IrsaliyeAsync(999_999, Ct));
                Assert.Null((await db.GridSeferleri.AsNoTracking().SingleAsync(s => s.Id == sefer)).IrsaliyeNo);
            }
            var cikis = await YolaCikarAsync(options, sefer);
            var ek = await SatirAsync(options, ProjeA, 5);
            Basarili(await TekilSevkAsync(options, ek, 3m, sefer, ekOnayi: true));

            GridSeferBelgesi belge;
            uint surumOnce;
            await using (var db = new AppDbContext(options))
            {
                surumOnce = (await db.GridSeferleri.AsNoTracking().SingleAsync(s => s.Id == sefer)).Version;
                belge = await RaporServisi(db, logger).IrsaliyeAsync(sefer, Ct);
                Assert.Equal(surumOnce, (await db.GridSeferleri.AsNoTracking().SingleAsync(s => s.Id == sefer)).Version);
            }
            Assert.Equal((cikis.IrsaliyeNo, 1, "34 ABC 123", "Deneme Şoför", OrnekTc), (belge.IrsaliyeNo, belge.IrsaliyeRevizyonNo, belge.AracPlaka, belge.SoforAdSoyad, belge.SoforTcKimlikNo));
            // Aracın tamamı (saha projesi dahil, proje tipi sınırı yok), geri alınan yok; sandık no doğal sırada (2, 5, 10).
            Assert.Equal(["PA-500", "PA-500-SAHA"], belge.Projeler.Select(p => p.ProjeNo));
            Assert.Equal("M", belge.Projeler[0].Musteri);
            Assert.Equal(["2", "5", "10"], belge.Projeler[0].Kalemler.Select(k => k.SandikNo));
            Assert.Empty(belge.GeriAlinanlar);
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

            // Handler: dosya adı, PDF baytları; sefer raporu (TC'siz) aynı modeli TC'siz üretir.
            await using (var db = new AppDbContext(options))
            {
                var handler = new GridSeferRaporQueryHandlers(RaporServisi(db, logger), new GridSeferRaporDosyaService(),
                    new TipRolleri(TumTipler), Kullanici);
                var dosya = (await handler.Handle(new GridSeferIrsaliyeQuery { Id = sefer }, Ct)).Value!;
                Assert.StartsWith($"Irsaliye_{cikis.IrsaliyeNo}_", dosya.DosyaAdi);
                Assert.Equal((DosyaIcerigi.PdfTuru, "%PDF"), (dosya.IcerikTuru, Encoding.ASCII.GetString(dosya.Icerik, 0, 4)));
                var rapor = await RaporServisi(db, logger).SeferRaporuAsync(sefer, [(int)ProjeTipi.Normal], Ct);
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
                Assert.Equal(GridIrsaliyeKurali.KimlikKayitliDegil, (await RaporServisi(db, logger).IrsaliyeAsync(sefer, Ct)).SoforTcKimlikNo);
                await db.Soforler.Where(s => s.Id == soforId).ExecuteUpdateAsync(x => x
                    .SetProperty(s => s.TcKimlikNoSifreli, "bozuk").SetProperty(s => s.TcKimlikNoSonIki, "46"));
                Assert.Equal(GridIrsaliyeKurali.KimlikOkunamadi, (await RaporServisi(db, logger).IrsaliyeAsync(sefer, Ct)).SoforTcKimlikNo);
            }
            Assert.All(logger.Kayitlar, k => Assert.DoesNotContain(OrnekTc, k.Mesaj));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_DonemRaporu_SuzgecGorunurluk_PdfExcel_1000Siniri()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var seferA = await SeferAcAsync(options, aracId, soforId);
            var seferB = await SeferAcAsync(options, aracId, soforId);
            Basarili(await TekilSevkAsync(options, await SatirAsync(options, ProjeA, 1), 10m, seferA));
            Basarili(await TekilSevkAsync(options, await SatirAsync(options, SahaProje, 2), 4m, seferA));
            Basarili(await TekilSevkAsync(options, await SatirAsync(options, ProjeB, 3), 5m, seferB));
            await YolaCikarAsync(options, seferA);
            var yalnizNormal = new[] { (int)ProjeTipi.Normal };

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
                // Süzgeç liste ile aynıdır: durum ve arama (proje no yalnız görünür tipte).
                Assert.Equal([seferA], (await servis.DonemRaporuAsync(new(GridSeferDurum.Yolda, null, null, null, null, null), yalnizNormal, true, Ct)).Seferler.Select(s => s.Id));
                await Assert.ThrowsAsync<KayitBulunamadiException>(() => servis.DonemRaporuAsync(new(null, null, null, "SAHA", null, null), yalnizNormal, true, Ct));
                Assert.Equal([seferA], (await servis.DonemRaporuAsync(new(null, null, null, "SAHA", null, null), TumTipler, true, Ct)).Seferler.Select(s => s.Id));

                // Excel sayfa ve sütunları; PDF üretilir.
                var dosyalar = new GridSeferRaporDosyaService();
                using var kitap = new XLWorkbook(new MemoryStream(dosyalar.DonemExcel(rapor)));
                Assert.Equal(["Seferler", "Araçlar", "Şoförler", "Kalemler"], kitap.Worksheets.Select(w => w.Name));
                var kalemler = kitap.Worksheet("Kalemler");
                Assert.Equal(GridSeferRaporDosyaService.KalemlerBasliklari, Enumerable.Range(1, GridSeferRaporDosyaService.KalemlerBasliklari.Length).Select(c => kalemler.Cell(5, c).GetString()));
                Assert.Equal(["PA-501", "PA-500"], new[] { kalemler.Cell(6, 3).GetString(), kalemler.Cell(7, 3).GetString() });
                Assert.True(kalemler.Row(8).IsEmpty());
                Assert.Equal(a.IrsaliyeNo, kitap.Worksheet("Seferler").Cell(7, 2).GetString());
                Assert.StartsWith("%PDF", Encoding.ASCII.GetString(dosyalar.DonemPdf(rapor), 0, 4));
            }

            // 1000 sınırı: 1001 sefer → 400 "Süzgeci daraltın"; 1000 sefer rapor verir.
            await using (var db = new AppDbContext(options))
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "GridSeferleri" ("SeferNo", "Durum", "AracId", "SoforId", "AracPlaka", "SoforAdSoyad", "CreatedDate")
                    SELECT 'GS-1999-' || lpad(g::text, 6, '0'), 1, {aracId}, {soforId}, '34ABC123', 'Deneme Şoför', now()
                    FROM generate_series(1, 998) g
                    """);
                var servis = RaporServisi(db, NullLogger<GridSeferRaporService>.Instance);
                Assert.Equal(GridIrsaliyeKurali.RaporEnFazlaSefer, (await servis.DonemRaporuAsync(new(null, null, null, null, null, null), TumTipler, true, Ct)).Seferler.Count);
                await SeferAcAsync(options, aracId, soforId);
                var hata = await Assert.ThrowsAsync<IsKuraliException>(() => servis.DonemRaporuAsync(new(null, null, null, null, null, null), TumTipler, true, Ct));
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
                var excel = await servis.DonemRaporuAsync(new(null, null, null, null, null, null), TumTipler, true, Ct);
                Assert.Equal((GridIrsaliyeKurali.RaporEnFazlaKalem, true), (excel.Seferler.Sum(s => s.Kalemler.Count), excel.KalemlerKisaltildi));
                var pdf = await servis.DonemRaporuAsync(new(null, null, null, null, null, null), [(int)ProjeTipi.Normal], false, Ct);
                Assert.Equal((0, false), (pdf.Seferler.Sum(s => s.Kalemler.Count), pdf.KalemlerKisaltildi));
                Assert.Equal(1, pdf.Seferler.Single(s => s.Id == seferA).GizliKalemSayisi);
                Assert.Equal("İlk 50.000 kalem", GridIrsaliyeKurali.KalemSiniriMetni);
            }
        });
    }

    // ===================== Yardımcılar =====================

    private static GridSeferRaporService RaporServisi(AppDbContext db, ILogger<GridSeferRaporService> logger) =>
        new(db, Koruyucu, Kullanici, logger);

    private static async Task<GridSeferDetayi> DetayAsync(DbContextOptions<AppDbContext> options, int sefer)
    {
        await using var db = new AppDbContext(options);
        return await SeferServisi(db).DetayAsync(sefer, TumTipler, Ct);
    }

    /// <summary>Seferi ekranda görülen yükle yola çıkarır (irsaliye numarası verilir).</summary>
    private static async Task<GridSeferDetayi> YolaCikarAsync(DbContextOptions<AppDbContext> options, int sefer)
    {
        await using var db = new AppDbContext(options);
        var detay = await SeferServisi(db).DetayAsync(sefer, TumTipler, Ct);
        return await SeferServisi(db).YolaCiktiAsync(sefer, detay.Version, detay.KalemSayisi, detay.ToplamMiktar, TumTipler, Ct);
    }

    private static async Task<List<GridSevkKaydi>> TumKayitlarAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        return await db.GridSevkKayitlari.AsNoTracking().OrderBy(k => k.Id).ToListAsync();
    }

    private static async Task<string> BaglantiAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        return db.Database.GetConnectionString()!;
    }

    /// <summary>Verilen proje tiplerinin Grid R'si olan kullanıcı (görünürlük kuralı için).</summary>
    private sealed class TipRolleri(IReadOnlyCollection<int> tipler) : IRolService
    {
        public Task<bool> HasUserPermissionAsync(int user, string menu, YetkiTipi required, CancellationToken ct = default) =>
            Task.FromResult(tipler.Any(t => _3K.Core.Constants.ProjeTipiYetkiKodlari.Getir(t)?.GridModulu == menu));
        public Task<List<MenuTanimi>> GetMenuAgaciAsync(CancellationToken ct = default) => Task.FromResult(new List<MenuTanimi>());
        public Task<List<RolYetki>> GetRolYetkileriAsync(int rolId, CancellationToken ct = default) => Task.FromResult(new List<RolYetki>());
        public Task YetkileriGuncelleAsync(int rolId, List<RolYetki> yetkiler, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
