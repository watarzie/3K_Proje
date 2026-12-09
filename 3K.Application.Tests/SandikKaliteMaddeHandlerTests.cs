using _3K.Application.Common;
using _3K.Application.Features.ProjeIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık kalite kontrol maddeleri handler'ları (bellek, C-20): işaretleme ve kaldırma, son eksik aktif maddenin onay
/// yazması (N aktif tanımla; pasif tanımın işareti sayılmaz), madde tanımı komutları (ekle, düzenle, kaldır, sırala; hiçbir
/// sandığı değiştirmez),
/// açık ve sevkli sandıkta retlerde verinin değişmemesi, bayat kaydın "geçersizleşti" ile kapanması, onaylı sandıkta
/// gerekçeli kaldırmanın onayı da kapatması; mevcut kalite onayı yollarının (tekil/toplu onay, onayı kaldırma, düzeltmeye
/// açma) maddeleri işaretlemesi ya da düşürmesi ve okuma sorgusu. Geri açılınca ve içerik değişince düşme, kısmi benzersiz
/// indeks ve geri doldurma PostgreSQL ile <see cref="SandikKaliteMaddePostgresTests"/>'te sınanır.
/// </summary>
public sealed class SandikKaliteMaddeHandlerTests
{
    private const int ProjeId = 3;
    private const int KullaniciId = 7;
    private static readonly DateTime Kapanis = new(2026, 12, 6, 9, 0, 0);

    [Fact]
    public async Task Isaretle_AcikSandik_KayitHareketVeGuncelListe()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);

        var sonuc = await k.Isaretle(1, 2);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        var madde = Assert.Single(k.Maddeler);
        Assert.Equal((1, 2, (DateTime?)null, KullaniciId, (DateTime?)null),
            (madde.SandikId, madde.MaddeTanimId, madde.KapanmaTarihi, madde.IsaretleyenKullaniciId, madde.KaldirmaTarihi));
        var hareket = Assert.Single(k.Hareketler);
        Assert.Equal(("Sandik", "1", "Kalite Kontrol Maddesi İşaretlendi", "Sandık 7: Malzeme, ambalajlama ve sabitleme — Uygun"),
            (hareket.ReferansTipi, hareket.ReferansId, hareket.Islem, hareket.Aciklama));
        Assert.Empty(k.Onaylar);

        var liste = sonuc.Value!;
        Assert.Equal((1, "7", false, 1, 5), (liste.SandikId, liste.SandikNo, liste.GecerliOnayVar, liste.UygunSayisi, liste.ToplamMadde));
        Assert.Equal([1, 2, 3, 4, 5], liste.Maddeler.Select(m => m.TanimId));
        Assert.Equal([1, 2, 3, 4, 5], liste.Maddeler.Select(m => m.Sira));
        Assert.Equal(KaliteMaddeTestDestegi.Tohum.Select(m => (m.Baslik, (string?)m.Aciklama)), liste.Maddeler.Select(m => (m.Baslik, m.Aciklama)));
        Assert.Equal("Malzeme, ambalajlama ve sabitleme", madde.MaddeBasligi);
        Assert.Equal([false, true, false, false, false], liste.Maddeler.Select(m => m.Sonuc == SandikKaliteMaddeSonucu.Uygun));
        Assert.Equal(("Kalite Sorumlusu", (DateTime?)madde.IsaretTarihi), (liste.Maddeler[1].IsaretleyenAdi, liste.Maddeler[1].IsaretTarihi));
        Assert.All(liste.Maddeler.Where(m => m.Sonuc == null), m => Assert.True(m.IsaretleyenAdi is null && m.IsaretTarihi is null));
    }

    [Theory]
    [InlineData(SandikDurum.Hazirlaniyor)]
    [InlineData(SandikDurum.Sevkedildi)]
    public async Task Isaretle_ZatenGecerli_HicbirSeyYazmaz(SandikDurum durum)
    {
        var k = new Kurgu();
        k.Sandik(1, "7", durum);
        var mevcut = k.Madde(1, 3, durum == SandikDurum.Sevkedildi ? Kapanis : null);

        var sonuc = await k.Isaretle(1, 3);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Same(mevcut, Assert.Single(k.Maddeler));
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
        Assert.Equal(1, sonuc.Value!.UygunSayisi);
    }

    [Fact]
    public async Task Isaretle_SevkliSandigaYeniIsaret_400VeriDegismez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Sevkedildi);

        var sonuc = await k.Isaretle(1, 1);

        Assert.Equal((400, SandikKaliteMaddeKurali.SevkliSandikMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Empty(k.Maddeler);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Theory]
    [InlineData(SandikDurum.Hazirlaniyor)]
    [InlineData(SandikDurum.Bos)]
    public async Task Isaretle_AcikSandiktaBesinciMadde_400VeriDegismez(SandikDurum durum)
    {
        var k = new Kurgu();
        k.Sandik(1, "7", durum);
        foreach (var no in new[] { 1, 2, 3, 5 })
            k.Madde(1, no, kapanma: null);

        var sonuc = await k.Isaretle(1, 4);

        Assert.Equal((400, SandikKaliteMaddeKurali.SonMaddeKapaliDegilMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Equal(4, k.Maddeler.Count);
        Assert.DoesNotContain(k.Maddeler, m => m.MaddeTanimId == 4);
        Assert.Empty(k.Hareketler);
        Assert.Empty(k.Onaylar);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>
    /// Beşinci madde Kapandı sandıkta onay yazar (açıkken işaretlenmiş maddeler kapanıştan sonra da geçerlidir). Onay
    /// işlemi eksik madde bulmaz; madde ve onay hareketleri ayrı yazılır.
    /// </summary>
    [Fact]
    public async Task Isaretle_KapaliSandiktaBesinciMadde_KaliteOnayiYazar()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Madde(1, 1, kapanma: null);
        k.Madde(1, 2, kapanma: null);
        k.Madde(1, 3, Kapanis);
        k.Madde(1, 4, Kapanis);

        var sonuc = await k.Isaretle(1, 5);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(5, k.Maddeler.Count(m => m.KaldirmaTarihi == null));
        Assert.Equal(5, k.Maddeler.Count);
        var onay = Assert.Single(k.Onaylar);
        Assert.Equal(((int?)1, (DateTime?)Kapanis, KullaniciId, (DateTime?)null),
            (onay.SandikId, onay.KapanmaTarihi, onay.OnaylayanKullaniciId, onay.KaldirmaTarihi));
        Assert.Equal(["Kalite Kontrol Maddesi İşaretlendi", "Sandık Kalite Onayı"], k.Hareketler.Select(h => h.Islem));
        Assert.Equal((true, 5), (sonuc.Value!.GecerliOnayVar, sonuc.Value.UygunSayisi));
    }

    [Fact]
    public async Task Isaretle_KapaliSandikDortMadde_OnayYazmaz()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Madde(1, 1, Kapanis);

        var sonuc = await k.Isaretle(1, 2);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Empty(k.Onaylar);
        Assert.Equal((false, 2), (sonuc.Value!.GecerliOnayVar, sonuc.Value.UygunSayisi));
    }

    /// <summary>
    /// Açıkken işaretlenen madde, işaretten sonra sandık açıldıysa ("Açıldı" olayı) bayattır: yeni işarette "geçersizleşti"
    /// ile kapanır ve kısmi benzersiz indeks için yeni kayıttan önce kaydedilir. İşaretten önceki açılış düşürmez.
    /// </summary>
    [Fact]
    public async Task Isaretle_AcilistanOnceIsaretlenenBayatKayit_GecersizlestiIleKapanirOnceKaydedilir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        var bayat = k.Madde(1, 1, kapanma: null, isaret: Kapanis.AddHours(-2));
        var korunan = k.Madde(1, 2, kapanma: null, isaret: Kapanis.AddHours(1));
        k.Acildi(1, Kapanis);

        var sonuc = await k.Isaretle(1, 1);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.Gecersizlesti, (int?)KullaniciId), (bayat.KaldirmaTuruId, bayat.KaldiranKullaniciId));
        Assert.Null(korunan.KaldirmaTarihi);
        Assert.Single(k.Maddeler, m => m.MaddeTanimId == 1 && m.KaldirmaTarihi == null);
        Assert.Equal(2, k.Uow.SaveCount);
        Assert.Equal(2, sonuc.Value!.UygunSayisi);
    }

    [Fact]
    public async Task Isaretle_SandikYoksa404OturumYoksa401()
    {
        var k = new Kurgu();
        Assert.Equal(404, (await k.Isaretle(99, 1)).StatusCode);
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        var oturumsuz = await new SandikKaliteMaddesiIsaretleCommandHandler(k.Uow, new OrtakUser(UserId: null), new Okuma(), new OrtakSaha())
            .Handle(new SandikKaliteMaddesiIsaretleCommand { SandikId = 1, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.Uygun }, default);
        Assert.Equal(401, oturumsuz.StatusCode);
        Assert.Empty(k.Maddeler);
    }

    [Fact]
    public async Task Isaretle_EszamanliBenzersizIhlal_409()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        var uow = new KaydetmedeHata(k.Uow, new UniqueConstraintViolationException(
            "IX_SandikKaliteKontrolMaddeleri_SandikId_MaddeTanimId_Aktif", "Benzersizlik kuralı ihlal edildi.", new InvalidOperationException()));

        var sonuc = await new SandikKaliteMaddesiIsaretleCommandHandler(uow, new OrtakUser(), new Okuma(), new OrtakSaha())
            .Handle(new SandikKaliteMaddesiIsaretleCommand { SandikId = 1, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.Uygun }, default);

        Assert.Equal((409, SandikKaliteMaddeKurali.EszamanliDegisiklikMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
    }

    [Fact]
    public async Task Kaldir_GecerliIsaretYoksa_HicbirSeyYazmaz()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        // Bayat (eski kapanışın) işaret geçerli sayılmaz; kaldırma ona dokunmaz.
        var bayat = k.Madde(1, 1, Kapanis.AddDays(-1));

        var sonuc = await k.Kaldir(1, 1, gerekce: null);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Null(bayat.KaldirmaTarihi);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Kaldir_OnaysizSandik_GerekceIstegeBagliMaddeKapanir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        var madde = k.Madde(1, 3, kapanma: null);

        var sonuc = await k.Kaldir(1, 3, gerekce: "  ");

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, (int?)KullaniciId, (string?)null),
            (madde.KaldirmaTuruId, madde.KaldiranKullaniciId, madde.KaldirmaGerekcesi));
        var hareket = Assert.Single(k.Hareketler);
        Assert.Equal(("Kalite Kontrol Maddesi Kaldırıldı", "Sandık 7: Fotoğraf ve arşiv"), (hareket.Islem, hareket.Aciklama));
        Assert.Equal(0, sonuc.Value!.UygunSayisi);
    }

    [Fact]
    public async Task Kaldir_OnayliSandikGerekcesiz_400VeriDegismez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var maddeler = k.BesMadde(1);
        var onay = k.Onay(1, Kapanis);

        var sonuc = await k.Kaldir(1, 2, gerekce: " ");

        Assert.Equal((400, SandikKaliteOnayKurali.GerekceBosMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.All(maddeler, m => Assert.Null(m.KaldirmaTarihi));
        Assert.Null(onay.KaldirmaTarihi);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>Onaylı sandıkta işaret kaldırmak onayı kaldırmaktır: madde ve onay aynı gerekçeyle kapanır (sevkli sandıkta da).</summary>
    [Theory]
    [InlineData(SandikDurum.Kapandi)]
    [InlineData(SandikDurum.Sevkedildi)]
    public async Task Kaldir_OnayliSandikGerekceli_MaddeVeOnayKapanir(SandikDurum durum)
    {
        var k = new Kurgu();
        k.Sandik(1, "7", durum);
        var maddeler = k.BesMadde(1);
        var onay = k.Onay(1, Kapanis);

        var sonuc = await k.Kaldir(1, 4, gerekce: "  Çivi çıkıntısı ");

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, "Çivi çıkıntısı"), (onay.KaldirmaTuruId, onay.KaldirmaGerekcesi));
        var kaldirilan = maddeler.Single(m => m.MaddeTanimId == 4);
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, "Çivi çıkıntısı"), (kaldirilan.KaldirmaTuruId, kaldirilan.KaldirmaGerekcesi));
        Assert.All(maddeler.Where(m => m.MaddeTanimId != 4), m => Assert.Null(m.KaldirmaTarihi));
        var hareket = Assert.Single(k.Hareketler);
        Assert.Equal("Sandık Kalite Onayı Kaldırıldı", hareket.Islem);
        Assert.Contains("(Sandık kapatma ve dış kontrol işareti kaldırıldı)", hareket.Aciklama);
        Assert.Contains("Gerekçe: Çivi çıkıntısı", hareket.Aciklama);
        Assert.Equal((false, 4), (sonuc.Value!.GecerliOnayVar, sonuc.Value.UygunSayisi));
    }

    /// <summary>Tekil onay (kalite-onayla) beş maddeyi sandığın kapanışıyla işaretler; onay ve maddeler tek kaydetmede.</summary>
    [Fact]
    public async Task TekilOnay_BesMaddeyiIsaretler()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Madde(1, 2, Kapanis);

        var sonuc = await new SandikKaliteOnaylaCommandHandler(k.Uow, new OrtakUser(), k.Saha)
            .Handle(new SandikKaliteOnaylaCommand { SandikId = 1 }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal([1, 2, 3, 4, 5], k.Maddeler.Where(m => m.KaldirmaTarihi == null).Select(m => m.MaddeTanimId).Order());
        Assert.Equal(5, k.Maddeler.Count);
        Assert.All(k.Maddeler, m => Assert.Equal((DateTime?)Kapanis, m.KapanmaTarihi));
        Assert.Single(k.Onaylar);
        Assert.Equal(1, k.Uow.SaveCount);
    }

    /// <summary>
    /// Toplu onay da beş maddeyi işaretler; zaten onaylı sandığın eksik maddeleri de tamamlanır (maddelerden önceki onay),
    /// bayat madde "geçersizleşti" ile kapanıp önce kaydedilir.
    /// </summary>
    [Fact]
    public async Task TopluOnay_BesMaddeyiIsaretlerZatenOnayliSandiginEksiginiTamamlar()
    {
        var k = new Kurgu();
        k.Sandik(1, "1", SandikDurum.Kapandi);
        k.Sandik(2, "2", SandikDurum.Kapandi);
        k.Onay(2, Kapanis);
        k.Madde(2, 1, Kapanis);
        var bayat = k.Madde(2, 2, Kapanis.AddDays(-1));

        var sonuc = await new TopluSandikKaliteOnaylaCommandHandler(k.Uow, new OrtakUser(), k.Saha)
            .Handle(new TopluSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikIds = [1, 2] }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((1, 1), (sonuc.Value!.OnaylananSayisi, sonuc.Value.ZatenOnayliSayisi));
        foreach (var sandikId in new[] { 1, 2 })
            Assert.Equal([1, 2, 3, 4, 5], k.Maddeler.Where(m => m.SandikId == sandikId && m.KaldirmaTarihi == null).Select(m => m.MaddeTanimId).Order());
        Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.Gecersizlesti, bayat.KaldirmaTuruId);
        // Zaten onaylı sandığın tamamlanan maddeleri işlemi yapan adına yazılır; izi sandık başına tek özet hareket.
        var ozet = Assert.Single(k.Hareketler, h => h.Islem == "Kalite Kontrol Maddeleri Tamamlandı");
        Assert.Equal(("2", "Sandık 2: onaylı sandığın 4 kontrol maddesi işaretlendi (Malzeme, ambalajlama ve sabitleme; " +
            "Fotoğraf ve arşiv; Sandık kapatma ve dış kontrol; Mühür ve ISPM 15 kontrolü)."), (ozet.ReferansId, ozet.Aciklama));
        Assert.All(k.Maddeler.Where(m => m.SandikId == 2 && m.KaldirmaTarihi == null && m.MaddeTanimId != 1),
            m => Assert.Equal(KullaniciId, m.IsaretleyenKullaniciId));
        Assert.Equal("1", Assert.Single(k.Hareketler, h => h.Islem == "Toplu Sandık Kalite Onayı").ReferansId);
        Assert.Equal(2, k.Uow.SaveCount);
    }

    [Fact]
    public async Task OnayiKaldir_GecerliMaddeleriAyniGerekceyleKapatir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var maddeler = k.BesMadde(1);
        // Başka sandığın maddesi etkilenmez.
        k.Sandik(2, "8", SandikDurum.Kapandi);
        var baska = k.Madde(2, 1, Kapanis);
        k.Onay(1, Kapanis);

        var sonuc = await new SandikKaliteOnayiKaldirCommandHandler(k.Uow, k.Hareket, new OrtakUser())
            .Handle(new SandikKaliteOnayiKaldirCommand { SandikId = 1, Gerekce = " Kapak hasarlı " }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.All(maddeler, m => Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, "Kapak hasarlı"),
            (m.KaldirmaTuruId, m.KaldirmaGerekcesi)));
        Assert.Null(baska.KaldirmaTarihi);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuzeltmeyeAcma_GecerliMaddeleriDuzeltmeyeAcildiIleDusurur(bool projeKilidi)
    {
        var k = new Kurgu(ProjeDurum.SevkEdildi);
        var sandik = k.Sandik(1, "7", SandikDurum.Sevkedildi);
        sandik.SevkOncesiDurumId = (int)SandikDurum.Kapandi;
        var maddeler = k.BesMadde(1);
        k.Onay(1, Kapanis);

        var sonuc = await k.KilidiAc(projeKilidi, SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.All(maddeler, m => Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.DuzeltmeyeAcildi, (int?)KullaniciId),
            (m.KaldirmaTuruId, m.KaldiranKullaniciId)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SevkiyatGeriAlinarakAcma_MaddelerKorunur(bool projeKilidi)
    {
        var k = new Kurgu(ProjeDurum.SevkEdildi);
        var sandik = k.Sandik(1, "7", SandikDurum.Sevkedildi);
        sandik.SevkOncesiDurumId = (int)SandikDurum.Kapandi;
        var maddeler = k.BesMadde(1);

        var sonuc = await k.KilidiAc(projeKilidi, SevkiyatKilitAcmaTipi.SevkiyatGeriAlinarakAc);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.All(maddeler, m => Assert.Null(m.KaldirmaTarihi));
    }

    /// <summary>Sorgu: beş madde, geçerli işaretler ve geçerli onay; düşmüş açık kayıt okurken kapatılmaz.</summary>
    [Fact]
    public async Task Sorgu_GecerliIsaretlerVeOnayVeriDegismez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.BesMadde(1);
        k.Onay(1, Kapanis);
        k.Sandik(2, "8", SandikDurum.Kapandi);
        var bayat = k.Madde(2, 1, Kapanis.AddDays(-1));

        var sonuc = await k.Oku(1);
        var ikinci = await k.Oku(2);

        Assert.Equal((true, 5), (sonuc.Value!.GecerliOnayVar, sonuc.Value.UygunSayisi));
        Assert.All(sonuc.Value.Maddeler, m => Assert.Equal((true, "Kalite Sorumlusu"), (m.Sonuc == SandikKaliteMaddeSonucu.Uygun, m.IsaretleyenAdi)));
        Assert.Equal((false, 0), (ikinci.Value!.GecerliOnayVar, ikinci.Value.UygunSayisi));
        Assert.Null(bayat.KaldirmaTarihi);
        Assert.Equal(0, k.Uow.SaveCount);
        Assert.Equal(404, (await k.Oku(99)).StatusCode);
    }

    /// <summary>
    /// Sahaya aktarılmış ya da saha üzerinden sevk edilmiş (fiziksel olarak sevk edilmemiş) sandık 3K listesinde
    /// kilitlidir; sunucu da yeni işareti reddeder (saha durumu sunucuda okunur), hiçbir şey yazılmaz.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Isaretle_SahayaAktarilmisKapaliSandik_400VeriDegismez(bool sahaUzerindenSevk)
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.SahayaAktar(1, sahaUzerindenSevk);

        var sonuc = await k.Isaretle(1, 2);

        Assert.Equal((400, sahaUzerindenSevk ? SandikKaliteOnayKurali.SahaUzerindenSevkKilitMesaji : SandikKaliteOnayKurali.SahayaAktarilmisKilitMesaji),
            (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Empty(k.Maddeler);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>Kilitli sandıkta işaret kaldırma serbesttir (onaylıysa onay da kalkar).</summary>
    [Fact]
    public async Task Kaldir_SahayaAktarilmisSandik_Serbest()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var madde = k.Madde(1, 3, Kapanis);
        k.SahayaAktar(1, sahaUzerindenSevk: false);

        var sonuc = await k.Kaldir(1, 3, gerekce: null);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, madde.KaldirmaTuruId);
    }

    [Fact]
    public async Task TekilOnay_SahayaAktarilmisKapaliSandik_400VeriDegismez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.SahayaAktar(1, sahaUzerindenSevk: false);

        var sonuc = await new SandikKaliteOnaylaCommandHandler(k.Uow, new OrtakUser(), k.Saha)
            .Handle(new SandikKaliteOnaylaCommand { SandikId = 1 }, default);

        Assert.Equal((400, SandikKaliteOnayKurali.SahayaAktarilmisKilitMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Empty(k.Onaylar);
        Assert.Empty(k.Maddeler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>Toplu onayda kilitli sandık varsa hiçbiri onaylanmaz; issues kilitli sandık numaralarıdır.</summary>
    [Fact]
    public async Task TopluOnay_SahayaAktarilmisKapaliSandikVarsa_HicbiriOnaylanmaz400()
    {
        var k = new Kurgu();
        k.Sandik(1, "1", SandikDurum.Kapandi);
        k.Sandik(2, "2", SandikDurum.Kapandi);
        k.SahayaAktar(2, sahaUzerindenSevk: true);

        var sonuc = await new TopluSandikKaliteOnaylaCommandHandler(k.Uow, new OrtakUser(), k.Saha)
            .Handle(new TopluSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikIds = [1, 2] }, default);

        Assert.Equal(400, sonuc.StatusCode);
        Assert.Equal(["2"], Assert.IsAssignableFrom<IEnumerable<string>>(sonuc.Error!.Issues));
        Assert.Empty(k.Onaylar);
        Assert.Empty(k.Maddeler);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>
    /// Kendini onaran yol: beş madde geçerli, sandık Kapandı ama geçerli onay yok (ör. eşzamanlılıktan ya da eski veriden
    /// kalmış); zaten geçerli maddenin yeniden işaretlenmesi madde yazmaz, onayı yazar.
    /// </summary>
    [Fact]
    public async Task Isaretle_ZatenGecerliBesMaddeOnaysiz_OnayYazar()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.BesMadde(1);

        var sonuc = await k.Isaretle(1, 3);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(5, k.Maddeler.Count);
        Assert.Single(k.Onaylar);
        Assert.Equal("Sandık Kalite Onayı", Assert.Single(k.Hareketler).Islem);
        Assert.True(sonuc.Value!.GecerliOnayVar);
    }

    /// <summary>Kilitli sandıkta kendini onaran yol da onay yazmaz.</summary>
    [Fact]
    public async Task Isaretle_ZatenGecerliBesMaddeKilitliSandik_OnayYazmaz()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.BesMadde(1);
        k.SahayaAktar(1, sahaUzerindenSevk: false);

        var sonuc = await k.Isaretle(1, 3);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Empty(k.Onaylar);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>Geçerli onay varken (ör. maddelerden önceki onay) beşinci madde ikinci onay yazmaz.</summary>
    [Fact]
    public async Task Isaretle_GecerliOnayVarkenBesinciMadde_IkinciOnayYazmaz()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        foreach (var no in new[] { 1, 2, 3, 4 })
            k.Madde(1, no, Kapanis);
        var onay = k.Onay(1, Kapanis);

        var sonuc = await k.Isaretle(1, 5);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(onay, Assert.Single(k.Onaylar));
        Assert.Null(onay.KaldirmaTarihi);
        Assert.Equal("Kalite Kontrol Maddesi İşaretlendi", Assert.Single(k.Hareketler).Islem);
        Assert.Equal((true, 5), (sonuc.Value!.GecerliOnayVar, sonuc.Value.UygunSayisi));
    }

    [Fact]
    public async Task Isaretle_SerilestirmeCakismasi_409()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        var uow = new KaydetmedeHata(k.Uow, new ConcurrencyConflictException(
            "Kayıtlar eşzamanlı başka bir işlem tarafından değiştirildi.", new InvalidOperationException()));

        var sonuc = await new SandikKaliteMaddesiIsaretleCommandHandler(uow, new OrtakUser(), new Okuma(), new OrtakSaha())
            .Handle(new SandikKaliteMaddesiIsaretleCommand { SandikId = 1, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.Uygun }, default);

        Assert.Equal((409, SandikKaliteMaddeKurali.EszamanliDegisiklikMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
    }

    /// <summary>Onay komutlarında eksik madde yazılırken madde indeksine takılma 409 (madde mesajı) döner.</summary>
    [Fact]
    public async Task TekilVeTopluOnay_MaddeIndeksiIhlali_409()
    {
        static UniqueConstraintViolationException Ihlal() => new(
            "IX_SandikKaliteKontrolMaddeleri_SandikId_MaddeTanimId_Aktif", "Benzersizlik kuralı ihlal edildi.", new InvalidOperationException());
        // Bellek UoW'si geri almadığı için her komut kendi kurgusunda çalışır.
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var k2 = new Kurgu();
        k2.Sandik(1, "7", SandikDurum.Kapandi);

        var tekil = await new SandikKaliteOnaylaCommandHandler(new KaydetmedeHata(k.Uow, Ihlal()), new OrtakUser(), k.Saha)
            .Handle(new SandikKaliteOnaylaCommand { SandikId = 1 }, default);
        var toplu = await new TopluSandikKaliteOnaylaCommandHandler(new KaydetmedeHata(k2.Uow, Ihlal()), new OrtakUser(), k2.Saha)
            .Handle(new TopluSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikIds = [1] }, default);

        Assert.Equal((409, SandikKaliteMaddeKurali.EszamanliDegisiklikMesaji), (tekil.StatusCode, tekil.Error!.Message));
        Assert.Equal((409, SandikKaliteMaddeKurali.EszamanliDegisiklikMesaji), (toplu.StatusCode, toplu.Error!.Message));
    }

    /// <summary>
    /// Payda aktif tanım sayısıdır (N): altıncı madde eklenmişken beş işaret onay yazmaz, altıncı işaret Kapandı sandıkta
    /// onayı yazar.
    /// </summary>
    [Fact]
    public async Task Isaretle_AltiAktifMadde_BesIsaretOnayYazmazAltinciYazar()
    {
        var k = new Kurgu();
        k.Tanim(6, "Nem kontrolü");
        k.Sandik(1, "7", SandikDurum.Kapandi);
        foreach (var no in new[] { 1, 2, 3, 4 })
            k.Madde(1, no, Kapanis);

        var besinci = await k.Isaretle(1, 5);
        Assert.True(besinci.IsSuccess, besinci.Error?.Message);
        Assert.Empty(k.Onaylar);
        Assert.Equal((5, 6, false), (besinci.Value!.UygunSayisi, besinci.Value.ToplamMadde, besinci.Value.GecerliOnayVar));

        var altinci = await k.Isaretle(1, 6);
        Assert.True(altinci.IsSuccess, altinci.Error?.Message);
        Assert.Single(k.Onaylar);
        Assert.Equal("Nem kontrolü", k.Maddeler.Single(m => m.MaddeTanimId == 6).MaddeBasligi);
        Assert.Equal((6, 6, true), (altinci.Value!.UygunSayisi, altinci.Value.ToplamMadde, altinci.Value.GecerliOnayVar));
    }

    /// <summary>Açık sandıkta son eksik aktif maddeyi (N = 6) tamamlayan işaret 400; beşinci işaret serbest.</summary>
    [Fact]
    public async Task Isaretle_AcikSandiktaSonEksikAktifMadde_400()
    {
        var k = new Kurgu();
        k.Tanim(6, "Nem kontrolü");
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        foreach (var no in new[] { 1, 2, 3, 4 })
            k.Madde(1, no, kapanma: null);

        Assert.True((await k.Isaretle(1, 5)).IsSuccess);
        var sonuc = await k.Isaretle(1, 6);

        Assert.Equal((400, SandikKaliteMaddeKurali.SonMaddeKapaliDegilMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.DoesNotContain(k.Maddeler, m => m.MaddeTanimId == 6);
    }

    /// <summary>Pasif tanımın işareti sayılmaz ve listede görünmez; kalan aktif maddeler tamamlanınca onay yazılır.</summary>
    [Fact]
    public async Task Isaretle_PasifTanimIsaretiSayilmaz_AktiflerTamamlanincaOnay()
    {
        var k = new Kurgu();
        k.Tanim(6, "Eski madde");
        k.Sandik(1, "7", SandikDurum.Kapandi);
        foreach (var no in new[] { 1, 2, 3, 6 })
            k.Madde(1, no, Kapanis);
        k.Pasiflestir(6);

        var dorduncu = await k.Isaretle(1, 4);
        Assert.True(dorduncu.IsSuccess, dorduncu.Error?.Message);
        Assert.Empty(k.Onaylar);
        Assert.Equal((4, 5), (dorduncu.Value!.UygunSayisi, dorduncu.Value.ToplamMadde));
        Assert.Equal([1, 2, 3, 4, 5], dorduncu.Value.Maddeler.Select(m => m.TanimId));

        var besinci = await k.Isaretle(1, 5);
        Assert.Single(k.Onaylar);
        Assert.Equal((5, 5, true), (besinci.Value!.UygunSayisi, besinci.Value.ToplamMadde, besinci.Value.GecerliOnayVar));
        // Pasif tanımın işaret kaydı silinmez, kapanmaz.
        Assert.Null(k.Maddeler.Single(m => m.MaddeTanimId == 6).KaldirmaTarihi);
    }

    /// <summary>
    /// Bir madde listeden kalkınca onaysız sandığın kalan aktif maddeleri tamam olabilir: sandık kendiliğinden değişmez;
    /// "Onayı tamamla" (kalite-onayla) onayı yazar, eksik madde yazmaz.
    /// </summary>
    [Fact]
    public async Task MaddeKaldirilinca_SandikDegismez_OnayiTamamlaOnayYazar()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        foreach (var no in new[] { 1, 2, 3, 4 })
            k.Madde(1, no, Kapanis);

        var kaldir = await k.TanimKaldir(5);
        Assert.True(kaldir.IsSuccess, kaldir.Error?.Message);
        Assert.Empty(k.Onaylar);
        Assert.Equal(4, k.Maddeler.Count);
        var okuma = (await k.Oku(1)).Value!;
        Assert.Equal((4, 4, false), (okuma.UygunSayisi, okuma.ToplamMadde, okuma.GecerliOnayVar));

        var onay = await new SandikKaliteOnaylaCommandHandler(k.Uow, new OrtakUser(), k.Saha)
            .Handle(new SandikKaliteOnaylaCommand { SandikId = 1 }, default);

        Assert.True(onay.IsSuccess, onay.Error?.Message);
        Assert.Single(k.Onaylar);
        Assert.Equal(4, k.Maddeler.Count);
    }

    /// <summary>Yeni madde eklenince geçerli onay onaylı kalır; onaylı sandıkta yeni madde işaretlenir, onay değişmez.</summary>
    [Fact]
    public async Task YeniTanim_GecerliOnayiDusurmez_IsaretOnayiDegistirmez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var maddeler = k.BesMadde(1);
        var onay = k.Onay(1, Kapanis);

        var ekle = await k.TanimEkle("Nem kontrolü", "Nem ölçüldü.");
        Assert.True(ekle.IsSuccess, ekle.Error?.Message);
        var yeniId = ekle.Value!.Last().Id;
        Assert.Null(onay.KaldirmaTarihi);
        Assert.All(maddeler, m => Assert.Null(m.KaldirmaTarihi));
        var okuma = (await k.Oku(1)).Value!;
        Assert.Equal((true, 5, 6), (okuma.GecerliOnayVar, okuma.UygunSayisi, okuma.ToplamMadde));

        var isaret = await k.Isaretle(1, yeniId);
        Assert.True(isaret.IsSuccess, isaret.Error?.Message);
        Assert.Same(onay, Assert.Single(k.Onaylar));
        Assert.Equal((true, 6, 6), (isaret.Value!.GecerliOnayVar, isaret.Value.UygunSayisi, isaret.Value.ToplamMadde));
    }

    [Fact]
    public async Task Isaretle_PasifYaDaOlmayanTanim_RetVeriDegismez()
    {
        var k = new Kurgu();
        k.Tanim(6, "Eski madde", aktif: false);
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var madde = k.Madde(1, 6, Kapanis);

        var isaret = await k.Isaretle(1, 6);
        var kaldir = await k.Kaldir(1, 6, gerekce: "x");
        var yok = await k.Isaretle(1, 99);

        Assert.Equal((400, SandikKaliteMaddeKurali.PasifMaddeMesaji), (isaret.StatusCode, isaret.Error!.Message));
        Assert.Equal((400, SandikKaliteMaddeKurali.PasifMaddeMesaji), (kaldir.StatusCode, kaldir.Error!.Message));
        Assert.Equal((404, SandikKaliteMaddeKurali.MaddeBulunamadiMesaji), (yok.StatusCode, yok.Error!.Message));
        Assert.Same(madde, Assert.Single(k.Maddeler));
        Assert.Null(madde.KaldirmaTarihi);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>Toplu onay yalnız aktif maddeleri işaretler; pasif tanıma işaret yazılmaz.</summary>
    [Fact]
    public async Task TopluOnay_YalnizAktifMaddeleriIsaretler()
    {
        var k = new Kurgu();
        k.Tanim(6, "Nem kontrolü");
        k.Pasiflestir(2);
        k.Sandik(1, "1", SandikDurum.Kapandi);

        var sonuc = await new TopluSandikKaliteOnaylaCommandHandler(k.Uow, new OrtakUser(), k.Saha)
            .Handle(new TopluSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikIds = [1] }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal([1, 3, 4, 5, 6], k.Maddeler.Select(m => m.MaddeTanimId).Order());
        Assert.Single(k.Onaylar);
    }

    [Fact]
    public async Task TanimEkle_KirpilarakSonaEklerGuncelListeDoner()
    {
        var k = new Kurgu();
        k.Pasiflestir(3);
        var sira = 1;
        foreach (var t in k.Tanimlar.Where(t => t.AktifMi).OrderBy(t => t.Sira))
            t.Sira = sira++;

        var sonuc = await k.TanimEkle("  Nem kontrolü ", "   ");

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        var yeni = k.Tanimlar.Single(t => t.Baslik == "Nem kontrolü");
        Assert.Equal((5, true, (string?)null), (yeni.Sira, yeni.AktifMi, yeni.Aciklama));
        Assert.Equal([1, 2, 4, 5, yeni.Id], sonuc.Value!.Select(t => t.Id));
        Assert.Equal([1, 2, 3, 4, 5], sonuc.Value!.Select(t => t.Sira));
        Assert.Equal(1, k.Uow.SaveCount);
    }

    [Fact]
    public async Task TanimEkle_YirmiAktifVarsa_400VeriDegismez()
    {
        var k = new Kurgu();
        for (var id = 6; id <= 20; id++)
            k.Tanim(id, $"Madde {id}");

        var sonuc = await k.TanimEkle("Fazla", null);

        Assert.Equal((400, KaliteMaddeTanimKurali.EnFazlaMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Equal(20, k.Tanimlar.Count);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>Başlık düzenlenir; işaret kaydındaki başlık kopyası (geçmiş) değişmez. Pasif ya da olmayan tanım 404.</summary>
    [Fact]
    public async Task TanimGuncelle_BaslikDegisirIsaretKopyasiKorunur()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var madde = k.Madde(1, 3, Kapanis);
        k.Tanim(6, "Eski madde", aktif: false);

        var sonuc = await new KaliteMaddeTanimiCommandHandlers(k.Uow, new OrtakUser(), new Okuma())
            .Handle(new KaliteMaddeTanimiGuncelleCommand { Id = 3, Baslik = " Fotoğraf ", Aciklama = "Yeni açıklama" }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        var tanim = k.Tanimlar.Single(t => t.Id == 3);
        Assert.Equal(("Fotoğraf", (string?)"Yeni açıklama", 3), (tanim.Baslik, tanim.Aciklama, tanim.Sira));
        Assert.Equal("Fotoğraf ve arşiv", madde.MaddeBasligi);
        Assert.Equal("Fotoğraf", (await k.Oku(1)).Value!.Maddeler[2].Baslik);
        foreach (var id in new[] { 6, 99 })
        {
            var ret = await new KaliteMaddeTanimiCommandHandlers(k.Uow, new OrtakUser(), new Okuma())
                .Handle(new KaliteMaddeTanimiGuncelleCommand { Id = id, Baslik = "X" }, default);
            Assert.Equal((404, SandikKaliteMaddeKurali.MaddeBulunamadiMesaji), (ret.StatusCode, ret.Error!.Message));
        }
        Assert.Equal("Eski madde", k.Tanimlar.Single(t => t.Id == 6).Baslik);
    }

    /// <summary>
    /// Kaldırma pasifleştirir (silmez), kalan aktifler boşluksuz sıralanır; onaylı sandığın onayı ve işaretleri değişmez.
    /// </summary>
    [Fact]
    public async Task TanimKaldir_PasiflestirirSirayiKapatirSandikDegismez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var maddeler = k.BesMadde(1);
        var onay = k.Onay(1, Kapanis);

        var sonuc = await k.TanimKaldir(2);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(5, k.Tanimlar.Count);
        Assert.False(k.Tanimlar.Single(t => t.Id == 2).AktifMi);
        Assert.Equal([1, 3, 4, 5], sonuc.Value!.Select(t => t.Id));
        Assert.Equal([1, 2, 3, 4], sonuc.Value!.Select(t => t.Sira));
        Assert.Null(onay.KaldirmaTarihi);
        Assert.All(maddeler, m => Assert.Null(m.KaldirmaTarihi));
        Assert.Empty(k.Hareketler);
        var okuma = (await k.Oku(1)).Value!;
        Assert.Equal((true, 4, 4), (okuma.GecerliOnayVar, okuma.UygunSayisi, okuma.ToplamMadde));
        Assert.Equal(404, (await k.TanimKaldir(2)).StatusCode);
    }

    [Fact]
    public async Task TanimKaldir_SonAktifMadde_400VeriDegismez()
    {
        var k = new Kurgu();
        foreach (var id in new[] { 1, 2, 3, 4 })
            k.Pasiflestir(id);

        var sonuc = await k.TanimKaldir(5);

        Assert.Equal((400, KaliteMaddeTanimKurali.SonMaddeMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.True(k.Tanimlar.Single(t => t.Id == 5).AktifMi);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task TanimSirala_ButunAktiflerleYeniSira_EksikIstek400VeriDegismez()
    {
        var k = new Kurgu();
        k.Tanim(6, "Eski madde", aktif: false);
        var handler = new KaliteMaddeTanimiCommandHandlers(k.Uow, new OrtakUser(), new Okuma());

        var eksik = await handler.Handle(new KaliteMaddeTanimlariSiralaCommand { TanimIdleri = [5, 4, 3, 2] }, default);
        var pasifli = await handler.Handle(new KaliteMaddeTanimlariSiralaCommand { TanimIdleri = [5, 4, 3, 2, 6] }, default);
        Assert.Equal((400, KaliteMaddeTanimKurali.SiralamaMesaji), (eksik.StatusCode, eksik.Error!.Message));
        Assert.Equal((400, KaliteMaddeTanimKurali.SiralamaMesaji), (pasifli.StatusCode, pasifli.Error!.Message));
        Assert.Equal([1, 2, 3, 4, 5], k.Tanimlar.Where(t => t.AktifMi).OrderBy(t => t.Id).Select(t => t.Sira));
        Assert.Equal(0, k.Uow.SaveCount);

        var sonuc = await handler.Handle(new KaliteMaddeTanimlariSiralaCommand { TanimIdleri = [5, 1, 2, 3, 4] }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal([5, 1, 2, 3, 4], sonuc.Value!.Select(t => t.Id));
        Assert.Equal([1, 2, 3, 4, 5], sonuc.Value!.Select(t => t.Sira));
        Assert.Equal(1, k.Tanimlar.Single(t => t.Id == 5).Sira);
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        Assert.Equal([5, 1, 2, 3, 4], (await k.Oku(1)).Value!.Maddeler.Select(m => m.TanimId));
    }

    [Fact]
    public async Task TanimKomutlari_EszamanliDegisiklik409_OturumYoksa401()
    {
        var k = new Kurgu();
        var uow = new KaydetmedeHata(k.Uow, new ConcurrencyConflictException(
            "Kayıtlar eşzamanlı başka bir işlem tarafından değiştirildi.", new InvalidOperationException()));

        var sonuc = await new KaliteMaddeTanimiCommandHandlers(uow, new OrtakUser(), new Okuma())
            .Handle(new KaliteMaddeTanimiEkleCommand { Baslik = "Yeni" }, default);
        var oturumsuz = await new KaliteMaddeTanimiCommandHandlers(k.Uow, new OrtakUser(UserId: null), new Okuma())
            .Handle(new KaliteMaddeTanimiEkleCommand { Baslik = "Yeni" }, default);

        Assert.Equal((409, KaliteMaddeTanimKurali.EszamanliDegisiklikMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Equal(401, oturumsuz.StatusCode);
    }

    /// <summary>Tanım sorgusu yalnız aktifleri sıra sırasıyla döner; veri değiştirmez.</summary>
    [Fact]
    public async Task TanimSorgusu_AktiflerSiraSirasiyla()
    {
        var k = new Kurgu();
        k.Tanim(6, "Eski madde", aktif: false);
        k.Tanimlar.Single(t => t.Id == 1).Sira = 9;

        var sonuc = await new GetKaliteMaddeTanimlariQueryHandler(k.Uow).Handle(new GetKaliteMaddeTanimlariQuery(), default);

        Assert.Equal([2, 3, 4, 5, 1], sonuc.Value!.Select(t => t.Id));
        Assert.Equal(KaliteMaddeTestDestegi.Baslik(2), sonuc.Value![0].Baslik);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    // ── C-21: madde sonucu (Uygun / Uygun değil) ─────────────────────────────────────────────────────────────────────

    /// <summary>Kapandı ve onaysız sandıkta Uygun değil: kayıt açıklamayla (kırpılmış) yazılır, durum Düzeltme Bekliyor.</summary>
    [Fact]
    public async Task UygunDegil_KapaliOnaysizSandik_DuzeltmeBekliyorVeHareket()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        for (var no = 1; no <= 4; no++)
            k.Madde(1, no, Kapanis);

        var sonuc = await k.SonucVer(1, 5, SandikKaliteMaddeSonucu.UygunDegil, "  Mühür eksik  ");

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        var madde = Assert.Single(k.Maddeler, m => m.MaddeTanimId == 5);
        Assert.Equal((SandikKaliteMaddeSonucu.UygunDegil, "Mühür eksik", (DateTime?)Kapanis, (DateTime?)null),
            (madde.Sonuc, madde.UygunsuzlukAciklamasi, madde.KapanmaTarihi, madde.KaldirmaTarihi));
        Assert.Empty(k.Onaylar);
        var hareket = Assert.Single(k.Hareketler);
        Assert.Equal(("Kalite Kontrol Maddesi İşaretlendi", "Sandık 7: Mühür ve ISPM 15 kontrolü — Uygun değil: Mühür eksik"),
            (hareket.Islem, hareket.Aciklama));
        var dto = sonuc.Value!;
        Assert.Equal((false, (SandikKaliteDurumu?)SandikKaliteDurumu.DuzeltmeBekliyor, 4, 1, 5),
            (dto.GecerliOnayVar, dto.KaliteDurumu, dto.UygunSayisi, dto.UygunsuzSayisi, dto.ToplamMadde));
        Assert.Equal((SandikKaliteMaddeSonucu.UygunDegil, "Mühür eksik"), (dto.Maddeler[4].Sonuc, dto.Maddeler[4].UygunsuzlukAciklamasi));
        Assert.All(dto.Maddeler.Take(4), m => Assert.Null(m.UygunsuzlukAciklamasi));
    }

    /// <summary>Açıklamasız, uzun ya da kontrol karakterli açıklama ve geçersiz sonuç 400: hiçbir şey yazılmaz.</summary>
    [Theory]
    [InlineData(2, null, SandikKaliteMaddeKurali.UygunsuzlukAciklamasiBosMesaji)]
    [InlineData(2, "   ", SandikKaliteMaddeKurali.UygunsuzlukAciklamasiBosMesaji)]
    [InlineData(2, "a\u0000b", SandikKaliteMaddeKurali.UygunsuzlukAciklamasiKontrolKarakteriMesaji)]
    [InlineData(3, null, SandikKaliteMaddeKurali.GecersizSonucMesaji)]
    [InlineData(0, null, SandikKaliteMaddeKurali.GecersizSonucMesaji)]
    public async Task UygunDegil_GecersizIstek_400VeVeriDegismez(int sonucDegeri, string? aciklama, string beklenen)
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var mevcut = k.Madde(1, 1, Kapanis);

        var sonuc = await k.SonucVer(1, 1, (SandikKaliteMaddeSonucu)sonucDegeri, aciklama);

        Assert.Equal((false, 400, beklenen), (sonuc.IsSuccess, sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Same(mevcut, Assert.Single(k.Maddeler));
        Assert.Null(mevcut.KaldirmaTarihi);
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task UygunDegil_501KarakterAciklama_400()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);

        var sonuc = await k.SonucVer(1, 1, SandikKaliteMaddeSonucu.UygunDegil, new string('a', 501));

        Assert.Equal((400, SandikKaliteMaddeKurali.UygunsuzlukAciklamasiUzunMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Empty(k.Maddeler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    /// <summary>
    /// Onaylı sandıkta Uygun değil (S-6): onay "elle kaldırıldı" türüyle, açıklamadan üretilen gerekçeyle kapanır; eski Uygun
    /// kayıt "sonuç değişti" (5) ile kapanır, yeni Uygun değil kaydı açılır; iki hareket yazılır.
    /// </summary>
    [Fact]
    public async Task UygunDegil_OnayliSandik_OnayKalkarEskiKayitSonucDegistiIleKapanir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var maddeler = k.BesMadde(1);
        var onay = k.Onay(1, Kapanis);

        var sonuc = await k.SonucVer(1, 2, SandikKaliteMaddeSonucu.UygunDegil, "Kapak hasarlı");

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        var gerekce = "Uygunsuzluk – Malzeme, ambalajlama ve sabitleme: Kapak hasarlı";
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, (int?)KullaniciId, gerekce),
            (onay.KaldirmaTuruId, onay.KaldiranKullaniciId, onay.KaldirmaGerekcesi));
        Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.SonucDegisti, maddeler[1].KaldirmaTuruId);
        Assert.Null(maddeler[1].KaldirmaGerekcesi);
        Assert.All(maddeler.Where((_, i) => i != 1), m => Assert.Null(m.KaldirmaTarihi));
        var yeni = Assert.Single(k.Maddeler, m => m.MaddeTanimId == 2 && m.KaldirmaTarihi == null);
        Assert.Equal((SandikKaliteMaddeSonucu.UygunDegil, "Kapak hasarlı"), (yeni.Sonuc, yeni.UygunsuzlukAciklamasi));
        Assert.Equal(["Kalite Kontrol Maddesi İşaretlendi", "Sandık Kalite Onayı Kaldırıldı"], k.Hareketler.Select(h => h.Islem));
        Assert.Equal($"Sandık 7 kalite onayı kaldırıldı (Malzeme, ambalajlama ve sabitleme uygun değil). Gerekçe: {gerekce}",
            k.Hareketler[1].Aciklama);
        // Eski kaydın kapanışı yeni kayıttan önce kaydedilir (kısmi benzersiz indeks).
        Assert.Equal(2, k.Uow.SaveCount);
        Assert.Equal((false, (SandikKaliteDurumu?)SandikKaliteDurumu.DuzeltmeBekliyor, 4, 1),
            (sonuc.Value!.GecerliOnayVar, sonuc.Value.KaliteDurumu, sonuc.Value.UygunSayisi, sonuc.Value.UygunsuzSayisi));
    }

    /// <summary>Uygun değil → Uygun (KK-05): eski kayıt silinmez, "sonuç değişti" ile kapanır; liste tamamlanınca onay yazılır.</summary>
    [Fact]
    public async Task UygunDegildenUygun_EskiKayitKapanirOnayYazilir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        for (var no = 1; no <= 4; no++)
            k.Madde(1, no, Kapanis);
        var uygunsuz = k.Madde(1, 5, Kapanis, sonuc: SandikKaliteMaddeSonucu.UygunDegil, uygunsuzlukAciklamasi: "Mühür eksik");

        var sonuc = await k.SonucVer(1, 5, SandikKaliteMaddeSonucu.Uygun, "yok sayılır");

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.SonucDegisti, "Mühür eksik"), (uygunsuz.KaldirmaTuruId, uygunsuz.UygunsuzlukAciklamasi));
        var yeni = Assert.Single(k.Maddeler, m => m.MaddeTanimId == 5 && m.KaldirmaTarihi == null);
        Assert.Equal((SandikKaliteMaddeSonucu.Uygun, (string?)null), (yeni.Sonuc, yeni.UygunsuzlukAciklamasi));
        Assert.Equal(6, k.Maddeler.Count);
        Assert.Null(Assert.Single(k.Onaylar).KaldirmaTarihi);
        Assert.Equal(["Kalite Kontrol Maddesi İşaretlendi", "Sandık Kalite Onayı"], k.Hareketler.Select(h => h.Islem));
        Assert.Equal((true, (SandikKaliteDurumu?)SandikKaliteDurumu.Onaylandi, 5, 0),
            (sonuc.Value!.GecerliOnayVar, sonuc.Value.KaliteDurumu, sonuc.Value.UygunSayisi, sonuc.Value.UygunsuzSayisi));
    }

    /// <summary>Aynı sonuç ve aynı (kırpılmış) açıklama: yazım yok. Yalnız açıklama değişirse eski kayıt kapanır, yenisi açılır.</summary>
    [Fact]
    public async Task UygunDegil_AyniAciklamaYazmazFarkliAciklamaYeniKayitAcar()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var mevcut = k.Madde(1, 3, Kapanis, sonuc: SandikKaliteMaddeSonucu.UygunDegil, uygunsuzlukAciklamasi: "Fotoğraf eksik");

        var ayni = await k.SonucVer(1, 3, SandikKaliteMaddeSonucu.UygunDegil, " Fotoğraf eksik ");
        Assert.True(ayni.IsSuccess, ayni.Error?.Message);
        Assert.Same(mevcut, Assert.Single(k.Maddeler));
        Assert.Equal((0, 0), (k.Hareketler.Count, k.Uow.SaveCount));

        var farkli = await k.SonucVer(1, 3, SandikKaliteMaddeSonucu.UygunDegil, "Fotoğraf bulanık");
        Assert.True(farkli.IsSuccess, farkli.Error?.Message);
        Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.SonucDegisti, mevcut.KaldirmaTuruId);
        Assert.Equal("Fotoğraf bulanık", Assert.Single(k.Maddeler, m => m.KaldirmaTarihi == null).UygunsuzlukAciklamasi);
    }

    /// <summary>
    /// Uygun değil hiçbir şeyi tamamlamaz: açık sandıkta son madde olarak da verilebilir (S-5), kalite durumu yoktur; sevkli
    /// sandıkta yeni sonuç verilmez (KK-07).
    /// </summary>
    [Fact]
    public async Task UygunDegil_AcikSandiktaSerbestSevkliSandiktaReddedilir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        for (var no = 1; no <= 4; no++)
            k.Madde(1, no, kapanma: null);
        k.Sandik(2, "8", SandikDurum.Sevkedildi);

        var acik = await k.SonucVer(1, 5, SandikKaliteMaddeSonucu.UygunDegil, "Çivi çıkıntılı");
        var sevkli = await k.SonucVer(2, 5, SandikKaliteMaddeSonucu.UygunDegil, "Çivi çıkıntılı");

        Assert.True(acik.IsSuccess, acik.Error?.Message);
        Assert.Equal(((SandikKaliteDurumu?)null, 1), (acik.Value!.KaliteDurumu, acik.Value.UygunsuzSayisi));
        Assert.Equal((400, SandikKaliteMaddeKurali.SevkliSandikMesaji), (sevkli.StatusCode, sevkli.Error!.Message));
        Assert.DoesNotContain(k.Maddeler, m => m.SandikId == 2);
    }

    /// <summary>Sonucu kaldırmak (sonuç boş) Uygun değil kaydını da elle kaldırır; durum yeniden Onay Bekliyor.</summary>
    [Fact]
    public async Task SonucKaldir_UygunDegilKaydiKapanir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var uygunsuz = k.Madde(1, 1, Kapanis, sonuc: SandikKaliteMaddeSonucu.UygunDegil, uygunsuzlukAciklamasi: "Etiket yok");

        var sonuc = await k.Kaldir(1, 1, gerekce: null);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, uygunsuz.KaldirmaTuruId);
        Assert.Equal(((SandikKaliteDurumu?)SandikKaliteDurumu.OnayBekliyor, 0), (sonuc.Value!.KaliteDurumu, sonuc.Value.UygunsuzSayisi));
    }

    private sealed class Kurgu
    {
        public OrtakMemoryUow Uow { get; } = new();
        /// <summary>Saha aktarım durumu (kalite kilidi); varsayılan kilitsiz.</summary>
        public OrtakSaha Saha { get; } = new();
        public OrtakHareket Hareket { get; } = new();
        public List<HareketGecmisi> Hareketler => [.. Hareket.Rows, .. Uow.Repo<HareketGecmisi>().Rows];
        public List<SandikKaliteOnayi> Onaylar => Uow.Repo<SandikKaliteOnayi>().Rows;
        public List<SandikKaliteKontrolMaddesi> Maddeler => Uow.Repo<SandikKaliteKontrolMaddesi>().Rows;

        public Kurgu(ProjeDurum projeDurumu = ProjeDurum.Hazirlaniyor)
        {
            Uow.Repo<Proje>().Rows.Add(new Proje
            {
                Id = ProjeId, ProjeNo = "PA-1", ProjeTipiId = (int)ProjeTipi.Yedek, DurumId = (int)projeDurumu
            });
            Uow.Repo<Kullanici>().Rows.Add(new Kullanici { Id = KullaniciId, AdSoyad = "Kalite Sorumlusu" });
            KaliteMaddeTestDestegi.TanimlariEkle(Uow);
        }

        public List<KaliteKontrolMaddeTanimi> Tanimlar => Uow.Repo<KaliteKontrolMaddeTanimi>().Rows;

        /// <summary>Listeye tanım ekler (aktif ya da pasif); sıra aktiflerin sonu.</summary>
        public KaliteKontrolMaddeTanimi Tanim(int id, string baslik, bool aktif = true)
        {
            var tanim = new KaliteKontrolMaddeTanimi
            {
                Id = id, Baslik = baslik, Sira = Tanimlar.Count(t => t.AktifMi) + 1, AktifMi = aktif
            };
            Tanimlar.Add(tanim);
            return tanim;
        }

        /// <summary>Tanımı pasifleştirir (sandıklara dokunmadan; komutun ne yaptığı ayrıca sınanır).</summary>
        public void Pasiflestir(int id) => Tanimlar.Single(t => t.Id == id).AktifMi = false;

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

        public SandikKaliteKontrolMaddesi Madde(int sandikId, int no, DateTime? kapanma, DateTime? isaret = null,
            SandikKaliteMaddeSonucu sonuc = SandikKaliteMaddeSonucu.Uygun, string? uygunsuzlukAciklamasi = null)
        {
            var madde = new SandikKaliteKontrolMaddesi
            {
                Id = Maddeler.Count + 100, SandikId = sandikId, MaddeTanimId = no,
                MaddeBasligi = Tanimlar.Single(t => t.Id == no).Baslik, KapanmaTarihi = kapanma,
                IsaretleyenKullaniciId = KullaniciId, IsaretTarihi = isaret ?? Kapanis.AddMinutes(no),
                Sonuc = sonuc, UygunsuzlukAciklamasi = uygunsuzlukAciklamasi
            };
            Maddeler.Add(madde);
            return madde;
        }

        public List<SandikKaliteKontrolMaddesi> BesMadde(int sandikId) =>
            Enumerable.Range(1, 5).Select(no => Madde(sandikId, no, Kapanis)).ToList();

        public SandikKaliteOnayi Onay(int sandikId, DateTime? kapanma)
        {
            var onay = new SandikKaliteOnayi
            {
                Id = Onaylar.Count + 100, ProjeId = ProjeId, SandikId = sandikId, SandikNo = "?", KapanmaTarihi = kapanma,
                OnaylayanKullaniciId = KullaniciId, OnayTarihi = Kapanis
            };
            Onaylar.Add(onay);
            return onay;
        }

        /// <summary>Sandığı aktif sandık bazlı saha aktarımına bağlar ya da saha üzerinden sevk edilmiş yapar.</summary>
        public void SahayaAktar(int sandikId, bool sahaUzerindenSevk) =>
            Saha.KaynakSandikDurumu = new KaynakSandikSahaAktarimDurumu
            {
                AktifAktarimaBagliSandikIds = new HashSet<int> { sandikId },
                SahaUzerindenSevkEdilenSandikIds = sahaUzerindenSevk ? new HashSet<int> { sandikId } : new HashSet<int>()
            };

        public void Acildi(int sandikId, DateTime tarih) =>
            Uow.Repo<SandikDurumOlayi>().Rows.Add(new SandikDurumOlayi
            {
                Id = Uow.Repo<SandikDurumOlayi>().Rows.Count + 1, ProjeId = ProjeId, SandikId = sandikId, SandikNo = "?",
                Tur = SandikDurumOlayTuru.Acildi, Kaynak = SandikDurumOlayKaynagi.Elle,
                EskiDurumId = (int)SandikDurum.Kapandi, YeniDurumId = (int)SandikDurum.Hazirlaniyor, Tarih = tarih
            });

        public Task<Result<SandikKaliteKontrolDto>> Isaretle(int sandikId, int tanimId) =>
            new SandikKaliteMaddesiIsaretleCommandHandler(Uow, new OrtakUser(), new Okuma(), Saha)
                .Handle(new SandikKaliteMaddesiIsaretleCommand { SandikId = sandikId, MaddeTanimId = tanimId, Sonuc = SandikKaliteMaddeSonucu.Uygun }, default);

        public Task<Result<SandikKaliteKontrolDto>> SonucVer(int sandikId, int tanimId, SandikKaliteMaddeSonucu? sonuc,
            string? uygunsuzlukAciklamasi) =>
            new SandikKaliteMaddesiIsaretleCommandHandler(Uow, new OrtakUser(), new Okuma(), Saha)
                .Handle(new SandikKaliteMaddesiIsaretleCommand
                {
                    SandikId = sandikId, MaddeTanimId = tanimId, Sonuc = sonuc, UygunsuzlukAciklamasi = uygunsuzlukAciklamasi
                }, default);

        public Task<Result<SandikKaliteKontrolDto>> Kaldir(int sandikId, int tanimId, string? gerekce) =>
            new SandikKaliteMaddesiIsaretleCommandHandler(Uow, new OrtakUser(), new Okuma(), Saha)
                .Handle(new SandikKaliteMaddesiIsaretleCommand
                {
                    SandikId = sandikId, MaddeTanimId = tanimId, Sonuc = null, Gerekce = gerekce
                }, default);

        public Task<Result<List<KaliteMaddeTanimiDto>>> TanimEkle(string baslik, string? aciklama) =>
            new KaliteMaddeTanimiCommandHandlers(Uow, new OrtakUser(), new Okuma())
                .Handle(new KaliteMaddeTanimiEkleCommand { Baslik = baslik, Aciklama = aciklama }, default);

        public Task<Result<List<KaliteMaddeTanimiDto>>> TanimKaldir(int id) =>
            new KaliteMaddeTanimiCommandHandlers(Uow, new OrtakUser(), new Okuma())
                .Handle(new KaliteMaddeTanimiKaldirCommand { Id = id }, default);

        public Task<Result<SandikKaliteKontrolDto>> Oku(int sandikId) =>
            new GetSandikKaliteKontrolQueryHandler(Uow, new Okuma())
                .Handle(new GetSandikKaliteKontrolQuery { SandikId = sandikId }, default);

        public Task<Result> KilidiAc(bool projeKilidi, SevkiyatKilitAcmaTipi tip) =>
            projeKilidi
                ? new ProjeKilidiAcCommandHandler(Uow, Hareket, new OrtakUser(), new OrtakSaha(), new Okuma())
                    .Handle(new ProjeKilidiAcCommand { ProjeId = ProjeId, KilitAcmaTipiId = (int)tip, Aciklama = "Düzeltme" }, default)
                : new SandikKilidiAcCommandHandler(Uow, Hareket, new OrtakUser(), new OrtakSaha(), new Okuma())
                    .Handle(new SandikKilidiAcCommand
                    {
                        ProjeId = ProjeId, SandikId = 1, KilitAcmaTipiId = (int)tip, Aciklama = "Düzeltme"
                    }, default);
    }

    /// <summary>Kaydetmede eşzamanlı isteğe takılmayı (benzersiz indeks) taklit eder.</summary>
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

    private sealed class Okuma : IReadQueryExecutor
    {
        public IQueryable<T> AsNoTracking<T>(IQueryable<T> query) where T : class => query;
        public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.Count());
        public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.ToList());
    }
}
