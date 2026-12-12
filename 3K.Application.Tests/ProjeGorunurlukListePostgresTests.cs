using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Features.AramaIslemleri;
using _3K.Application.Features.SevkiyatIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.Etiketler;
using _3K.Infrastructure.Services.GridNakliye;
using _3K.Infrastructure.Services.Raporlar;
using static _3K.Application.Tests.ProjeGorunurlukKapisiPostgresTests;

namespace _3K.Application.Tests;

/// <summary>
/// Projeler arası liste süzgeci gerçek PostgreSQL'de (Madde 2 Faz 6, Y-21; izole sunucu, <c>THREEK_TEST_POSTGRES</c> yoksa
/// atlanır). Kapsamı sınırlı kullanıcı (yalnız müdürü olduğu projeler) başka müdürün ve müdürsüz projenin kayıtlarını listede, toplamda
/// ve özet sayılarda görmez; bütün projeleri gören kapsamda sonuçlar süzgeçsiz sorguyla aynıdır. Sefer projeler arası bir
/// kaptır: liste en az bir görünür kalemi olan seferi gösterir, detay ve raporlar yalnız görünür kalemleri taşır, kapsamda
/// kalemi olmayan sefer yoktur (404), başka projenin kalemini taşıyan sefer düzenlenemez/iptal edilemez (403, veri değişmez).
/// Fikstür <see cref="ProjeGorunurlukKapisiPostgresTests.KurAsync"/>: PG-KENDI ve PG-SAHA kendi müdürün, PG-BASKA başka
/// müdürün, PG-MUDURSUZ müdürsüz. Adlar sentetiktir.
/// </summary>
public sealed class ProjeGorunurlukListePostgresTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly int[] TumTipler = [(int)ProjeTipi.Normal, (int)ProjeTipi.Saha, (int)ProjeTipi.Yedek];

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_ProjeListesiVeAcilirListe_YalnizGorunenProjeler_ToplamDahil()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            await using var db = new AppDbContext(options);
            var repo = new ProjeRepository(db);
            var sinirli = ProjeGorunurlukKapsami.Mudur(v.MudurKullaniciId);

            // Toplam sayfalamadan önce süzülür: tek satırlık sayfada da toplam yalnız görünen projelerdir.
            var (sayfa, toplam) = await repo.GetFilteredPagedAsync(null, null, null, null, 1, 1, sinirli, Ct);
            Assert.Equal(2, toplam);
            Assert.Single(sayfa);
            var (hepsi, _) = await repo.GetFilteredPagedAsync(null, null, null, null, 1, 100, sinirli, Ct);
            Assert.Equal(["PG-KENDI", "PG-SAHA"], hepsi.Select(p => p.ProjeNo).Order());
            Assert.Equal(4, (await repo.GetFilteredPagedAsync(null, null, null, null, 1, 100, ProjeGorunurlukKapsami.Tumu, Ct)).TotalCount);
            // Başka müdürün süzgeciyle aranınca da gelmez.
            Assert.Equal(0, (await repo.GetFilteredPagedAsync(null, null, null, v.BaskaKullaniciId, 1, 100, sinirli, Ct)).TotalCount);

            // Dashboard proje tipi izni: yalnız Normal görünürse toplam ve sayfa sayfalamadan önce tipe göre süzülür; müdür
            // kapsamıyla birlikte iki koşul da uygulanır.
            var yalnizNormal = ProjeTipiKapsami.Yalniz([(int)ProjeTipi.Normal]);
            var (normalSayfa, normalToplam) = await repo.GetFilteredPagedAsync(null, null, null, null, 1, 1,
                ProjeGorunurlukKapsami.Tumu, yalnizNormal, Ct);
            Assert.Equal(3, normalToplam);
            Assert.Equal((int)ProjeTipi.Normal, Assert.Single(normalSayfa).ProjeTipiId);
            var (normaller, _) = await repo.GetFilteredPagedAsync(null, null, null, null, 1, 100,
                ProjeGorunurlukKapsami.Tumu, yalnizNormal, Ct);
            Assert.Equal(["PG-BASKA", "PG-KENDI", "PG-MUDURSUZ"], normaller.Select(p => p.ProjeNo).Order());
            var (kendiNormal, kendiToplam) = await repo.GetFilteredPagedAsync(null, null, null, null, 1, 100, sinirli, yalnizNormal, Ct);
            Assert.Equal((1, "PG-KENDI"), (kendiToplam, Assert.Single(kendiNormal).ProjeNo));
            Assert.Equal(4, (await repo.GetFilteredPagedAsync(null, null, null, null, 1, 100,
                ProjeGorunurlukKapsami.Tumu, ProjeTipiKapsami.Tumu, Ct)).TotalCount);

            // Açılır liste: istemcinin verdiği seçili kimlik görünmeyen projeyi listeye sokmaz.
            var acilir = await repo.GetLightFilteredAsync(null, "PG", null, null, 100, [v.BaskaProjeId, v.KendiProjeId], sinirli, Ct);
            Assert.Equal(["PG-KENDI", "PG-SAHA"], acilir.Select(p => p.ProjeNo).Order());
            Assert.Equal(2, (await repo.GetAllLightAsync(sinirli, Ct)).Count());
            Assert.Equal(4, (await repo.GetAllLightAsync(ProjeGorunurlukKapsami.Tumu, Ct)).Count());
            Assert.Empty(await repo.GetAllLightAsync(ProjeGorunurlukKapsami.Mudur(v.YoneticiKullaniciId), Ct));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_GenelAramaBarkodAramaVeEtiketProjeleri_GorunmeyenProjeSayilmaz()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            await using var db = new AppDbContext(options);
            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);

            async Task<GenelAramaSonucuDto> Ara(string q, SabitGorunurluk gorunurluk)
            {
                var sonuc = await new GenelAramaQueryHandler(uow, new EntityFrameworkReadQueryExecutor(), OrtakRoller.TumIzinler(),
                    new DegisenKullanici(v.MudurKullaniciId), gorunurluk).Handle(new GenelAramaQuery { Q = q }, Ct);
                Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
                return sonuc.Value!;
            }

            var sinirli = SabitGorunurluk.Mudur(v.MudurKullaniciId);
            Assert.Equal(["PG-KENDI", "PG-SAHA"], (await Ara("PG-", sinirli)).Projeler.Select(p => p.ProjeNo).Order());
            Assert.Equal(4, (await Ara("PG-", SabitGorunurluk.Tumu)).Projeler.Count);
            // Ürün satırı barkod başına tektir; proje sayısı yalnız görünen projelerden.
            Assert.Equal(2, Assert.Single((await Ara("B-1", sinirli)).Urunler).ProjeSayisi);
            Assert.Equal(4, Assert.Single((await Ara("B-1", SabitGorunurluk.Tumu)).Urunler).ProjeSayisi);

            var barkod = new BarkodUrunAramaService(db);
            var sinirliKapsam = ProjeGorunurlukKapsami.Mudur(v.MudurKullaniciId);
            Assert.Equal(["PG-KENDI", "PG-SAHA"],
                (await barkod.AraAsync(new("B-1", false, null), sinirliKapsam, Ct)).Satirlar.Select(s => s.ProjeNo).Order());
            Assert.Equal(4, (await barkod.AraAsync(new("B-1", false, null), ProjeGorunurlukKapsami.Tumu, Ct)).Satirlar.Count);

            var etiket = new BarkodEtiketService(db);
            var etiketProjeleri = await etiket.ProjeleriListeleAsync("PG", null, null, sinirliKapsam, Ct);
            Assert.Equal(2, etiketProjeleri.TotalCount);
            Assert.Equal(4, (await etiket.ProjeleriListeleAsync("PG", null, null, ProjeGorunurlukKapsami.Tumu, Ct)).TotalCount);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_DashboardOzet_SayilarGorunurKumeden()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            await using var db = new AppDbContext(options);
            var saglayici = new DashboardStatsProvider(db, new OrtakSaha());

            var sinirli = await saglayici.GetOzetStatsAsync(ProjeGorunurlukKapsami.Mudur(v.MudurKullaniciId), ProjeTipiKapsami.Tumu, Ct);
            var tumu = await saglayici.GetOzetStatsAsync(ProjeGorunurlukKapsami.Tumu, ProjeTipiKapsami.Tumu, Ct);
            Assert.Equal((2, 2, 1, 1), (sinirli.ToplamProje, sinirli.ToplamSandik, sinirli.NormalSandik, sinirli.SahaSandik));
            Assert.Equal((4, 4, 3, 1), (tumu.ToplamProje, tumu.ToplamSandik, tumu.NormalSandik, tumu.SahaSandik));
            var bos = await saglayici.GetOzetStatsAsync(ProjeGorunurlukKapsami.Mudur(v.YoneticiKullaniciId), ProjeTipiKapsami.Tumu, Ct);
            Assert.Equal((0, 0), (bos.ToplamProje, bos.ToplamSandik));

            // Proje tipi izni: yalnız Normal okuyabilen kullanıcı saha projesini, sandığını ve saha tipi özetini görmez.
            var yalnizNormal = await saglayici.GetOzetStatsAsync(
                ProjeGorunurlukKapsami.Tumu, ProjeTipiKapsami.Yalniz([(int)ProjeTipi.Normal]), Ct);
            Assert.Equal((3, 3, 3, 0), (yalnizNormal.ToplamProje, yalnizNormal.ToplamSandik, yalnizNormal.NormalSandik, yalnizNormal.SahaSandik));
            Assert.Equal([(int)ProjeTipi.Normal], yalnizNormal.ProjeTipiOzetleri.Select(o => o.ProjeTipiId));
            Assert.Equal(3, tumu.ProjeTipiOzetleri.Count);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_GridSeferi_ListeEnAzBirGorunurKalem_DetayVeRaporGorunurKalemler_KarisikSeferDegismez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            var s = await SeferlerKurAsync(options, v);
            await using var db = new AppDbContext(options);
            var kullanici = new DegisenKullanici(v.MudurKullaniciId);
            var servis = new GridSeferService(db, new UnitOfWork(db, NullLogger<UnitOfWork>.Instance), kullanici,
                NullLogger<GridSeferService>.Instance);
            var rapor = new GridSeferRaporService(db, new SoforKimlikKoruyucu(new EphemeralDataProtectionProvider()), kullanici,
                NullLogger<GridSeferRaporService>.Instance);
            var sinirliKapsam = ProjeGorunurlukKapsami.Mudur(v.MudurKullaniciId);
            var sinirli = new GridKalemGorunurlugu(TumTipler, sinirliKapsam);
            var tumu = new GridKalemGorunurlugu(TumTipler, ProjeGorunurlukKapsami.Tumu);
            GridSeferFiltresi Filtre(string? arama = null) => new(null, null, null, arama, null, null);

            // Liste ve toplam: yalnız en az bir kalemi kapsamda olan seferler (karışık A ve kendi C); B yalnız başkanın.
            var liste = await servis.ListeleAsync(Filtre(), sinirli, Ct);
            Assert.Equal(2, liste.TotalCount);
            Assert.Equal(new[] { s.Karisik, s.Kendi }.Order(), liste.Items.Select(x => x.Id).Order());
            Assert.Equal(3, (await servis.ListeleAsync(Filtre(), tumu, Ct)).TotalCount);
            // Proje no araması görünmeyen kalemde eşleşmez.
            Assert.Empty((await servis.ListeleAsync(Filtre("PG-BASKA"), sinirli, Ct)).Items);
            Assert.Equal(2, (await servis.ListeleAsync(Filtre("PG-BASKA"), tumu, Ct)).TotalCount);
            Assert.Equal(new[] { s.Karisik, s.Kendi }.Order(),
                (await servis.EklenebilirSeferlerAsync(sinirliKapsam, Ct)).Select(x => x.Id).Order());
            Assert.Equal(3, (await servis.EklenebilirSeferlerAsync(ProjeGorunurlukKapsami.Tumu, Ct)).Count);

            // Detay: yalnız görünür kalem, gizli kalem yalnız sayı; kapsamda kalemi olmayan sefer yok (404).
            var detay = await servis.DetayAsync(s.Karisik, sinirli, Ct);
            Assert.Equal(["PG-KENDI"], detay.Kayitlar.Select(k => k.ProjeNo));
            Assert.Equal(1, detay.GizliKalemSayisi);
            Assert.Equal(0, (await servis.DetayAsync(s.Karisik, tumu, Ct)).GizliKalemSayisi);
            var yok = await Assert.ThrowsAsync<KayitBulunamadiException>(() => servis.DetayAsync(s.Baska, sinirli, Ct));
            Assert.Equal(GridSeferKurali.BulunamadiMesaji, yok.Message);

            // Raporlar: aynı kalem kümesi; İrsaliye Excel'i aracın tamamıdır, gizli kalem varsa üretilmez (409).
            var belge = await rapor.SeferRaporuAsync(s.Karisik, sinirli, Ct);
            Assert.Equal(["PG-KENDI"], belge.Kalemler.Select(k => k.ProjeNo));
            Assert.Equal(1, belge.GizliKalemSayisi);
            await Assert.ThrowsAsync<KayitBulunamadiException>(() => rapor.SeferRaporuAsync(s.Baska, sinirli, Ct));
            // İrsaliye PDF'i: kapsamında kalemi olmayan sefer detayla aynı 404; kapsamında kalemi olan seferin belgesi aracın
            // tamamıdır (gizli kalem de belgededir; uç ayrıca TC izni ister).
            var gizliIrsaliye = await Assert.ThrowsAsync<KayitBulunamadiException>(() => rapor.IrsaliyeAsync(s.Baska, sinirliKapsam, Ct));
            Assert.Equal(GridSeferKurali.BulunamadiMesaji, gizliIrsaliye.Message);
            Assert.Equal(["PG-BASKA", "PG-KENDI"], (await rapor.IrsaliyeAsync(s.Karisik, sinirliKapsam, Ct)).Kalemler.Select(k => k.ProjeNo).Order());
            Assert.NotEmpty((await rapor.IrsaliyeAsync(s.Baska, ProjeGorunurlukKapsami.Tumu, Ct)).Kalemler);
            Assert.Equal(409, (await Assert.ThrowsAsync<IsKuraliException>(() => rapor.IrsaliyeKalemleriAsync(s.Karisik, null, sinirli, Ct))).StatusCode);
            await Assert.ThrowsAsync<KayitBulunamadiException>(() => rapor.IrsaliyeKalemleriAsync(s.Baska, null, sinirli, Ct));
            Assert.Single((await rapor.IrsaliyeKalemleriAsync(s.Kendi, null, sinirli, Ct)).Satirlar);
            var donem = await rapor.DonemRaporuAsync(Filtre(), sinirli, true, Ct);
            Assert.Equal(new[] { s.Karisik, s.Kendi }.Order(), donem.Seferler.Select(x => x.Id).Order());
            Assert.Equal(1, donem.Seferler.Single(x => x.Id == s.Karisik).GizliKalemSayisi);

            // Düzenleme ve iptal: başka projenin kalemini taşıyan sefer 403, kapsamda kalemi olmayan 404; hiçbir şey yazılmaz.
            var karisik = await db.GridSeferleri.AsNoTracking().SingleAsync(x => x.Id == s.Karisik);
            var guncelle = await Assert.ThrowsAsync<IsKuraliException>(() =>
                servis.GuncelleAsync(s.Karisik, karisik.AracId, karisik.SoforId, "değişti", karisik.Version, sinirli, Ct));
            var iptal = await Assert.ThrowsAsync<IsKuraliException>(() =>
                servis.IptalAsync(s.Karisik, "Araç arızalandı", karisik.Version, sinirli, Ct));
            Assert.All([guncelle, iptal], h => Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), (h.StatusCode, h.Message)));
            await Assert.ThrowsAsync<KayitBulunamadiException>(() =>
                servis.IptalAsync(s.Baska, "Araç arızalandı", karisik.Version, sinirli, Ct));
            await using (var kontrol = new AppDbContext(options))
            {
                var sonra = await kontrol.GridSeferleri.AsNoTracking().SingleAsync(x => x.Id == s.Karisik);
                Assert.Equal((GridSeferDurum.Yolda, karisik.Aciklama, karisik.Version), (sonra.Durum, sonra.Aciklama, sonra.Version));
            }
            // Bütün kalemleri kapsamda olan seferi düzenler (yalnız açıklama).
            var kendi = await db.GridSeferleri.AsNoTracking().SingleAsync(x => x.Id == s.Kendi);
            var duzenli = await servis.GuncelleAsync(s.Kendi, kendi.AracId, kendi.SoforId, "kendi seferi", kendi.Version, sinirli, Ct);
            Assert.Equal("kendi seferi", duzenli.Aciklama);

            // İrsaliyesiz sevkler: liste, toplam ve sayaç aynı kapsamdan.
            var irsaliyesiz = await servis.IrsaliyesizSevklerAsync(null, null, null, sinirliKapsam, Ct);
            Assert.Equal((1, "PG-KENDI"), (irsaliyesiz.TotalCount, irsaliyesiz.Items.Single().ProjeNo));
            Assert.Equal(2, (await servis.IrsaliyesizSevklerAsync(null, null, null, ProjeGorunurlukKapsami.Tumu, Ct)).TotalCount);
            var okuyucu = new GridSatirSeferOkuyucu(db, NullLogger<GridSatirSeferOkuyucu>.Instance);
            Assert.Equal((1, 2), (await okuyucu.IrsaliyesizSevkSayisiAsync(sinirliKapsam, Ct),
                await okuyucu.IrsaliyesizSevkSayisiAsync(ProjeGorunurlukKapsami.Tumu, Ct)));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SevkSeferi_ListeDetayIstatistik_YalnizGorunenProjeler()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            int karisikSefer, baskaSefer;
            await using (var hazirlik = new AppDbContext(options))
            {
                var bugun = TurkeyTime.Now;
                var karisik = new SevkSeferi { SeferNo = "PG-SS-1", AracPlaka = "34PG001", SevkTarihi = bugun, KullaniciId = v.YoneticiKullaniciId };
                var baska = new SevkSeferi { SeferNo = "PG-SS-2", AracPlaka = "34PG002", SevkTarihi = bugun, KullaniciId = v.YoneticiKullaniciId };
                hazirlik.AddRange(karisik, baska);
                Sevkiyat Sevk(int projeId, int sandikId, SevkSeferi sefer, int no)
                {
                    var sevk = new Sevkiyat { ProjeId = projeId, SevkiyatNo = no, SevkTarihi = bugun, KullaniciId = v.YoneticiKullaniciId, SevkSeferi = sefer };
                    sevk.Sandiklar.Add(new SevkiyatSandik { SandikId = sandikId });
                    return sevk;
                }
                hazirlik.AddRange(
                    Sevk(v.KendiProjeId, v.KendiSandikId, karisik, 1),
                    Sevk(v.BaskaProjeId, v.BaskaSandikId, karisik, 1),
                    Sevk(v.BaskaProjeId, v.BaskaSandikId, baska, 2));
                await hazirlik.SaveChangesAsync();
                (karisikSefer, baskaSefer) = (karisik.Id, baska.Id);
            }

            await using var db = new AppDbContext(options);
            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
            SevkiyatQueryHandlers Handler(SabitGorunurluk g) => new(uow, new EntityFrameworkReadQueryExecutor(), g);
            var sinirli = Handler(SabitGorunurluk.Mudur(v.MudurKullaniciId));

            var liste = (await sinirli.Handle(new SevkSeferleriQuery(), Ct)).Value!;
            Assert.Equal(1, liste.TotalCount);
            var satir = Assert.Single(liste.Items);
            Assert.Equal((karisikSefer, 1, 1), (satir.SeferId!.Value, satir.ProjeSayisi, satir.SandikSayisi));
            Assert.Equal(2, (await Handler(SabitGorunurluk.Tumu).Handle(new SevkSeferleriQuery(), Ct)).Value!.TotalCount);

            var detay = (await sinirli.Handle(new SevkSeferiDetayQuery { SeferId = karisikSefer }, Ct)).Value!;
            Assert.Equal(["PG-KENDI"], detay.Projeler.Select(p => p.ProjeNo));
            var yok = await sinirli.Handle(new SevkSeferiDetayQuery { SeferId = baskaSefer }, Ct);
            Assert.Equal(404, yok.StatusCode);

            var istatistik = (await sinirli.Handle(new SevkiyatIstatistikQuery(), Ct)).Value!;
            Assert.Equal((1, 1, 1), (istatistik.SeferSayisi, istatistik.ProjeSayisi, istatistik.SandikSayisi));
            var tumIstatistik = (await Handler(SabitGorunurluk.Tumu).Handle(new SevkiyatIstatistikQuery(), Ct)).Value!;
            Assert.Equal((2, 2, 3), (tumIstatistik.SeferSayisi, tumIstatistik.ProjeSayisi, tumIstatistik.SandikSayisi));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_BekleyenOnaylar_ProjesiGorunmeyenGizli_ProjesizGorunur_SayiAyniKumeden()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            await using (var hazirlik = new AppDbContext(options))
            {
                OnayBekleyenIslem Onay(int? projeId, string aciklama, string islemKodu = "SENTETIK") => new()
                {
                    IslemAciklamasi = aciklama, CommandType = "Sentetik", PayloadJson = "{}", IslemKodu = islemKodu,
                    TalepEdenKullaniciId = v.YoneticiKullaniciId, ProjeId = projeId
                };
                var mudursuzId = await hazirlik.Projeler.Where(p => p.ProjeNo == "PG-MUDURSUZ").Select(p => p.Id).SingleAsync();
                // Finans PO iş onayı kapsam dışı modüldür: projesi kapsam dışı olsa da kuyrukta görünür (kapıyla aynı kural).
                hazirlik.AddRange(Onay(v.KendiProjeId, "kendi"), Onay(v.BaskaProjeId, "baska"), Onay(mudursuzId, "mudursuz"),
                    Onay(null, "projesiz"), Onay(v.BaskaProjeId, "finans-po", OnayIslemKodlari.FinansPoIsOnayi));
                await hazirlik.SaveChangesAsync();
            }

            await using var db = new AppDbContext(options);
            var repo = new OnayIslemRepository(db);
            var erisim = new OnayErisimKapsami { TumIslemler = true };
            var sinirli = ProjeGorunurlukKapsami.Mudur(v.MudurKullaniciId);

            var liste = await repo.GetYetkiliBekleyenlerAsync(v.MudurKullaniciId, erisim, sinirli, Ct);
            Assert.Equal(["finans-po", "kendi", "projesiz"], liste.Select(x => x.IslemAciklamasi).Order());
            Assert.Equal(3, await repo.GetYetkiliBekleyenSayisiAsync(v.MudurKullaniciId, erisim, sinirli, Ct));
            Assert.Equal(5, await repo.GetYetkiliBekleyenSayisiAsync(v.MudurKullaniciId, erisim, ProjeGorunurlukKapsami.Tumu, Ct));
            Assert.Equal(5, (await repo.GetYetkiliBekleyenlerAsync(v.MudurKullaniciId, erisim, ProjeGorunurlukKapsami.Tumu, Ct)).Count);
        });
    }

    /// <summary>
    /// Onay geçmişi (Y-21): onay yetkisiyle görülen başkasının bekleyen kaydı yalnız onay kuyruğuyla aynı koşulda görünür
    /// (projesiz ve Finans PO onayı görünür, görünmeyen projeninki gizli); kullanıcının kendi talebi ve verdiği karar
    /// projesi görünmese de görünür. Detay listeyle aynı kümedir: görünmeyen kayıt olmayanla aynı sonucu (null) verir.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OnayGecmisi_GorunmeyenProjeninBekleyeniGizli_KendiTalepVeKarariGorunur_DetayAyniKume()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            var idler = new Dictionary<string, int>();
            await using (var hazirlik = new AppDbContext(options))
            {
                OnayBekleyenIslem Onay(int? projeId, string aciklama, int talepEden, string islemKodu = "SENTETIK") => new()
                {
                    IslemAciklamasi = aciklama, CommandType = "Sentetik", PayloadJson = "{}", IslemKodu = islemKodu,
                    TalepEdenKullaniciId = talepEden, ProjeId = projeId
                };
                var kayitlar = new[]
                {
                    Onay(v.KendiProjeId, "kendi", v.YoneticiKullaniciId),
                    Onay(v.BaskaProjeId, "baska", v.YoneticiKullaniciId),
                    Onay(null, "projesiz", v.YoneticiKullaniciId),
                    Onay(v.BaskaProjeId, "finans-po", v.YoneticiKullaniciId, OnayIslemKodlari.FinansPoIsOnayi),
                    Onay(v.BaskaProjeId, "kendi-talep-baska", v.MudurKullaniciId),
                    Onay(v.BaskaProjeId, "kendi-karar-baska", v.YoneticiKullaniciId)
                };
                kayitlar[^1].Durum = OnayDurumu.Onaylandi;
                kayitlar[^1].OnaylayanKullaniciId = v.MudurKullaniciId;
                kayitlar[^1].KararTarihi = TurkeyTime.Now;
                hazirlik.AddRange(kayitlar);
                await hazirlik.SaveChangesAsync();
                foreach (var kayit in kayitlar) idler[kayit.IslemAciklamasi!] = kayit.Id;
            }

            await using var db = new AppDbContext(options);
            var repo = new OnayIslemRepository(db);
            var erisim = new OnayErisimKapsami { TumIslemler = true };
            var sinirli = ProjeGorunurlukKapsami.Mudur(v.MudurKullaniciId);
            // Adlar sıralı ve virgülle birleşik: toplam ayrı Count'tan gelir, sayfa ile aynı kümeyi saymalıdır.
            async Task<(string Adlar, int Toplam)> ListeAsync(OnayGecmisiKapsami kapsam, ProjeGorunurlukKapsami gorunurluk)
            {
                var sonuc = await repo.GetGecmisAsync(v.MudurKullaniciId, true, false, erisim,
                    new OnayGecmisiFiltresi { Kapsam = kapsam, Sayfa = 1, SayfaBoyutu = 50 }, gorunurluk, Ct);
                return (string.Join(",", sonuc.Kayitlar.Select(x => x.IslemAciklamasi).Order(StringComparer.Ordinal)), sonuc.ToplamKayit);
            }

            Assert.Equal(("finans-po,kendi,kendi-karar-baska,kendi-talep-baska,projesiz", 5),
                await ListeAsync(OnayGecmisiKapsami.Tumu, sinirli));
            Assert.Equal(("finans-po,kendi,projesiz", 3), await ListeAsync(OnayGecmisiKapsami.Bekleyenler, sinirli));
            Assert.Equal(("kendi-talep-baska", 1), await ListeAsync(OnayGecmisiKapsami.Taleplerim, sinirli));
            Assert.Equal(("kendi-karar-baska", 1), await ListeAsync(OnayGecmisiKapsami.KararVerdiklerim, sinirli));
            // Bütün projeleri gören kapsamda davranış aynı: başkasının bekleyeni de görünür.
            Assert.Equal(6, (await ListeAsync(OnayGecmisiKapsami.Tumu, ProjeGorunurlukKapsami.Tumu)).Toplam);

            // Detay: görünmeyen bekleyen kayıt olmayan kayıtla aynı (null); kendi talebi ve görünen kayıt açılır.
            Assert.Null(await repo.GetGecmisDetayiAsync(idler["baska"], v.MudurKullaniciId, true, false, erisim, sinirli, Ct));
            Assert.Null(await repo.GetGecmisDetayiAsync(int.MaxValue, v.MudurKullaniciId, true, false, erisim, sinirli, Ct));
            Assert.NotNull(await repo.GetGecmisDetayiAsync(idler["kendi-talep-baska"], v.MudurKullaniciId, true, false, erisim, sinirli, Ct));
            Assert.NotNull(await repo.GetGecmisDetayiAsync(idler["kendi"], v.MudurKullaniciId, true, false, erisim, sinirli, Ct));
            Assert.NotNull(await repo.GetGecmisDetayiAsync(idler["baska"], v.MudurKullaniciId, true, false, erisim, ProjeGorunurlukKapsami.Tumu, Ct));
        });
    }

    /// <summary>
    /// onay-gecmisi-tumu R (11.12.2026): kullanıcı başkasının talebini ve başkasının verdiği kararı da görür (kim neyi
    /// onayladı); izinsiz kullanıcı onları görmez. Proje görünürlüğü (Y-21) aynı koşulla geçerlidir. Finans PO iş onayı
    /// bu izinle genişlemez (detayı Finans tutarı taşır). "Bekleyenler" yalnız bekleyen kayıttır, onay yetkisi vermez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OnayGecmisiTumu_BaskasininKarariGorunur_GorunurlukVeFinansPoKorunur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            var idler = new Dictionary<string, int>();
            await using (var hazirlik = new AppDbContext(options))
            {
                OnayBekleyenIslem Karar(int? projeId, string aciklama, string islemKodu = "SENTETIK", OnayDurumu durum = OnayDurumu.Onaylandi) => new()
                {
                    IslemAciklamasi = aciklama, CommandType = "Sentetik", PayloadJson = "{}", IslemKodu = islemKodu,
                    TalepEdenKullaniciId = v.YoneticiKullaniciId, ProjeId = projeId, Durum = durum,
                    OnaylayanKullaniciId = durum == OnayDurumu.Bekliyor ? null : v.YoneticiKullaniciId,
                    KararTarihi = durum == OnayDurumu.Bekliyor ? null : TurkeyTime.Now
                };
                var kayitlar = new[]
                {
                    Karar(v.KendiProjeId, "onay-kendi-proje"),
                    Karar(v.KendiProjeId, "ret-kendi-proje", durum: OnayDurumu.Reddedildi),
                    Karar(v.BaskaProjeId, "onay-baska-proje"),
                    Karar(null, "onay-projesiz"),
                    Karar(v.KendiProjeId, "finans-po-karar", OnayIslemKodlari.FinansPoIsOnayi),
                    Karar(v.KendiProjeId, "bekleyen-kendi-proje", durum: OnayDurumu.Bekliyor)
                };
                hazirlik.AddRange(kayitlar);
                await hazirlik.SaveChangesAsync();
                foreach (var kayit in kayitlar) idler[kayit.IslemAciklamasi!] = kayit.Id;
            }

            await using var db = new AppDbContext(options);
            var repo = new OnayIslemRepository(db);
            var onaySiz = new OnayErisimKapsami();
            var sinirli = ProjeGorunurlukKapsami.Mudur(v.MudurKullaniciId);
            async Task<string> ListeAsync(OnayGecmisiKapsami kapsam, bool tumu, ProjeGorunurlukKapsami gorunurluk)
            {
                var sonuc = await repo.GetGecmisAsync(v.MudurKullaniciId, false, tumu, onaySiz,
                    new OnayGecmisiFiltresi { Kapsam = kapsam, Sayfa = 1, SayfaBoyutu = 50 }, gorunurluk, Ct);
                var adlar = sonuc.Kayitlar.Select(x => x.IslemAciklamasi).Order(StringComparer.Ordinal).ToList();
                Assert.Equal(adlar.Count, sonuc.ToplamKayit);
                Assert.All(sonuc.Kayitlar, x => Assert.False(x.AksiyonAktifMi));
                return string.Join(",", adlar);
            }

            // İzinsiz: başkasının talebi ve kararı görünmez.
            Assert.Equal("", await ListeAsync(OnayGecmisiKapsami.Tumu, false, ProjeGorunurlukKapsami.Tumu));
            // İzinli, bütün projeler: Finans PO dışındaki her kayıt.
            Assert.Equal("bekleyen-kendi-proje,onay-baska-proje,onay-kendi-proje,onay-projesiz,ret-kendi-proje",
                await ListeAsync(OnayGecmisiKapsami.Tumu, true, ProjeGorunurlukKapsami.Tumu));
            // İzinli, sınırlı görünürlük: görünmeyen projenin kaydı gizli, projesiz kayıt görünür.
            Assert.Equal("bekleyen-kendi-proje,onay-kendi-proje,onay-projesiz,ret-kendi-proje",
                await ListeAsync(OnayGecmisiKapsami.Tumu, true, sinirli));
            Assert.Equal("bekleyen-kendi-proje", await ListeAsync(OnayGecmisiKapsami.Bekleyenler, true, sinirli));
            // Kişisel kapsamlar izinle değişmez.
            Assert.Equal("", await ListeAsync(OnayGecmisiKapsami.KararVerdiklerim, true, ProjeGorunurlukKapsami.Tumu));
            Assert.Equal("", await ListeAsync(OnayGecmisiKapsami.Taleplerim, true, ProjeGorunurlukKapsami.Tumu));

            // Detay listeyle aynı küme.
            Assert.NotNull(await repo.GetGecmisDetayiAsync(idler["onay-kendi-proje"], v.MudurKullaniciId, false, true, onaySiz, sinirli, Ct));
            Assert.Null(await repo.GetGecmisDetayiAsync(idler["onay-kendi-proje"], v.MudurKullaniciId, false, false, onaySiz, sinirli, Ct));
            Assert.Null(await repo.GetGecmisDetayiAsync(idler["onay-baska-proje"], v.MudurKullaniciId, false, true, onaySiz, sinirli, Ct));
            Assert.Null(await repo.GetGecmisDetayiAsync(idler["finans-po-karar"], v.MudurKullaniciId, false, true, onaySiz, ProjeGorunurlukKapsami.Tumu, Ct));

            // Onay yetkisi olan izinli kullanıcı onaylayabileceği bekleyen Finans PO kaydını yine görür (mevcut kural).
            await using (var ekle = new AppDbContext(options))
            {
                var po = new OnayBekleyenIslem
                {
                    IslemAciklamasi = "finans-po-bekleyen", CommandType = "Sentetik", PayloadJson = "{}",
                    IslemKodu = OnayIslemKodlari.FinansPoIsOnayi, TalepEdenKullaniciId = v.YoneticiKullaniciId,
                    ProjeId = v.KendiProjeId
                };
                ekle.Add(po);
                await ekle.SaveChangesAsync();
            }
            var onayli = new OnayErisimKapsami { TumIslemler = true };
            var bekleyenler = await repo.GetGecmisAsync(v.MudurKullaniciId, true, true, onayli,
                new OnayGecmisiFiltresi { Kapsam = OnayGecmisiKapsami.Bekleyenler, Sayfa = 1, SayfaBoyutu = 50 }, sinirli, Ct);
            Assert.Equal(["bekleyen-kendi-proje", "finans-po-bekleyen"],
                bekleyenler.Kayitlar.Select(x => x.IslemAciklamasi!).Order(StringComparer.Ordinal));
            Assert.All(bekleyenler.Kayitlar, x => Assert.True(x.AksiyonAktifMi));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SandikDurumIstatistigiVeMalKabulSayaci_GorunurKumeden()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            var v = await KurAsync(options);
            var bugun = TurkeyTime.Now;
            await using (var hazirlik = new AppDbContext(options))
            {
                SandikDurumOlayi Olay(int projeId, int sandikId) => new()
                {
                    ProjeId = projeId, SandikId = sandikId, SandikNo = "1", Tur = SandikDurumOlayTuru.Kapandi,
                    Kaynak = SandikDurumOlayKaynagi.Elle, YeniDurumId = (int)SandikDurum.Kapandi, KullaniciId = v.YoneticiKullaniciId,
                    Tarih = bugun
                };
                HareketGecmisi MalKabul(int projeId, int satirId) => new()
                {
                    ProjeId = projeId, ReferansTipi = GridHareketSabitleri.CekiSatiriReferansi, ReferansId = satirId.ToString(),
                    Islem = "Grid durumu", IslemTipiId = (int)IslemTipi.GridDurumGuncellendi, KullaniciId = v.YoneticiKullaniciId,
                    Tarih = bugun, EskiDeger = null, YeniDeger = ((int)GridDurum.TamGeldi).ToString()
                };
                hazirlik.AddRange(Olay(v.KendiProjeId, v.KendiSandikId), Olay(v.BaskaProjeId, v.BaskaSandikId),
                    Olay(v.BaskaProjeId, v.BaskaSandikId));
                hazirlik.AddRange(MalKabul(v.KendiProjeId, v.KendiSatirId), MalKabul(v.BaskaProjeId, v.BaskaSatirId));
                await hazirlik.SaveChangesAsync();
            }

            await using var db = new AppDbContext(options);
            var istatistik = new SandikDurumIstatistikService(db);
            var sinirli = ProjeGorunurlukKapsami.Mudur(v.MudurKullaniciId);
            var kriter = new SandikDurumIstatistikKriteri(null, null, null, null);
            Assert.Equal(1, (await istatistik.IstatistikAsync(kriter, sinirli, Ct)).Ozet.KapanmaSayisi);
            Assert.Equal(3, (await istatistik.IstatistikAsync(kriter, ProjeGorunurlukKapsami.Tumu, Ct)).Ozet.KapanmaSayisi);
            Assert.Equal(1, (await istatistik.OlaylarAsync(kriter, sinirli, 1, 25, Ct)).TotalCount);
            Assert.Equal(["PG-KENDI"], (await istatistik.ProjelerAsync(kriter, sinirli, 1, 25, Ct)).Items.Select(p => p.ProjeNo));
            // Arama görünmeyen projeyi bulmaz.
            Assert.Equal(0, (await istatistik.IstatistikAsync(kriter with { ProjeArama = "PG-BASKA" }, sinirli, Ct)).Ozet.KapanmaSayisi);

            var hareket = new GridHareketOkuyucu(db);
            Assert.Equal(1, await hareket.MalKabulSayisiAsync(bugun.Date, bugun.Date.AddDays(1), sinirli, Ct));
            Assert.Equal(2, await hareket.MalKabulSayisiAsync(bugun.Date, bugun.Date.AddDays(1), ProjeGorunurlukKapsami.Tumu, Ct));
            var filtre = new GridHareketFiltresi(bugun.Date, bugun.Date.AddDays(1), GridHareketTuru.MalKabul, null, null, null, 1, 25);
            var sayfa = await hareket.GridHareketleriAsync(filtre, sinirli, Ct);
            Assert.Equal((1, "PG-KENDI", 1), (sayfa.ToplamKayit, sayfa.Kayitlar.Single().ProjeNo, sayfa.PersonelOzeti.Single().IslemSayisi));
        });
    }

    private sealed record Seferler(int Karisik, int Baska, int Kendi);

    /// <summary>
    /// Üç yolda sefer (irsaliyeli, ek süresi içinde): karışık (kendi + başka kalem), yalnız başka, yalnız kendi; ayrıca kendi
    /// ve başka projede birer sefersiz (irsaliyesiz) sevk kaydı.
    /// </summary>
    private static async Task<Seferler> SeferlerKurAsync(DbContextOptions<AppDbContext> options, Veri v)
    {
        await using var db = new AppDbContext(options);
        var arac = new Arac { Plaka = "34PG100", AracTipi = AracTipi.Kamyon };
        var sofor = new Sofor { AdSoyad = "Sentetik Şoför" };
        db.AddRange(arac, sofor);
        await db.SaveChangesAsync();

        var simdi = TurkeyTime.Now;
        GridSeferi Sefer(string no) => new()
        {
            SeferNo = no, Durum = GridSeferDurum.Yolda, AracId = arac.Id, SoforId = sofor.Id, AracPlaka = arac.Plaka,
            SoforAdSoyad = sofor.AdSoyad, CikisTarihi = simdi, IrsaliyeNo = "IRS-" + no, IrsaliyeTarihi = simdi
        };
        GridSevkKaydi Kalem(int projeId, string projeNo, int satirId) => new()
        {
            ProjeId = projeId, ProjeNo = projeNo, ProjeTipiId = (int)ProjeTipi.Normal, CekiSatiriId = satirId, BarkodNo = "B-1",
            UrunAciklama = "Sentetik ürün", SandikNo = "1", BirimId = 1, PartiNo = 1, PartiTuru = GridSevkPartiTuru.IlkSevk,
            Miktar = 1, SevkTarihi = simdi
        };
        var karisik = Sefer("PG-GS-1");
        karisik.Kayitlar.Add(Kalem(v.KendiProjeId, "PG-KENDI", v.KendiSatirId));
        karisik.Kayitlar.Add(Kalem(v.BaskaProjeId, "PG-BASKA", v.BaskaSatirId));
        var baska = Sefer("PG-GS-2");
        baska.Kayitlar.Add(Kalem(v.BaskaProjeId, "PG-BASKA", v.BaskaSatirId));
        var kendi = Sefer("PG-GS-3");
        kendi.Kayitlar.Add(Kalem(v.KendiProjeId, "PG-KENDI", v.KendiSatirId));
        db.AddRange(karisik, baska, kendi);
        db.AddRange(Kalem(v.KendiProjeId, "PG-KENDI", v.KendiSatirId), Kalem(v.BaskaProjeId, "PG-BASKA", v.BaskaSatirId));
        await db.SaveChangesAsync();
        return new Seferler(karisik.Id, baska.Id, kendi.Id);
    }
}
