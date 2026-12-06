using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Validators;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık kalite kontrol maddelerinin saf kuralı (<see cref="SandikKaliteMaddeKurali"/>, C-20) ve madde tanımı kuralı
/// (<see cref="KaliteMaddeTanimKurali"/>): N aktif maddeyle tamamlanma, tanım metin ve sayı sınırları, sıralama, geçerlilik matrisi (kapalıyken işaretlenen madde kapanma tarihiyle, açıkken işaretlenen madde işaretten sonraki "Açıldı"
/// olayıyla düşer), işaretleme retleri, kaldırma gerekçesi ve kapatma; doğrulayıcı aynı kuralı kullanır.
/// </summary>
public sealed class SandikKaliteMaddeKuraliTests
{
    private static readonly DateTime Kapanis = new(2026, 12, 6, 9, 0, 0);
    private static readonly DateTime Isaret = new(2026, 12, 6, 10, 0, 0);

    /// <summary>Tamamlanma bütün AKTİF maddelerin geçerli işaretidir; aktif madde yoksa hiçbir sandık tamamlanmaz.</summary>
    [Theory]
    [InlineData(5, 5, true)]
    [InlineData(6, 5, true)]
    [InlineData(4, 5, false)]
    [InlineData(1, 1, true)]
    [InlineData(0, 1, false)]
    [InlineData(0, 0, false)]
    public void TamamlandiMi_ButunAktifMaddelerGecerli(int gecerliAktif, int aktif, bool beklenen) =>
        Assert.Equal(beklenen, SandikKaliteMaddeKurali.TamamlandiMi(gecerliAktif, aktif));

    /// <summary>Tanım başlığı zorunlu ve en fazla 200, açıklama isteğe bağlı ve en fazla 1000 (kırpıldıktan sonra).</summary>
    [Fact]
    public void TanimMetinleri_BaslikZorunluSinirlarKirpilmisUzunlukla()
    {
        Assert.Equal(KaliteMaddeTanimKurali.BaslikBosMesaji, KaliteMaddeTanimKurali.BaslikHatasi(null));
        Assert.Equal(KaliteMaddeTanimKurali.BaslikBosMesaji, KaliteMaddeTanimKurali.BaslikHatasi("   "));
        Assert.Null(KaliteMaddeTanimKurali.BaslikHatasi(" " + new string('a', 200) + " "));
        Assert.Equal(KaliteMaddeTanimKurali.BaslikUzunMesaji, KaliteMaddeTanimKurali.BaslikHatasi(new string('a', 201)));
        Assert.Equal("Mühür", KaliteMaddeTanimKurali.BaslikNormalize("  Mühür "));
        Assert.Null(KaliteMaddeTanimKurali.AciklamaHatasi(null));
        Assert.Null(KaliteMaddeTanimKurali.AciklamaHatasi(new string('a', 1000)));
        Assert.Equal(KaliteMaddeTanimKurali.AciklamaUzunMesaji, KaliteMaddeTanimKurali.AciklamaHatasi(new string('a', 1001)));
        Assert.Null(KaliteMaddeTanimKurali.AciklamaNormalize("   "));
        Assert.Equal("Ayrıntı", KaliteMaddeTanimKurali.AciklamaNormalize(" Ayrıntı "));
    }

    /// <summary>En fazla 20 aktif madde; son aktif madde kaldırılamaz.</summary>
    [Fact]
    public void TanimSayisi_EnAzBirEnFazlaYirmiAktif()
    {
        Assert.Null(KaliteMaddeTanimKurali.EklemeHatasi(19));
        Assert.Equal(KaliteMaddeTanimKurali.EnFazlaMesaji, KaliteMaddeTanimKurali.EklemeHatasi(20));
        Assert.Null(KaliteMaddeTanimKurali.KaldirmaHatasi(2));
        Assert.Equal(KaliteMaddeTanimKurali.SonMaddeMesaji, KaliteMaddeTanimKurali.KaldirmaHatasi(1));
    }

    /// <summary>Sıralama bütün aktif kimlikleri tam bir kez içermelidir (eksik, fazla, tekrar, yabancı kimlik reddedilir).</summary>
    [Fact]
    public void Siralama_ButunAktifKimlikleriBirerKezIcermeli()
    {
        int[] aktifler = [1, 2, 3];
        Assert.Null(KaliteMaddeTanimKurali.SiralamaHatasi(aktifler, [3, 1, 2]));
        Assert.Equal(KaliteMaddeTanimKurali.SiralamaMesaji, KaliteMaddeTanimKurali.SiralamaHatasi(aktifler, [3, 1]));
        Assert.Equal(KaliteMaddeTanimKurali.SiralamaMesaji, KaliteMaddeTanimKurali.SiralamaHatasi(aktifler, [3, 1, 2, 4]));
        Assert.Equal(KaliteMaddeTanimKurali.SiralamaMesaji, KaliteMaddeTanimKurali.SiralamaHatasi(aktifler, [3, 1, 1]));
        Assert.Equal(KaliteMaddeTanimKurali.SiralamaMesaji, KaliteMaddeTanimKurali.SiralamaHatasi(aktifler, [3, 1, 4]));
        Assert.Equal(KaliteMaddeTanimKurali.SiralamaMesaji, KaliteMaddeTanimKurali.SiralamaHatasi(aktifler, []));
        Assert.Equal(KaliteMaddeTanimKurali.SiralamaMesaji, KaliteMaddeTanimKurali.SiralamaHatasi(aktifler, null));
        Assert.False(KaliteMaddeTanimKurali.SiralamaBicimiGecerli(Enumerable.Range(1, 21).ToList()));
        Assert.True(KaliteMaddeTanimKurali.SiralamaBicimiGecerli(Enumerable.Range(1, 20).ToList()));
    }

    /// <summary>Kapalıyken işaretlenen madde kalite onayıyla aynı kuraldadır: aynı kapanış, Kapandı ya da Sevk edildi.</summary>
    [Theory]
    [InlineData((int)SandikDurum.Kapandi, true)]
    [InlineData((int)SandikDurum.Sevkedildi, true)]
    [InlineData((int)SandikDurum.Hazirlaniyor, false)]
    [InlineData((int)SandikDurum.Bos, false)]
    public void GecerliMi_KapaliykenIsaretlenen_AyniKapanistaGecerli(int durumId, bool beklenen)
    {
        var madde = Madde(Kapanis);
        // Kapalıyken işaretlenen maddede "Açıldı" olayı tarihe bakılmaz; sandık açılınca kapanma tarihi zaten değişir.
        Assert.Equal(beklenen, SandikKaliteMaddeKurali.GecerliMi(madde, durumId, Kapanis, sandikSonAcilmaTarihi: null));
        Assert.False(SandikKaliteMaddeKurali.GecerliMi(madde, (int)SandikDurum.Kapandi, Kapanis.AddMinutes(5), null));
        Assert.False(SandikKaliteMaddeKurali.GecerliMi(madde, (int)SandikDurum.Kapandi, null, null));
    }

    /// <summary>
    /// Açıkken işaretlenen madde sandığın durumundan bağımsızdır (açık, sonra kapanmış ya da sevk edilmiş); işaretten SONRA
    /// "Açıldı" olayı varsa düşer. İşaretten önceki açılış düşürmez.
    /// </summary>
    [Theory]
    [InlineData((int)SandikDurum.Hazirlaniyor)]
    [InlineData((int)SandikDurum.Bos)]
    [InlineData((int)SandikDurum.Kapandi)]
    [InlineData((int)SandikDurum.Sevkedildi)]
    public void GecerliMi_AcikkenIsaretlenen_IsaretSonrasiAcilmaDusurur(int durumId)
    {
        var madde = Madde(kapanma: null);
        Assert.True(SandikKaliteMaddeKurali.GecerliMi(madde, durumId, Kapanis, sandikSonAcilmaTarihi: null));
        Assert.True(SandikKaliteMaddeKurali.GecerliMi(madde, durumId, Kapanis, Isaret.AddHours(-1)));
        Assert.True(SandikKaliteMaddeKurali.GecerliMi(madde, durumId, Kapanis, Isaret));
        Assert.False(SandikKaliteMaddeKurali.GecerliMi(madde, durumId, Kapanis, Isaret.AddSeconds(1)));
    }

    [Fact]
    public void GecerliMi_KapatilmisKayitHicGecerliDegil()
    {
        var madde = Madde(Kapanis);
        SandikKaliteMaddeKurali.Kapat(madde, SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, 7, Isaret.AddHours(1));
        Assert.False(SandikKaliteMaddeKurali.GecerliMi(madde, (int)SandikDurum.Kapandi, Kapanis, null));
        var acikta = Madde(kapanma: null);
        SandikKaliteMaddeKurali.Kapat(acikta, SandikKaliteOnayKaldirmaTuru.IcerikDegisti, null, Isaret.AddHours(1));
        Assert.False(SandikKaliteMaddeKurali.GecerliMi(acikta, (int)SandikDurum.Hazirlaniyor, null, null));
    }

    /// <summary>Son eksik AKTİF maddeyi tamamlayan işaret yalnız Kapandı sandıkta; aktif madde sayısı N ile.</summary>
    [Theory]
    [InlineData((int)SandikDurum.Sevkedildi, 0, 5, SandikKaliteMaddeKurali.SevkliSandikMesaji)]
    [InlineData((int)SandikDurum.Sevkedildi, 4, 5, SandikKaliteMaddeKurali.SevkliSandikMesaji)]
    [InlineData((int)SandikDurum.Hazirlaniyor, 4, 5, SandikKaliteMaddeKurali.SonMaddeKapaliDegilMesaji)]
    [InlineData((int)SandikDurum.Bos, 4, 5, SandikKaliteMaddeKurali.SonMaddeKapaliDegilMesaji)]
    [InlineData((int)SandikDurum.Hazirlaniyor, 3, 5, null)]
    [InlineData((int)SandikDurum.Bos, 0, 5, null)]
    [InlineData((int)SandikDurum.Kapandi, 4, 5, null)]
    [InlineData((int)SandikDurum.Kapandi, 0, 5, null)]
    [InlineData((int)SandikDurum.Hazirlaniyor, 5, 6, SandikKaliteMaddeKurali.SonMaddeKapaliDegilMesaji)]
    [InlineData((int)SandikDurum.Hazirlaniyor, 4, 6, null)]
    [InlineData((int)SandikDurum.Hazirlaniyor, 0, 1, SandikKaliteMaddeKurali.SonMaddeKapaliDegilMesaji)]
    [InlineData((int)SandikDurum.Kapandi, 0, 1, null)]
    public void IsaretlemeHatasi_SevkliVeAcikSandiktaSonMadde(int durumId, int digerGecerliAktif, int aktif, string? beklenen) =>
        Assert.Equal(beklenen, SandikKaliteMaddeKurali.IsaretlemeHatasi(durumId, SandikKaliteMaddeSonucu.Uygun, digerGecerliAktif, aktif));

    [Fact]
    public void KaldirmaGerekcesi_OnayKalkacaksaZorunluDegilseIstegeBagli()
    {
        Assert.Equal(SandikKaliteOnayKurali.GerekceBosMesaji, SandikKaliteMaddeKurali.KaldirmaGerekcesiHatasi("  ", onayKalkacak: true));
        Assert.Equal(SandikKaliteOnayKurali.GerekceBosMesaji, SandikKaliteMaddeKurali.KaldirmaGerekcesiHatasi(null, onayKalkacak: true));
        Assert.Null(SandikKaliteMaddeKurali.KaldirmaGerekcesiHatasi(" Kapak hasarlı ", onayKalkacak: true));
        Assert.Null(SandikKaliteMaddeKurali.KaldirmaGerekcesiHatasi(null, onayKalkacak: false));
        Assert.Null(SandikKaliteMaddeKurali.KaldirmaGerekcesiHatasi(new string('a', 500), onayKalkacak: false));
        Assert.Equal(SandikKaliteOnayKurali.GerekceUzunMesaji, SandikKaliteMaddeKurali.KaldirmaGerekcesiHatasi(new string('a', 501), onayKalkacak: false));
        Assert.Equal(SandikKaliteOnayKurali.GerekceUzunMesaji, SandikKaliteMaddeKurali.KaldirmaGerekcesiHatasi(new string('a', 501), onayKalkacak: true));
    }

    [Fact]
    public void Kapat_GerekceYalnizElleKaldirmadaKirpilarakSaklanir()
    {
        var elle = Madde(Kapanis);
        SandikKaliteMaddeKurali.Kapat(elle, SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, 7, Isaret, "  Kapak hasarlı ");
        Assert.Equal(((DateTime?)Isaret, (int?)1, (int?)7, "Kapak hasarlı"),
            (elle.KaldirmaTarihi, elle.KaldirmaTuruId, elle.KaldiranKullaniciId, elle.KaldirmaGerekcesi));
        var icerik = Madde(Kapanis);
        SandikKaliteMaddeKurali.Kapat(icerik, SandikKaliteOnayKaldirmaTuru.IcerikDegisti, null, Isaret, "yok sayılır");
        Assert.Equal(((int?)3, (int?)null, (string?)null), (icerik.KaldirmaTuruId, icerik.KaldiranKullaniciId, icerik.KaldirmaGerekcesi));
    }

    [Fact]
    public void Dogrulayici_MaddeTanimIdVeGerekceUzunlugu()
    {
        var dogrulayici = new SandikKaliteMaddesiIsaretleCommandValidator();
        Assert.True(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand { SandikId = 1, MaddeTanimId = 30, Sonuc = SandikKaliteMaddeSonucu.Uygun }).IsValid);
        Assert.Equal(SandikKaliteMaddeKurali.GecersizMaddeMesaji,
            Assert.Single(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand { SandikId = 1, MaddeTanimId = 0 }).Errors).ErrorMessage);
        Assert.False(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand { SandikId = 1, MaddeTanimId = -1 }).IsValid);
        Assert.False(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand { SandikId = 0, MaddeTanimId = 1 }).IsValid);
        Assert.Equal(SandikKaliteOnayKurali.GerekceUzunMesaji, Assert.Single(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand
            { SandikId = 1, MaddeTanimId = 1, Gerekce = new string('a', SandikKaliteOnayKurali.GerekceEnFazlaUzunluk + 1) }).Errors).ErrorMessage);
        // Onaylı sandıkta gerekçe zorunluluğu sandığın durumuna bağlıdır; doğrulayıcı boş gerekçeyi reddetmez.
        Assert.True(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand { SandikId = 1, MaddeTanimId = 1, Sonuc = null }).IsValid);
        Assert.False(new GetSandikKaliteKontrolQueryValidator().Validate(new GetSandikKaliteKontrolQuery { SandikId = 0 }).IsValid);
    }

    /// <summary>Tanım doğrulayıcıları aynı Core kuralını kullanır (başlık, açıklama, kimlik, sıralama biçimi).</summary>
    [Fact]
    public void Dogrulayici_TanimKomutlari()
    {
        var ekle = new KaliteMaddeTanimiEkleCommandValidator();
        Assert.True(ekle.Validate(new KaliteMaddeTanimiEkleCommand { Baslik = "Nem kontrolü" }).IsValid);
        Assert.Equal(KaliteMaddeTanimKurali.BaslikBosMesaji, Assert.Single(ekle.Validate(new KaliteMaddeTanimiEkleCommand { Baslik = " " }).Errors).ErrorMessage);
        Assert.Equal(KaliteMaddeTanimKurali.BaslikUzunMesaji,
            Assert.Single(ekle.Validate(new KaliteMaddeTanimiEkleCommand { Baslik = new string('a', 201) }).Errors).ErrorMessage);
        Assert.Equal(KaliteMaddeTanimKurali.AciklamaUzunMesaji,
            Assert.Single(ekle.Validate(new KaliteMaddeTanimiEkleCommand { Baslik = "A", Aciklama = new string('a', 1001) }).Errors).ErrorMessage);
        var guncelle = new KaliteMaddeTanimiGuncelleCommandValidator();
        Assert.True(guncelle.Validate(new KaliteMaddeTanimiGuncelleCommand { Id = 3, Baslik = "A" }).IsValid);
        Assert.False(guncelle.Validate(new KaliteMaddeTanimiGuncelleCommand { Id = 0, Baslik = "A" }).IsValid);
        Assert.False(guncelle.Validate(new KaliteMaddeTanimiGuncelleCommand { Id = 3, Baslik = "" }).IsValid);
        Assert.False(new KaliteMaddeTanimiKaldirCommandValidator().Validate(new KaliteMaddeTanimiKaldirCommand { Id = 0 }).IsValid);
        var sirala = new KaliteMaddeTanimlariSiralaCommandValidator();
        Assert.True(sirala.Validate(new KaliteMaddeTanimlariSiralaCommand { TanimIdleri = [2, 1] }).IsValid);
        Assert.Equal(KaliteMaddeTanimKurali.SiralamaMesaji,
            Assert.Single(sirala.Validate(new KaliteMaddeTanimlariSiralaCommand { TanimIdleri = [2, 2] }).Errors).ErrorMessage);
        Assert.False(sirala.Validate(new KaliteMaddeTanimlariSiralaCommand { TanimIdleri = [] }).IsValid);
    }

    /// <summary>
    /// Kalite işlemlerindeki sandık kilidi, ön yüzdeki 3K sandık kartı kilidiyle (<c>isSandikKilitli</c>: saha üzerinden
    /// sevk VEYA sahaya aktarıldı VEYA düzeltmeye açık olmayan sevkli) birebir aynıdır; saha bayrakları yalnız fiziksel
    /// olarak sevk edilmemiş sandıkta sayılır (sandık listesindeki hesap).
    /// </summary>
    [Theory]
    [InlineData(SandikDurum.Kapandi, false, false, false, null)]
    [InlineData(SandikDurum.Kapandi, false, false, true, SandikKaliteOnayKurali.SahayaAktarilmisKilitMesaji)]
    [InlineData(SandikDurum.Kapandi, false, true, false, SandikKaliteOnayKurali.SahaUzerindenSevkKilitMesaji)]
    [InlineData(SandikDurum.Kapandi, true, true, true, SandikKaliteOnayKurali.SahaUzerindenSevkKilitMesaji)]
    [InlineData(SandikDurum.Hazirlaniyor, false, false, true, SandikKaliteOnayKurali.SahayaAktarilmisKilitMesaji)]
    [InlineData(SandikDurum.Bos, true, false, false, null)]
    [InlineData(SandikDurum.Sevkedildi, false, false, false, SandikKaliteOnayKurali.SevkEdilmisKilitMesaji)]
    [InlineData(SandikDurum.Sevkedildi, false, true, true, SandikKaliteOnayKurali.SevkEdilmisKilitMesaji)]
    [InlineData(SandikDurum.Sevkedildi, true, true, true, null)]
    public void SahaKilidiHatasi_OnYuzSandikKilidiyleAyni(SandikDurum durum, bool duzeltmeAcik, bool sahaUzerindenSevk,
        bool aktifAktarim, string? beklenen) =>
        Assert.Equal(beklenen, SandikKaliteOnayKurali.SahaKilidiHatasi((int)durum, duzeltmeAcik, sahaUzerindenSevk, aktifAktarim));

    /// <summary>
    /// Uygun değil hiçbir şeyi tamamlamaz (C-21): açık sandıkta son madde olarak da verilebilir; sevkli sandıkta yine
    /// reddedilir.
    /// </summary>
    [Theory]
    [InlineData((int)SandikDurum.Hazirlaniyor, 4, 5, null)]
    [InlineData((int)SandikDurum.Bos, 0, 1, null)]
    [InlineData((int)SandikDurum.Kapandi, 4, 5, null)]
    [InlineData((int)SandikDurum.Sevkedildi, 0, 5, SandikKaliteMaddeKurali.SevkliSandikMesaji)]
    public void IsaretlemeHatasi_UygunDegilTamamlamaz(int durumId, int digerUygun, int aktif, string? beklenen) =>
        Assert.Equal(beklenen, SandikKaliteMaddeKurali.IsaretlemeHatasi(durumId, SandikKaliteMaddeSonucu.UygunDegil, digerUygun, aktif));

    [Fact]
    public void SonucGecerliMi_BosUygunUygunDegil()
    {
        Assert.True(SandikKaliteMaddeKurali.SonucGecerliMi(null));
        Assert.True(SandikKaliteMaddeKurali.SonucGecerliMi(SandikKaliteMaddeSonucu.Uygun));
        Assert.True(SandikKaliteMaddeKurali.SonucGecerliMi(SandikKaliteMaddeSonucu.UygunDegil));
        Assert.False(SandikKaliteMaddeKurali.SonucGecerliMi((SandikKaliteMaddeSonucu)0));
        Assert.False(SandikKaliteMaddeKurali.SonucGecerliMi((SandikKaliteMaddeSonucu)3));
    }

    /// <summary>Açıklama yalnız Uygun değilde saklanır ve zorunludur; kırpılır, 500 sınırı, satır sonu dışında kontrol karakteri yok.</summary>
    [Fact]
    public void UygunsuzlukAciklamasi_ZorunluKirpilirSinirVeKontrolKarakteri()
    {
        var uygunDegil = SandikKaliteMaddeSonucu.UygunDegil;
        Assert.Equal("Mühür eksik", SandikKaliteMaddeKurali.AciklamaNormalize(uygunDegil, "  Mühür eksik "));
        Assert.Null(SandikKaliteMaddeKurali.AciklamaNormalize(uygunDegil, "   "));
        Assert.Null(SandikKaliteMaddeKurali.AciklamaNormalize(SandikKaliteMaddeSonucu.Uygun, "yok sayılır"));
        Assert.Null(SandikKaliteMaddeKurali.AciklamaNormalize(null, "yok sayılır"));

        Assert.Equal(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiBosMesaji, SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(uygunDegil, null));
        Assert.Equal(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiBosMesaji, SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(uygunDegil, " \t "));
        Assert.Null(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(uygunDegil, " " + new string('a', 500) + " "));
        Assert.Equal(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiUzunMesaji,
            SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(uygunDegil, new string('a', 501)));
        Assert.Null(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(uygunDegil, "Kapak\r\nhasarlı\tsol"));
        Assert.Equal(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiKontrolKarakteriMesaji,
            SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(uygunDegil, "Kapak\u0000hasarlı"));
        // Uygun ya da kaldırmada açıklama yok sayılır.
        Assert.Null(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(SandikKaliteMaddeSonucu.Uygun, new string('a', 900)));
        Assert.Null(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(null, "\u0000"));
    }

    [Fact]
    public void UygunsuzlukGerekcesi_MaddeVeAciklama500eKirpilir()
    {
        Assert.Equal("Uygunsuzluk – Fotoğraf ve arşiv: Fotoğraf eksik",
            SandikKaliteMaddeKurali.UygunsuzlukGerekcesi("Fotoğraf ve arşiv", "Fotoğraf eksik"));
        var uzun = SandikKaliteMaddeKurali.UygunsuzlukGerekcesi(new string('b', 200), new string('a', 500));
        Assert.Equal(SandikKaliteOnayKurali.GerekceEnFazlaUzunluk, uzun.Length);
        Assert.StartsWith("Uygunsuzluk – bbb", uzun);
    }

    /// <summary>
    /// Kırpma sınırı bir emojinin (vekil çift) ortasına düşerse yarım yüksek vekil kalmaz: emoji bütünüyle dışarıda kalır
    /// ve metin 499 karakter olur. Sınırdan önce biten emoji korunur.
    /// </summary>
    [Fact]
    public void UygunsuzlukGerekcesi_SinirdakiEmojiyiBolmez()
    {
        const string emoji = "\U0001F4E6";
        // "Uygunsuzluk – T: " 17 karakter; 482 'a' ile emojinin yüksek vekili 500. konuma (dizin 499) düşer.
        var bolunen = SandikKaliteMaddeKurali.UygunsuzlukGerekcesi("T", new string('a', 482) + emoji + "son");
        Assert.Equal(SandikKaliteOnayKurali.GerekceEnFazlaUzunluk - 1, bolunen.Length);
        Assert.False(char.IsHighSurrogate(bolunen[^1]));
        Assert.EndsWith("a", bolunen);

        // 481 'a' ile emoji 499-500. konumlarda tam sığar.
        var sigan = SandikKaliteMaddeKurali.UygunsuzlukGerekcesi("T", new string('a', 481) + emoji + "son");
        Assert.Equal(SandikKaliteOnayKurali.GerekceEnFazlaUzunluk, sigan.Length);
        Assert.EndsWith(emoji, sigan);
    }

    [Fact]
    public void Dogrulayici_SonucVeUygunsuzlukAciklamasi()
    {
        var dogrulayici = new SandikKaliteMaddesiIsaretleCommandValidator();
        Assert.True(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand
            { SandikId = 1, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.UygunDegil, UygunsuzlukAciklamasi = "Mühür eksik" }).IsValid);
        Assert.Equal(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiBosMesaji, Assert.Single(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand
            { SandikId = 1, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.UygunDegil, UygunsuzlukAciklamasi = " " }).Errors).ErrorMessage);
        Assert.Equal(SandikKaliteMaddeKurali.UygunsuzlukAciklamasiUzunMesaji, Assert.Single(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand
            { SandikId = 1, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.UygunDegil, UygunsuzlukAciklamasi = new string('a', 501) }).Errors).ErrorMessage);
        // Geçersiz sonuçta tek hata: açıklama kuralı ayrıca çalışmaz.
        Assert.Equal(SandikKaliteMaddeKurali.GecersizSonucMesaji, Assert.Single(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand
            { SandikId = 1, MaddeTanimId = 1, Sonuc = (SandikKaliteMaddeSonucu)7 }).Errors).ErrorMessage);
        Assert.True(dogrulayici.Validate(new SandikKaliteMaddesiIsaretleCommand
            { SandikId = 1, MaddeTanimId = 1, Sonuc = SandikKaliteMaddeSonucu.Uygun, UygunsuzlukAciklamasi = new string('a', 900) }).IsValid);
    }

    private static SandikKaliteKontrolMaddesi Madde(DateTime? kapanma) =>
        new() { SandikId = 1, MaddeTanimId = 1, MaddeBasligi = "Madde", KapanmaTarihi = kapanma, IsaretleyenKullaniciId = 7, IsaretTarihi = Isaret };
}
