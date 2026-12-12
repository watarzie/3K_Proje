using _3K.Application.Common;
using _3K.Application.Features.DashboardIslemleri.DTOs;
using _3K.Application.Features.DashboardIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Dashboard genel bakışı handler'ı (bellek içi depo; SQL çevirisi <see cref="DashboardGenelBakisPostgresTests"/>'te):
/// bölümler proje tipi okuma izniyle ve proje görünürlüğüyle (Y-21) süzülür, izni olmayan bölüm null döner, Finans
/// onayı sayılmaz, sevk takvimi/eğilim pencereleri ve üst sınırlar sözleşmeye uyar.
/// </summary>
public sealed class DashboardGenelBakisHandlerTests
{
    private const int Ben = 7;

    [Fact]
    public async Task TipSuzgeci_YalnizNormalIzni_SahaProjesiniHicbirBolumdeGormez()
    {
        var v = new Veri();
        var normal = v.Proje(1, ProjeTipi.Normal, v.Bugun.AddDays(3));
        var saha = v.Proje(2, ProjeTipi.Saha, v.Bugun.AddDays(2));
        foreach (var p in new[] { normal, saha })
        {
            var sandik = v.Sandik(p, SandikDurum.Sevkedildi, kapanma: v.Bugun.AddHours(9));
            v.Sevk(sandik, v.Bugun.AddHours(10));
            v.Hareket(p, v.Bugun.AddHours(11));
        }

        var kisitli = await v.CalistirAsync(OrtakRoller.Yalniz(
            YetkiKodlari.Dashboard, YetkiKodlari.Proje.AktifProjeler, YetkiKodlari.HareketGecmisi));
        Assert.Equal([(int)ProjeTipi.Normal], kisitli.GorunenProjeTipleri);
        var op = kisitli.Operasyon!;
        Assert.Equal((1, 1, 1, 1), (op.AktifProje, op.YaklasanSevk, op.BugunKapananSandik, op.BugunSevkEdilenSandik));
        Assert.Equal(1, op.SandikDurumlari.Sum(d => d.SandikSayisi));
        Assert.Equal(1, op.HaftalikEgilim.Sum(h => h.KapananSandik));
        Assert.Equal([1], kisitli.SevkTakvimi!.Kayitlar.Select(k => k.ProjeId));
        Assert.Equal(1, kisitli.SevkTakvimi.ToplamKayit);
        Assert.Equal([1], kisitli.SonHareketler!.Select(h => h.ProjeId));

        var hepsi = await v.CalistirAsync(OrtakRoller.TumIzinler());
        Assert.Equal([1, 2, 3], hepsi.GorunenProjeTipleri);
        Assert.Equal((2, 2, 2, 2), (hepsi.Operasyon!.AktifProje, hepsi.Operasyon.YaklasanSevk,
            hepsi.Operasyon.BugunKapananSandik, hepsi.Operasyon.BugunSevkEdilenSandik));
        Assert.Equal([2, 1], hepsi.SevkTakvimi!.Kayitlar.Select(k => k.ProjeId));
        Assert.Equal(2, hepsi.SonHareketler!.Count);
    }

    [Fact]
    public async Task IzinsizBolumler_NullDoner()
    {
        var v = new Veri();
        var p = v.Proje(1, ProjeTipi.Normal, v.Bugun);
        v.Hareket(p, v.Bugun);
        v.OnayRepo.Bekleyenler.Add(v.BekleyenKayit(1, OnayIslemKodlari.SandikKilidiAc, v.Bugun));

        // Yalnız dashboard: hiçbir tip görünmez; hareket izni tek başına bölümü açmaz.
        var yalnizDashboard = await v.CalistirAsync(OrtakRoller.Yalniz(YetkiKodlari.Dashboard, YetkiKodlari.HareketGecmisi));
        Assert.Empty(yalnizDashboard.GorunenProjeTipleri);
        Assert.Null(yalnizDashboard.Operasyon);
        Assert.Null(yalnizDashboard.SevkTakvimi);
        Assert.Null(yalnizDashboard.SonHareketler);
        Assert.Null(yalnizDashboard.Onaylar);
        Assert.Equal(0, v.OnayRepo.Cagri);

        // Tip var, onay merkezi ve hareket geçmişi izni yok.
        var tipli = await v.CalistirAsync(OrtakRoller.Yalniz(YetkiKodlari.Dashboard, YetkiKodlari.Proje.AktifProjeler));
        Assert.NotNull(tipli.Operasyon);
        Assert.NotNull(tipli.SevkTakvimi);
        Assert.Null(tipli.SonHareketler);
        Assert.Null(tipli.Onaylar);

        // Onay merkezi izni tek başına onay bölümünü açar.
        var onayci = await v.CalistirAsync(OrtakRoller.Yalniz(YetkiKodlari.Dashboard, YetkiKodlari.Onay.Merkezi));
        Assert.Null(onayci.Operasyon);
        Assert.Equal(1, onayci.Onaylar!.BekleyenSayisi);
    }

    [Fact]
    public async Task Onaylar_FinansKayitlariSayilmaz_EnUzunBekleyenBesKayit_TaleplerimFinansHaric()
    {
        var v = new Veri();
        var bugun = v.Bugun;
        v.OnayRepo.Bekleyenler.Add(v.BekleyenKayit(100, OnayIslemKodlari.FinansPoIsOnayi, bugun.AddDays(-30),
            OnayReferansTipleri.FinansPoOnayTalebi));
        v.OnayRepo.Bekleyenler.Add(v.BekleyenKayit(101, OnayIslemKodlari.Genel, bugun.AddDays(-29),
            OnayReferansTipleri.FinansPoOnayTalebi));
        // Sırasız gelen altı bekleyen kayıt (en eski 6, sonra 5, … 1 gün önce).
        foreach (var gun in new[] { 3, 1, 6, 2, 5, 4 })
            v.OnayRepo.Bekleyenler.Add(v.BekleyenKayit(gun, OnayIslemKodlari.SandikKilidiAc, bugun.AddDays(-gun)));

        var onayRows = v.Uow.Repo<OnayBekleyenIslem>().Rows;
        onayRows.Add(new OnayBekleyenIslem { Id = 1, TalepEdenKullaniciId = Ben, Durum = OnayDurumu.Bekliyor, IslemKodu = OnayIslemKodlari.Genel });
        onayRows.Add(new OnayBekleyenIslem
        {
            Id = 2, TalepEdenKullaniciId = Ben, Durum = OnayDurumu.Bekliyor,
            IslemKodu = OnayIslemKodlari.FinansPoIsOnayi, ReferansTipi = OnayReferansTipleri.FinansPoOnayTalebi
        });
        onayRows.Add(new OnayBekleyenIslem { Id = 3, TalepEdenKullaniciId = Ben, Durum = OnayDurumu.Onaylandi, IslemKodu = OnayIslemKodlari.Genel });
        onayRows.Add(new OnayBekleyenIslem { Id = 4, TalepEdenKullaniciId = 8, Durum = OnayDurumu.Bekliyor, IslemKodu = OnayIslemKodlari.Genel });

        var sonuc = (await v.CalistirAsync(OrtakRoller.Yalniz(YetkiKodlari.Dashboard, YetkiKodlari.Onay.Merkezi))).Onaylar!;

        Assert.Equal(6, sonuc.BekleyenSayisi);
        Assert.Equal([6, 5, 4, 3, 2], sonuc.IlkKayitlar.Select(o => o.Id));
        Assert.DoesNotContain(sonuc.IlkKayitlar, o => o.IslemKodu == OnayIslemKodlari.FinansPoIsOnayi);
        Assert.Equal(1, sonuc.TaleplerimBekleyen);
        // Onay merkeziyle aynı küme: kullanıcının erişim kapsamı ve görünürlük kapsamı depoya verilir.
        Assert.Same(ProjeGorunurlukKapsami.Tumu, v.OnayRepo.SonGorunurluk);
        Assert.Equal(Ben, v.OnayRepo.SonKullanici);
    }

    [Fact]
    public async Task Y21_MudurKapsami_YalnizKendiProjeleriSayilir()
    {
        var v = new Veri();
        var kendi = v.Proje(1, ProjeTipi.Normal, v.Bugun.AddDays(1), mudur: Ben);
        var baska = v.Proje(2, ProjeTipi.Normal, v.Bugun.AddDays(1), mudur: 8);
        var mudursuz = v.Proje(3, ProjeTipi.Normal, v.Bugun.AddDays(1), mudur: null);
        foreach (var p in new[] { kendi, baska, mudursuz })
        {
            v.Sevk(v.Sandik(p, SandikDurum.Sevkedildi, kapanma: v.Bugun), v.Bugun);
            v.Hareket(p, v.Bugun);
        }
        var onayRows = v.Uow.Repo<OnayBekleyenIslem>().Rows;
        onayRows.Add(new OnayBekleyenIslem { Id = 1, TalepEdenKullaniciId = Ben, Durum = OnayDurumu.Bekliyor, ProjeId = 1, Proje = kendi });
        onayRows.Add(new OnayBekleyenIslem { Id = 2, TalepEdenKullaniciId = Ben, Durum = OnayDurumu.Bekliyor, ProjeId = 2, Proje = baska });
        onayRows.Add(new OnayBekleyenIslem { Id = 3, TalepEdenKullaniciId = Ben, Durum = OnayDurumu.Bekliyor });

        var mudurKapsami = SabitGorunurluk.Mudur(Ben);
        var sonuc = await v.CalistirAsync(OrtakRoller.TumIzinler(), mudurKapsami);

        var op = sonuc.Operasyon!;
        Assert.Equal((1, 1, 1, 1), (op.AktifProje, op.YaklasanSevk, op.BugunKapananSandik, op.BugunSevkEdilenSandik));
        Assert.Equal([1], sonuc.SevkTakvimi!.Kayitlar.Select(k => k.ProjeId));
        Assert.Equal([1], sonuc.SonHareketler!.Select(h => h.ProjeId));
        // Kendi talebi görünmeyen projedeyse sayılmaz; projesiz talep sayılır (onay kuyruğu kuralı).
        Assert.Equal(2, sonuc.Onaylar!.TaleplerimBekleyen);
        Assert.Equal(ProjeGorunurlukKapsami.Mudur(Ben).MudurKullaniciId, v.OnayRepo.SonGorunurluk!.MudurKullaniciId);
    }

    [Fact]
    public async Task YaklasanVeKalanGun_GecikmisSevkEdilmisVePencereDisiSayilmaz()
    {
        var v = new Veri();
        var b = v.Bugun;
        v.Proje(1, ProjeTipi.Normal, b.AddDays(-3).AddHours(15), ProjeDurum.Devam);       // gecikmiş: panoda yok
        v.Proje(2, ProjeTipi.Normal, b.AddHours(23), ProjeDurum.Beklemede);               // bugün: yaklaşan, 0
        v.Proje(3, ProjeTipi.Normal, b.AddDays(5), ProjeDurum.Tamamlandi);                // yaklaşan, aktif değil
        v.Proje(4, ProjeTipi.Normal, b.AddDays(14).AddHours(20), ProjeDurum.Hazirlaniyor); // son gün: yaklaşan
        v.Proje(5, ProjeTipi.Normal, b.AddDays(15), ProjeDurum.Hazirlaniyor);             // pencere dışı
        v.Proje(6, ProjeTipi.Normal, null, ProjeDurum.Hazirlaniyor);                      // tarihsiz
        v.Proje(7, ProjeTipi.Normal, b.AddDays(-10), ProjeDurum.SevkEdildi);              // sevk edilmiş
        v.Proje(8, ProjeTipi.Normal, b.AddDays(-1), ProjeDurum.EksikSevkEdildi);          // eksik sevk edilmiş
        var hazir = v.Uow.Repo<Proje>().Rows.Single(p => p.Id == 2);
        v.Sandik(hazir, SandikDurum.Kapandi, kapanma: b.AddDays(-5));
        v.Sandik(hazir, SandikDurum.Sevkedildi, kapanma: b.AddDays(-5));
        v.Sandik(hazir, SandikDurum.Hazirlaniyor, kapanma: null);

        var sonuc = await v.CalistirAsync(OrtakRoller.TumIzinler());
        Assert.Equal(b, sonuc.OlusturmaZamani.Date);

        var op = sonuc.Operasyon!;
        Assert.Equal((5, 3), (op.AktifProje, op.YaklasanSevk));
        var takvim = sonuc.SevkTakvimi!;
        Assert.Equal(3, takvim.ToplamKayit);
        Assert.Equal([2, 3, 4], takvim.Kayitlar.Select(k => k.ProjeId));
        Assert.Equal([0, 5, 14], takvim.Kayitlar.Select(k => k.KalanGun));
        var ilk = takvim.Kayitlar[0];
        Assert.Equal((3, 2, "Durum 4"), (ilk.ToplamSandik, ilk.HazirSandik, ilk.DurumMetni));
    }

    [Fact]
    public async Task SevkTakvimi_UstSekizKayit_ToplamHepsi_TarihSonraProjeNo()
    {
        var v = new Veri();
        for (var i = 1; i <= 10; i++)
            v.Proje(i, ProjeTipi.Normal, v.Bugun.AddDays(2), projeNo: $"PA-{11 - i:00}");
        var takvim = (await v.CalistirAsync(OrtakRoller.TumIzinler())).SevkTakvimi!;
        Assert.Equal(10, takvim.ToplamKayit);
        Assert.Equal(DashboardGenelBakisKurali.SevkTakvimiUstSiniri, takvim.Kayitlar.Count);
        Assert.Equal(Enumerable.Range(1, 8).Select(i => $"PA-{i:00}"), takvim.Kayitlar.Select(k => k.ProjeNo));
    }

    [Fact]
    public async Task HaftalikEgilim_12Hafta_SifirDolgu_SevkSandikBasinaBirKez_30GunPencereleri()
    {
        var v = new Veri();
        var b = v.Bugun;
        var p = DashboardGenelBakisKurali.Pencereler(TurkeyTime.Now);
        var proje = v.Proje(1, ProjeTipi.Normal, null);
        v.Sandik(proje, SandikDurum.Kapandi, kapanma: b.AddHours(1));                         // bugün, bu hafta
        v.Sandik(proje, SandikDurum.Kapandi, kapanma: p.BuHaftaBasi.AddMinutes(-1));          // geçen hafta
        v.Sandik(proje, SandikDurum.Kapandi, kapanma: p.EgilimBaslangici);                    // ilk hafta
        v.Sandik(proje, SandikDurum.Kapandi, kapanma: p.EgilimBaslangici.AddSeconds(-1));     // pencere dışı

        var a = v.Sandik(proje, SandikDurum.Sevkedildi, kapanma: null);
        v.Sevk(a, b.AddHours(8));
        v.Sevk(a, b.AddHours(9)); // aynı gün ikinci sevk (kilit açılıp yeniden): bir kez
        var son30 = v.Sandik(proje, SandikDurum.Sevkedildi, kapanma: null);
        v.Sevk(son30, b.AddDays(-29));
        var onceki30 = v.Sandik(proje, SandikDurum.Sevkedildi, kapanma: null);
        v.Sevk(onceki30, b.AddDays(-30).AddHours(23));
        var disarida = v.Sandik(proje, SandikDurum.Sevkedildi, kapanma: null);
        v.Sevk(disarida, b.AddDays(-60));

        var op = (await v.CalistirAsync(OrtakRoller.TumIzinler())).Operasyon!;

        Assert.Equal((1, 1, 1), (op.BugunKapananSandik, op.BuHaftaKapananSandik, op.GecenHaftaKapananSandik));
        Assert.Equal((1, 2, 1), (op.BugunSevkEdilenSandik, op.Son30GunSevkEdilenSandik, op.Onceki30GunSevkEdilenSandik));

        Assert.Equal(DashboardGenelBakisKurali.HaftaSayisi, op.HaftalikEgilim.Count);
        Assert.Equal(p.EgilimBaslangici, op.HaftalikEgilim[0].HaftaBaslangici);
        Assert.Equal(p.BuHaftaBasi, op.HaftalikEgilim[^1].HaftaBaslangici);
        var beklenenKapanan = new int[12];
        beklenenKapanan[0] += 1;
        beklenenKapanan[10] += 1;
        beklenenKapanan[11] += 1;
        Assert.Equal(beklenenKapanan, op.HaftalikEgilim.Select(h => h.KapananSandik));
        var beklenenSevk = new int[12];
        foreach (var tarih in new[] { b, b.AddDays(-29), b.AddDays(-30).AddHours(23), b.AddDays(-60) })
        {
            if (tarih >= p.EgilimBaslangici && tarih < p.SonrakiHaftaBasi)
                beklenenSevk[DashboardGenelBakisKurali.HaftaSirasi(tarih, p.EgilimBaslangici)]++;
        }
        Assert.Equal(beklenenSevk, op.HaftalikEgilim.Select(h => h.SevkEdilenSandik));
        // Sandık durumları sözlük sırasıyla, sıfırlar dahil.
        Assert.Equal([1, 2, 3, 4], op.SandikDurumlari.Select(d => d.DurumId));
        Assert.Equal([0, 0, 4, 4], op.SandikDurumlari.Select(d => d.SandikSayisi));
    }

    [Fact]
    public async Task Oturumsuz_401()
    {
        var v = new Veri();
        var sonuc = await new DashboardGenelBakisQueryHandler(v.Uow, new BellekOkuma(), OrtakRoller.TumIzinler(),
                new OrtakUser(UserId: null), SabitGorunurluk.Tumu, v.OnayRepo, new OnayYetki(), new Etiketler())
            .Handle(new DashboardGenelBakisQuery(), default);
        Assert.Equal(401, sonuc.StatusCode);
    }

    private sealed class Veri
    {
        private int _sandikId = 100;
        private int _sevkiyatId = 1000;
        private int _hareketId = 5000;
        public OrtakMemoryUow Uow { get; } = new();
        public BekleyenOnayDeposu OnayRepo { get; } = new();
        public Kullanici Kisi { get; } = new() { Id = Ben, AdSoyad = "Sentetik Kişi" };
        public DateTime Bugun { get; } = TurkeyTime.Now.Date;

        public Proje Proje(int id, ProjeTipi tip, DateTime? planlanan, ProjeDurum durum = ProjeDurum.Hazirlaniyor,
            int? mudur = Ben, string? projeNo = null)
        {
            var proje = new Proje
            {
                Id = id, ProjeNo = projeNo ?? $"PA-{id:000}", Musteri = "QA", ProjeTipiId = (int)tip, DurumId = (int)durum,
                PlanlananSevkTarihi = planlanan, ProjeMuduruKullaniciId = mudur
            };
            Uow.Repo<Proje>().Rows.Add(proje);
            return proje;
        }

        public Sandik Sandik(Proje proje, SandikDurum durum, DateTime? kapanma)
        {
            var sandik = new Sandik
            {
                Id = ++_sandikId, SandikNo = _sandikId.ToString(), ProjeId = proje.Id, Proje = proje, DurumId = (int)durum,
                KapanmaTarihi = kapanma
            };
            proje.Sandiklar.Add(sandik);
            Uow.Repo<Sandik>().Rows.Add(sandik);
            return sandik;
        }

        public void Sevk(Sandik sandik, DateTime tarih)
        {
            var sevkiyat = new Sevkiyat { Id = ++_sevkiyatId, ProjeId = sandik.ProjeId, Proje = sandik.Proje, SevkTarihi = tarih };
            Uow.Repo<SevkiyatSandik>().Rows.Add(new SevkiyatSandik
            {
                Id = _sevkiyatId, SevkiyatId = sevkiyat.Id, Sevkiyat = sevkiyat, SandikId = sandik.Id, Sandik = sandik
            });
        }

        public void Hareket(Proje proje, DateTime tarih) =>
            Uow.Repo<HareketGecmisi>().Rows.Add(new HareketGecmisi
            {
                Id = ++_hareketId, ProjeId = proje.Id, Proje = proje, KullaniciId = Kisi.Id, Kullanici = Kisi, Tarih = tarih,
                Islem = "Sandık Kapatıldı", ReferansTipi = "Sandik", ReferansMetni = "No: 1"
            });

        public OnayBekleyenSorguKaydi BekleyenKayit(int id, string islemKodu, DateTime tarih, string? referansTipi = null) =>
            new()
            {
                Id = id, IslemKodu = islemKodu, IslemAciklamasi = "Sentetik", TalepEdenKisi = "Sentetik Talep",
                OlusturulmaTarihi = tarih, Durum = OnayDurumu.Bekliyor, ReferansTipi = referansTipi
            };

        public async Task<DashboardGenelBakisDto> CalistirAsync(OrtakRoller roller, SabitGorunurluk? gorunurluk = null)
        {
            var sonuc = await new DashboardGenelBakisQueryHandler(Uow, new BellekOkuma(), roller, new OrtakUser(),
                    gorunurluk ?? SabitGorunurluk.Tumu, OnayRepo, new OnayYetki(), new Etiketler())
                .Handle(new DashboardGenelBakisQuery(), default);
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return sonuc.Value!;
        }
    }

    private sealed class BellekOkuma : IReadQueryExecutor
    {
        public IQueryable<T> AsNoTracking<T>(IQueryable<T> query) where T : class => query;
        public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.Count());
        public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.ToList());
    }

    private sealed class Etiketler : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase => $"Durum {id}";
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }

    private sealed class OnayYetki : IOnayYetkiService
    {
        public Task<bool> KullaniciIslemOnaylayabilirMiAsync(int kullaniciId, string? islemKodu, int talepEdenKullaniciId,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task<OnayErisimKapsami> GetErisimKapsamiAsync(int kullaniciId, CancellationToken ct = default) =>
            Task.FromResult(new OnayErisimKapsami { TumIslemler = true });
    }

    /// <summary>Yetkili bekleyenleri olduğu gibi döner; çağrı parametrelerini kaydeder.</summary>
    private sealed class BekleyenOnayDeposu : IOnayIslemRepository
    {
        public List<OnayBekleyenSorguKaydi> Bekleyenler { get; } = [];
        public int Cagri { get; private set; }
        public int? SonKullanici { get; private set; }
        public ProjeGorunurlukKapsami? SonGorunurluk { get; private set; }

        public Task<IReadOnlyList<OnayBekleyenSorguKaydi>> GetYetkiliBekleyenlerAsync(int kullaniciId,
            OnayErisimKapsami erisimKapsami, ProjeGorunurlukKapsami gorunurluk, CancellationToken cancellationToken = default)
        {
            Cagri++;
            SonKullanici = kullaniciId;
            SonGorunurluk = gorunurluk;
            return Task.FromResult<IReadOnlyList<OnayBekleyenSorguKaydi>>(Bekleyenler.ToList());
        }

        public Task<OnayBekleyenIslem?> GetByIdNoTrackingAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<bool> OnayKarariniAlVeCalistirmayiBaslatAsync(int id, int kararVerenKullaniciId, DateTime kararTarihi,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ReddetAsync(int id, int kararVerenKullaniciId, DateTime kararTarihi, string kararAciklamasi,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> CalistirmayiTamamlaAsync(int id, int kararVerenKullaniciId, OnayCalistirmaDurumu durum,
            DateTime bitisTarihi, string? kullaniciyaGuvenliHata, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<OnayGecmisiSayfaliSonuc> GetGecmisAsync(int kullaniciId, bool bekleyenleriGorebilir,
            bool tumKayitlariGorebilir, OnayErisimKapsami erisimKapsami, OnayGecmisiFiltresi filtre,
            ProjeGorunurlukKapsami gorunurluk, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OnayGecmisiKaydi?> GetGecmisDetayiAsync(int id, int kullaniciId, bool bekleyenleriGorebilir,
            bool tumKayitlariGorebilir, OnayErisimKapsami erisimKapsami, ProjeGorunurlukKapsami gorunurluk,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetYetkiliBekleyenSayisiAsync(int kullaniciId, OnayErisimKapsami erisimKapsami,
            ProjeGorunurlukKapsami gorunurluk, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CekiRevizyonOnizlemeKaydi?> GetRevizyonOnizlemeKaydiAsync(int talepId, int talepEdenKullaniciId,
            int? projeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
