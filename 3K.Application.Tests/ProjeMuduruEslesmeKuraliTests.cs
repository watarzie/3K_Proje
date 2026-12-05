using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Çekideki proje müdürü adını sistem kullanıcısına eşleyen kural (Madde 2, K-065, Y-20): hatırlanan yazılış önce, sonra
/// <c>AdSoyad</c> anahtarında tek eşleşme; çok ya da hiç eşleşme atanmaz. Revizyon bilgisinin farklılık kuralı (K-066).
/// Adlar sentetiktir.
/// </summary>
public sealed class ProjeMuduruEslesmeKuraliTests
{
    private static readonly ProjeMuduruKullanicisi Deneme = new(4, "Deneme Müdür");
    private static readonly ProjeMuduruKullanicisi Kisaltma = new(9, "Kısaltma Sahibi");

    [Fact]
    public void AdSoyadTekKullanici_Eslesir()
    {
        var eslesme = Kural([], Deneme, Kisaltma).Eslestir("Deneme Müdür");

        Assert.Equal(new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.Eslesti, "Deneme Müdür", "DENEME MUDUR",
            4, "Deneme Müdür", ProjeMuduruEslesmeTuru.AdSoyad), eslesme);
    }

    [Theory]
    [InlineData("DENEME MUDUR")]
    [InlineData("deneme müdür")]
    [InlineData(" : Deneme   MÜDÜR ")]
    [InlineData("Deneme-Müdür")]
    [InlineData("Ｄｅｎｅｍｅ Müdür")]
    public void AksanBuyukKucukHarfVeIsaret_AyniKullaniciyaIner(string yazim)
    {
        var eslesme = Kural([], Deneme, Kisaltma).Eslestir(yazim);

        Assert.Equal((ProjeMuduruEslesmeSonucu.Eslesti, (int?)4, (ProjeMuduruEslesmeTuru?)ProjeMuduruEslesmeTuru.AdSoyad),
            (eslesme.Sonuc, eslesme.KullaniciId, eslesme.Tur));
    }

    [Fact]
    public void KullaniciAdSoyadiAksanliYazilmamis_CekidekiAksanliAdEslesir()
    {
        // Eşleşme iki yönlüdür: kullanıcı kaydı aksansız, çekideki ad aksanlı olabilir.
        var eslesme = Kural([], new ProjeMuduruKullanicisi(6, "Gulsen Ozturk")).Eslestir("Gülşen Öztürk");

        Assert.Equal((ProjeMuduruEslesmeSonucu.Eslesti, (int?)6), (eslesme.Sonuc, eslesme.KullaniciId));
    }

    [Fact]
    public void AdSoyadBirdenCokKullanici_AtanmazAdlarKorunur()
    {
        var eslesme = Kural([], new(11, "Ortak Ad"), new(12, "ORTAK  AD"), Deneme).Eslestir("ortak ad");

        Assert.Equal(new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.BirdenCokKullanici, "ortak ad", "ORTAK AD"), eslesme);
    }

    [Fact]
    public void AdHicbirKullaniciyaInmez_KullaniciBulunamadi()
    {
        var eslesme = Kural([], Deneme).Eslestir("Deneme");

        // Kısmi ad (yalnız ad) eşleşme değildir; kullanıcı oluşturulmaz.
        Assert.Equal(new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.KullaniciBulunamadi, "Deneme", "DENEME"), eslesme);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  :  ")]
    [InlineData("12345")]
    [InlineData("Denеme Müdür")]
    public void GecerliAdYok_AdYok(string? ham)
    {
        Assert.Equal(new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.AdYok, null, null), Kural([], Deneme).Eslestir(ham));
    }

    [Fact]
    public void HatirlananYazilis_AdSoyaddanOnceGelir()
    {
        // "Deneme Müdür" yazılışı 9'a hatırlatılmış: AdSoyad'ı aynı olan 4 değil 9 eşleşir.
        var eslesme = Kural([("DENEME MUDUR", 9)], Deneme, Kisaltma).Eslestir("deneme mudur");

        Assert.Equal(new ProjeMuduruEslesmesi(ProjeMuduruEslesmeSonucu.Eslesti, "deneme mudur", "DENEME MUDUR",
            9, "Kısaltma Sahibi", ProjeMuduruEslesmeTuru.HatirlananYazilis), eslesme);
    }

    [Fact]
    public void HatirlananYazilis_BirdenCokAdSoyadBelirsizliginiCozer()
    {
        var kural = Kural([("ORTAK AD", 12)], new(11, "Ortak Ad"), new(12, "Ortak Ad"));

        Assert.Equal((ProjeMuduruEslesmeSonucu.Eslesti, (int?)12), (kural.Eslestir("Ortak Ad").Sonuc, kural.Eslestir("Ortak Ad").KullaniciId));
    }

    [Fact]
    public void HatirlananYazilis_KullanicisiSilinmis_YokSayilirAdSoyadaDuser()
    {
        // Yazılışın kullanıcısı aday kümede yok (silinmiş): yazılış yok sayılır, ad AdSoyad kuralıyla değerlendirilir.
        var kural = Kural([("DENEME MUDUR", 77), ("KISA", 78)], Deneme);

        Assert.Equal((ProjeMuduruEslesmeSonucu.Eslesti, (int?)4, (ProjeMuduruEslesmeTuru?)ProjeMuduruEslesmeTuru.AdSoyad),
            (kural.Eslestir("Deneme Müdür").Sonuc, kural.Eslestir("Deneme Müdür").KullaniciId, kural.Eslestir("Deneme Müdür").Tur));
        Assert.Equal(ProjeMuduruEslesmeSonucu.KullaniciBulunamadi, kural.Eslestir("Kısa").Sonuc);
    }

    [Fact]
    public void SilinmisKullanici_AdayKumedeYok_Eslesmez()
    {
        // Silme fizikseldir: silinen kullanıcı aday kümeye girmez, adı kimseye eşleşmez.
        Assert.Equal(ProjeMuduruEslesmeSonucu.KullaniciBulunamadi, Kural([], Kisaltma).Eslestir("Deneme Müdür").Sonuc);
    }

    [Fact]
    public void AnahtariOlmayanKullaniciAdi_KumeyeGirmez()
    {
        var eslesme = Kural([], new(5, "123"), Deneme).Eslestir("Deneme Müdür");

        Assert.Equal((int?)4, eslesme.KullaniciId);
    }

    [Theory]
    // Çekideki ad eşleşti: kullanıcılar karşılaştırılır.
    [InlineData("Deneme Müdür", 4, "Deneme Müdür", false)]
    [InlineData("Deneme Müdür", 9, "Kısaltma Sahibi", true)]
    [InlineData("Deneme Müdür", null, null, true)]
    // Çekideki ad eşleşmedi: ad, atanmış kullanıcının AdSoyad'ıyla anahtara göre karşılaştırılır.
    [InlineData("Eşleşmeyen Ad", 4, "Deneme Müdür", true)]
    [InlineData("Eşleşmeyen Ad", null, null, true)]
    // Çekide ad yok.
    [InlineData(null, null, null, false)]
    [InlineData(null, 4, "Deneme Müdür", true)]
    public void Farkli_RevizyonBilgisi(string? cekidekiAd, int? atanmisId, string? atanmisAdSoyad, bool beklenen)
    {
        var eslesme = Kural([], Deneme, Kisaltma).Eslestir(cekidekiAd);

        Assert.Equal(beklenen, ProjeMuduruEslesmeKurali.Farkli(eslesme, atanmisId, atanmisAdSoyad));
    }

    private static ProjeMuduruEslesmeKurali Kural(
        (string Anahtar, int KullaniciId)[] yazilislar, params ProjeMuduruKullanicisi[] kullanicilar) =>
        new(yazilislar.Select(y => new KeyValuePair<string, int>(y.Anahtar, y.KullaniciId)), kullanicilar);
}
