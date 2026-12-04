using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık malzeme kuralı (C-19, saf Core): satır ve liste doğrulaması (kontrol karakteri dahil), aynı malzeme + birim
/// tekrarı (Türkçe büyük/küçük harf), düzenlenebilirlik (sevk, proje kilidi, sahaya aktarım kaynağı, kalite onayı), liste
/// sürümü, ad önerisinin yazım birleştirmesi, proje toplamları ve rapor notu (R-09; saf fonksiyon, veritabanısız).
/// </summary>
public sealed class SandikMalzemeKuraliTests
{
    private const int Kg = (int)Birim.Kg;
    private const int Metre = (int)Birim.Metre;

    [Theory]
    [InlineData(null, Kg, 1, null, SandikMalzemeKurali.AdBosMesaji)]
    [InlineData("   ", Kg, 1, null, SandikMalzemeKurali.AdBosMesaji)]
    [InlineData("Çivi", 0, 1, null, SandikMalzemeKurali.BirimGecersizMesaji)]
    [InlineData("Çivi", 11, 1, null, SandikMalzemeKurali.BirimGecersizMesaji)]
    [InlineData("Çivi", Kg, 0, null, SandikMalzemeKurali.MiktarPozitifMesaji)]
    [InlineData("Çivi", Kg, -1, null, SandikMalzemeKurali.MiktarPozitifMesaji)]
    [InlineData("Çivi", Kg, 1.23456, null, SandikMalzemeKurali.MiktarOndalikMesaji)]
    [InlineData("Çivi", Kg, 10000000000, null, SandikMalzemeKurali.MiktarBuyukMesaji)]
    [InlineData("  Çivi ", Kg, 0.0001, "  ", null)]
    public void SatirHatasi_IlkHatayiVerir(string? ad, int birimId, double miktar, string? aciklama, string? beklenen) =>
        Assert.Equal(beklenen, SandikMalzemeKurali.SatirHatasi(ad, birimId, (decimal)miktar, aciklama));

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    [InlineData("a\tb")]
    [InlineData("a\u0000b")]
    [InlineData("a\u001fb")]
    [InlineData("a\u007fb")]
    public void SatirHatasi_AdVeAciklamadaKontrolKarakteriReddedilir(string metin)
    {
        Assert.True(SandikMalzemeKurali.KontrolKarakteriVar(metin));
        Assert.Equal(SandikMalzemeKurali.KontrolKarakteriMesaji, SandikMalzemeKurali.SatirHatasi(metin, Kg, 1, null));
        Assert.Equal(SandikMalzemeKurali.KontrolKarakteriMesaji, SandikMalzemeKurali.SatirHatasi("Çivi", Kg, 1, metin));
        Assert.Equal(SandikMalzemeKurali.KontrolKarakteriMesaji,
            SandikMalzemeKurali.ListeHatasi([new SandikMalzemeSatiri(null, "Çivi", Kg, 1, metin)]));
    }

    [Fact]
    public void SatirHatasi_KontrolKarakteriOlmayanMetinGecerli()
    {
        Assert.False(SandikMalzemeKurali.KontrolKarakteriVar(null));
        // Baş/son boşluk kırpılır; Türkçe harf ve noktalama kontrol karakteri değildir.
        Assert.Null(SandikMalzemeKurali.SatirHatasi("  Çivi (ısıl, 5 cm) ", Kg, 1, "Şerit/İğne; ğüöç"));
    }

    [Fact]
    public void SatirHatasi_UzunlukSinirlari()
    {
        Assert.Null(SandikMalzemeKurali.SatirHatasi(new string('a', 200), Kg, 1, new string('b', 500)));
        Assert.Equal(SandikMalzemeKurali.AdUzunMesaji, SandikMalzemeKurali.SatirHatasi(new string('a', 201), Kg, 1, null));
        Assert.Equal(SandikMalzemeKurali.AciklamaUzunMesaji, SandikMalzemeKurali.SatirHatasi("Çivi", Kg, 1, new string('b', 501)));
        // Kırpma sonrası uzunluk sayılır.
        Assert.Null(SandikMalzemeKurali.SatirHatasi("  " + new string('a', 200) + "  ", Kg, 1, null));
        // 10 tam + 4 ondalık hane geçerli (ön yüzün double'ında kayıpsız), 11 tam hane çok büyük.
        Assert.Null(SandikMalzemeKurali.SatirHatasi("Çivi", Kg, 9_999_999_999.9999m, null));
        Assert.Equal(SandikMalzemeKurali.MiktarBuyukMesaji, SandikMalzemeKurali.SatirHatasi("Çivi", Kg, 10_000_000_000m, null));
    }

    [Fact]
    public void ListeHatasi_BosListeGecerliNullGecersiz()
    {
        Assert.Null(SandikMalzemeKurali.ListeHatasi([]));
        Assert.Equal(SandikMalzemeKurali.SatirKimligiGecersizMesaji, SandikMalzemeKurali.ListeHatasi(null));
    }

    [Fact]
    public void ListeHatasi_SatirSiniri()
    {
        var yuz = Enumerable.Range(1, 100).Select(i => Satir($"Malzeme {i}")).ToList();
        Assert.Null(SandikMalzemeKurali.ListeHatasi(yuz));
        Assert.Equal(SandikMalzemeKurali.SatirSiniriMesaji, SandikMalzemeKurali.ListeHatasi([.. yuz, Satir("Fazla")]));
    }

    [Fact]
    public void ListeHatasi_SatirKimlikleri()
    {
        Assert.Equal(SandikMalzemeKurali.SatirKimligiGecersizMesaji, SandikMalzemeKurali.ListeHatasi([Satir("Çivi", id: 0)]));
        Assert.Equal(SandikMalzemeKurali.SatirKimligiGecersizMesaji, SandikMalzemeKurali.ListeHatasi([Satir("Çivi", id: -3)]));
        Assert.Equal(SandikMalzemeKurali.SatirTekrarMesaji,
            SandikMalzemeKurali.ListeHatasi([Satir("Çivi", id: 5), Satir("Bant", id: 5)]));
        Assert.Null(SandikMalzemeKurali.ListeHatasi([Satir("Çivi", id: 5), Satir("Bant"), Satir("Vida")]));
    }

    [Fact]
    public void ListeHatasi_SatirHatasiniVerir() =>
        Assert.Equal(SandikMalzemeKurali.MiktarPozitifMesaji, SandikMalzemeKurali.ListeHatasi([Satir("Çivi"), Satir("Bant", miktar: 0)]));

    [Theory]
    [InlineData("çivi", "ÇİVİ")]
    [InlineData("Çivi", " çivi ")]
    [InlineData("ISIL BANT", "ısıl bant")]
    public void ListeHatasi_AyniAdVeBirimTurkceHarfDuyarsizTekrardir(string ilk, string ikinci) =>
        Assert.Equal($"{SandikMalzemeKurali.TekrarMesaji} ({ilk.Trim()})",
            SandikMalzemeKurali.ListeHatasi([Satir(ilk), Satir(ikinci)]));

    [Fact]
    public void ListeHatasi_AyniAdFarkliBirimTekrarDegildir() =>
        Assert.Null(SandikMalzemeKurali.ListeHatasi([Satir("Bant", birimId: Kg), Satir("bant", birimId: Metre)]));

    [Fact]
    public void ListeHatasi_NoktaliVeNoktasizIFarkliMalzemedir() =>
        // Türkçe büyük harfte "ısı" → "ISI", "isi" → "İSİ": ayrı anahtarlardır.
        Assert.Null(SandikMalzemeKurali.ListeHatasi([Satir("ısı"), Satir("isi")]));

    [Theory]
    [InlineData(SandikDurum.Bos, false, false, null)]
    [InlineData(SandikDurum.Hazirlaniyor, false, false, null)]
    [InlineData(SandikDurum.Kapandi, false, false, null)]
    [InlineData(SandikDurum.Kapandi, false, true, SandikMalzemeKurali.KaliteOnayliMesaji)]
    [InlineData(SandikDurum.Sevkedildi, false, false, SandikMalzemeKurali.SevkEdilmisMesaji)]
    [InlineData(SandikDurum.Sevkedildi, false, true, SandikMalzemeKurali.SevkEdilmisMesaji)]
    [InlineData(SandikDurum.Sevkedildi, true, false, null)]
    [InlineData(SandikDurum.Sevkedildi, true, true, SandikMalzemeKurali.KaliteOnayliMesaji)]
    public void DuzenlemeHatasi_SevkVeKaliteOnayi(SandikDurum durum, bool duzeltmeAcik, bool onayli, string? beklenen) =>
        Assert.Equal(beklenen, SandikMalzemeKurali.DuzenlemeHatasi((int)durum, duzeltmeAcik, projeKilitli: false,
            sahaKaynagi: false, onayli));

    /// <summary>
    /// Kilitli projede interceptor'ın sandık yazımı kararı: yalnız düzeltmeye açık sevkli sandık yazılır, o da aktif sahaya
    /// aktarımın kaynağı değilse. Kilitsiz projede sahaya aktarım kaynağı olmak engel değildir.
    /// </summary>
    [Theory]
    [InlineData(SandikDurum.Bos, false, true, false, SandikMalzemeKurali.ProjeKilitliMesaji)]
    [InlineData(SandikDurum.Hazirlaniyor, false, true, false, SandikMalzemeKurali.ProjeKilitliMesaji)]
    [InlineData(SandikDurum.Kapandi, false, true, false, SandikMalzemeKurali.ProjeKilitliMesaji)]
    [InlineData(SandikDurum.Kapandi, true, true, false, SandikMalzemeKurali.ProjeKilitliMesaji)]
    [InlineData(SandikDurum.Sevkedildi, false, true, false, SandikMalzemeKurali.SevkEdilmisMesaji)]
    [InlineData(SandikDurum.Sevkedildi, true, true, false, null)]
    [InlineData(SandikDurum.Sevkedildi, true, true, true, SandikMalzemeKurali.SahaKaynagiMesaji)]
    [InlineData(SandikDurum.Kapandi, false, false, true, null)]
    [InlineData(SandikDurum.Sevkedildi, true, false, true, null)]
    public void DuzenlemeHatasi_ProjeKilidiVeSahaKaynagi(
        SandikDurum durum, bool duzeltmeAcik, bool projeKilitli, bool sahaKaynagi, string? beklenen)
    {
        Assert.Equal(beklenen, SandikMalzemeKurali.DuzenlemeHatasi((int)durum, duzeltmeAcik, projeKilitli, sahaKaynagi, false));
        // Kilit ve kaynak reddi kalite onayından önce gelir; serbest durumda onay yine reddeder.
        Assert.Equal(beklenen ?? SandikMalzemeKurali.KaliteOnayliMesaji,
            SandikMalzemeKurali.DuzenlemeHatasi((int)durum, duzeltmeAcik, projeKilitli, sahaKaynagi, true));
        // Kaynak yalnız kilitli projede düzeltmeye açık sevkli sandıkta sorgulanır.
        Assert.Equal(projeKilitli && durum == SandikDurum.Sevkedildi && duzeltmeAcik,
            SandikMalzemeKurali.SahaKaynagiDenetimiGerekir((int)durum, duzeltmeAcik, projeKilitli));
    }

    [Theory]
    [InlineData(ProjeDurum.SevkEdildi, true)]
    [InlineData(ProjeDurum.EksikSevkEdildi, false)]
    [InlineData(ProjeDurum.Devam, false)]
    public void ProjeKilitliMi_InterceptorIleAyniYalnizSevkEdildi(ProjeDurum durum, bool beklenen) =>
        Assert.Equal(beklenen, SandikMalzemeKurali.ProjeKilitliMi((int)durum));

    [Fact]
    public void Surum_OlcektenVeGirisSirasindanBagimsizIcerigeDuyarli()
    {
        var a = Kayit(1, "Çivi", 2m, sira: 1);
        var b = Kayit(2, "Bant", 3m, sira: 2);
        var surum = SandikMalzemeKurali.Surum([a, b]);

        Assert.Equal(SandikMalzemeKurali.SurumUzunlugu, surum.Length);
        // Okunan sıra değil, Sira alanı belirler; 2 ile 2.0000 aynıdır (veritabanı ölçeği).
        Assert.Equal(surum, SandikMalzemeKurali.Surum([b, Kayit(1, "Çivi", 2.0000m, sira: 1)]));
        Assert.NotEqual(surum, SandikMalzemeKurali.Surum([Kayit(1, "Çivi", 2.5m, sira: 1), b]));
        Assert.NotEqual(surum, SandikMalzemeKurali.Surum([Kayit(1, "Çivi", 2m, sira: 3), b]));
        Assert.NotEqual(surum, SandikMalzemeKurali.Surum([Kayit(1, "Çivi", 2m, sira: 1, aciklama: "not"), b]));
        Assert.NotEqual(surum, SandikMalzemeKurali.Surum([Kayit(1, "Çivi", 2m, sira: 1, birimId: Metre), b]));
        Assert.NotEqual(surum, SandikMalzemeKurali.Surum([a]));
        // Boş liste de sabit bir sürüm taşır.
        Assert.Equal(SandikMalzemeKurali.Surum([]), SandikMalzemeKurali.Surum([]));
        Assert.NotEqual(surum, SandikMalzemeKurali.Surum([]));
    }

    [Fact]
    public void OneriAdlari_YazimlarBirlesirEnSikYazimSiklikSonraAd()
    {
        var oneriler = SandikMalzemeKurali.OneriAdlari(
        [
            new("Çivi", 2), new("çivi", 3), new("ÇİVİ", 1), new(" çivi ", 1),
            new("Bant", 6),
            new("vida", 2), new("Ahşap", 2),
            // ı ile i ayrı anahtardır (Türkçe büyük harf).
            new("ısı", 1), new("isi", 1),
            new("   ", 9)
        ]);

        // Çivi: 7 (en sık yazım "çivi" 4: kırpılmış " çivi " dahil); Bant 6; eşit sıklıkta ad sırası Türkçe alfabedir
        // (ı, i'den önce gelir).
        Assert.Equal(["çivi", "Bant", "Ahşap", "vida", "ısı", "isi"], oneriler);
    }

    [Fact]
    public void OneriAdlari_EnFazlaYirmiEsitlikteSiralamadaOnceGelenYazim()
    {
        Assert.Equal("Bant", Assert.Single(SandikMalzemeKurali.OneriAdlari([new("bant", 2), new("Bant", 2)])));
        var cok = SandikMalzemeKurali.OneriAdlari(Enumerable.Range(1, 30).Select(i => new SandikMalzemeAdSayisi($"Malzeme {i:00}", 1)));
        Assert.Equal(SandikMalzemeKurali.OneriEnFazla, cok.Count);
        Assert.Equal("Malzeme 01", cok[0]);
        Assert.Empty(SandikMalzemeKurali.OneriAdlari([]));
    }

    [Fact]
    public void ProjeToplamlari_AdVeBirimBazindaToplarSandikSayar()
    {
        var toplamlar = SandikMalzemeKurali.ProjeToplamlari(
        [
            new(1, "Çivi", Kg, 2m),
            new(2, "çivi", Kg, 1.5m),
            new(3, " Çivi ", Kg, 0.25m),
            new(2, "Bant", Metre, 10m),
            new(2, "Bant", Kg, 1m),
            new(4, "ahşap takoz", (int)Birim.Adet, 8m)
        ]);

        Assert.Equal(
            [("ahşap takoz", (int)Birim.Adet, 8m, 1), ("Bant", Metre, 10m, 1), ("Bant", Kg, 1m, 1), ("Çivi", Kg, 3.75m, 3)],
            toplamlar.Select(t => (t.MalzemeAdi, t.BirimId, t.ToplamMiktar, t.SandikSayisi)));
    }

    [Fact]
    public void ProjeToplamlari_GorunenAdEnSikYazimSandikSayisiTekil()
    {
        var toplam = Assert.Single(SandikMalzemeKurali.ProjeToplamlari(
        [
            new(1, "ÇİVİ", Kg, 1m),
            new(2, "Çivi", Kg, 1m),
            new(3, "Çivi", Kg, 1m)
        ]));
        Assert.Equal(("Çivi", 3m, 3), (toplam.MalzemeAdi, toplam.ToplamMiktar, toplam.SandikSayisi));

        Assert.Empty(SandikMalzemeKurali.ProjeToplamlari([]));
    }

    [Fact]
    public void RaporNotu_MalzemesizSandiklarIlkOtuzSonraSayi()
    {
        var on = Enumerable.Range(1, 10).Select(i => $"{i}").ToList();
        Assert.Equal("40 sandıktan 30 sandıkta malzeme girildi. Malzeme girilmemiş sandıklar: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10.",
            SandikMalzemeRaporService.Not(40, 30, on, 50));

        var otuz = Enumerable.Range(1, SandikMalzemeRaporService.EnFazlaNotSandikNo).Select(i => $"{i}").ToList();
        Assert.EndsWith($" {string.Join(", ", otuz)}.", SandikMalzemeRaporService.Not(31, 1, otuz, 1));

        var kirkIki = Enumerable.Range(1, 42).Select(i => $"S{i}").ToList();
        var not = SandikMalzemeRaporService.Not(50, 8, kirkIki, 20);
        Assert.Equal("50 sandıktan 8 sandıkta malzeme girildi. Malzeme girilmemiş sandıklar: " +
            string.Join(", ", kirkIki.Take(30)) + " ve 12 sandık daha.", not);
        Assert.DoesNotContain("S31", not);
    }

    [Fact]
    public void RaporNotu_SatirSiniriAsilincaKesmeNotu()
    {
        var sinir = SandikMalzemeRaporService.EnFazlaSandikSatiri;
        Assert.Equal("2 sandıktan 2 sandıkta malzeme girildi.", SandikMalzemeRaporService.Not(2, 2, [], sinir));
        Assert.Equal($"2 sandıktan 2 sandıkta malzeme girildi. {sinir + 1} malzeme satırından ilk {sinir} tanesi listelendi; " +
            "proje toplamı bütün satırlardandır.", SandikMalzemeRaporService.Not(2, 2, [], sinir + 1));
        // Kısaltılmış numara listesi ve kesme notu birlikte.
        var not = SandikMalzemeRaporService.Not(100, 60, Enumerable.Range(1, 40).Select(i => $"{i}").ToList(), sinir + 5);
        Assert.Contains(" ve 10 sandık daha.", not);
        Assert.EndsWith($"{sinir + 5} malzeme satırından ilk {sinir} tanesi listelendi; proje toplamı bütün satırlardandır.", not);
        // Malzemesiz proje ve sandıksız proje.
        Assert.Equal("Projede malzeme girilmiş sandık yok.", SandikMalzemeRaporService.Not(3, 0, ["1", "2", "3"], 0));
        Assert.Equal("Projede sandık yok.", SandikMalzemeRaporService.Not(0, 0, [], 0));
    }

    private static SandikMalzemeSatiri Satir(string? ad, int? id = null, int birimId = Kg, decimal miktar = 1m) =>
        new(id, ad, birimId, miktar, null);

    private static SandikMalzemeKullanimi Kayit(int id, string ad, decimal miktar, int sira, int birimId = Kg, string? aciklama = null) =>
        new() { Id = id, SandikId = 1, MalzemeAdi = ad, BirimId = birimId, Miktar = miktar, Sira = sira, Aciklama = aciklama };
}
