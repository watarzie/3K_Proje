using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Proje müdürü adının görünen biçimi ve eşleme anahtarı (Madde 2, Y-19): aynı kişinin farklı yazımları aynı anahtara
/// iner; harf içermeyen ya da sınırı aşan metin ad sayılmaz. Adlar sentetiktir.
/// </summary>
public sealed class ProjeMuduruAdKuraliTests
{
    [Theory]
    [InlineData("Deneme Müdür", "Deneme Müdür")]
    [InlineData("  Deneme   Müdür  ", "Deneme Müdür")]
    [InlineData("Deneme\u00A0Müdür", "Deneme Müdür")]
    [InlineData("Deneme\tMüdür", "Deneme Müdür")]
    [InlineData("Deneme\r\nMüdür", "Deneme Müdür")]
    [InlineData(": Deneme Müdür", "Deneme Müdür")]
    [InlineData(":Deneme Müdür", "Deneme Müdür")]
    [InlineData(" : : Deneme Müdür", "Deneme Müdür")]
    [InlineData("Örnek Kişi-Ad", "Örnek Kişi-Ad")]
    public void GorunenAd_BosluklariVeBastakiIkiNoktayiTemizler(string ham, string beklenen) =>
        Assert.Equal(beklenen, ProjeMuduruAdKurali.GorunenAd(ham));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(":")]
    [InlineData(" : : ")]
    [InlineData("12345")]
    [InlineData("- . -")]
    public void GorunenAd_HarfIcermeyenMetinAdDegildir(string? ham)
    {
        Assert.Null(ProjeMuduruAdKurali.GorunenAd(ham));
        Assert.Null(ProjeMuduruAdKurali.Anahtar(ham));
    }

    [Fact]
    public void GorunenAd_SiniriAsanMetinAdSayilmaz_SinirdakiKabulEdilir()
    {
        var sinirda = new string('A', ProjeMuduruAdKurali.EnFazlaUzunluk);
        Assert.Equal(sinirda, ProjeMuduruAdKurali.GorunenAd(sinirda));
        Assert.Equal(sinirda, ProjeMuduruAdKurali.Anahtar(sinirda));
        Assert.Null(ProjeMuduruAdKurali.GorunenAd(sinirda + "A"));
        Assert.Null(ProjeMuduruAdKurali.Anahtar(sinirda + "A"));
    }

    [Theory]
    [InlineData("Deneme Müdür", "DENEME MUDUR")]
    [InlineData("DENEME MÜDÜR", "DENEME MUDUR")]
    [InlineData("deneme müdür", "DENEME MUDUR")]
    [InlineData("Deneme Mudur", "DENEME MUDUR")]
    [InlineData(": deneme   MÜDÜR ", "DENEME MUDUR")]
    [InlineData("çağ ışıl öğüş", "CAG ISIL OGUS")]
    [InlineData("ÇAĞ IŞIL ÖĞÜŞ", "CAG ISIL OGUS")]
    [InlineData("İlk iİıI", "ILK IIII")]
    [InlineData("A.Deneme", "A DENEME")]
    [InlineData("Ad-Soyad", "AD SOYAD")]
    [InlineData("O'Ornek", "O ORNEK")]
    [InlineData("O\u2019Ornek", "O ORNEK")]
    [InlineData("Deneme (Proje) Müdür", "DENEME PROJE MUDUR")]
    [InlineData("Deneme Müdür 2", "DENEME MUDUR 2")]
    public void Anahtar_TurkceBuyukHarf_AksansizVeAyiricisiz(string ham, string beklenen) =>
        Assert.Equal(beklenen, ProjeMuduruAdKurali.Anahtar(ham));

    [Theory]
    // Harf/rakam dışındaki her işaret boşluk olur: eğik çizgi, parantez, virgül, alt çizgi, artı aynı kişiyi bölmez.
    [InlineData("Ad/Soyad", "Ad Soyad")]
    [InlineData("Deneme(Proje)", "Deneme (Proje)")]
    [InlineData("Deneme,Müdür", "Deneme Müdür")]
    [InlineData("Deneme_Müdür", "Deneme Müdür")]
    [InlineData("Deneme+Müdür", "Deneme - Müdür")]
    [InlineData("Deneme   /  Müdür", "Deneme Müdür")]
    public void Anahtar_HarfRakamDisiHerIsaretAyirici(string birinci, string ikinci)
    {
        Assert.Equal(ProjeMuduruAdKurali.Anahtar(ikinci), ProjeMuduruAdKurali.Anahtar(birinci));
        Assert.NotNull(ProjeMuduruAdKurali.Anahtar(birinci));
    }

    [Theory]
    // NFKC: tam genişlikli harfler ve boşluk Latin karşılığına iner.
    [InlineData("Ｄｅｎｅｍｅ　Müdür", "Deneme Müdür")]
    // Görünmez biçim karakterleri (Cf) atılır: sıfır genişlikli boşluk/birleştirici, kelime birleştirici, BOM, yumuşak tire,
    // sağdan sola geçersiz kılma.
    [InlineData("Den​eme Müdür", "Deneme Müdür")]
    [InlineData("Den‍eme Müdür", "Deneme Müdür")]
    [InlineData("Deneme⁠ Müdür", "Deneme Müdür")]
    [InlineData("﻿Deneme Müdür", "Deneme Müdür")]
    [InlineData("Den­eme Müdür", "Deneme Müdür")]
    [InlineData("‮Deneme Müdür", "Deneme Müdür")]
    public void GorunenAd_NfkcVeGorunmezKarakterTemizligi(string ham, string beklenen)
    {
        Assert.Equal(beklenen, ProjeMuduruAdKurali.GorunenAd(ham));
        Assert.Equal(ProjeMuduruAdKurali.Anahtar(beklenen), ProjeMuduruAdKurali.Anahtar(ham));
    }

    [Theory]
    // Latin + Kiril (е U+0435, А U+0410) ya da Latin + Yunan (ο U+03BF) aynı adda: ad sayılmaz.
    [InlineData("Denеme Müdür")]
    [InlineData("Аli Deneme")]
    [InlineData("Deneme Mudοr")]
    public void KarisikAlfabeliAd_AdSayilmaz(string ham)
    {
        Assert.Null(ProjeMuduruAdKurali.GorunenAd(ham));
        Assert.Null(ProjeMuduruAdKurali.Anahtar(ham));
    }

    [Theory]
    // Tek alfabeli Latin dışı ad kabul edilir; rakam ve işaret alfabe sayılmaz; değiştirici harf (U+02BC kesme) karışım değildir.
    [InlineData("Иван Петров", "ИВАН ПЕТРОВ")]
    [InlineData("Νίκος Δοκιμή", "ΝΙΚΟΣ ΔΟΚΙΜΗ")]
    [InlineData("Иван Петров 2", "ИВАН ПЕТРОВ 2")]
    [InlineData("OʼOrnek", "O ORNEK")]
    public void TekAlfabeliAd_Kabul(string ham, string beklenenAnahtar)
    {
        Assert.NotNull(ProjeMuduruAdKurali.GorunenAd(ham));
        Assert.Equal(beklenenAnahtar, ProjeMuduruAdKurali.Anahtar(ham));
    }

    [Fact]
    public void Anahtar_GorunenAdUzerindeAyniSonucuVerir()
    {
        const string ham = " :  deneme\u00A0müdür ";
        Assert.Equal(ProjeMuduruAdKurali.Anahtar(ham), ProjeMuduruAdKurali.Anahtar(ProjeMuduruAdKurali.GorunenAd(ham)));
    }

    [Theory]
    [InlineData("Deneme Müdür", "DENEME MUDUR", true)]
    [InlineData(": Deneme Müdür", "deneme mudur", true)]
    [InlineData("Deneme Müdür", "Başka Müdür", false)]
    [InlineData(null, null, true)]
    [InlineData(null, ":", true)]
    [InlineData("Deneme Müdür", null, false)]
    [InlineData(null, "Deneme Müdür", false)]
    public void AyniKisi_AnahtaraGoreKarsilastirir(string? birinci, string? ikinci, bool beklenen) =>
        Assert.Equal(beklenen, ProjeMuduruAdKurali.AyniKisi(birinci, ikinci));
}
