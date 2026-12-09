using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using _3K.Application.Common;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;

namespace _3K.Application.Tests;

/// <summary>
/// Grid Nakliye Faz 5 düzeltme turu, gerçek PostgreSQL ile: irsaliye Grid'e gelen adedi asla değiştirmez (çeki revizyonu
/// istenen adedi Grid durumuna dokunmadan değiştirdiğinde satır engellidir); irsaliyesiz kayıt tanımı (yolda, parti açık,
/// projeli); devam partisinde girebilir miktar Grid'de bekleyenle sınırlı; irsaliye hareketi eski Grid açıklamasını
/// "Not:" olarak yazmaz. Veriler uydurmadır.
/// </summary>
public sealed partial class GridSeferleriPostgresTests
{
    /// <summary>
    /// Çeki revizyonu Tam Geldi satırın istenen adedini Grid durumuna dokunmadan 15'e ya da 8'e çeker
    /// (<c>CekiRevizyonUygulayici</c>; burada doğrudan kurulur). Tekil Tam Geldi komutu Grid'e geleni istenene eşitlediği
    /// için irsaliye bu satırı sevk ederse Grid'e gelen adet değişirdi: satır "miktar uyumsuz" engeliyle reddedilir, hiçbir
    /// şey yazılmaz. Eksik Geldi satırında Trafo payı varsa da aynı engel.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_RevizyonSonrasiTamGeldi_IstenenDegisti_IrsaliyeGrideGeleniDegistirmez_Engellidir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            foreach (var (no, istenen) in new[] { (1, 15m), (2, 8m) })
            {
                var satir = await SatirAsync(options, ProjeA, no);
                Basarili(await GridDurumAsync(options, satir, GridDurum.TamGeldi));
                await using (var db = new AppDbContext(options))
                    await db.CekiSatirlari.Where(s => s.Id == satir.SatirId).ExecuteUpdateAsync(x => x.SetProperty(s => s.IstenenAdet, istenen));
                var once = await SayaclarAsync(options, satir.SatirId);
                Assert.Equal(10m, once.GridGelen);

                var sonuc = await IrsaliyeAsync(options, aracId, soforId, [(satir, 8m)]);
                Assert.Equal((409, GridIrsaliyeGirebilirKurali.MiktarUyumsuzMesaji),
                    (sonuc.StatusCode, Assert.Single(Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(sonuc.Error!.Issues)).Mesaj));
                Assert.Equal(once, await SayaclarAsync(options, satir.SatirId));
                Assert.Empty(await KayitlarAsync(options, satir.SatirId));
            }

            // Eksik Geldi satırında Trafo payı (eski veri): tekil Eksik Geldi Trafo'yu sıfırlar; irsaliye bu satırı almaz.
            var trafolu = await SatirAsync(options, ProjeA, 3);
            Basarili(await GridDurumAsync(options, trafolu, GridDurum.EksikGeldi, gridGelen: 6m));
            await using (var db = new AppDbContext(options))
                await db.CekiSatirlari.Where(s => s.Id == trafolu.SatirId).ExecuteUpdateAsync(x => x.SetProperty(s => s.TrafoSevkAdet, 2m));
            var trafoOnce = await SayaclarAsync(options, trafolu.SatirId);
            var red = await IrsaliyeAsync(options, aracId, soforId, [(trafolu, 4m)]);
            Assert.Equal(409, red.StatusCode);
            Assert.Equal(trafoOnce, await SayaclarAsync(options, trafolu.SatirId));
            Assert.Equal(0, await SeferSayisiAsync(options));
        });
    }

    /// <summary>
    /// İrsaliyesiz kayıt yalnız yoldaki, partisi açık ve projeli sefersiz kayıttır: 3K'nın teslim aldığı (ya da yeni parti
    /// açılınca kapanan) önceki parti kaydı irsaliyesiz listede ve sayıda yoktur, irsaliyeye bağlanamaz (409).
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IrsaliyesizKayit_YalnizYoldaVeAcikParti_TeslimAlinmisKapanmisGirmez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            Basarili(await TekilSevkAsync(options, satir, 6m));
            Basarili(await UcKAsync(options, satir, UcKDurum.TamGeldi, null));
            var teslimAlinan = Assert.Single(await KayitlarAsync(options, satir.SatirId));
            Assert.Equal(GridSevkKaydiDurum.TeslimAlindi, teslimAlinan.Durum);
            // Parçalı devam (yeni parti, sefersiz): önceki parti kaydı kapanır, yeni kayıt yolda.
            Basarili(await TekilSevkAsync(options, satir, 4m));
            var kayitlar = await KayitlarAsync(options, satir.SatirId);
            Assert.Equal([(1, true, GridSevkKaydiDurum.TeslimAlindi), (2, false, GridSevkKaydiDurum.Yolda)],
                kayitlar.Select(k => (k.PartiNo, k.PartiKapandi, k.Durum)));

            await using (var db = new AppDbContext(options))
                Assert.Equal([kayitlar[1].Id], (await SeferServisi(db).IrsaliyesizSevklerAsync(null, null, null, ProjeGorunurlukKapsami.Tumu, Ct)).Items.Select(k => k.Id));
            var red = await IrsaliyeAsync(options, aracId, soforId, [], [teslimAlinan.Id]);
            Assert.Equal((409, GridIrsaliyeKurali.KayitBaglanmisMesaji),
                (red.StatusCode, Assert.Single(Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(red.Error!.Issues)).Mesaj));
            Assert.Null((await KayitlarAsync(options, satir.SatirId))[0].GridSeferiId);
            // Yoldaki açık parti kaydı bağlanır.
            Basarili(await IrsaliyeAsync(options, aracId, soforId, [], [kayitlar[1].Id]));
        });
    }

    /// <summary>
    /// Devam partisinde girebilir miktar devam kararının üst sınırı ile Grid'de bekleyenin küçüğüdür; irsaliye hareketi
    /// satırın Grid açıklamasını "Not:" olarak yazmaz ve alanı korur (tekil sevk aynı kalır).
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_DevamPartisiGrideBekleyenleSinirli_IrsaliyeHareketiNotYazmaz_AciklamaKorunur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            // Transfer telafisi: devam üst sınırı 3 (başka projeye verilen), Grid'de bekleyen 0 (gelen 10'un tamamı 3K'da).
            var kaynak = await SatirAsync(options, ProjeA, 1);
            var hedef = await SatirAsync(options, ProjeB, 1);
            Basarili(await TekilSevkAsync(options, kaynak, 10m));
            Basarili(await UcKAsync(options, kaynak, UcKDurum.TamGeldi, null));
            Basarili(await GridDurumAsync(options, hedef, GridDurum.Gelmedi));
            Basarili(await UcKAsync(options, hedef, UcKDurum.ProjedenKarsilandi, 3m, kaynakSatirId: kaynak.SatirId, kaynakProjeNo: "PA-500"));
            await using (var db = new AppDbContext(options))
                await db.CekiSatirlari.Where(x => x.Id == kaynak.SatirId).ExecuteUpdateAsync(x => x
                    .SetProperty(c => c.YenidenSevkGerekliAdet, 0m).SetProperty(c => c.GridSevkDurumuId, (int)GridSevkDurum.SevkEdildi));
            Assert.Equal(GridSevkPartiTuru.TransferTelafi, await DevamTuruAsync(options, kaynak));
            var kaynakOnce = await SayaclarAsync(options, kaynak.SatirId);
            var red = await IrsaliyeAsync(options, aracId, soforId, [(kaynak, 3m)]);
            Assert.Equal((409, GridIrsaliyeGirebilirKurali.GriddeBekleyenYokMesaji),
                (red.StatusCode, Assert.Single(Assert.IsAssignableFrom<IEnumerable<GridIrsaliyeEngeli>>(red.Error!.Issues)).Mesaj));
            Assert.Equal(kaynakOnce, await SayaclarAsync(options, kaynak.SatirId));

            // Grid açıklaması korunur, irsaliye hareketine "Not:" yazılmaz.
            var notlu = await SatirAsync(options, ProjeA, 2);
            await using (var k = new Kapsam(options, true, null))
                Basarili(await new _3K.Application.Features.GridIslemleri.Commands.GridDurumGuncelleCommandHandler(
                        k.Uow, Kullanici, new _3K.Infrastructure.Services.DurumHesaplaService(), k.Hareket, new Lookup(), new OrtakSaha(), k.Baglam)
                    .Handle(new _3K.Application.Features.GridIslemleri.Commands.GridDurumGuncelleCommand
                    {
                        CekiSatiriId = notlu.SatirId, ProjeId = notlu.ProjeId, YeniDurumId = (int)GridDurum.TamGeldi, Aciklama = "ambalaj hasarlı"
                    }, Ct));
            await IrsaliyeIdAsync(options, aracId, soforId, (notlu, 10m));
            await using (var db = new AppDbContext(options))
                Assert.Equal("ambalaj hasarlı", (await db.CekiSatirlari.AsNoTracking().SingleAsync(s => s.Id == notlu.SatirId)).GridAciklama);
            var son = (await HareketlerAsync(options, notlu.SatirId))[^1];
            Assert.Equal("Durum: TamGeldi | Sevk Durumu: SevkEdildi (10 Adet) | Gelen: 10", son.Aciklama);
        });
    }

    /// <summary>
    /// 403 kalır (yetki çözümleyicisi kapalı başarısız): olmayan çeki satırı ya da projesi silinmiş kayıt irsaliyeye konursa
    /// 403 ve hiçbir şey yazılmaz. İrsaliyeye ek de aynı izinleri ister: başka tipteki satır, başka tipteki kayıt ya da
    /// grid-seferleri W'siz kullanıcı 403.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IrsaliyeVeEkYetkisi_OlmayanSatirSilinmisProjeKaydi_BaskaTip_403HicbirSeyYazilmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var normal = await SatirAsync(options, ProjeA, 1);
            var saha = await SatirAsync(options, SahaProje, 2);
            Basarili(await GridDurumAsync(options, normal, GridDurum.TamGeldi));
            Basarili(await GridDurumAsync(options, saha, GridDurum.TamGeldi));
            var sahaKaydiSatiri = await SatirAsync(options, SahaProje, 3);
            Basarili(await TekilSevkAsync(options, sahaKaydiSatiri, 10m));
            var sahaKaydi = Assert.Single(await KayitlarAsync(options, sahaKaydiSatiri.SatirId)).Id;
            // Projesi silinmiş kayıt (bağ boşalmış; kopyalar duruyor).
            var silinenProjeSatiri = await SatirAsync(options, ProjeB, 4);
            Basarili(await TekilSevkAsync(options, silinenProjeSatiri, 10m));
            var silinenKayit = Assert.Single(await KayitlarAsync(options, silinenProjeSatiri.SatirId)).Id;
            await using (var db = new AppDbContext(options))
                await db.GridSevkKayitlari.Where(k => k.Id == silinenKayit).ExecuteUpdateAsync(x => x.SetProperty(k => k.ProjeId, (int?)null));

            var seferW = YetkiKodlari.GridNakliye.GridSeferleri;
            var tumu = OrtakRoller.Yalniz(seferW, YetkiKodlari.Sandik.GridModulu, YetkiKodlari.Saha.GridModulu);
            async Task<Result<GridSeferDetayi>> YetkiyleAsync<TIstek>(OrtakRoller roller, TIstek istek)
                where TIstek : MediatR.IRequest<Result<GridSeferDetayi>>
            {
                await using var k = new IrsaliyeKapsami(options);
                var cozumleyici = new RequestMenuPermissionResolver(k.Uow, new _3K.Infrastructure.Repositories.EntityFrameworkReadQueryExecutor(), Kullanici);
                return await new _3K.Application.Behaviors.AuthorizationBehavior<TIstek, Result<GridSeferDetayi>>(Kullanici, roller, cozumleyici)
                    .Handle(istek, () => istek switch
                    {
                        GridIrsaliyeOlusturCommand o => k.Handler.Handle(o, Ct),
                        GridIrsaliyeyeEkleCommand e => k.Handler.Handle(e, Ct),
                        _ => throw new NotSupportedException()
                    }, Ct);
            }
            GridIrsaliyeOlusturCommand Olustur(List<GridIrsaliyeKalemi> kalemler, List<int> kayitlar) =>
                new() { IslemAnahtari = Guid.NewGuid(), AracId = aracId, SoforId = soforId, Kalemler = kalemler, KayitIdler = kayitlar };

            Assert.Equal(403, (await YetkiyleAsync(tumu, Olustur([new(normal.SatirId, 10m), new(999_999, 1m)], []))).StatusCode);
            Assert.Equal(403, (await YetkiyleAsync(tumu, Olustur([new(normal.SatirId, 10m)], [silinenKayit]))).StatusCode);
            Assert.Equal(0, await SeferSayisiAsync(options));
            Assert.Empty(await KayitlarAsync(options, normal.SatirId));

            // Ek: yalnız normal tipte bir irsaliye; sonra ek denemeleri.
            var sefer = await YetkiyleAsync(tumu, Olustur([new(normal.SatirId, 10m)], []));
            Basarili(sefer);
            GridIrsaliyeyeEkleCommand Ekle(List<GridIrsaliyeKalemi> kalemler, List<int> kayitlar) =>
                new() { Id = sefer.Value!.Id, Version = sefer.Value.Version, IslemAnahtari = Guid.NewGuid(), Kalemler = kalemler, KayitIdler = kayitlar };
            var yalnizNormal = OrtakRoller.Yalniz(seferW, YetkiKodlari.Sandik.GridModulu);
            Assert.Equal(403, (await YetkiyleAsync(yalnizNormal, Ekle([new(saha.SatirId, 10m)], []))).StatusCode);
            Assert.Equal(403, (await YetkiyleAsync(yalnizNormal, Ekle([], [sahaKaydi]))).StatusCode);
            Assert.Equal(403, (await YetkiyleAsync(OrtakRoller.Yalniz(YetkiKodlari.Sandik.GridModulu, YetkiKodlari.Saha.GridModulu),
                Ekle([new(saha.SatirId, 10m)], [sahaKaydi]))).StatusCode);
            var detay = await DetayAsync(options, sefer.Value!.Id);
            Assert.Equal((0, 1, sefer.Value.Version), (detay.IrsaliyeRevizyonNo, detay.KalemSayisi, detay.Version));
            Assert.Empty(await KayitlarAsync(options, saha.SatirId));
            Assert.Null((await KayitlarAsync(options, sahaKaydiSatiri.SatirId))[0].GridSeferiId);
            // İzinler tamamsa ek yapılır.
            Basarili(await YetkiyleAsync(tumu, Ekle([new(saha.SatirId, 10m)], [sahaKaydi])));
        });
    }

    /// <summary>
    /// Kayıt tablosunu tutan bir irsaliye sürerken çeki satırı silme (kapatıcı ve SET NULL) bekler; irsaliye bitince silme
    /// tamamlanır ve kayıtlar tutarlı kapanır. Silinen satır sonradan irsaliyeye konursa irsaliye oluşmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IrsaliyeSurerkenSatirSilme_Bekler_SonraTutarliKapanir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            Basarili(await TekilSevkAsync(options, satir, 10m));

            // Sürmekte olan irsaliye: tabloyu aynı kipte tutan, henüz commit edilmemiş transaction.
            await using var tutucu = new Npgsql.NpgsqlConnection(await BaglantiAsync(options));
            await tutucu.OpenAsync();
            await using var tx = await tutucu.BeginTransactionAsync();
            await using (var komut = new Npgsql.NpgsqlCommand("LOCK TABLE \"GridSevkKayitlari\" IN SHARE ROW EXCLUSIVE MODE", tutucu, tx))
                await komut.ExecuteNonQueryAsync();
            var silme = Task.Run(() => CekiSatirSilAsync(options, [satir.SatirId]));
            await KilitBeklenenAsync(options);
            Assert.False(silme.IsCompleted);
            await tx.CommitAsync();
            Basarili(await silme);

            await using (var db = new AppDbContext(options))
            {
                var kayit = await db.GridSevkKayitlari.AsNoTracking().SingleAsync();
                Assert.Equal(((int?)null, GridSevkKaydiDurum.GeriAlindi, true), (kayit.CekiSatiriId, kayit.Durum, kayit.PartiKapandi));
            }
            var sonuc = await IrsaliyeAsync(options, aracId, soforId, [(satir, 10m)]);
            Assert.False(sonuc.IsSuccess);
            Assert.Equal(0, await SeferSayisiAsync(options));
        });
    }

    /// <summary>
    /// Ölçüm: N kalemli irsaliyenin (en büyükte <see cref="GridIrsaliyeKurali.KayitEnFazla"/> irsaliyesiz kayıtla birlikte)
    /// tek başına süresi ve aynı boyutta bir irsaliye kayıt tablosunu tutarken başka projedeki
    /// tekil Grid sevkinin yanıt süresi (iş commit'i irsaliyeyi beklemez; commit sonrası uzlaştırması tablo kilidini bekler).
    /// Eşzamanlı durumda irsaliye ya tamamen yazılır ya da (Serializable çakışması) hiçbir şey yazılmaz; tekil sevkin kaydı
    /// her durumda yazılır. Karşılaştırma için aynı boyutta toplu Grid sevki (sınırı yok) aynı eşzamanlılıkla koşulur. Planlayıcının
    /// sıralı taraması açık ve kapalı (büyük tablodaki indeks taramasına yakın) iki koşu. Sonuçlar test çıktısına yazılır; üst
    /// sınır bu ölçüme göre seçilir.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Olcum_EnCokKalemliIrsaliye_VeEsZamanliTekilSevkYanitSuresi()
    {
        await FinansPostgresTests.InDatabase(async tabanOptions =>
        {
            var (aracId, soforId) = await TohumAsync(tabanOptions);
            string baglanti;
            await using (var db = new AppDbContext(tabanOptions))
                baglanti = db.Database.GetConnectionString()!;
            var sira = 5000;
            var tekilNo = 1;
            foreach (var (planAdi, planBaglantisi) in new[]
            {
                ("sıralı tarama açık", baglanti),
                ("sıralı tarama kapalı", new Npgsql.NpgsqlConnectionStringBuilder(baglanti) { Options = "-c enable_seqscan=off" }.ConnectionString)
            })
            {
                var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(planBaglantisi).Options;
                await OlcAsync(options, planAdi);
            }

            async Task<List<SatirBilgisi>> TamGelenlerAsync(DbContextOptions<AppDbContext> options, int adet)
            {
                await using var db = new AppDbContext(options);
                var cekiSatirlari = Enumerable.Range(sira, adet).Select(i => new CekiSatiri
                {
                    CekiId = ProjeA, SiraNo = i, BarkodNo = $"O-{i}", Aciklama = "Ürün", CekideGecenSandikNo = $"S{i}",
                    IstenenAdet = 10, BirimId = (int)Birim.Adet, GridDurumuId = (int)GridDurum.TamGeldi, GridGelenAdet = 10
                }).ToList();
                var sandiklar = Enumerable.Range(sira, adet).Select(i => new Sandik
                {
                    ProjeId = ProjeA, SandikNo = $"S{i}", DurumId = (int)SandikDurum.Hazirlaniyor
                }).ToList();
                sira += adet;
                db.AddRange(cekiSatirlari);
                db.AddRange(sandiklar);
                await db.SaveChangesAsync();
                db.SandikIcerikleri.AddRange(cekiSatirlari.Select((s, i) => new SandikIcerik { SandikId = sandiklar[i].Id, CekiSatiriId = s.Id, TahsisMiktari = 10 }));
                await db.SaveChangesAsync();
                return cekiSatirlari.Select((s, i) => new SatirBilgisi(s.Id, ProjeA, sandiklar[i].Id, 0)).ToList();
            }

            async Task OlcAsync(DbContextOptions<AppDbContext> options, string planAdi)
            {
                // Isınma (model kurulumu ölçüme girmesin).
                await IrsaliyeIdAsync(options, aracId, soforId, ((await TamGelenlerAsync(options, 1))[0], 1m));
                Basarili(await TopluSevkAsync(options, ProjeA, [(await TamGelenlerAsync(options, 1))[0].SatirId]));
                foreach (var adet in new[] { 50, 100, GridIrsaliyeKurali.KalemEnFazla })
                {
                    var yalniz = await TamGelenlerAsync(options, adet);
                    // En büyük boyutta sınır kadar irsaliyesiz kayıt da bağlanır (en kötü durum).
                    var kayitIdler = new List<int>();
                    if (adet == GridIrsaliyeKurali.KalemEnFazla)
                    {
                        var irsaliyesiz = await TamGelenlerAsync(options, GridIrsaliyeKurali.KayitEnFazla);
                        Basarili(await TopluSevkAsync(options, ProjeA, irsaliyesiz.Select(s => s.SatirId).ToList()));
                        await using var db = new AppDbContext(options);
                        var kimlikler = irsaliyesiz.Select(s => s.SatirId).ToList();
                        kayitIdler = await db.GridSevkKayitlari.Where(k => k.CekiSatiriId != null && kimlikler.Contains(k.CekiSatiriId.Value))
                            .Select(k => k.Id).ToListAsync();
                        Assert.Equal(GridIrsaliyeKurali.KayitEnFazla, kayitIdler.Count);
                    }
                    var saat = System.Diagnostics.Stopwatch.StartNew();
                    Basarili(await IrsaliyeAsync(options, aracId, soforId, yalniz.Select(s => (s, 10m)), kayitIdler));
                    var yalnizMs = saat.ElapsedMilliseconds;

                    var satirlar = await TamGelenlerAsync(options, adet);
                    var tekilSatir = await SatirAsync(options, ProjeB, tekilNo++);
                    var seferOnce = await SeferSayisiAsync(options);
                    saat.Restart();
                    var irsaliye = Task.Run(() => IrsaliyeAsync(options, aracId, soforId, satirlar.Select(s => (s, 10m))));
                    await TabloKilidiTutulanaKadarAsync(options, irsaliye);
                    var tekilSaat = System.Diagnostics.Stopwatch.StartNew();
                    var tekilKod = await HataKoduAsync(() => TekilSevkAsync(options, tekilSatir, 10m));
                    var tekilMs = tekilSaat.ElapsedMilliseconds;
                    var sonuc = await irsaliye;
                    var esZamanliMs = saat.ElapsedMilliseconds;

                    // Başarılı tekil sevkin kaydı (uzlaştırması irsaliyeyi bekler) yazılmıştır.
                    Assert.Equal(tekilKod is null ? [10m] : [], (await KayitlarAsync(options, tekilSatir.SatirId)).Select(k => k.Miktar));
                    await using (var db = new AppDbContext(options))
                    {
                        var kimlikler = satirlar.Select(s => s.SatirId).ToList();
                        var sevkliSatir = await db.CekiSatirlari.CountAsync(c => kimlikler.Contains(c.Id) && c.GridSevkMiktari != null);
                        var kayitSayisi = await db.GridSevkKayitlari.CountAsync(k => k.CekiSatiriId != null && kimlikler.Contains(k.CekiSatiriId.Value));
                        // Hepsi ya da hiçbiri.
                        Assert.Equal(sonuc.IsSuccess ? (adet, adet, seferOnce + 1) : (0, 0, seferOnce),
                            (sevkliSatir, kayitSayisi, await SeferSayisiAsync(options)));
                    }
                    if (!sonuc.IsSuccess)
                        Assert.Equal((409, GridIrsaliyeKurali.EsZamanliMesaji), (sonuc.StatusCode, sonuc.Error!.Message));

                    // Taban çizgisi: aynı boyutta toplu Grid sevki (kayıt tablosunu tutmaz) tek başına ve eşzamanlı tekil sevkle.
                    var topluYalniz = await TamGelenlerAsync(options, adet);
                    saat.Restart();
                    Basarili(await TopluSevkAsync(options, ProjeA, topluYalniz.Select(s => s.SatirId).ToList()));
                    var topluYalnizMs = saat.ElapsedMilliseconds;
                    var topluSatirlar = await TamGelenlerAsync(options, adet);
                    var topluTekil = await SatirAsync(options, ProjeB, tekilNo++);
                    saat.Restart();
                    var toplu = Task.Run(() => HataKoduAsync(() => TopluSevkAsync(options, ProjeA, topluSatirlar.Select(s => s.SatirId).ToList())));
                    await Task.Delay(Math.Max(10, (int)(topluYalnizMs / 3)));
                    tekilSaat.Restart();
                    var topluTekilKod = await HataKoduAsync(() => TekilSevkAsync(options, topluTekil, 10m));
                    var topluTekilMs = tekilSaat.ElapsedMilliseconds;
                    var topluKod = await toplu;
                    var topluMs = saat.ElapsedMilliseconds;

                    static string Sonuc(int? kod) => kod is null ? "yazıldı" : $"{kod}, hiçbir şey yazılmadı";
                    cikti.WriteLine($"{planAdi}, {adet} kalem + {kayitIdler.Count} kayıt: irsaliye tek başına {yalnizMs} ms; eşzamanlı irsaliye {esZamanliMs} ms " +
                        $"({(sonuc.IsSuccess ? "yazıldı" : "409, hiçbir şey yazılmadı")}), tekil sevk {tekilMs} ms ({Sonuc(tekilKod)}); " +
                        $"taban: toplu sevk tek başına {topluYalnizMs} ms, eşzamanlı {topluMs} ms ({Sonuc(topluKod)}), tekil sevk {topluTekilMs} ms ({Sonuc(topluTekilKod)}).");
                }
            }
        });
    }

    /// <summary>İrsaliye kayıt tablosunu SHARE ROW EXCLUSIVE kipte tutmaya başlayana (ya da bitene) kadar bekler.</summary>
    private static async Task TabloKilidiTutulanaKadarAsync(DbContextOptions<AppDbContext> options, Task irsaliye)
    {
        await using var db = new AppDbContext(options);
        for (var i = 0; i < 500 && !irsaliye.IsCompleted; i++)
        {
            var tutuluyor = (await db.Database.SqlQueryRaw<int>(
                """
                SELECT count(*)::int AS "Value" FROM pg_locks l JOIN pg_class c ON c.oid = l.relation
                WHERE c.relname = 'GridSevkKayitlari' AND l.mode = 'ShareRowExclusiveLock' AND l.granted
                """).ToListAsync()).Single();
            if (tutuluyor > 0)
                return;
            await Task.Delay(10);
        }
    }

    /// <summary>
    /// Dış bir bağlantı kayıt tablosunu SHARE ROW EXCLUSIVE kipte tutarken irsaliye tablo kilidini
    /// <c>GridIrsaliyeKayitService.KilitBeklemeSiniri</c> (5 sn) kadar bekler, sonra 409 "kilit meşgul" alır; sefer, kayıt ve
    /// satırın sayaçları değişmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IrsaliyeTabloKilidiBeklemesiAsilir_409KilitMesgul_HicbirSeyYazilmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            Basarili(await GridDurumAsync(options, satir, GridDurum.TamGeldi));
            var once = await SayaclarAsync(options, satir.SatirId);
            var hareketOnce = await HareketlerAsync(options, satir.SatirId);

            await using var tutucu = new Npgsql.NpgsqlConnection(await BaglantiAsync(options));
            await tutucu.OpenAsync();
            await using var tx = await tutucu.BeginTransactionAsync();
            await using (var komut = new Npgsql.NpgsqlCommand("LOCK TABLE \"GridSevkKayitlari\" IN SHARE ROW EXCLUSIVE MODE", tutucu, tx))
                await komut.ExecuteNonQueryAsync();
            var saat = System.Diagnostics.Stopwatch.StartNew();
            var hata = await Assert.ThrowsAsync<IsKuraliException>(() => IrsaliyeAsync(options, aracId, soforId, [(satir, 10m)]));
            saat.Stop();
            await tx.RollbackAsync();

            Assert.Equal((409, GridIrsaliyeKurali.KilitMesgulMesaji), Hata(hata));
            Assert.InRange(saat.Elapsed.TotalSeconds, 4.5, 30);
            Assert.Equal(0, await SeferSayisiAsync(options));
            Assert.Empty(await KayitlarAsync(options, satir.SatirId));
            Assert.Equal(once, await SayaclarAsync(options, satir.SatirId));
            Assert.Equal(hareketOnce, await HareketlerAsync(options, satir.SatirId));
        });
    }

    /// <summary>
    /// Uzlaştırıcı ilk denemede kayıt tablosunun yazma kilidini <c>GridSevkKaydiUzlastirici.KilitBeklemeSiniri</c> içinde
    /// alamaz (Warning, yeniden deneme); kilit bırakılınca ikinci deneme kaydı yazar. Error yoktur.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UzlastirmaIlkDenemedeKilitAlamaz_KilitBirakilincaIkinciDenemeKaydiYazar()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            Basarili(await GridDurumAsync(options, satir, GridDurum.TamGeldi));
            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();

            await using var tutucu = new Npgsql.NpgsqlConnection(await BaglantiAsync(options));
            await tutucu.OpenAsync();
            await using var tx = await tutucu.BeginTransactionAsync();
            await using (var komut = new Npgsql.NpgsqlCommand("LOCK TABLE \"GridSevkKayitlari\" IN SHARE ROW EXCLUSIVE MODE", tutucu, tx))
                await komut.ExecuteNonQueryAsync();
            var sevk = Task.Run(() => TekilSevkAsync(options, satir, 10m, logger: logger));
            var bekleme = System.Diagnostics.Stopwatch.StartNew();
            while (!logger.Kayitlar.Any(k => k.Seviye == LogLevel.Warning) && !sevk.IsCompleted && bekleme.Elapsed < TimeSpan.FromSeconds(30))
                await Task.Delay(50);
            // İlk deneme aşıldı, ikinci deneme kilidi bekliyor: iş commit'i yapılmış, kayıt henüz yok.
            Assert.Single(logger.Kayitlar, k => k.Seviye == LogLevel.Warning);
            Assert.False(sevk.IsCompleted);
            Assert.Equal(10m, (await SayaclarAsync(options, satir.SatirId)).GridSevkMiktari);
            await tx.CommitAsync();

            Basarili(await sevk);
            Assert.Equal([10m], (await KayitlarAsync(options, satir.SatirId)).Select(k => k.Miktar));
            Assert.Single(logger.Kayitlar, k => k.Seviye == LogLevel.Warning);
            Assert.DoesNotContain(logger.Kayitlar, k => k.Seviye == LogLevel.Error);
        });
    }

    /// <summary>
    /// İki deneme de kilit beklemesini aşarsa uzlaştırma Error loglar; iş commit'i bozulmaz (sevk başarılı, satırın sayaçları
    /// yazılmış), kayıt yazılmaz. Kayıt, satırın sevk miktarını değiştiren sonraki kaydetmede güncel durumdan kurulur.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UzlastirmaIkiDenemedeKilitAlamaz_ErrorLoglanir_IsCommitiBozulmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            Basarili(await GridDurumAsync(options, satir, GridDurum.TamGeldi));
            var logger = new ToplayanLogger<GridSevkKaydiInterceptor>();

            await using (var tutucu = new Npgsql.NpgsqlConnection(await BaglantiAsync(options)))
            {
                await tutucu.OpenAsync();
                await using var tx = await tutucu.BeginTransactionAsync();
                await using (var komut = new Npgsql.NpgsqlCommand("LOCK TABLE \"GridSevkKayitlari\" IN SHARE ROW EXCLUSIVE MODE", tutucu, tx))
                    await komut.ExecuteNonQueryAsync();
                Basarili(await TekilSevkAsync(options, satir, 10m, logger: logger));
                await tx.RollbackAsync();
            }

            Assert.Equal((1, 1), (logger.Kayitlar.Count(k => k.Seviye == LogLevel.Warning), logger.Kayitlar.Count(k => k.Seviye == LogLevel.Error)));
            var sayac = await SayaclarAsync(options, satir.SatirId);
            Assert.Equal((10m, (int)GridSevkDurum.SevkEdildi), (sayac.GridSevkMiktari, sayac.GridSevkDurumu));
            Assert.Empty(await KayitlarAsync(options, satir.SatirId));

            // Kilit kalkınca satırın sevk miktarını değiştiren sonraki kaydetme (mutlak düzeltme 9) kaydı güncel durumdan kurar.
            Basarili(await TekilSevkAsync(options, satir, 9m, logger: logger));
            Assert.Equal([(9m, GridSevkKaydiDurum.Yolda)], (await KayitlarAsync(options, satir.SatirId)).Select(k => (k.Miktar, k.Durum)));
            Assert.Equal(1, logger.Kayitlar.Count(k => k.Seviye == LogLevel.Error));
        });
    }

    /// <summary>
    /// Tek istekte satırın kalanı kalem olarak ve aynı satırın kendi sefersiz kaydı: iki kayıt da aynı sefere yazılır; satırın
    /// sayaçları ve kayıt miktarları aynı sevkleri tekil yapan ikizle aynıdır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_AyniSatirinKalaniVeKendiSefersizKaydi_TekIstekteAyniSefere_SayaclarIkizleAyni()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var (aracId, soforId) = await TohumAsync(options);
            var satir = await SatirAsync(options, ProjeA, 1);
            var ikiz = await SatirAsync(options, ProjeB, 1);
            foreach (var s in new[] { satir, ikiz })
            {
                Basarili(await GridDurumAsync(options, s, GridDurum.TamGeldi));
                Basarili(await TekilSevkAsync(options, s, 6m));
            }
            var sefersiz = Assert.Single(await KayitlarAsync(options, satir.SatirId)).Id;

            var sefer = await IrsaliyeIdAsync(options, aracId, soforId, [(satir, 4m)], [sefersiz]);
            Basarili(await TekilSevkAsync(options, ikiz, 10m));

            var kayitlar = await KayitlarAsync(options, satir.SatirId);
            Assert.Equal([(6m, (int?)sefer), (4m, (int?)sefer)], kayitlar.Select(k => (k.Miktar, k.GridSeferiId)));
            Assert.Equal((await KayitlarAsync(options, ikiz.SatirId)).Select(k => (k.PartiNo, k.Miktar)), kayitlar.Select(k => (k.PartiNo, k.Miktar)));
            Assert.Equal(await SayaclarAsync(options, ikiz.SatirId), await SayaclarAsync(options, satir.SatirId));
        });
    }
}
