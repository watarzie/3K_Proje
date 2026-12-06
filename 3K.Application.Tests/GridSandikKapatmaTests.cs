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
/// handler'ı (bellek içi UoW; ret durumunda sandık, olay ve hareket değişmez), tekil uygunluk sorgusu ve sandık görünümünün
/// toplu uygunluk sorgusu (G-116; tekil kararla birebir aynı). Yetki matrisi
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
        var toplu = new GetGridSandikKapanisDurumlariQueryValidator();
        Assert.True(toplu.Validate(new GetGridSandikKapanisDurumlariQuery { ProjeId = 1 }).IsValid);
        Assert.Equal("Geçerli bir proje ID belirtilmeli.",
            Assert.Single(toplu.Validate(new GetGridSandikKapanisDurumlariQuery { ProjeId = 0 }).Errors).ErrorMessage);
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

    /// <summary>
    /// Sandık görünümünün toplu uygunluk sorgusu (G-116): her sandık için tekil sorguyla aynı karar ve neden; engel sırası
    /// C-01 → C-02 → içerik kuralı. Bölünmüş satırın her sandıktaki payı kendi içeriğiyle değerlendirilir. Okumalar sandık
    /// sayısıyla çoğalmaz; başka projenin sandığı dönmez; veri değişmez.
    /// </summary>
    [Fact]
    public async Task TopluSorgu_HerSandikIcinTekilSorguylaAyniKarariDonerVeriDegistirmez()
    {
        var k = new Kurgu();
        var uygun = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor);
        k.Icerik(uygun, k.Satir(10, GridDurum.GridKapandi));
        k.Sandik(2, "S-2", SandikDurum.Bos);
        var elle = k.Sandik(3, "S-3", SandikDurum.Hazirlaniyor);
        k.Icerik(elle, k.Satir(11, GridDurum.GridKapandi));
        k.Uow.Repo<SandikIcerik>().Rows.Add(new SandikIcerik { Id = 99, SandikId = elle.Id, Isim = "Elle", Miktar = 1m });
        var gelmedi = k.Sandik(4, "S-4", SandikDurum.Hazirlaniyor);
        k.Icerik(gelmedi, k.Satir(12, GridDurum.GridKapandi));
        k.Icerik(gelmedi, k.Satir(13, GridDurum.TamGeldi));
        var iptal = k.Sandik(5, "S-5", SandikDurum.Hazirlaniyor);
        k.Icerik(iptal, k.Satir(14, GridDurum.Iptal));
        var kapali = k.Sandik(6, "S-6", SandikDurum.Kapandi);
        k.Icerik(kapali, k.Satir(15, GridDurum.GridKapandi));
        var sevkli = k.Sandik(7, "S-7", SandikDurum.Sevkedildi);
        k.Icerik(sevkli, k.Satir(16, GridDurum.GridKapandi));
        var sahada = k.Sandik(8, "S-8", SandikDurum.Hazirlaniyor);
        k.Icerik(sahada, k.Satir(17, GridDurum.GridKapandi));
        // Sahaya aktarılmış satır Grid İptal de olsa C-02 içerik kuralından önce gelir.
        k.Icerik(sahada, k.Satir(18, GridDurum.Iptal));
        k.Saha.AktifKaynaklar.Add(17);
        // Satır 19 iki sandığa bölünmüş ve Grid Kapandı; sandık 10'da ayrıca Grid İptal satır var. Satır 20'nin çekideki fiili
        // sandık numarası S-9'u gösterse de karar yalnız içerik kayıtlarından çıkar.
        var bolunmusBir = k.Sandik(9, "S-9", SandikDurum.Hazirlaniyor);
        var bolunmusIki = k.Sandik(10, "S-10", SandikDurum.Hazirlaniyor);
        var bolunmus = k.Satir(19, GridDurum.GridKapandi);
        k.Icerik(bolunmusBir, bolunmus);
        k.Icerik(bolunmusIki, bolunmus);
        var ikinciIptal = k.Satir(20, GridDurum.Iptal);
        ikinciIptal.FiiliSandikNo = "S-9";
        k.Icerik(bolunmusIki, ikinciIptal);
        var baskaProje = k.Sandik(11, "S-11", SandikDurum.Hazirlaniyor, projeId: ProjeId + 1);
        k.Icerik(baskaProje, k.Satir(21, GridDurum.GridKapandi));

        var sonuc = await k.Durumlar();

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        // Okumalar sandık sayısıyla çoğalmaz: sandık, içerik, satır ve sahaya aktarım birer kez.
        Assert.Equal((1, 1, 1, 1), (k.Uow.Repo<Sandik>().FindCount, k.Uow.Repo<SandikIcerik>().FindCount,
            k.Uow.Repo<CekiSatiri>().FindCount, k.Saha.AktifTamamlamaMapCagrisi));
        var toplu = sonuc.Value!;
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], toplu.Select(d => d.SandikId));
        var gridKapanmamis = "Sandıktaki bütün ürünler Grid Kapandı olmalıdır; 1 ürün Grid Kapandı değil.";
        Assert.Equal(
            new (int, bool, string?)[]
            {
                (1, true, null),
                (2, false, GridSandikKapanisKurali.BosSandikMesaji),
                (3, false, GridSandikKapanisKurali.BagsizIcerikMesaji),
                (4, false, gridKapanmamis),
                (5, false, gridKapanmamis),
                (6, false, SandikKapatmaIslemi.ZatenKapaliMesaji),
                (7, false, SandikSevkKilidiHelper.SandikKilitliMesaji),
                (8, false, SandikKapatmaIslemi.SahayaAktarilmisMesaji),
                (9, true, null),
                (10, false, gridKapanmamis)
            },
            toplu.Select(d => (d.SandikId, d.Kapatilabilir, d.Neden)));

        // Tek karar fonksiyonu: her sandığın toplu sonucu tekil sorgunun sonucuyla birebir aynıdır.
        foreach (var durum in toplu)
        {
            var tekil = (await k.Durum(durum.SandikId)).Value!;
            Assert.Equal((tekil.SandikId, tekil.SandikNo, tekil.DurumId, tekil.Kapatilabilir, tekil.Neden),
                (durum.SandikId, durum.SandikNo, durum.DurumId, durum.Kapatilabilir, durum.Neden));
        }

        Assert.Equal((int)SandikDurum.Hazirlaniyor, uygun.DurumId);
        Assert.Empty(k.Olaylar);
        Assert.Empty(k.Hareket.Rows);
        Assert.Empty(k.Kilit.Kilitlenenler);
        Assert.Equal(0, k.Uow.SaveCount);
        Assert.Equal(0, k.Uow.Repo<Sandik>().UpdateCount);
    }

    [Fact]
    public async Task TopluSorgu_SandigiOlmayanProjeBosListeDonerVeIcerikOkumaz()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor);
        k.Icerik(sandik, k.Satir(10, GridDurum.GridKapandi));

        var sonuc = await k.Durumlar(ProjeId + 1);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Empty(sonuc.Value!);
        Assert.Equal((0, 0, 0), (k.Uow.Repo<SandikIcerik>().FindCount, k.Uow.Repo<CekiSatiri>().FindCount,
            k.Saha.AktifTamamlamaMapCagrisi));
    }

    /// <summary>
    /// Tahsissiz (fallback) satır: hiç <see cref="SandikIcerik"/> kaydı olmayan çeki satırı, fiili ya da çekide geçen sandık
    /// numarası var olan bir sandıkla eşleşince Grid listesinde (ve sandık görünümü kartında) o sandıkta görünür
    /// (<see cref="GridUrunListesiOkuyucu"/> fallback yolu), ama kapanış kararına girmez: karar yalnız sandık kimliğine bağlı
    /// içerik kayıtlarından çıkar. Grid İptal ya da Grid Kapandı olmayan fallback satır toplu ve tekil uygunluğu bozmaz ve
    /// komut sandığı kapatır; fallback satırlara dokunulmaz.
    /// </summary>
    [Fact]
    public async Task FallbackSatir_ListedeSandiktaGorunurAmaKapanisKararinaGirmez()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "S-1", SandikDurum.Hazirlaniyor);
        var bagli = k.Satir(10, GridDurum.GridKapandi);
        k.Icerik(sandik, bagli);
        // İçerik kaydı olmayan iki satır: biri fiili, öteki çekide geçen sandık numarasıyla S-1'i gösterir.
        var iptal = k.Satir(11, GridDurum.Iptal);
        iptal.FiiliSandikNo = "S-1";
        var gelmis = k.Satir(12, GridDurum.TamGeldi);
        gelmis.CekideGecenSandikNo = "S-1";
        // Liste okuyucusu bellek içi sorguda gezinme özelliklerini kullanır (çekinin projesi, içeriğin çeki satırı).
        var ceki = k.Uow.Repo<Ceki>().Rows.Single();
        foreach (var satir in k.Uow.Repo<CekiSatiri>().Rows)
            satir.Ceki = ceki;
        k.Uow.Repo<SandikIcerik>().Rows.Single().CekiSatiri = bagli;

        // Satırların gerçekten fallback yoluyla S-1'e bağlandığı: listede sandık kimliği S-1, içerik kimliği yok.
        var liste = await new GridUrunListesiOkuyucu(k.Uow, new LookupStub(), k.Saha)
            .OkuAsync(new Proje { Id = ProjeId, ProjeTipiId = (int)ProjeTipi.Normal }, null, null, default);
        Assert.Equal(
            new (int, int?, bool)[] { (10, 1, true), (11, 1, false), (12, 1, false) },
            liste!.OrderBy(u => u.CekiSatiriId).Select(u => (u.CekiSatiriId, u.SandikId, u.SandikIcerikId.HasValue)));

        var toplu = Assert.Single((await k.Durumlar()).Value!);
        var tekil = (await k.Durum(sandik.Id)).Value!;
        Assert.Equal((1, true, (string?)null), (toplu.SandikId, toplu.Kapatilabilir, toplu.Neden));
        Assert.Equal((true, (string?)null), (tekil.Kapatilabilir, tekil.Neden));

        var sonuc = await k.Kapat(sandik.Id);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((int)SandikDurum.Kapandi, sandik.DurumId);
        Assert.Equal(sandik.Id, Assert.Single(k.Olaylar).SandikId);
        Assert.Equal(((int)GridDurum.Iptal, (int)GridDurum.TamGeldi), (iptal.GridDurumuId, gelmis.GridDurumuId));
    }

    /// <summary>Liste okuyucusunun durum metinleri için sabit etiket üretir.</summary>
    private sealed class LookupStub : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase => $"{typeof(TLookup).Name}:{id}";
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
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

        public Task<Result<List<Features.GridIslemleri.DTOs.GridSandikKapanisDurumuDto>>> Durumlar(int projeId = ProjeId) =>
            new GetGridSandikKapanisDurumlariQueryHandler(Uow, Saha)
                .Handle(new GetGridSandikKapanisDurumlariQuery { ProjeId = projeId }, default);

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
