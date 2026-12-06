using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık kalite durumu kuralı (<see cref="SandikKaliteDurumuKurali"/>, C-21): durum matrisi (açık / Kapandı / Sevk ×
/// geçerli onay × uygunsuz madde), "onay bekliyor" tanımı (Günlük Sandık Takibi'nin Bekleyen listesi), bekleme dakikası,
/// onay engeli ve Türkçe etiketler (raporda enum adı yazılmaz).
/// </summary>
public sealed class SandikKaliteDurumuKuraliTests
{
    [Theory]
    [InlineData(SandikDurum.Bos, false, 0, null)]
    [InlineData(SandikDurum.Hazirlaniyor, false, 2, null)]
    [InlineData(SandikDurum.Hazirlaniyor, true, 0, null)]
    [InlineData(SandikDurum.Kapandi, false, 0, SandikKaliteDurumu.OnayBekliyor)]
    [InlineData(SandikDurum.Kapandi, false, 1, SandikKaliteDurumu.DuzeltmeBekliyor)]
    [InlineData(SandikDurum.Kapandi, true, 0, SandikKaliteDurumu.Onaylandi)]
    // Onay varken uygunsuz madde normalde olamaz (Uygun değil onayı düşürür); olursa onay kaydı esastır.
    [InlineData(SandikDurum.Kapandi, true, 1, SandikKaliteDurumu.Onaylandi)]
    [InlineData(SandikDurum.Sevkedildi, true, 0, SandikKaliteDurumu.Onaylandi)]
    [InlineData(SandikDurum.Sevkedildi, false, 0, SandikKaliteDurumu.OnaysizSevkEdildi)]
    [InlineData(SandikDurum.Sevkedildi, false, 3, SandikKaliteDurumu.OnaysizSevkEdildi)]
    public void Hesapla_DurumMatrisi(SandikDurum durum, bool onay, int uygunsuz, SandikKaliteDurumu? beklenen) =>
        Assert.Equal(beklenen, SandikKaliteDurumuKurali.Hesapla((int)durum, onay, uygunsuz));

    /// <summary>Yalnız Kapandı ve geçerli onaysız sandık bekler (Düzeltme Bekliyor dahil); sevkli ve açık sandık beklemez.</summary>
    [Theory]
    [InlineData(SandikDurum.Kapandi, false, true)]
    [InlineData(SandikDurum.Kapandi, true, false)]
    [InlineData(SandikDurum.Sevkedildi, false, false)]
    [InlineData(SandikDurum.Hazirlaniyor, false, false)]
    [InlineData(SandikDurum.Bos, false, false)]
    public void BekliyorMu_YalnizKapaliVeOnaysiz(SandikDurum durum, bool onay, bool beklenen) =>
        Assert.Equal(beklenen, SandikKaliteDurumuKurali.BekliyorMu((int)durum, onay));

    [Fact]
    public void BeklemeDakikasi_TamDakikaEksiyeDusmezKapanmaYoksaBos()
    {
        var kapanma = new DateTime(2026, 12, 6, 8, 0, 0);
        Assert.Equal(135, SandikKaliteDurumuKurali.BeklemeDakikasi(kapanma, kapanma.AddMinutes(135).AddSeconds(59)));
        Assert.Equal(0, SandikKaliteDurumuKurali.BeklemeDakikasi(kapanma, kapanma.AddSeconds(30)));
        Assert.Equal(0, SandikKaliteDurumuKurali.BeklemeDakikasi(kapanma, kapanma.AddMinutes(-5)));
        Assert.Equal(2 * 1440 + 3 * 60, SandikKaliteDurumuKurali.BeklemeDakikasi(kapanma, kapanma.AddDays(2).AddHours(3)));
        Assert.Null(SandikKaliteDurumuKurali.BeklemeDakikasi(null, kapanma));
    }

    [Fact]
    public void OnayEngeli_UygunsuzMaddeVarsaMesaj()
    {
        Assert.Null(SandikKaliteDurumuKurali.OnayEngeli(0));
        Assert.Equal(SandikKaliteDurumuKurali.OnayEngeliMesaji, SandikKaliteDurumuKurali.OnayEngeli(2));
        Assert.Equal("Seçimdeki 3 sandıkta uygun olmayan kontrol maddesi var; hiçbir sandık onaylanmadı.",
            SandikKaliteDurumuKurali.TopluOnayEngeliMesaji(3));
    }

    [Fact]
    public void Etiketler_TurkceVeEnumAdiDegil()
    {
        Assert.Equal(
            ["Onay bekliyor", "Düzeltme bekliyor", "Onaylandı", "Onaysız sevk edildi", "Sandık açık"],
            new SandikKaliteDurumu?[]
            {
                SandikKaliteDurumu.OnayBekliyor, SandikKaliteDurumu.DuzeltmeBekliyor, SandikKaliteDurumu.Onaylandi,
                SandikKaliteDurumu.OnaysizSevkEdildi, null
            }.Select(SandikKaliteDurumuKurali.Etiket));
        Assert.Equal(["Uygun", "Uygun değil", "Kontrol edilmedi"],
            new SandikKaliteMaddeSonucu?[] { SandikKaliteMaddeSonucu.Uygun, SandikKaliteMaddeSonucu.UygunDegil, null }
                .Select(SandikKaliteDurumuKurali.SonucEtiketi));
        Assert.Equal(["Geçerli", "Kaldırıldı", "Düştü"],
            Enum.GetValues<SandikKaliteOnayGecmisDurumu>().Select(SandikKaliteDurumuKurali.OnayKaydiEtiketi));
    }

    /// <summary>API sözleşmesi enum sayısıdır; ön yüz aynı sayıları kullanır.</summary>
    [Fact]
    public void EnumSayilari_SozlesmeyleAyni()
    {
        Assert.Equal([1, 2, 3, 4], Enum.GetValues<SandikKaliteDurumu>().Select(d => (int)d));
        Assert.Equal([1, 2], Enum.GetValues<SandikKaliteMaddeSonucu>().Select(d => (int)d));
        Assert.Equal([1, 2, 3], Enum.GetValues<GunlukSandikListesi>().Select(d => (int)d));
        Assert.Equal(5, (int)SandikKaliteOnayKaldirmaTuru.SonucDegisti);
    }
}
