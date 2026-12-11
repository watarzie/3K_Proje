using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Aylık satır yuvarlaması (11.12.2026): satırın neti görünen 3 basamaklı m³ × birim fiyattır; sandık başına
/// yuvarlamadan kalan kuruş farkı satırın PO'suz kayıtlarına dağıtılır. Aktif PO'lu ya da elle net girilmiş kayıt donuktur.
/// </summary>
public sealed class FinansSatirYuvarlamasiTests
{
    // PA600-27 sandık m³'leri (sandık sırası 10…19, 2, 20, 26, 3…9).
    private static readonly decimal[] Pa60027Net =
    [
        0.441412m, 0.629300m, 0.459925m, 0.613898m, 0.224882m, 0.572608m, 0.401680m, 0.630870m, 0.491375m, 0.912533m,
        0.274313m, 0.502317m, 0.256211m, 0.486920m, 0.462512m, 1.380262m, 0.530451m, 0.530451m, 0.639640m, 0.639640m
    ];

    private static readonly decimal[] Pa60027Sarf =
    [
        0.048555m, 0.069223m, 0.050592m, 0.067529m, 0.024737m, 0.062987m, 0.044185m, 0.069396m, 0.054051m, 0.100379m,
        0.030174m, 0.055255m, 0.028183m, 0.053561m, 0.050876m, 0.151829m, 0.058350m, 0.058350m, 0.070360m, 0.070360m
    ];

    private static readonly DateTime Donem = new(2026, 12, 1);

    private static FinansIsKaydi Sandik(int id, decimal m3, decimal fiyat, FinansIsTuru tur = FinansIsTuru.AnaAmbalaj, int projeId = 27) => new()
    {
        Id = id, ProjeId = projeId, ProjeNo = "PA600-27", Musteri = "M", IsTuru = tur, KaynakAktif = true, Adet = 1,
        BirimM3 = m3, ToplamM3 = m3, AhsapM3 = m3, FinansUrunId = 5,
        FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup, BirimFiyatSnapshot = fiyat,
        ParaBirimiSnapshot = "EUR", KdvOraniSnapshot = 20m, FinansDonemi = Donem, FinansTarihi = Donem.AddDays(9)
    };

    private static List<FinansIsKaydi> Satir(decimal[] m3ler, decimal fiyat, FinansIsTuru tur = FinansIsTuru.AnaAmbalaj)
        => m3ler.Select((m3, i) => Sandik(i + 1, m3, fiyat, tur)).ToList();

    private static IReadOnlyDictionary<FinansIsKaydi, decimal> Farklar(IReadOnlyCollection<FinansIsKaydi> kayitlar)
        => FinansSatirYuvarlamasi.Farklar(kayitlar, _ => false);

    private static void Uygula(IEnumerable<FinansIsKaydi> kayitlar)
    {
        foreach (var (kayit, fark) in Farklar(kayitlar.ToList()))
            kayit.SatirYuvarlamaFarki = fark;
    }

    private static void PoyaBagla(FinansIsKaydi kayit, bool iptal = false) => kayit.SiparisKalemleri.Add(new FinansSiparisKalemi
    {
        FinansSiparis = new FinansSiparis { PoNumarasi = "PO-1", IptalEdildi = iptal }, FinansIsKaydi = kayit,
        M3 = kayit.ToplamM3, FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup,
        NetTutarSnapshot = FinansTutarKurallari.IsNet(kayit)
    });

    [Fact]
    public void Pa60027_sarf_satir_neti_gorunen_m3_carpi_fiyattir()
    {
        var satir = Satir(Pa60027Sarf, 500m, FinansIsTuru.SarfKereste);
        // Sandık başına: 609,00; görünen 1,219 m³ × 500 = 609,50 (eski 6 basamaklı toplam 609,48).
        Assert.Equal(609.00m, satir.Sum(FinansTutarKurallari.IsNet));

        Uygula(satir);

        Assert.Equal(609.50m, satir.Sum(FinansTutarKurallari.IsNet));
        // 50 kuruş 20 sandığa tur atarak dağılır: 10 sandık 3, 10 sandık 2 kuruş; en çok aşağı yuvarlanan (17. sandık) önce.
        Assert.All(satir, x => Assert.Contains(x.SatirYuvarlamaFarki, new[] { 0.02m, 0.03m }));
        Assert.Equal(10, satir.Count(x => x.SatirYuvarlamaFarki == 0.03m));
        Assert.Equal(0.03m, satir[7].SatirYuvarlamaFarki);
    }

    [Fact]
    public void Pa60027_net_satiri_hedefe_tek_kurusla_ulasir()
    {
        var satir = Satir(Pa60027Net, 561m);
        Assert.Equal(6216.43m, satir.Sum(FinansTutarKurallari.IsNet));

        Uygula(satir);

        Assert.Equal(6216.44m, satir.Sum(FinansTutarKurallari.IsNet));
        // En büyük kalıntı 5. ve 6. sandıkta eşit (0,253011); eşitlikte Id sırası.
        var farkli = Assert.Single(satir, x => x.SatirYuvarlamaFarki != 0m);
        Assert.Equal((17, 0.01m), (farkli.Id, farkli.SatirYuvarlamaFarki));
        Assert.Equal(6216.44m, FinansSatirYuvarlamasi.SatirHedefi(satir));
    }

    [Fact]
    public void Donuk_kayit_degismez_neti_ve_farki_hedeften_dusulur_negatif_fark_dagitilir()
    {
        var satir = Satir([0.0015m, 0.0015m, 0.0015m], 100m);
        satir[0].SatirYuvarlamaFarki = 0.03m;
        PoyaBagla(satir[0]);

        var farklar = Farklar(satir);

        // Hedef 100 × 0,005 = 0,50; donuk 0,23 → serbest hedef 0,27, taban 0,40 → −13 kuruş; kalıntılar eşit, Id sırası.
        Assert.False(farklar.ContainsKey(satir[0]));
        Assert.Equal((-0.07m, -0.06m), (farklar[satir[1]], farklar[satir[2]]));
        Uygula(satir);
        Assert.Equal(0.50m, satir.Sum(FinansTutarKurallari.IsNet));
        Assert.Equal(0.03m, satir[0].SatirYuvarlamaFarki);
    }

    [Fact]
    public void Iptal_edilmis_po_kaydi_donuk_saymaz_elle_net_donuk_sayar()
    {
        var satir = Satir([0.0015m, 0.0015m], 100m);
        PoyaBagla(satir[0], iptal: true);
        satir[1].ManuelNetTutar = 0.15m;

        var farklar = Farklar(satir);

        // Hedef 100 × 0,003 = 0,30; elle 0,15 → serbest hedef 0,15, taban 0,20 → −0,05.
        Assert.Equal(-0.05m, Assert.Single(farklar).Value);
        Assert.Same(satir[0], farklar.Single().Key);
    }

    [Fact]
    public void Serbest_kaydi_olmayan_satirda_hicbir_sey_degismez()
    {
        var satir = Satir([0.0015m, 0.0015m], 100m);
        satir.ForEach(x => PoyaBagla(x));

        Assert.Empty(Farklar(satir));
    }

    [Fact]
    public void Tur_atan_dagitim_kayit_sayisini_asar_ve_id_sirasina_gore_kalan_kurusu_verir()
    {
        var satir = Satir([0.0014m, 0.0014m, 0.0014m], 1000m);
        // Taban 3 × 1,00; hedef 1000 × 0,004 = 4,00 → 100 kuruş üç kayda.

        var farklar = Farklar(satir);

        Assert.Equal((0.34m, 0.33m, 0.33m), (farklar[satir[0]], farklar[satir[1]], farklar[satir[2]]));
    }

    [Fact]
    public void Dagitim_girdi_sirasindan_bagimsizdir()
    {
        var sirali = Satir(Pa60027Sarf, 500m);
        var karisik = Satir(Pa60027Sarf, 500m).OrderBy(x => (x.Id * 7919) % 23).ToList();

        var a = Farklar(sirali).ToDictionary(x => x.Key.Id, x => x.Value);
        var b = Farklar(karisik).ToDictionary(x => x.Key.Id, x => x.Value);

        Assert.Equal(a.OrderBy(x => x.Key), b.OrderBy(x => x.Key));
    }

    [Fact]
    public void Malzemeli_satir_kontra_ve_ahsap_ayri_yuvarlanir()
    {
        var satir = Satir([0.003m, 0.003m], 600m);
        foreach (var kayit in satir)
        {
            kayit.AhsapBirimFiyatSnapshot = 400m;
            kayit.AhsapM3 = 0.0016m;
            kayit.KontraM3 = 0.0014m;
        }

        Uygula(satir);

        // Kayıt başına 600 × 0,001 + 400 × 0,002 = 1,40; satır 600 × 0,003 + 400 × 0,003 = 3,00.
        Assert.Equal((0.10m, 0.10m), (satir[0].SatirYuvarlamaFarki, satir[1].SatirYuvarlamaFarki));
        Assert.Equal(3.00m, satir.Sum(FinansTutarKurallari.IsNet));
    }

    [Fact]
    public void M3_disi_satirda_ve_satir_disi_kayitta_fark_sifirlanir()
    {
        var adetli = Sandik(1, 0.0014m, 10m);
        adetli.FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Adet;
        adetli.SatirYuvarlamaFarki = 0.04m;
        var iptal = Sandik(2, 0.0014m, 10m);
        iptal.IptalEdildi = true;
        iptal.SatirYuvarlamaFarki = 0.04m;
        var donukIptal = Sandik(3, 0.0014m, 10m);
        donukIptal.IptalEdildi = true;
        donukIptal.SatirYuvarlamaFarki = 0.04m;
        PoyaBagla(donukIptal);

        var farklar = Farklar([adetli, iptal, donukIptal]);

        Assert.Equal((0m, 0m), (farklar[adetli], farklar[iptal]));
        Assert.False(farklar.ContainsKey(donukIptal));
    }

    [Fact]
    public void Satirlar_anahtara_ve_aya_gore_ayrilir_ozel_is_kayit_basinadir()
    {
        var aralik = Satir([0.0014m, 0.0014m], 1000m);
        var ocak = Satir([0.0014m, 0.0014m], 1000m);
        for (var i = 0; i < ocak.Count; i++)
        {
            ocak[i].Id = 10 + i;
            ocak[i].FinansDonemi = new DateTime(2027, 1, 1);
        }
        var ozel = Satir([0.0014m, 0.0014m], 1000m, FinansIsTuru.OzelIs);
        ozel[0].Id = 20;
        ozel[1].Id = 21;

        var farklar = Farklar([.. aralik, .. ocak, .. ozel]);

        // İki kayıtlı satır: 2 × 1,00 → 1000 × 0,003 = 3,00. Özel İş tek kayıtlı satırdır: fark yok.
        Assert.All(aralik.Concat(ocak), x => Assert.Equal(0.50m, farklar[x]));
        Assert.All(ozel, x => Assert.Equal(0m, farklar[x]));
        Assert.NotEqual(FinansSatirYuvarlamasi.Anahtar(aralik[0]), FinansSatirYuvarlamasi.Anahtar(ocak[0]));
        Assert.NotEqual(FinansSatirYuvarlamasi.Anahtar(ozel[0]), FinansSatirYuvarlamasi.Anahtar(ozel[1]));
    }

    [Fact]
    public void Sifir_m3_kayda_fark_yazilmaz_tur_yalniz_tabani_olan_kayitlarda_doner()
    {
        var satir = Satir([0.0014m, 0.0014m, 0m], 1000m);
        satir[2].SatirYuvarlamaFarki = 0.04m;

        var farklar = Farklar(satir);

        // Taban 1,00 + 1,00 + 0; hedef 1000 × 0,003 = 3,00 → 100 kuruş yalnız m³'ü olan iki kayda; sıfır m³ kaydın farkı silinir.
        Assert.Equal((0.50m, 0.50m, 0m), (farklar[satir[0]], farklar[satir[1]], farklar[satir[2]]));
    }

    [Fact]
    public void Negatif_farkta_kayittan_tabanindan_fazlasi_dusulmez_neti_eksiye_inmez()
    {
        // A: 0,0005 m³ → taban 0,01; B: 0,0105 m³ → taban 0,11; üç donuk kayıt elle 0,03 (taban 0,02).
        var a = Sandik(1, 0.0005m, 10m);
        var b = Sandik(2, 0.0105m, 10m);
        var donuk = Enumerable.Range(3, 3).Select(id => Sandik(id, 0.002m, 10m)).ToList();
        donuk.ForEach(x => x.ManuelNetTutar = 0.03m);
        List<FinansIsKaydi> satir = [a, b, .. donuk];

        Uygula(satir);

        // Hedef 10 × 0,017 = 0,17; D = 0,17 − 0,09 − 0,12 = −0,04. Kalıntılar eşit (Id sırası): A en çok 1 kuruş verir,
        // kalan 3 kuruş B'den düşülür.
        Assert.Equal((-0.01m, -0.03m), (a.SatirYuvarlamaFarki, b.SatirYuvarlamaFarki));
        Assert.Equal((0m, 0.08m), (FinansTutarKurallari.IsNet(a), FinansTutarKurallari.IsNet(b)));
        Assert.Equal(0.17m, satir.Sum(FinansTutarKurallari.IsNet));
    }

    [Fact]
    public void Uygun_kayit_kalmazsa_kalan_fark_dagitilmaz()
    {
        var a = Sandik(1, 0.0005m, 10m);
        var sifir = Sandik(2, 0m, 10m);
        var donuk = Enumerable.Range(3, 4).Select(id => Sandik(id, 0.002m, 10m)).ToList();
        donuk.ForEach(x => x.ManuelNetTutar = 0.03m);
        List<FinansIsKaydi> satir = [a, sifir, .. donuk];

        var farklar = Farklar(satir);

        // Hedef 10 × 0,009 = 0,09; D = 0,09 − 0,12 − 0,01 = −0,04: A yalnız 1 kuruş verebilir, sıfır m³ kayıt hiç; 3 kuruş kalır.
        Assert.Equal((-0.01m, 0m), (farklar[a], farklar[sifir]));
        Assert.Equal(2, farklar.Count);
    }

    [Fact]
    public void Po_oncesi_onayli_ve_onay_bekleyen_kayit_donuktur_reddedilen_serbesttir()
    {
        var satir = Satir([0.0015m, 0.0015m, 0.0015m, 0.0015m], 100m);
        satir[0].PoOnayNetTutar = 0.20m;
        satir[1].PoOnayTalebiId = 7;
        satir[3].PoOnayTalebiId = 8;

        var farklar = FinansSatirYuvarlamasi.Farklar(satir, x => x.PoOnayTalebiId == 7);

        // Hedef 100 × 0,006 = 0,60; onaylı ve bekleyen 0,20 + 0,20; serbest taban 0,40 → −0,20 iki serbest kayda.
        Assert.Equal([satir[2], satir[3]], farklar.Keys.OrderBy(x => x.Id));
        Assert.Equal((-0.10m, -0.10m), (farklar[satir[2]], farklar[satir[3]]));
        Assert.True(FinansSatirYuvarlamasi.Donuk(satir[0], _ => false));
        Assert.False(FinansSatirYuvarlamasi.Donuk(satir[1], _ => false));
    }

    [Fact]
    public void Onay_bekliyor_tanimi_po_onay_durumuyla_aynidir()
    {
        var kayit = Sandik(1, 0.5m, 10m);
        kayit.PoOnayTalebiId = 3;
        OnayDurumu?[] kararlar = [null, OnayDurumu.Bekliyor, OnayDurumu.Onaylandi, OnayDurumu.Reddedildi];
        OnayCalistirmaDurumu?[] calistirmalar = [null, .. Enum.GetValues<OnayCalistirmaDurumu>().Cast<OnayCalistirmaDurumu?>()];

        foreach (var karar in kararlar)
        foreach (var calistirma in calistirmalar)
            Assert.Equal(
                FinansPoOnayKurali.Durum(kayit, karar, calistirma) == FinansPoOnayDurumu.OnayBekliyor,
                FinansPoOnayKurali.KararBekliyor(karar, calistirma));
    }

    [Fact]
    public void Guvenlik_sinirini_asan_satirda_dagitim_yapilmaz_satir_atlanan_olarak_doner()
    {
        var satir = Satir([0.0015m, 0.0015m, 0.0015m], 100m);
        satir[0].ManuelNetTutar = 5.00m;
        satir[1].SatirYuvarlamaFarki = 0.02m;

        var sonuc = FinansSatirYuvarlamasi.Hesapla(satir, _ => false);

        // D = 0,50 − 5,00 − 0,40 = −4,90; sınır 3 × (100 × 0,0005 + 0,005) + 0,01 = 0,175. Var olan fark yerinde kalır.
        Assert.Empty(sonuc.Farklar);
        Assert.Equal(
            new FinansSatirYuvarlamaAtlanan(FinansSatirYuvarlamasi.Anahtar(satir[0]), -4.90m, 0.175m, 3),
            Assert.Single(sonuc.Atlananlar));
    }

    [Fact]
    public void Guvenlik_siniri_kayit_sayisi_ve_malzemeli_fiyat_toplamiyla_buyur()
    {
        var satir = Satir([0.003m, 0.003m], 600m);
        Assert.Equal(2 * (600m * 0.0005m + 0.005m) + 0.01m, FinansSatirYuvarlamasi.GuvenlikSiniri(satir));

        satir.ForEach(x => x.AhsapBirimFiyatSnapshot = 400m);
        Assert.Equal(2 * (1000m * 0.0005m + 0.005m) + 0.01m, FinansSatirYuvarlamasi.GuvenlikSiniri(satir));
    }

    [Fact]
    public void Anahtar_aylik_ozetin_ayirmadigi_alanlari_yok_sayar()
    {
        var a = Sandik(1, 0.5m, 10m);
        var b = Sandik(2, 0.7m, 10m);
        b.ProjeNo = "ESKI-NO";
        b.Boy = 1200m;
        b.SandikTipi = "Kafes";
        b.FinansTarihi = Donem.AddDays(20);
        b.BirimFiyatSnapshot = 10.000m;

        Assert.Equal(FinansSatirYuvarlamasi.Anahtar(a), FinansSatirYuvarlamasi.Anahtar(b));

        b.IsTuru = FinansIsTuru.YedekSandik;
        Assert.NotEqual(FinansSatirYuvarlamasi.Anahtar(a), FinansSatirYuvarlamasi.Anahtar(b));
    }
}
