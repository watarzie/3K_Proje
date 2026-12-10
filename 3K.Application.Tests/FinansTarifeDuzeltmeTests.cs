using _3K.Application.Common;
using _3K.Application.Features.FinansIslemleri.Commands;
using _3K.Application.Features.FinansIslemleri.Queries;
using _3K.Application.Features.FinansIslemleri.Validators;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Hatalı tarife düzeltme kuralı: yalnız sürümün tarife değeriyle fiyatlanmış açık kalem düzeltilir; PO'da sabitlenmiş,
/// elle fiyatlanmış, bileşenli ya da iptal kalem korunur. Yetki (Ürün ve Tarifeler alt sekmesi W) ve doğrulama da sabitlenir.
/// </summary>
public sealed class FinansTarifeDuzeltmeTests
{
    private static FinansFiyatTarifesi Surum() => new() { Id = 12, BirimFiyat = 500m, KdvOrani = 20m, ParaBirimi = "EUR" };

    private static FinansIsKaydi Kalem() => new()
    {
        Id = 1, ProjeNo = "PA727-03", IsAdi = "Sarf kereste", KaynakAktif = true, TarifeIdSnapshot = 12,
        FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup, Adet = 1, ToplamM3 = 2.5m,
        BirimFiyatSnapshot = 500m, KdvOraniSnapshot = 20m, ParaBirimiSnapshot = "EUR"
    };

    private static FinansSiparisKalemi PoSatiri(bool iptal) => new() { FinansSiparis = new FinansSiparis { IptalEdildi = iptal } };

    /// <summary>Malzemeli kalem: kontra tarifesi sürüm 12 (500), ahşap tarifesi sürüm 30 (200).</summary>
    private static FinansIsKaydi MalzemeliKalem()
    {
        var kalem = Kalem();
        kalem.AhsapM3 = 1m;
        kalem.KontraM3 = 1.5m;
        kalem.AhsapBirimFiyatSnapshot = 200m;
        kalem.AhsapTarifeIdSnapshot = 30;
        return kalem;
    }

    [Fact]
    public void Malzemeli_kalemde_duzeltme_yalniz_surumun_tarafini_degistirir()
    {
        var kalem = MalzemeliKalem();
        var ahsapSurumu = new FinansFiyatTarifesi { Id = 30, BirimFiyat = 200m, KdvOrani = 0m, ParaBirimi = "EUR" };

        Assert.Equal(500m * 1.5m + 200m * 1m, FinansTutarKurallari.IsNet(kalem));
        Assert.Equal(520m * 1.5m + 200m * 1m, FinansTarifeDuzeltmeKurali.YeniNet(kalem, 520m, 12));
        Assert.Equal(500m * 1.5m + 260m * 1m, FinansTarifeDuzeltmeKurali.YeniNet(kalem, 260m, 30));

        // Ahşap sürümünde fiyat ahşap tarafıyla karşılaştırılır; KDV kontra tarafından gelir, elle fiyat sayılmaz.
        Assert.True(FinansTarifeDuzeltmeKurali.AhsapTarafi(kalem, ahsapSurumu));
        Assert.Null(FinansTarifeDuzeltmeKurali.KorunmaNedeni(kalem, ahsapSurumu));
        kalem.AhsapBirimFiyatSnapshot = 190m;
        Assert.Equal(FinansTarifeDuzeltmeKurali.ElleFiyat, FinansTarifeDuzeltmeKurali.KorunmaNedeni(kalem, ahsapSurumu));
        Assert.Null(FinansTarifeDuzeltmeKurali.KorunmaNedeni(kalem, Surum()));
    }

    [Fact]
    public void Tarife_degeriyle_fiyatlanmis_acik_kalem_duzeltilir_iptal_po_kalemi_engellemez()
    {
        var kalem = Kalem();
        Assert.Null(FinansTarifeDuzeltmeKurali.KorunmaNedeni(kalem, Surum()));

        kalem.SiparisKalemleri.Add(PoSatiri(iptal: true));
        Assert.Null(FinansTarifeDuzeltmeKurali.KorunmaNedeni(kalem, Surum()));

        // Para birimi büyük/küçük harf farkı elle değişiklik sayılmaz.
        kalem.ParaBirimiSnapshot = "eur";
        Assert.Null(FinansTarifeDuzeltmeKurali.KorunmaNedeni(kalem, Surum()));
    }

    public static TheoryData<string, Action<FinansIsKaydi>> KorunanKalemler => new()
    {
        { FinansTarifeDuzeltmeKurali.PoyaBagli, k => k.SiparisKalemleri.Add(PoSatiri(iptal: false)) },
        { FinansTarifeDuzeltmeKurali.IptalVeyaPasif, k => k.IptalEdildi = true },
        { FinansTarifeDuzeltmeKurali.IptalVeyaPasif, k => k.KaynakAktif = false },
        { FinansTarifeDuzeltmeKurali.ManuelNet, k => k.ManuelNetTutar = 900m },
        { FinansTarifeDuzeltmeKurali.Bilesenli, k => k.HesaplamaYontemi = FinansHesaplamaYontemi.Bilesenli },
        { FinansTarifeDuzeltmeKurali.ElleFiyat, k => k.BirimFiyatSnapshot = 480m },
        { FinansTarifeDuzeltmeKurali.ElleFiyat, k => k.KdvOraniSnapshot = 10m },
        { FinansTarifeDuzeltmeKurali.ElleFiyat, k => k.ParaBirimiSnapshot = "TRY" },
    };

    [Theory]
    [MemberData(nameof(KorunanKalemler))]
    public void Po_manuel_bilesenli_iptal_ve_elle_fiyatli_kalem_korunur(string neden, Action<FinansIsKaydi> degistir)
    {
        var kalem = Kalem();
        degistir(kalem);
        Assert.Equal(neden, FinansTarifeDuzeltmeKurali.KorunmaNedeni(kalem, Surum()));
    }

    [Fact]
    public void Yeni_net_kalemin_fiyatlandirma_miktariyla_ve_iki_ondalikla_hesaplanir()
    {
        Assert.Equal(1412.50m, FinansTarifeDuzeltmeKurali.YeniNet(Kalem(), 565m));
        var adetli = Kalem();
        adetli.FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Adet;
        adetli.Adet = 3;
        Assert.Equal(33.34m, FinansTarifeDuzeltmeKurali.YeniNet(adetli, 11.1133m));
    }

    /// <summary>Düzeltilen neti iş bedeliyle aynı m³ yuvarlaması verir: yeni kayıt görünen 3 basamaklı m³'le (PA600-27).</summary>
    [Theory]
    [InlineData(3, 6216.44, 459.30)]
    [InlineData(6, 6216.55, 459.23)]
    public void Yeni_net_kaydin_m3_basamagini_kullanir(short basamak, decimal tekTarife, decimal malzemeli)
    {
        var kalem = Kalem();
        kalem.ToplamM3 = 11.0812m;
        kalem.M3FiyatBasamagi = basamak;
        Assert.Equal(tekTarife, FinansTarifeDuzeltmeKurali.YeniNet(kalem, 561m));

        // Kontra 1,2345 m³ × 300 (düzeltilen sürüm 12) + ahşap 0,4444 m³ × 200; basamak 3'te 1,235 ve 0,444.
        var malzemeliKalem = MalzemeliKalem();
        malzemeliKalem.ToplamM3 = 1.6789m;
        malzemeliKalem.AhsapM3 = 0.4444m;
        malzemeliKalem.KontraM3 = 1.2345m;
        malzemeliKalem.M3FiyatBasamagi = basamak;
        Assert.Equal(malzemeli, FinansTarifeDuzeltmeKurali.YeniNet(malzemeliKalem, 300m, 12));
    }

    [Fact]
    public void Negatif_fiyat_aralik_disi_kdv_ve_ayni_deger_reddedilir_yalniz_kdv_duzeltmesi_gecerlidir()
    {
        Assert.Throws<IsKuraliException>(() => FinansTarifeDuzeltmeKurali.Dogrula(Surum(), -1m, 20m));
        Assert.Throws<IsKuraliException>(() => FinansTarifeDuzeltmeKurali.Dogrula(Surum(), 565m, 101m));
        var ayni = Assert.Throws<IsKuraliException>(() => FinansTarifeDuzeltmeKurali.Dogrula(Surum(), 500m, 20m));
        Assert.Contains("aynı", ayni.Message);
        FinansTarifeDuzeltmeKurali.Dogrula(Surum(), 500m, 10m);
        FinansTarifeDuzeltmeKurali.Dogrula(Surum(), 565m, 20m);
    }

    [Fact]
    public void Gerekcesiz_duzeltme_dogrulamadan_gecmez()
    {
        var validator = new FinansTarifeDuzeltCommandValidator();
        FinansTarifeDuzeltCommand Komut(string gerekce) => new() { UrunId = 3, TarifeId = 12, Model = new(565m, 20m, gerekce) };

        Assert.False(validator.Validate(Komut("kısa")).IsValid);
        Assert.False(validator.Validate(new FinansTarifeDuzeltCommand { UrunId = 0, TarifeId = 12, Model = new(565m, 20m, "500 yanlış girildi") }).IsValid);
        Assert.True(validator.Validate(Komut("500 yanlışlıkla girildi")).IsValid);
    }
}
