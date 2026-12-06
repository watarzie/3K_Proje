using _3K.Application.Common;
using _3K.Application.Features.ProjeIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık kalite onayı handler'ları (bellek): tekil/toplu onay, idempotent tekrar, bayat kaydın kapatılması, toplu ya hep
/// ya hiç, elle kaldırma, retlerde verinin değişmemesi ve sevk sonrası düzeltmeye açmada onayın düşmesi. İçerik
/// değişince düşme (kaydetme anındaki interceptor) ve benzersiz indeks PostgreSQL ile
/// <see cref="SandikKaliteOnayPostgresTests"/>'te sınanır.
/// </summary>
public sealed class SandikKaliteOnayHandlerTests
{
    private const int ProjeId = 3;
    private static readonly DateTime Kapanis = new(2026, 11, 28, 9, 0, 0);

    [Fact]
    public async Task Onayla_KapaliSandik_KayitVeHareketYazar()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "7", SandikDurum.Kapandi);

        var sonuc = await k.Onayla(sandik.Id);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((1, 0), (sonuc.Value!.OnaylananSayisi, sonuc.Value.ZatenOnayliSayisi));
        var onay = Assert.Single(k.Onaylar);
        Assert.Equal((ProjeId, (int?)1, "7", (DateTime?)Kapanis, 7, (DateTime?)null),
            (onay.ProjeId, onay.SandikId, onay.SandikNo, onay.KapanmaTarihi, onay.OnaylayanKullaniciId, onay.KaldirmaTarihi));
        var hareket = Assert.Single(k.Hareketler);
        Assert.Equal(("Sandik", "1", "Sandık Kalite Onayı", 7), (hareket.ReferansTipi, hareket.ReferansId, hareket.Islem, hareket.KullaniciId));
    }

    [Theory]
    [InlineData(SandikDurum.Bos)]
    [InlineData(SandikDurum.Hazirlaniyor)]
    [InlineData(SandikDurum.Sevkedildi)]
    public async Task Onayla_KapaliOlmayanSandik_400VeVeriDegismez(SandikDurum durum)
    {
        var k = new Kurgu();
        k.Sandik(1, "7", durum);

        var sonuc = await k.Onayla(1);

        Assert.Equal((400, SandikKaliteOnayKurali.YalnizKapaliMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Empty(k.Onaylar);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Onayla_SandikYoksa404OturumYoksa401()
    {
        var k = new Kurgu();
        Assert.Equal((404, "Sandık bulunamadı."), ((await k.Onayla(99)).StatusCode, (await k.Onayla(99)).Error!.Message));
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var oturumsuz = await new SandikKaliteOnaylaCommandHandler(k.Uow, new OrtakUser(UserId: null), new OrtakSaha())
            .Handle(new SandikKaliteOnaylaCommand { SandikId = 1 }, default);
        Assert.Equal(401, oturumsuz.StatusCode);
        Assert.Empty(k.Onaylar);
    }

    [Fact]
    public async Task Onayla_Tekrar_YeniKayitVeHareketYazmaz()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        Assert.True((await k.Onayla(1)).IsSuccess);
        var kayit = k.Uow.SaveCount;

        var tekrar = await k.Onayla(1);

        Assert.True(tekrar.IsSuccess);
        Assert.Equal((0, 1), (tekrar.Value!.OnaylananSayisi, tekrar.Value.ZatenOnayliSayisi));
        Assert.Single(k.Onaylar);
        Assert.Single(k.Hareketler);
        Assert.Equal(kayit, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Onayla_BayatAcikKayit_GecersizlestiIleKapanirYeniKayitEklenir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        // Sandık önceki onaydan sonra açılıp yeniden kapandı: açık kayıt eski kapanışı taşıyor.
        var bayat = k.Onay(1, Kapanis.AddDays(-1));

        var sonuc = await k.Onayla(1);

        Assert.Equal((1, 0), (sonuc.Value!.OnaylananSayisi, sonuc.Value.ZatenOnayliSayisi));
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.Gecersizlesti, (int?)7, (string?)null),
            (bayat.KaldirmaTuruId, bayat.KaldiranKullaniciId, bayat.KaldirmaGerekcesi));
        Assert.NotNull(bayat.KaldirmaTarihi);
        var yeni = Assert.Single(k.Onaylar, o => o.KaldirmaTarihi == null);
        Assert.Equal(Kapanis, yeni.KapanmaTarihi);
        // Kapanış, yeni açık kayıttan önce ayrı kaydedilir (kısmi benzersiz indeks).
        Assert.Equal(2, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Onayla_EszamanliBenzersizIhlal_409()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var uow = new KaydetmedeHata(k.Uow, Benzersizlik());

        var sonuc = await new SandikKaliteOnaylaCommandHandler(uow, new OrtakUser(), new OrtakSaha())
            .Handle(new SandikKaliteOnaylaCommand { SandikId = 1 }, default);

        // Kayıtların geri alınması veritabanı transaction'ının işidir; PostgreSQL testi hareket yazılmadığını sınar.
        Assert.Equal((409, SandikKaliteOnayKurali.EszamanliOnayMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
    }

    [Fact]
    public async Task Onayla_SerilestirmeCakismasi_GenelDegisiklik409()
    {
        var cakisma = new ConcurrencyConflictException("Kayıtlar eşzamanlı başka bir işlem tarafından değiştirildi.", new InvalidOperationException());
        // Bellek UoW geri almaz; iki istek ayrı kurguda çalışır.
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var k2 = new Kurgu();
        k2.Sandik(1, "7", SandikDurum.Kapandi);

        var tekil = await new SandikKaliteOnaylaCommandHandler(new KaydetmedeHata(k.Uow, cakisma), new OrtakUser(), new OrtakSaha())
            .Handle(new SandikKaliteOnaylaCommand { SandikId = 1 }, default);
        var toplu = await new TopluSandikKaliteOnaylaCommandHandler(new KaydetmedeHata(k2.Uow, cakisma), new OrtakUser(), new OrtakSaha())
            .Handle(new TopluSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikIds = [1] }, default);

        // Serileştirme hatası eşzamanlı onaydan da malzeme değişikliğinden (C-19) de gelebilir: "başkası onayladı" denmez.
        Assert.All(new Result[] { tekil, toplu }, s =>
            Assert.Equal((409, SandikKaliteOnayKurali.EszamanliDegisiklikMesaji), (s.StatusCode, s.Error!.Message)));
    }

    [Fact]
    public async Task Toplu_KapaliOlmayanVarsa_HicbiriOnaylanmazNumaralarDogalSirayla()
    {
        var k = new Kurgu();
        k.Sandik(1, "10", SandikDurum.Kapandi);
        k.Sandik(2, "2", SandikDurum.Hazirlaniyor);
        k.Sandik(3, "1", SandikDurum.Sevkedildi);
        k.Sandik(4, "3", SandikDurum.Kapandi);

        var sonuc = await k.Toplu(1, 2, 3, 4);

        Assert.Equal(400, sonuc.StatusCode);
        Assert.StartsWith(SandikKaliteOnayKurali.YalnizKapaliMesaji, sonuc.Error!.Message);
        Assert.Equal(["1", "2"], Assert.IsAssignableFrom<IEnumerable<string>>(sonuc.Error.Issues));
        Assert.Empty(k.Onaylar);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Toplu_ZatenOnayliAtlanirDigerleriOnaylanir()
    {
        var k = new Kurgu();
        k.Sandik(1, "1", SandikDurum.Kapandi);
        k.Sandik(2, "2", SandikDurum.Kapandi);
        k.Sandik(3, "3", SandikDurum.Kapandi);
        k.Onay(2, Kapanis);

        var sonuc = await k.Toplu(3, 1, 2);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((2, 1), (sonuc.Value!.OnaylananSayisi, sonuc.Value.ZatenOnayliSayisi));
        Assert.Equal([1, 2, 3], k.Onaylar.Where(o => o.KaldirmaTarihi == null).Select(o => o.SandikId!.Value).Order());
        Assert.Equal(["1", "3"], k.Hareketler.Where(h => h.Islem == "Toplu Sandık Kalite Onayı").Select(h => h.ReferansId));
        // Zaten onaylı sandığın eksik kontrol maddeleri (C-20) işlemi yapan adına yazılır; izi tek özet harekettir.
        var ozet = Assert.Single(k.Hareketler, h => h.Islem == "Kalite Kontrol Maddeleri Tamamlandı");
        Assert.Equal(("2", "Sandık 2: onaylı sandığın 5 kontrol maddesi işaretlendi (" +
            string.Join("; ", KaliteMaddeTestDestegi.Tohum.Select(t => t.Baslik)) + ")."), (ozet.ReferansId, ozet.Aciklama));
        Assert.Equal(3, k.Hareketler.Count);
        // Onaylar ve hareketler tek kaydetmede.
        Assert.Equal(1, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Toplu_BaskaProjeninVeyaOlmayanSandik_404()
    {
        var k = new Kurgu();
        k.Sandik(1, "1", SandikDurum.Kapandi);
        k.Uow.Repo<Sandik>().Rows.Add(new Sandik { Id = 2, ProjeId = 99, SandikNo = "1", DurumId = (int)SandikDurum.Kapandi });

        Assert.Equal(404, (await k.Toplu(1, 2)).StatusCode);
        Assert.Equal(404, (await k.Toplu(1, 50)).StatusCode);
        Assert.Empty(k.Onaylar);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Kaldir_GerekceYoksa400VeOnayDegismez(string gerekce)
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var onay = k.Onay(1, Kapanis);

        var sonuc = await k.Kaldir(1, gerekce);

        Assert.Equal((400, SandikKaliteOnayKurali.GerekceBosMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Null(onay.KaldirmaTarihi);
        Assert.Empty(k.Hareketler);
    }

    [Fact]
    public async Task Kaldir_GecerliOnayYoksa400BayatKayitDokunulmaz()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        Assert.Equal(SandikKaliteOnayKurali.GecerliOnayYokMesaji, (await k.Kaldir(1, "Kapak hasarlı")).Error!.Message);

        var bayat = k.Onay(1, Kapanis.AddDays(-1));
        var sonuc = await k.Kaldir(1, "Kapak hasarlı");

        Assert.Equal(400, sonuc.StatusCode);
        Assert.Null(bayat.KaldirmaTarihi);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Theory]
    [InlineData(SandikDurum.Kapandi)]
    [InlineData(SandikDurum.Sevkedildi)]
    public async Task Kaldir_GecerliOnay_ElleKapanirGerekceKirpilirKayitSilinmez(SandikDurum durum)
    {
        var k = new Kurgu();
        k.Sandik(1, "7", durum);
        var onay = k.Onay(1, Kapanis);

        var sonuc = await k.Kaldir(1, "  Kapak hasarlı  ");

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, (int?)7, "Kapak hasarlı"),
            (onay.KaldirmaTuruId, onay.KaldiranKullaniciId, onay.KaldirmaGerekcesi));
        Assert.Single(k.Onaylar);
        var hareket = Assert.Single(k.Hareketler);
        Assert.Equal("Sandık Kalite Onayı Kaldırıldı", hareket.Islem);
        Assert.Contains("Kapak hasarlı", hareket.Aciklama);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuzeltmeyeAcma_GecerliOnayiDuzeltmeyeAcildiIleDusurur(bool projeKilidi)
    {
        var k = new Kurgu(ProjeDurum.SevkEdildi);
        var sandik = k.Sandik(1, "7", SandikDurum.Sevkedildi);
        sandik.SevkOncesiDurumId = (int)SandikDurum.Kapandi;
        var onay = k.Onay(1, Kapanis);

        var sonuc = await k.KilidiAc(projeKilidi, SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.True(sandik.SevkiyatDuzeltmeAcikMi);
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.DuzeltmeyeAcildi, (int?)7),
            (onay.KaldirmaTuruId, onay.KaldiranKullaniciId));
        Assert.False(SandikKaliteOnayKurali.GecerliMi(onay, sandik));
    }

    [Fact]
    public async Task ProjeKilidiKorunarakAcma_BirdenFazlaSandiginOnayiniTekSorguylaDusurur()
    {
        var k = new Kurgu(ProjeDurum.SevkEdildi);
        var onaylar = new[] { 1, 2 }.Select(id =>
        {
            var sandik = k.Sandik(id, id.ToString(), SandikDurum.Sevkedildi);
            sandik.SevkOncesiDurumId = (int)SandikDurum.Kapandi;
            return k.Onay(id, Kapanis);
        }).ToList();

        var sonuc = await k.KilidiAc(projeKilidi: true, SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.All(onaylar, o => Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.DuzeltmeyeAcildi, o.KaldirmaTuruId));
        Assert.Equal(1, k.Uow.Repo<SandikKaliteOnayi>().FindCount);
    }

    /// <summary>
    /// Sandık silinince açık onay (geçerli ya da bayat) aynı transaction'da "içerik değişti" ile kapanır: commit sonrası
    /// sandık bağı boşaldığı için içerik düşürmesi onu bulamazdı. Kayıt silinmez, iz sandık numarasıyla kalır.
    /// </summary>
    [Fact]
    public async Task SandikSil_AcikOnayAyniTransactiondaIcerikDegistiIleKapanir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var onay = k.Onay(1, Kapanis);

        var sonuc = await new SandikSilCommandHandler(k.Uow, k.Hareket, new OrtakUser(), new SilmeKorumasiYok(), new EtkinIcerikYok(),
                new OrtakSaha())
            .Handle(new SandikSilCommand { SandikId = 1, ProjeId = ProjeId }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Empty(k.Uow.Repo<Sandik>().Rows);
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, (int?)7), (onay.KaldirmaTuruId, onay.KaldiranKullaniciId));
        Assert.Single(k.Onaylar);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SevkiyatGeriAlinarakAcma_OnayKorunur(bool projeKilidi)
    {
        var k = new Kurgu(ProjeDurum.SevkEdildi);
        var sandik = k.Sandik(1, "7", SandikDurum.Sevkedildi);
        sandik.SevkOncesiDurumId = (int)SandikDurum.Kapandi;
        var onay = k.Onay(1, Kapanis);

        var sonuc = await k.KilidiAc(projeKilidi, SevkiyatKilitAcmaTipi.SevkiyatGeriAlinarakAc);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((int)SandikDurum.Kapandi, sandik.DurumId);
        Assert.Null(onay.KaldirmaTarihi);
        Assert.True(SandikKaliteOnayKurali.GecerliMi(onay, sandik));
    }

    /// <summary>
    /// Uygun değil maddesi olan sandık onaylanamaz (C-21, KK-06): madde Uygun'a çevrilmez, eksik madde yazılmaz, onay ve
    /// hareket yok.
    /// </summary>
    [Fact]
    public async Task Onayla_UygunsuzMaddeliSandik_400VeVeriDegismez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var uygunsuz = k.UygunsuzMadde(1, 3);

        var sonuc = await k.Onayla(1);

        Assert.Equal((400, SandikKaliteDurumuKurali.OnayEngeliMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Same(uygunsuz, Assert.Single(k.Maddeler));
        Assert.Equal((SandikKaliteMaddeSonucu.UygunDegil, (DateTime?)null), (uygunsuz.Sonuc, uygunsuz.KaldirmaTarihi));
        Assert.Empty(k.Onaylar);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>Toplu onay hep ya hiç: seçimde uygunsuz maddeli sandık varsa hiçbiri onaylanmaz, issues doğal sıralı numaralar.</summary>
    [Fact]
    public async Task Toplu_UygunsuzMaddeliVarsa_HicbiriOnaylanmazNumaralarDogalSirayla()
    {
        var k = new Kurgu();
        k.Sandik(1, "10", SandikDurum.Kapandi);
        k.Sandik(2, "2", SandikDurum.Kapandi);
        k.Sandik(3, "3", SandikDurum.Kapandi);
        k.UygunsuzMadde(1, 1);
        k.UygunsuzMadde(2, 4);

        var sonuc = await k.Toplu(1, 2, 3);

        Assert.Equal((400, SandikKaliteDurumuKurali.TopluOnayEngeliMesaji(2)), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Equal(["2", "10"], Assert.IsAssignableFrom<IEnumerable<string>>(sonuc.Error.Issues));
        Assert.Empty(k.Onaylar);
        Assert.Empty(k.Hareketler);
        Assert.Equal(2, k.Maddeler.Count);
        Assert.All(k.Maddeler, m => Assert.Equal((SandikKaliteMaddeSonucu.UygunDegil, (DateTime?)null), (m.Sonuc, m.KaldirmaTarihi)));
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>Bayat (önceki kapanışa ait) Uygun değil kaydı engel değildir: onay verilir, eksik maddeler Uygun yazılır.</summary>
    [Fact]
    public async Task Onayla_BayatUygunsuzKayitEngelDegil_EksiklerUygunYazilir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var bayat = k.UygunsuzMadde(1, 2);
        bayat.KapanmaTarihi = Kapanis.AddDays(-1);

        var sonuc = await k.Onayla(1);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Single(k.Onaylar);
        Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.Gecersizlesti, bayat.KaldirmaTuruId);
        var aciklar = k.Maddeler.Where(m => m.KaldirmaTarihi == null).ToList();
        Assert.Equal(5, aciklar.Count);
        Assert.All(aciklar, m => Assert.Equal((SandikKaliteMaddeSonucu.Uygun, (string?)null), (m.Sonuc, m.UygunsuzlukAciklamasi)));
    }

    private sealed class Kurgu
    {
        public OrtakMemoryUow Uow { get; } = new();
        /// <summary>Saha aktarım durumu (kalite kilidi); varsayılan kilitsiz.</summary>
        public OrtakSaha Saha { get; } = new();
        public OrtakHareket Hareket { get; } = new();
        /// <summary>Hareket servisinden ve doğrudan depodan yazılan bütün hareket kayıtları.</summary>
        public List<HareketGecmisi> Hareketler => [.. Hareket.Rows, .. Uow.Repo<HareketGecmisi>().Rows];
        public List<SandikKaliteOnayi> Onaylar => Uow.Repo<SandikKaliteOnayi>().Rows;

        public Kurgu(ProjeDurum projeDurumu = ProjeDurum.Hazirlaniyor)
        {
            Uow.Repo<Proje>().Rows.Add(new Proje
            {
                Id = ProjeId, ProjeNo = "PA-1", ProjeTipiId = (int)ProjeTipi.Yedek, DurumId = (int)projeDurumu
            });
            KaliteMaddeTestDestegi.TanimlariEkle(Uow);
        }

        public Sandik Sandik(int id, string no, SandikDurum durum)
        {
            var sandik = new Sandik
            {
                Id = id, ProjeId = ProjeId, SandikNo = no, DurumId = (int)durum,
                KapanmaTarihi = durum is SandikDurum.Kapandi or SandikDurum.Sevkedildi ? Kapanis : null
            };
            Uow.Repo<Sandik>().Rows.Add(sandik);
            return sandik;
        }

        public SandikKaliteOnayi Onay(int sandikId, DateTime? kapanma)
        {
            var onay = new SandikKaliteOnayi
            {
                Id = Onaylar.Count + 100, ProjeId = ProjeId, SandikId = sandikId, SandikNo = "?", KapanmaTarihi = kapanma,
                OnaylayanKullaniciId = 5, OnayTarihi = Kapanis
            };
            Onaylar.Add(onay);
            return onay;
        }

        public List<SandikKaliteKontrolMaddesi> Maddeler => Uow.Repo<SandikKaliteKontrolMaddesi>().Rows;

        /// <summary>Sandığın kapanışına ait geçerli Uygun değil madde kaydı (C-21).</summary>
        public SandikKaliteKontrolMaddesi UygunsuzMadde(int sandikId, int tanimId)
        {
            var madde = new SandikKaliteKontrolMaddesi
            {
                Id = Maddeler.Count + 100, SandikId = sandikId, MaddeTanimId = tanimId, MaddeBasligi = "?", KapanmaTarihi = Kapanis,
                IsaretleyenKullaniciId = 5, IsaretTarihi = Kapanis.AddMinutes(1), Sonuc = SandikKaliteMaddeSonucu.UygunDegil,
                UygunsuzlukAciklamasi = "Mühür eksik"
            };
            Maddeler.Add(madde);
            return madde;
        }

        public Task<Result<_3K.Application.Features.SandikIslemleri.DTOs.SandikKaliteOnaySonucDto>> Onayla(int sandikId) =>
            new SandikKaliteOnaylaCommandHandler(Uow, new OrtakUser(), Saha)
                .Handle(new SandikKaliteOnaylaCommand { SandikId = sandikId }, default);

        public Task<Result<_3K.Application.Features.SandikIslemleri.DTOs.SandikKaliteOnaySonucDto>> Toplu(params int[] idler) =>
            new TopluSandikKaliteOnaylaCommandHandler(Uow, new OrtakUser(), Saha)
                .Handle(new TopluSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikIds = idler.ToList() }, default);

        public Task<Result> Kaldir(int sandikId, string gerekce) =>
            new SandikKaliteOnayiKaldirCommandHandler(Uow, Hareket, new OrtakUser())
                .Handle(new SandikKaliteOnayiKaldirCommand { SandikId = sandikId, Gerekce = gerekce }, default);

        public Task<Result> KilidiAc(bool projeKilidi, SevkiyatKilitAcmaTipi tip) =>
            projeKilidi
                ? new ProjeKilidiAcCommandHandler(Uow, Hareket, new OrtakUser(), new OrtakSaha(), new BellekOkuma())
                    .Handle(new ProjeKilidiAcCommand { ProjeId = ProjeId, KilitAcmaTipiId = (int)tip, Aciklama = "Düzeltme" }, default)
                : new SandikKilidiAcCommandHandler(Uow, Hareket, new OrtakUser(), new OrtakSaha(), new BellekOkuma())
                    .Handle(new SandikKilidiAcCommand
                    {
                        ProjeId = ProjeId, SandikId = 1, KilitAcmaTipiId = (int)tip, Aciklama = "Düzeltme"
                    }, default);
    }

    private static UniqueConstraintViolationException Benzersizlik() =>
        new("IX_SandikKaliteOnaylari_SandikId_Aktif", "Benzersizlik kuralı ihlal edildi.", new InvalidOperationException());

    /// <summary>Kaydetmede eşzamanlı isteğe takılmayı (benzersiz indeks ya da serileştirme hatası) taklit eder.</summary>
    private sealed class KaydetmedeHata(OrtakMemoryUow ic, Exception hata) : IUnitOfWork
    {
        public bool HasActiveTransaction => ic.HasActiveTransaction;
        public IGenericRepository<T> GetRepository<T>() where T : BaseEntity => ic.GetRepository<T>();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => throw hata;
        public Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation,
            CancellationToken cancellationToken = default) => ic.ExecuteInTransactionAsync(operation, cancellationToken);
        public void RegisterAfterCommit(Func<CancellationToken, Task> callback) => ic.RegisterAfterCommit(callback);
        public void RegisterAfterRollback(Func<CancellationToken, Task> callback) => ic.RegisterAfterRollback(callback);
        public void Dispose() { }
    }

    private sealed class SilmeKorumasiYok : ISahaAktarimSilmeKorumaService
    {
        public Task<HashSet<int>> GetAktifAktarimBagliCekiSatiriIdsAsync(IEnumerable<int> ids, CancellationToken token = default) =>
            Task.FromResult(new HashSet<int>());
        public Task<HashSet<int>> GetAktifAktarimBagliSandikIdsAsync(IEnumerable<int> ids, CancellationToken token = default) =>
            Task.FromResult(new HashSet<int>());
    }

    private sealed class EtkinIcerikYok : ISandikService
    {
        public Task<IReadOnlyDictionary<int, IReadOnlyCollection<SandikIcerik>>> GetEtkinSandikIcerikleriAsync(
            IEnumerable<int> sandikIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<int, IReadOnlyCollection<SandikIcerik>>>(new Dictionary<int, IReadOnlyCollection<SandikIcerik>>());
        public Task<IEnumerable<Sandik>> GetProjeSandiklariAsync(int projeId) => throw new NotSupportedException();
        public Task<Sandik?> GetSandikDetayAsync(int sandikId) => throw new NotSupportedException();
        public Task<Sandik?> GetSandikByNoAsync(int projeId, string sandikNo) => throw new NotSupportedException();
        public Task<Sandik> SandikOlusturAsync(int projeId, string sandikNo, string depoLokasyonu = "Belirsiz") => throw new NotSupportedException();
        public Task<bool> SandikDegistirAsync(int cekiSatiriId, int yeniSandikId, int kullaniciId, int projeId) => throw new NotSupportedException();
        public Task<IEnumerable<SandikIcerik>> GetSandikIcerikAsync(int sandikId) => throw new NotSupportedException();
    }

    private sealed class BellekOkuma : IReadQueryExecutor
    {
        public IQueryable<T> AsNoTracking<T>(IQueryable<T> query) where T : class => query;
        public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.Count());
        public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.ToList());
    }
}
