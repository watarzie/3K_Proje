using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.GridIslemleri.Validators;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Grid'den sandık kapatma (C-18): saf içerik kuralı (<see cref="GridSandikKapanisKurali"/>), doğrulayıcılar, komut
/// handler'ı (bellek içi UoW; ret durumunda sandık, olay ve hareket değişmez) ve uygunluk sorgusu. Yetki matrisi
/// <see cref="ServerAuthorizationRegressionTests"/>'te, kapanma tarihinin kaydetme anında yazılması
/// <see cref="SandikAcilisKapanisPostgresTests"/>'teki ortak interceptor yolunda, gerçek PostgreSQL'de kapanış, ret ve
/// eşzamanlılık <see cref="GridSandikKapatmaPostgresTests"/>'tedir.
/// </summary>
public sealed class GridSandikKapatmaTests
{
    private const int ProjeId = 3;
    private const int Kapandi = (int)GridDurum.GridKapandi;

    [Fact]
    public void Kural_ButunSatirlarGridKapandiIseUygundur()
    {
        var icerik = new[] { new GridSandikIcerikDurumu(10, Kapandi), new GridSandikIcerikDurumu(11, Kapandi) };
        Assert.True(GridSandikKapanisKurali.UygunMu(icerik));
        Assert.Null(GridSandikKapanisKurali.UygunsuzlukNedeni(icerik));
    }

    [Fact]
    public void Kural_GridIptalSatirVarsaUygunDegildir()
    {
        var icerik = new[]
        {
            new GridSandikIcerikDurumu(10, Kapandi),
            new GridSandikIcerikDurumu(11, (int)GridDurum.Iptal),
            new GridSandikIcerikDurumu(12, (int)GridDurum.TamGeldi)
        };
        Assert.False(GridSandikKapanisKurali.UygunMu(icerik));
        Assert.Equal("Sandıktaki bütün ürünler Grid Kapandı olmalıdır; 2 ürün Grid Kapandı değil.",
            GridSandikKapanisKurali.UygunsuzlukNedeni(icerik));
    }

    [Fact]
    public void Kural_CekiyeBagsizElleIcerikVarsaUygunDegildir()
    {
        var icerik = new[] { new GridSandikIcerikDurumu(10, Kapandi), new GridSandikIcerikDurumu(null, null) };
        Assert.Equal(GridSandikKapanisKurali.BagsizIcerikMesaji, GridSandikKapanisKurali.UygunsuzlukNedeni(icerik));
    }

    [Fact]
    public void Kural_BosSandikUygunDegildir() =>
        Assert.Equal(GridSandikKapanisKurali.BosSandikMesaji, GridSandikKapanisKurali.UygunsuzlukNedeni([]));

    [Fact]
    public void Kural_BagliAmaSatiriBulunamayanIcerikKapanmamisSayilir() =>
        Assert.False(GridSandikKapanisKurali.UygunMu([new GridSandikIcerikDurumu(10, null)]));

    [Fact]
    public void OlayKaynagi_GridEtiketi() =>
        Assert.Equal("Grid", SandikDurumOlayKurali.KaynakEtiketi(SandikDurumOlayKaynagi.Grid));

    [Fact]
    public void Validatorler_ProjeVeSandikIster()
    {
        var komut = new GridSandikKapatCommandValidator();
        Assert.True(komut.Validate(new GridSandikKapatCommand { ProjeId = 1, SandikId = 2 }).IsValid);
        Assert.False(komut.Validate(new GridSandikKapatCommand { ProjeId = 0, SandikId = 2 }).IsValid);
        Assert.False(komut.Validate(new GridSandikKapatCommand { ProjeId = 1, SandikId = 0 }).IsValid);
        var sorgu = new GetGridSandikKapanisDurumuQueryValidator();
        Assert.True(sorgu.Validate(new GetGridSandikKapanisDurumuQuery { ProjeId = 1, SandikId = 2 }).IsValid);
        Assert.False(sorgu.Validate(new GetGridSandikKapanisDurumuQuery { ProjeId = 1, SandikId = -1 }).IsValid);
    }

    [Fact]
    public async Task Kapat_ButunUrunlerGridKapandi_KapandiOlurGridOlayiVeHareketYazar()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor);
        k.Icerik(sandik, k.Satir(10, GridDurum.GridKapandi));
        k.Icerik(sandik, k.Satir(11, GridDurum.GridKapandi));

        var sonuc = await k.Kapat(sandik.Id);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((int)SandikDurum.Kapandi, sandik.DurumId);
        var olay = Assert.Single(k.Olaylar);
        Assert.Equal((SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, (int?)(int)SandikDurum.Hazirlaniyor,
                (int)SandikDurum.Kapandi, (int?)7, (int?)null, (string?)null),
            (olay.Tur, olay.Kaynak, olay.EskiDurumId, olay.YeniDurumId, olay.KullaniciId, olay.SebepId, olay.Not));
        var hareket = Assert.Single(k.Hareket.Rows);
        Assert.Equal(((int?)(int)IslemTipi.SandikKapatildi, "Grid Sandık Kapatma", "Sandik", "1", ProjeId, "Hazirlaniyor", "Kapandi"),
            (hareket.IslemTipiId, hareket.Islem, hareket.ReferansTipi, hareket.ReferansId, hareket.ProjeId, hareket.EskiDeger, hareket.YeniDeger));
        Assert.Contains("Grid tarafından kapatıldı", hareket.Aciklama);
        // Uygunluk satır kilidi altında okunur (gerçek kilit davranışı GridSandikKapatmaPostgresTests'te).
        Assert.Equal([sandik.Id], k.Kilit.Kilitlenenler);
        // Ürün satırlarına dokunulmaz: Grid durumu ve miktarlar aynı kalır.
        Assert.All(k.Uow.Repo<CekiSatiri>().Rows, s => Assert.Equal(Kapandi, s.GridDurumuId));
    }

    [Fact]
    public async Task Kapat_BolunmusSatir_SandigaKendiIcerikKaydiylaBakilirSandikNumarasiylaDegil()
    {
        var k = new Kurgu();
        var bir = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor);
        var iki = k.Sandik(2, "S-2", SandikDurum.Hazirlaniyor);
        // Satır 10 iki sandığa bölünmüş ve Grid Kapandı; satır 11 Grid İptal ve yalnız sandık 2'de, ama çekideki fiili sandık
        // numarası sandık 1'i gösteriyor. Sandık 1'in kararı yalnız kendi içerik kayıtlarından çıkar.
        var bolunmus = k.Satir(10, GridDurum.GridKapandi);
        k.Icerik(bir, bolunmus);
        k.Icerik(iki, bolunmus);
        var iptal = k.Satir(11, GridDurum.Iptal);
        iptal.FiiliSandikNo = "S-1";
        k.Icerik(iki, iptal);

        Assert.True((await k.Kapat(bir.Id)).IsSuccess);
        var ikinci = await k.Kapat(iki.Id);

        Assert.Equal((int)SandikDurum.Kapandi, bir.DurumId);
        Assert.Equal(400, ikinci.StatusCode);
        Assert.Equal((int)SandikDurum.Hazirlaniyor, iki.DurumId);
        Assert.Equal(1, Assert.Single(k.Olaylar).SandikId);
    }

    [Theory]
    [InlineData(SandikDurum.Sevkedildi, SandikSevkKilidiHelper.SandikKilitliMesaji)]
    [InlineData(SandikDurum.Kapandi, SandikKapatmaIslemi.ZatenKapaliMesaji)]
    public async Task Kapat_SevkliYaDaZatenKapaliSandik_400VeVeriDegismez(SandikDurum durum, string mesaj)
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "S-1", durum);
        k.Icerik(sandik, k.Satir(10, GridDurum.GridKapandi));

        var sonuc = await k.Kapat(sandik.Id);

        k.DegismediDogrula(sonuc, sandik, durum, 400, mesaj);
    }

    [Fact]
    public async Task Kapat_SahayaAktarilmisUrunVarsa_400VeVeriDegismez()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor);
        k.Icerik(sandik, k.Satir(10, GridDurum.GridKapandi));
        k.Saha.AktifKaynaklar.Add(10);

        var sonuc = await k.Kapat(sandik.Id);

        k.DegismediDogrula(sonuc, sandik, SandikDurum.Hazirlaniyor, 400, SandikKapatmaIslemi.SahayaAktarilmisMesaji);
    }

    [Fact]
    public async Task Kapat_GridIptalSatirVarsa_400VeVeriDegismez()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor);
        k.Icerik(sandik, k.Satir(10, GridDurum.GridKapandi));
        k.Icerik(sandik, k.Satir(11, GridDurum.Iptal));

        var sonuc = await k.Kapat(sandik.Id);

        k.DegismediDogrula(sonuc, sandik, SandikDurum.Hazirlaniyor, 400,
            "Sandıktaki bütün ürünler Grid Kapandı olmalıdır; 1 ürün Grid Kapandı değil.");
    }

    [Fact]
    public async Task Kapat_ElleEklenmisBagsizIcerikVarsa_400VeVeriDegismez()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor);
        k.Icerik(sandik, k.Satir(10, GridDurum.GridKapandi));
        k.Uow.Repo<SandikIcerik>().Rows.Add(new SandikIcerik { Id = 99, SandikId = sandik.Id, Isim = "Elle", Miktar = 1m });

        var sonuc = await k.Kapat(sandik.Id);

        k.DegismediDogrula(sonuc, sandik, SandikDurum.Hazirlaniyor, 400, GridSandikKapanisKurali.BagsizIcerikMesaji);
    }

    [Fact]
    public async Task Kapat_BosSandik_400VeVeriDegismez()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "S-1", SandikDurum.Bos);

        var sonuc = await k.Kapat(sandik.Id);

        k.DegismediDogrula(sonuc, sandik, SandikDurum.Bos, 400, GridSandikKapanisKurali.BosSandikMesaji);
    }

    [Fact]
    public async Task Kapat_BaskaProjeninSandigi_404VeVeriDegismez()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor, projeId: ProjeId + 1);
        k.Icerik(sandik, k.Satir(10, GridDurum.GridKapandi));

        var sonuc = await k.Kapat(sandik.Id);

        k.DegismediDogrula(sonuc, sandik, SandikDurum.Hazirlaniyor, 404, "Sandık bulunamadı.");
        // Başka projenin sandığı kilitlenmez.
        Assert.Empty(k.Kilit.Kilitlenenler);
    }

    [Fact]
    public async Task Sorgu_UygunlukVeNedeniDonerVeriDegistirmez()
    {
        var k = new Kurgu();
        var uygun = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor);
        k.Icerik(uygun, k.Satir(10, GridDurum.GridKapandi));
        var uygunsuz = k.Sandik(2, "S-2", SandikDurum.Hazirlaniyor);
        k.Icerik(uygunsuz, k.Satir(11, GridDurum.Iptal));

        var evet = await k.Durum(uygun.Id);
        var hayir = await k.Durum(uygunsuz.Id);
        var yok = await k.Durum(uygun.Id, projeId: ProjeId + 1);

        Assert.Equal((1, "S-1", (int)SandikDurum.Hazirlaniyor, true, (string?)null),
            (evet.Value!.SandikId, evet.Value.SandikNo, evet.Value.DurumId, evet.Value.Kapatilabilir, evet.Value.Neden));
        Assert.Equal((false, "Sandıktaki bütün ürünler Grid Kapandı olmalıdır; 1 ürün Grid Kapandı değil."),
            (hayir.Value!.Kapatilabilir, hayir.Value.Neden));
        Assert.Equal(404, yok.StatusCode);
        Assert.Equal((int)SandikDurum.Hazirlaniyor, uygun.DurumId);
        Assert.Empty(k.Olaylar);
        Assert.Empty(k.Hareket.Rows);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>Kilit çağrılarını kaydeder; bellek içi UoW'da satır kilidi yoktur.</summary>
    private sealed class KilitKaydi : IGridSandikKapanisKilidi
    {
        public List<int> Kilitlenenler { get; } = [];

        public Task KilitleAsync(int sandikId, CancellationToken cancellationToken)
        {
            Kilitlenenler.Add(sandikId);
            return Task.CompletedTask;
        }
    }

    private sealed class Kurgu
    {
        public OrtakMemoryUow Uow { get; } = new();
        public OrtakHareket Hareket { get; } = new();
        public OrtakSaha Saha { get; } = new();
        public KilitKaydi Kilit { get; } = new();
        public List<SandikDurumOlayi> Olaylar => Uow.Repo<SandikDurumOlayi>().Rows;

        public Kurgu()
        {
            Uow.Repo<Ceki>().Rows.Add(new Ceki { Id = 20, ProjeId = ProjeId });
        }

        public Sandik Sandik(int id, string no, SandikDurum durum, int projeId = ProjeId)
        {
            var sandik = new Sandik { Id = id, ProjeId = projeId, SandikNo = no, DurumId = (int)durum };
            Uow.Repo<Sandik>().Rows.Add(sandik);
            return sandik;
        }

        public CekiSatiri Satir(int id, GridDurum gridDurum)
        {
            var satir = new CekiSatiri { Id = id, CekiId = 20, IstenenAdet = 2m, GridDurumuId = (int)gridDurum };
            Uow.Repo<CekiSatiri>().Rows.Add(satir);
            return satir;
        }

        public void Icerik(Sandik sandik, CekiSatiri satir)
        {
            var icerikler = Uow.Repo<SandikIcerik>().Rows;
            icerikler.Add(new SandikIcerik
            {
                Id = icerikler.Select(i => i.Id).DefaultIfEmpty(100).Max() + 1,
                SandikId = sandik.Id,
                CekiSatiriId = satir.Id,
                TahsisMiktari = 1m
            });
        }

        public Task<Result> Kapat(int sandikId) =>
            new GridSandikKapatCommandHandler(Uow, new OrtakUser(), Hareket, Saha, Kilit)
                .Handle(new GridSandikKapatCommand { ProjeId = ProjeId, SandikId = sandikId }, default);

        public Task<Result<Features.GridIslemleri.DTOs.GridSandikKapanisDurumuDto>> Durum(int sandikId, int projeId = ProjeId) =>
            new GetGridSandikKapanisDurumuQueryHandler(Uow, Saha)
                .Handle(new GetGridSandikKapanisDurumuQuery { ProjeId = projeId, SandikId = sandikId }, default);

        public void DegismediDogrula(Result sonuc, Sandik sandik, SandikDurum beklenenDurum, int kod, string mesaj)
        {
            Assert.False(sonuc.IsSuccess);
            Assert.Equal(kod, sonuc.StatusCode);
            Assert.Equal(mesaj, sonuc.Error!.Message);
            Assert.Equal((int)beklenenDurum, sandik.DurumId);
            Assert.Empty(Olaylar);
            Assert.Empty(Hareket.Rows);
            Assert.Equal(0, Uow.SaveCount);
            Assert.Equal(0, Uow.Repo<Sandik>().UpdateCount);
        }
    }
}
