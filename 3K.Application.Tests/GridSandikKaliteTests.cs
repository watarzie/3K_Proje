using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.GridIslemleri.Validators;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Grid'den kalite onayı (C-23), bellekte: "Grid kapattı" kuralı (<see cref="SandikGridKapanisKurali"/>; Grid kapattı, 3K
/// kapattı, 3K açıp yeniden kapattı, sevk edildi, açık sandık, başka sandığın olayı) ve sorgu ifadesinin bellekteki
/// kararla eşliği; Grid komutlarının yalnız Grid'in kapattığı sandıkta çalışması (değilse 409, başka projenin sandığında
/// 404; retlerde hiçbir şey yazılmaz), başarıda 3K kalite akışıyla aynı kayıtları yazması ve sorguların 3K yanıtını
/// döndürmesi. Gerçek veritabanında aynı akış ve SQL eşliği <see cref="GridSandikKalitePostgresTests"/>'tedir.
/// </summary>
public sealed class GridSandikKaliteTests
{
    private const int ProjeId = 3;
    private const int KullaniciId = 7;
    private static readonly DateTime GridKapanis = new(2026, 12, 8, 9, 0, 0);
    private static readonly DateTime UcKKapanis = new(2026, 12, 8, 11, 0, 0);

    private static SandikDurumOlayi Olay(int sandikId, SandikDurumOlayTuru tur, SandikDurumOlayKaynagi kaynak, DateTime tarih) => new()
    {
        ProjeId = ProjeId, SandikId = sandikId, SandikNo = sandikId.ToString(), Tur = tur, Kaynak = kaynak,
        YeniDurumId = tur == SandikDurumOlayTuru.Kapandi ? (int)SandikDurum.Kapandi : (int)SandikDurum.Hazirlaniyor, Tarih = tarih
    };

    /// <summary>Kural senaryoları: sandığın durumu ve kapanma tarihi, sandığın (ve gerekirse başka sandığın) olayları, beklenen karar.</summary>
    private static List<(string Senaryo, int DurumId, DateTime? Kapanma, SandikDurumOlayi[] Olaylar, bool Beklenen)> Senaryolar() =>
    [
        ("Grid kapattı", (int)SandikDurum.Kapandi, GridKapanis,
            [Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, GridKapanis)], true),
        ("Grid kapattı, sonra sevk edildi", (int)SandikDurum.Sevkedildi, GridKapanis,
            [Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, GridKapanis)], true),
        ("3K elle kapattı", (int)SandikDurum.Kapandi, UcKKapanis,
            [Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, UcKKapanis)], false),
        ("3K toplu kapattı, sevk edildi", (int)SandikDurum.Sevkedildi, UcKKapanis,
            [Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Toplu, UcKKapanis)], false),
        ("Grid kapattı, 3K açıp yeniden kapattı", (int)SandikDurum.Kapandi, UcKKapanis,
            [
                Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, GridKapanis),
                Olay(1, SandikDurumOlayTuru.Acildi, SandikDurumOlayKaynagi.Elle, GridKapanis.AddMinutes(30)),
                Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, UcKKapanis)
            ], false),
        ("Grid kapattı, 3K açtı", (int)SandikDurum.Hazirlaniyor, null,
            [
                Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, GridKapanis),
                Olay(1, SandikDurumOlayTuru.Acildi, SandikDurumOlayKaynagi.Elle, GridKapanis.AddMinutes(30))
            ], false),
        ("3K kapattı, açıldı, Grid yeniden kapattı", (int)SandikDurum.Kapandi, GridKapanis.AddHours(5),
            [
                Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, GridKapanis),
                Olay(1, SandikDurumOlayTuru.Acildi, SandikDurumOlayKaynagi.Elle, GridKapanis.AddHours(1)),
                Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, GridKapanis.AddHours(5))
            ], true),
        ("Başka sandığın Grid olayı", (int)SandikDurum.Kapandi, GridKapanis,
            [Olay(2, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, GridKapanis)], false),
        ("Olay yok (eski kapanış)", (int)SandikDurum.Kapandi, GridKapanis, [], false),
        ("Kapanma tarihi bilinmiyor", (int)SandikDurum.Kapandi, null,
            [Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, GridKapanis)], false)
    ];

    [Fact]
    public void GridKapattiMi_SimdikiKapanisGridOlayiylaEslesmeli()
    {
        Assert.All(Senaryolar(), x =>
            Assert.True(x.Beklenen == SandikGridKapanisKurali.GridKapattiMi(1, x.DurumId, x.Kapanma, x.Olaylar), x.Senaryo));
    }

    /// <summary>Sorgu ifadesi bütün senaryolarda bellekteki kararla aynı sandıkları seçer.</summary>
    [Fact]
    public void GridKapattiIfadesi_BellektekiKararlaAyni()
    {
        var sandiklar = new List<Sandik>();
        var olaylar = new List<SandikDurumOlayi>();
        var beklenen = new List<int>();
        var id = 0;
        foreach (var (_, durumId, kapanma, senaryoOlaylari, _) in Senaryolar())
        {
            id++;
            sandiklar.Add(new Sandik { Id = id, ProjeId = ProjeId, SandikNo = id.ToString(), DurumId = durumId, KapanmaTarihi = kapanma });
            // Senaryodaki sandık 1 bu senaryonun sandığıdır; "başka sandık" (2) hiçbir senaryonun sandığıyla çakışmaz.
            olaylar.AddRange(senaryoOlaylari.Select(o => new SandikDurumOlayi
            {
                SandikId = o.SandikId == 1 ? id : -id, Tur = o.Tur, Kaynak = o.Kaynak, Tarih = o.Tarih, SandikNo = o.SandikNo
            }));
            if (SandikGridKapanisKurali.GridKapattiMi(id, durumId, kapanma, olaylar.Where(o => o.SandikId == id)))
                beklenen.Add(id);
        }
        // Bütün olaylar tek listede: başka senaryoların olayları karar değiştirmez.
        Assert.Equal(beklenen, sandiklar.Where(s => SandikGridKapanisKurali.GridKapattiMi(s, olaylar)).Select(s => s.Id));

        var secilen = sandiklar.AsQueryable()
            .Where(SandikGridKapanisKurali.GridKapattiIfadesi(olaylar.AsQueryable()))
            .Select(s => s.Id)
            .ToList();

        Assert.Equal(beklenen, secilen);
        Assert.Equal(3, beklenen.Count);
    }

    [Fact]
    public async Task GridOnayla_3KKapattigiSandik_409HicbirSeyYazilmaz()
    {
        var k = new Kurgu();
        k.UcKKapattigiSandik(1);

        var sonuc = await k.Onayla(1);

        Assert.Equal((409, SandikGridKapanisKurali.GridKapatmadiMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        k.HicbirSeyYazilmadi();
    }

    [Fact]
    public async Task GridMaddeSonucu_3KAcipYenidenKapattigiSandik_409HicbirSeyYazilmaz()
    {
        var k = new Kurgu();
        var sandik = k.GridKapattigiSandik(1);
        // 3K açıp yeniden kapattı: yeni kapanma tarihi Grid olayıyla eşleşmez.
        k.Olaylar.Add(Olay(1, SandikDurumOlayTuru.Acildi, SandikDurumOlayKaynagi.Elle, GridKapanis.AddMinutes(10)));
        k.Olaylar.Add(Olay(1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, UcKKapanis));
        sandik.KapanmaTarihi = UcKKapanis;

        var sonuc = await k.SonucVer(1, 2, SandikKaliteMaddeSonucu.Uygun);

        Assert.Equal((409, SandikGridKapanisKurali.GridKapatmadiMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        k.HicbirSeyYazilmadi();
    }

    [Fact]
    public async Task GridOnayKaldir_3KKapattigiOnayliSandik_409OnayYerindeKalir()
    {
        var k = new Kurgu();
        k.UcKKapattigiSandik(1);
        var onay = k.Onay(1, UcKKapanis);

        var sonuc = await k.Kaldir(1, "Kapak hasarlı");

        Assert.Equal((409, SandikGridKapanisKurali.GridKapatmadiMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Null(onay.KaldirmaTarihi);
        k.HicbirSeyYazilmadi();
    }

    [Fact]
    public async Task GridKomutlari_BaskaProjeninSandigi_404HicbirSeyYazilmaz()
    {
        var k = new Kurgu();
        k.GridKapattigiSandik(1).ProjeId = ProjeId + 1;

        var sonuclar = new Result[]
        {
            await k.Onayla(1), await k.SonucVer(1, 1, SandikKaliteMaddeSonucu.Uygun), await k.Kaldir(1, "Kapak hasarlı")
        };

        Assert.All(sonuclar, s => Assert.Equal((404, "Sandık bulunamadı."), (s.StatusCode, s.Error!.Message)));
        k.HicbirSeyYazilmadi();
    }

    /// <summary>
    /// Grid'in kapattığı sandık: beş madde Grid'den Uygun verilince 3K'daki gibi onay yazılır (aynı tablo, işlemi yapan
    /// kullanıcı); onayı kaldırma gerekçeyle onayı ve maddeleri kapatır.
    /// </summary>
    [Fact]
    public async Task GridKapattigiSandik_MaddelerOnayVeKaldirma3KAkisiylaAyni()
    {
        var k = new Kurgu();
        k.GridKapattigiSandik(1);

        for (var no = 1; no <= 4; no++)
            Assert.True((await k.SonucVer(1, no, SandikKaliteMaddeSonucu.Uygun)).IsSuccess);
        Assert.Empty(k.Onaylar);
        var son = await k.SonucVer(1, 5, SandikKaliteMaddeSonucu.Uygun);

        Assert.True(son.IsSuccess, son.Error?.Message);
        Assert.Equal((true, 5, 5), (son.Value!.GecerliOnayVar, son.Value.UygunSayisi, son.Value.ToplamMadde));
        var onay = Assert.Single(k.Onaylar);
        Assert.Equal((KullaniciId, (DateTime?)GridKapanis, (DateTime?)null), (onay.OnaylayanKullaniciId, onay.KapanmaTarihi, onay.KaldirmaTarihi));
        Assert.All(k.Maddeler, m => Assert.Equal(KullaniciId, m.IsaretleyenKullaniciId));

        // Zaten onaylı: tekil onay yeni kayıt yazmaz.
        var tekrar = await k.Onayla(1);
        Assert.Equal((0, 1), (tekrar.Value!.OnaylananSayisi, tekrar.Value.ZatenOnayliSayisi));

        var kaldir = await k.Kaldir(1, "Kapak hasarlı");

        Assert.True(kaldir.IsSuccess, kaldir.Error?.Message);
        Assert.Equal(("Kapak hasarlı", (int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi), (onay.KaldirmaGerekcesi, onay.KaldirmaTuruId));
        Assert.All(k.Maddeler, m => Assert.NotNull(m.KaldirmaTarihi));
        Assert.Contains(k.Hareketler, h => h.Islem == "Sandık Kalite Onayı Kaldırıldı");
    }

    [Fact]
    public async Task GridOnayla_GridKapattigiSandik_EksikMaddeleriIsaretlerVeOnaylar()
    {
        var k = new Kurgu();
        k.GridKapattigiSandik(1);

        var sonuc = await k.Onayla(1);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((1, 0), (sonuc.Value!.OnaylananSayisi, sonuc.Value.ZatenOnayliSayisi));
        Assert.Single(k.Onaylar);
        Assert.Equal(5, k.Maddeler.Count(m => m.KaldirmaTarihi == null));
    }

    /// <summary>Grid'in kapattığı sevkli sandıkta da onay kaldırılabilir (3K'daki gibi); yeni onay verilmez (400).</summary>
    [Fact]
    public async Task GridKapattigiSevkliSandik_OnayKaldirilirYeniOnayVerilmez()
    {
        var k = new Kurgu();
        k.GridKapattigiSandik(1).DurumId = (int)SandikDurum.Sevkedildi;
        var onay = k.Onay(1, GridKapanis);

        var yeni = await k.Onayla(1);
        var kaldir = await k.Kaldir(1, "Sevkten sonra hasar görüldü");

        Assert.Equal((400, SandikKaliteOnayKurali.YalnizKapaliMesaji), (yeni.StatusCode, yeni.Error!.Message));
        Assert.True(kaldir.IsSuccess, kaldir.Error?.Message);
        Assert.NotNull(onay.KaldirmaTarihi);
    }

    [Fact]
    public async Task GridSorgulari_3KYanitiniDondururBaskaProjede404()
    {
        var k = new Kurgu();
        k.GridKapattigiSandik(1);
        k.Onay(1, GridKapanis);
        var handler = new GetGridSandikKaliteQueryHandlers(k.Uow, new Okuma());

        var kontrol = await handler.Handle(new GetGridSandikKaliteKontrolQuery { ProjeId = ProjeId, SandikId = 1 }, default);
        var gecmis = await handler.Handle(new GetGridSandikKaliteOnayGecmisiQuery { ProjeId = ProjeId, SandikId = 1 }, default);
        var baskaProje = await handler.Handle(new GetGridSandikKaliteKontrolQuery { ProjeId = ProjeId + 1, SandikId = 1 }, default);
        var baskaProjeGecmis = await handler.Handle(new GetGridSandikKaliteOnayGecmisiQuery { ProjeId = ProjeId + 1, SandikId = 1 }, default);

        Assert.True(kontrol.IsSuccess, kontrol.Error?.Message);
        Assert.Equal((1, "1", true, 5), (kontrol.Value!.SandikId, kontrol.Value.SandikNo, kontrol.Value.GecerliOnayVar, kontrol.Value.ToplamMadde));
        Assert.True(gecmis.IsSuccess, gecmis.Error?.Message);
        Assert.Equal((true, 1), (gecmis.Value!.GecerliOnayVar, gecmis.Value.Kayitlar.Count));
        Assert.Equal(404, baskaProje.StatusCode);
        Assert.Equal(404, baskaProjeGecmis.StatusCode);
    }

    [Fact]
    public void Dogrulayicilar_ProjeSandikMaddeVeGerekceyiDenetler()
    {
        Assert.True(new GridSandikKaliteMaddesiIsaretleCommandValidator().Validate(new GridSandikKaliteMaddesiIsaretleCommand
            { ProjeId = 1, SandikId = 2, MaddeTanimId = 3, Sonuc = SandikKaliteMaddeSonucu.Uygun }).IsValid);
        Assert.False(new GridSandikKaliteMaddesiIsaretleCommandValidator().Validate(new GridSandikKaliteMaddesiIsaretleCommand
            { ProjeId = 0, SandikId = 2, MaddeTanimId = 3 }).IsValid);
        Assert.False(new GridSandikKaliteMaddesiIsaretleCommandValidator().Validate(new GridSandikKaliteMaddesiIsaretleCommand
            { ProjeId = 1, SandikId = 2, MaddeTanimId = 3, Sonuc = SandikKaliteMaddeSonucu.UygunDegil }).IsValid);
        Assert.True(new GridSandikKaliteOnaylaCommandValidator().Validate(new GridSandikKaliteOnaylaCommand { ProjeId = 1, SandikId = 2 }).IsValid);
        Assert.False(new GridSandikKaliteOnaylaCommandValidator().Validate(new GridSandikKaliteOnaylaCommand { ProjeId = 1, SandikId = 0 }).IsValid);
        Assert.Equal(SandikKaliteOnayKurali.GerekceBosMesaji, Assert.Single(new GridSandikKaliteOnayiKaldirCommandValidator()
            .Validate(new GridSandikKaliteOnayiKaldirCommand { ProjeId = 1, SandikId = 2, Gerekce = "  " }).Errors).ErrorMessage);
        Assert.False(new GetGridSandikKaliteKontrolQueryValidator().Validate(new GetGridSandikKaliteKontrolQuery { ProjeId = 0, SandikId = 2 }).IsValid);
        Assert.False(new GetGridSandikKaliteOnayGecmisiQueryValidator().Validate(new GetGridSandikKaliteOnayGecmisiQuery { ProjeId = 1, SandikId = 0 }).IsValid);
    }

    private sealed class Kurgu
    {
        public OrtakMemoryUow Uow { get; } = new();
        public OrtakSaha Saha { get; } = new();
        public OrtakHareket Hareket { get; } = new();
        public List<HareketGecmisi> Hareketler => [.. Hareket.Rows, .. Uow.Repo<HareketGecmisi>().Rows];
        public List<SandikKaliteOnayi> Onaylar => Uow.Repo<SandikKaliteOnayi>().Rows;
        public List<SandikKaliteKontrolMaddesi> Maddeler => Uow.Repo<SandikKaliteKontrolMaddesi>().Rows;
        public List<SandikDurumOlayi> Olaylar => Uow.Repo<SandikDurumOlayi>().Rows;

        public Kurgu()
        {
            Uow.Repo<Proje>().Rows.Add(new Proje { Id = ProjeId, ProjeNo = "PA-1", ProjeTipiId = (int)ProjeTipi.Normal });
            Uow.Repo<Kullanici>().Rows.Add(new Kullanici { Id = KullaniciId, AdSoyad = "Grid Sorumlusu" });
            KaliteMaddeTestDestegi.TanimlariEkle(Uow);
        }

        /// <summary>Grid'den kapatılmış (C-18) Kapandı sandık: Grid kaynaklı olay ve aynı kapanma tarihi.</summary>
        public Sandik GridKapattigiSandik(int id) => Sandik(id, GridKapanis, SandikDurumOlayKaynagi.Grid);

        /// <summary>3K'da elle kapatılmış Kapandı sandık.</summary>
        public Sandik UcKKapattigiSandik(int id) => Sandik(id, UcKKapanis, SandikDurumOlayKaynagi.Elle);

        private Sandik Sandik(int id, DateTime kapanma, SandikDurumOlayKaynagi kaynak)
        {
            var sandik = new Sandik
            {
                Id = id, ProjeId = ProjeId, SandikNo = id.ToString(), DurumId = (int)SandikDurum.Kapandi, KapanmaTarihi = kapanma
            };
            Uow.Repo<Sandik>().Rows.Add(sandik);
            Olaylar.Add(Olay(id, SandikDurumOlayTuru.Kapandi, kaynak, kapanma));
            return sandik;
        }

        public SandikKaliteOnayi Onay(int sandikId, DateTime? kapanma)
        {
            var onay = new SandikKaliteOnayi
            {
                Id = Onaylar.Count + 100, ProjeId = ProjeId, SandikId = sandikId, SandikNo = sandikId.ToString(),
                KapanmaTarihi = kapanma, OnaylayanKullaniciId = KullaniciId, OnayTarihi = GridKapanis.AddMinutes(5)
            };
            Onaylar.Add(onay);
            return onay;
        }

        /// <summary>Ret sonrası: madde, onay ve hareket yazılmadı, kaydetme çağrılmadı.</summary>
        public void HicbirSeyYazilmadi()
        {
            Assert.All(Maddeler, m => Assert.Null(m.KaldirmaTarihi));
            Assert.Empty(Maddeler);
            Assert.All(Onaylar, o => Assert.Null(o.KaldirmaTarihi));
            Assert.Empty(Hareketler);
            Assert.Equal(0, Uow.SaveCount);
        }

        public Task<Result<SandikKaliteOnaySonucDto>> Onayla(int sandikId) =>
            new GridSandikKaliteOnaylaCommandHandler(Uow, new OrtakUser(KullaniciId), Saha)
                .Handle(new GridSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikId = sandikId }, default);

        public Task<Result<SandikKaliteKontrolDto>> SonucVer(int sandikId, int tanimId, SandikKaliteMaddeSonucu sonuc) =>
            new GridSandikKaliteMaddesiIsaretleCommandHandler(Uow, new OrtakUser(KullaniciId), new Okuma(), Saha)
                .Handle(new GridSandikKaliteMaddesiIsaretleCommand
                {
                    ProjeId = ProjeId, SandikId = sandikId, MaddeTanimId = tanimId, Sonuc = sonuc
                }, default);

        public Task<Result> Kaldir(int sandikId, string gerekce) =>
            new GridSandikKaliteOnayiKaldirCommandHandler(Uow, Hareket, new OrtakUser(KullaniciId))
                .Handle(new GridSandikKaliteOnayiKaldirCommand { ProjeId = ProjeId, SandikId = sandikId, Gerekce = gerekce }, default);
    }

    private sealed class Okuma : IReadQueryExecutor
    {
        public IQueryable<T> AsNoTracking<T>(IQueryable<T> query) where T : class => query;
        public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.Count());
        public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.ToList());
    }
}
