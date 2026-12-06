using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Validators;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Günlük Sandık Takibi kuralı (<see cref="GunlukSandikTakibiKurali"/>, C-22): gün aralığı (boş tarih = bugün), gelecek
/// gün ve 2000 öncesi reddi, liste değeri, "sonradan açıldı" işareti, bekleme metni, dosya adı; doğrulayıcılar aynı
/// fonksiyonları kullanır.
/// </summary>
public sealed class GunlukSandikTakibiKuraliTests
{
    private static readonly DateTime Simdi = new(2026, 12, 6, 14, 30, 0);

    [Fact]
    public void GunAraligi_GunBasindanErtesiGunBasinaBosTarihBugun()
    {
        Assert.Equal((new DateTime(2026, 12, 6), new DateTime(2026, 12, 7)), GunlukSandikTakibiKurali.GunAraligi(null, Simdi));
        Assert.Equal((new DateTime(2026, 12, 1), new DateTime(2026, 12, 2)),
            GunlukSandikTakibiKurali.GunAraligi(new DateTime(2026, 12, 1, 23, 59, 59), Simdi));
        // Ay ve yıl sınırı.
        Assert.Equal((new DateTime(2025, 12, 31), new DateTime(2026, 1, 1)),
            GunlukSandikTakibiKurali.GunAraligi(new DateTime(2025, 12, 31), Simdi));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("2026-12-06", null)]
    [InlineData("2026-12-06 23:59:59", null)]
    [InlineData("2026-12-05", null)]
    [InlineData("2000-01-01", null)]
    [InlineData("2026-12-07", GunlukSandikTakibiKurali.GelecekGunMesaji)]
    [InlineData("1999-12-31", GunlukSandikTakibiKurali.GecersizTarihMesaji)]
    public void TarihHatasi_GelecekVeCokEskiGunReddedilir(string? tarih, string? beklenen) =>
        Assert.Equal(beklenen, GunlukSandikTakibiKurali.TarihHatasi(tarih is null ? null : DateTime.Parse(tarih), Simdi));

    [Fact]
    public void SonradanAcildiMi_YalnizGununSonKapanisindanSonrakiAcilis()
    {
        var kapanis = new DateTime(2026, 12, 6, 10, 0, 0);
        Assert.True(GunlukSandikTakibiKurali.SonradanAcildiMi(kapanis.AddMinutes(1), kapanis));
        Assert.False(GunlukSandikTakibiKurali.SonradanAcildiMi(kapanis, kapanis));
        Assert.False(GunlukSandikTakibiKurali.SonradanAcildiMi(kapanis.AddHours(-1), kapanis));
        Assert.False(GunlukSandikTakibiKurali.SonradanAcildiMi(null, kapanis));
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(0, "0 dk")]
    [InlineData(45, "45 dk")]
    [InlineData(60, "1 sa 0 dk")]
    [InlineData(195, "3 sa 15 dk")]
    [InlineData(1440, "1 gün 0 sa")]
    [InlineData(2 * 1440 + 3 * 60 + 59, "2 gün 3 sa")]
    public void BeklemeMetni(int? dakika, string beklenen) =>
        Assert.Equal(beklenen, GunlukSandikTakibiKurali.BeklemeMetni(dakika));

    [Fact]
    public void DosyaAdi_TarihVeTemizlenmisProjeNo()
    {
        var gun = new DateTime(2026, 12, 6);
        Assert.Equal("GunlukSandikTakibi_20261206.pdf", GunlukSandikTakibiKurali.DosyaAdi(gun, null, "pdf"));
        Assert.Equal("GunlukSandikTakibi_20261206_PA-12.xlsx", GunlukSandikTakibiKurali.DosyaAdi(gun, " PA-12 ", "xlsx"));
        Assert.Equal("GunlukSandikTakibi_20261206_PA-1-2.pdf", GunlukSandikTakibiKurali.DosyaAdi(gun, "PA/1\\2", "pdf"));
        Assert.Equal("GunlukSandikTakibi_20261206.pdf", GunlukSandikTakibiKurali.DosyaAdi(gun, "///", "pdf"));
    }

    [Fact]
    public void ListeGecerliMi_YalnizUcListe()
    {
        Assert.True(GunlukSandikTakibiKurali.ListeGecerliMi(GunlukSandikListesi.Kapanan));
        Assert.True(GunlukSandikTakibiKurali.ListeGecerliMi(GunlukSandikListesi.Bekleyen));
        Assert.False(GunlukSandikTakibiKurali.ListeGecerliMi((GunlukSandikListesi)0));
        Assert.False(GunlukSandikTakibiKurali.ListeGecerliMi((GunlukSandikListesi)4));
    }

    /// <summary>Doğrulayıcılar Core kuralını sunucunun Türkiye saatiyle kullanır (gelecek gün 400).</summary>
    [Fact]
    public void Dogrulayicilar_TarihProjeListeBicimVeSandik()
    {
        var yarin = TurkeyTime.Now.Date.AddDays(1);
        var ozet = new GunlukSandikTakibiOzetQueryValidator();
        Assert.True(ozet.Validate(new GunlukSandikTakibiOzetQuery()).IsValid);
        Assert.True(ozet.Validate(new GunlukSandikTakibiOzetQuery { Tarih = TurkeyTime.Now.Date, ProjeId = 4 }).IsValid);
        Assert.Equal(GunlukSandikTakibiKurali.GelecekGunMesaji,
            Assert.Single(ozet.Validate(new GunlukSandikTakibiOzetQuery { Tarih = yarin }).Errors).ErrorMessage);
        Assert.Equal(GunlukSandikTakibiKurali.GecersizProjeMesaji,
            Assert.Single(ozet.Validate(new GunlukSandikTakibiOzetQuery { ProjeId = 0 }).Errors).ErrorMessage);

        var liste = new GunlukSandikTakibiListeQueryValidator();
        Assert.True(liste.Validate(new GunlukSandikTakibiListeQuery { Liste = GunlukSandikListesi.Bekleyen }).IsValid);
        Assert.Equal(GunlukSandikTakibiKurali.GecersizListeMesaji,
            Assert.Single(liste.Validate(new GunlukSandikTakibiListeQuery { Liste = (GunlukSandikListesi)9 }).Errors).ErrorMessage);
        Assert.False(liste.Validate(new GunlukSandikTakibiListeQuery { Tarih = yarin }).IsValid);

        var rapor = new GunlukSandikTakibiRaporQueryValidator();
        Assert.True(rapor.Validate(new GunlukSandikTakibiRaporQuery { Format = "EXCEL" }).IsValid);
        Assert.True(rapor.Validate(new GunlukSandikTakibiRaporQuery { Format = "pdf" }).IsValid);
        Assert.Equal("Rapor biçimi pdf veya excel olmalıdır.",
            Assert.Single(rapor.Validate(new GunlukSandikTakibiRaporQuery { Format = "csv" }).Errors).ErrorMessage);

        Assert.False(new GetGunlukSandikKaliteDetayiQueryValidator().Validate(new GetGunlukSandikKaliteDetayiQuery { SandikId = 0 }).IsValid);
        Assert.True(new GetGunlukSandikKaliteDetayiQueryValidator().Validate(new GetGunlukSandikKaliteDetayiQuery { SandikId = 3 }).IsValid);
    }
}
