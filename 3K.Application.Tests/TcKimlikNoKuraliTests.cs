using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// TC kimlik numarası kuralı (saf, veritabanısız): 11 ASCII rakam, ilk hane 0 değil, 10. ve 11. denetim haneleri; maske
/// yalnız son iki haneyi gösterir. Örnek numaralar kuralı sağlayan uydurma değerlerdir (algoritmayla hesaplanmış).
/// </summary>
public sealed class TcKimlikNoKuraliTests
{
    [Theory]
    [InlineData("10000000146")]
    [InlineData("10000000214")]
    [InlineData("20000000046")]
    // (tekler × 7 − çiftler) negatif çıkan numara: 7 − 36 = −29, kalan 1 olmalı (C# kalanı −9 verir).
    [InlineData("19090909018")]
    [InlineData("  10000000146  ")]
    public void GecerliNumara_KabulEdilir(string numara) => Assert.True(TcKimlikNoKurali.Gecerli(numara));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    // Uzunluk: 10 ve 12 hane.
    [InlineData("1000000014")]
    [InlineData("100000001460")]
    // İlk hane 0 olamaz (denetim haneleri tutan örnek: IlkHaneSifir_DenetimHaneleriTutsaDaGecersiz).
    [InlineData("01000000090")]
    // 10. hane yanlış (doğrusu 4).
    [InlineData("10000000156")]
    // 11. hane yanlış (doğrusu 6).
    [InlineData("10000000147")]
    // Rakam olmayan karakter, aradaki boşluk ve tire.
    [InlineData("1000000014A")]
    [InlineData("100 0000 0146")]
    [InlineData("100-000-00146")]
    [InlineData("+1000000014")]
    // Arap-Hint rakamları ASCII değildir (char.IsDigit kabul ederdi).
    [InlineData("١٠٠٠٠٠٠٠١٤٦")]
    [InlineData("11111111111")]
    public void GecersizNumara_Reddedilir(string? numara) => Assert.False(TcKimlikNoKurali.Gecerli(numara));

    /// <summary>İlk hanesi 0 olan örnek gerçekten yalnız ilk hane kuralına takılır: aynı haneler başa 1 gelince geçerlidir.</summary>
    [Fact]
    public void IlkHaneSifir_DenetimHaneleriTutsaDaGecersiz()
    {
        // 0,1,0,0,0,0,0,0,0 → tekler 0, çiftler 1: 10. hane (0 − 1) mod 10 = 9; 11. hane (1 + 9) mod 10 = 0.
        Assert.False(TcKimlikNoKurali.Gecerli("01000000090"));
        // 1,1,0,0,0,0,0,0,0 → tekler 1, çiftler 1: 10. hane 6; 11. hane (2 + 6) mod 10 = 8.
        Assert.True(TcKimlikNoKurali.Gecerli("11000000068"));
    }

    [Fact]
    public void Normalize_KirparBosuYokSayar()
    {
        Assert.Equal("10000000146", TcKimlikNoKurali.Normalize(" 10000000146 "));
        Assert.Null(TcKimlikNoKurali.Normalize(null));
        Assert.Null(TcKimlikNoKurali.Normalize("  "));
    }

    [Fact]
    public void Maske_YalnizSonIkiHaneyiGosterir()
    {
        Assert.Equal("46", TcKimlikNoKurali.SonIki("10000000146"));
        Assert.Equal("46", TcKimlikNoKurali.SonIki(" 10000000146 "));
        // Geçersiz numaranın son iki hanesi alınmaz.
        Assert.Null(TcKimlikNoKurali.SonIki("10000000147"));
        Assert.Null(TcKimlikNoKurali.SonIki(null));

        var maske = TcKimlikNoKurali.Maske("46");
        Assert.Equal("*********46", maske);
        Assert.Equal(TcKimlikNoKurali.Uzunluk, maske!.Length);
        Assert.Equal("*********00", TcKimlikNoKurali.Maske("00"));
        // Kimlik kayıtlı değilse ya da saklanan değer iki rakam değilse maske yoktur (tam numara asla maskeye sızmaz).
        Assert.Null(TcKimlikNoKurali.Maske(null));
        Assert.Null(TcKimlikNoKurali.Maske(""));
        Assert.Null(TcKimlikNoKurali.Maske("4"));
        Assert.Null(TcKimlikNoKurali.Maske("4A"));
        Assert.Null(TcKimlikNoKurali.Maske("10000000146"));
    }
}
