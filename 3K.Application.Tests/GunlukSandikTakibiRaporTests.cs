using ClosedXML.Excel;
using _3K.Core.Models;
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// Günlük Sandık Takibi raporunun biçimleri (veritabanısız, R-10): PDF ve Excel aynı modelden üretilir; boş gün raporu
/// bölüm notlarıyla oluşur; 5000 satırı aşan bölümde "ilk N satır" notu yazılır, satırlar sınırda kesilir; Excel'de tarih
/// ve sayı hücreleri tipli yazılır. Sorgudan modele giden yol <see cref="GunlukSandikTakibiPostgresTests"/>'te sınanır.
/// </summary>
public sealed class GunlukSandikTakibiRaporTests
{
    private static readonly DateTime Gun = new(2026, 12, 3);

    [Fact]
    public void BolumNotu_BosBilgiSinirdaNotYokAsilincaIlkNSatir()
    {
        var sinir = GunlukSandikTakibiKurali.RaporBolumSiniri;
        Assert.Equal("Boş.", GunlukSandikTakibiService.BolumNotu(0, "Boş."));
        Assert.Null(GunlukSandikTakibiService.BolumNotu(1, "Boş."));
        Assert.Null(GunlukSandikTakibiService.BolumNotu(sinir, "Boş."));
        Assert.Equal("5.001 satırdan ilk 5.000 tanesi yazıldı; ekrandaki listeyi kullanın ya da proje seçin.",
            GunlukSandikTakibiService.BolumNotu(sinir + 1, "Boş."));
    }

    /// <summary>
    /// Uygunsuz Maddeler bölümünün ekranda karşılığı yoktur: sınır aşımında "ekrandaki listeyi kullanın" denmez, raporu proje
    /// seçerek daraltmak önerilir. Boş bölüm kendi bilgisini yazar.
    /// </summary>
    [Fact]
    public void UygunsuzBolumNotu_EkranListesiOnermezProjeyleDaraltmayiOnerir()
    {
        var sinir = GunlukSandikTakibiKurali.RaporBolumSiniri;
        Assert.Equal("Rapordaki sandıklarda uygun olmayan kontrol maddesi yok.", GunlukSandikTakibiService.UygunsuzBolumNotu(0));
        Assert.Null(GunlukSandikTakibiService.UygunsuzBolumNotu(sinir));
        var not = GunlukSandikTakibiService.UygunsuzBolumNotu(sinir + 1);
        Assert.Equal("5.001 satırdan ilk 5.000 tanesi yazıldı; proje seçerek raporu daraltın.", not);
        Assert.DoesNotContain("ekran", not);
    }

    [Fact]
    public void BosGun_ExcelBesSayfaVeBolumNotlariPdfUretilir()
    {
        var model = Model(
            Bolum(GunlukSandikTakibiService.KapananBolumu, GunlukSandikTakibiService.KapananBasliklari, [], 0, "Seçilen gün kapanan sandık yok."),
            Bolum(GunlukSandikTakibiService.OnayAlanBolumu, GunlukSandikTakibiService.OnayAlanBasliklari, [], 0, "Onay yok."),
            Bolum(GunlukSandikTakibiService.BekleyenBolumu, GunlukSandikTakibiService.BekleyenBasliklari, [], 0, "Bekleyen yok."),
            Bolum(GunlukSandikTakibiService.UygunsuzBolumu, GunlukSandikTakibiService.UygunsuzBasliklari, [], 0, "Uygunsuz yok."));

        var excel = GunlukSandikTakibiService.Excel(model);
        var pdf = GunlukSandikTakibiService.Pdf(model);

        using var wb = new XLWorkbook(new MemoryStream(excel));
        Assert.Equal(["Özet", "Kapanan Sandıklar", "Kalite Onayı Alan Sandıklar", "Kalite Onayı Bekleyen Sandıklar", "Uygunsuz Maddeler"],
            wb.Worksheets.Select(w => w.Name));
        Assert.Equal("Seçilen gün kapanan sandık yok.", wb.Worksheet("Kapanan Sandıklar").Cell(4, 1).GetString());
        Assert.Equal("Bekleyen yok.", wb.Worksheet("Kalite Onayı Bekleyen Sandıklar").Cell(4, 1).GetString());
        // Başlık satırının altında veri yok.
        Assert.True(wb.Worksheet("Kapanan Sandıklar").Cell(7, 1).IsEmpty());
        var ozet = wb.Worksheet("Özet");
        Assert.Equal("Günlük Sandık Takibi – Özet", ozet.Cell(1, 1).GetString());
        Assert.Equal("Gün: 03.12.2026 · Proje: görebildiğiniz bütün projeler", ozet.Cell(2, 1).GetString());
        Assert.Equal([0, 0, 0], Enumerable.Range(7, 3).Select(r => ozet.Cell(r, 2).GetValue<int>()));
        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
    }

    [Fact]
    public void SiniriAsanBolum_NotYazilirSatirlarTipliVeAyniIcerikIkiBicimde()
    {
        var sinir = GunlukSandikTakibiKurali.RaporBolumSiniri;
        var kapanis = Gun.AddHours(9).AddMinutes(5);
        var satirlar = Enumerable.Range(1, sinir)
            .Select(i => new object?[]
            {
                i, "PA-1", "Müşteri", i.ToString(), kapanis, "Kalite Sorumlusu", "Elle", 1, "Hayır", "Onay bekliyor",
                "0/5 uygun", null, null
            })
            .ToList();
        var model = Model(
            Bolum(GunlukSandikTakibiService.KapananBolumu, GunlukSandikTakibiService.KapananBasliklari, satirlar, sinir + 250,
                GunlukSandikTakibiService.BolumNotu(sinir + 250, "-")),
            Bolum(GunlukSandikTakibiService.OnayAlanBolumu, GunlukSandikTakibiService.OnayAlanBasliklari, [], 0, "-"),
            Bolum(GunlukSandikTakibiService.BekleyenBolumu, GunlukSandikTakibiService.BekleyenBasliklari, [], 0, "-"),
            Bolum(GunlukSandikTakibiService.UygunsuzBolumu, GunlukSandikTakibiService.UygunsuzBasliklari,
                [[1, "PA-1", "7", "Fotoğraf ve arşiv", "Fotoğraf eksik", "Kalite Sorumlusu", kapanis]], 1, null));

        var excel = GunlukSandikTakibiService.Excel(model);
        var pdf = GunlukSandikTakibiService.Pdf(model);

        using var wb = new XLWorkbook(new MemoryStream(excel));
        var sayfa = wb.Worksheet("Kapanan Sandıklar");
        Assert.Equal("5.250 satırdan ilk 5.000 tanesi yazıldı; ekrandaki listeyi kullanın ya da proje seçin.",
            sayfa.Cell(4, 1).GetString());
        Assert.Equal((6 + sinir, sinir.ToString()), (sayfa.LastRowUsed()!.RowNumber(), sayfa.Cell(6 + sinir, 4).GetString()));
        Assert.Equal((XLDataType.DateTime, kapanis), (sayfa.Cell(7, 5).DataType, sayfa.Cell(7, 5).GetDateTime()));
        Assert.Equal((XLDataType.Number, 1), (sayfa.Cell(7, 8).DataType, sayfa.Cell(7, 8).GetValue<int>()));
        // Boş hücre "-" yazılmaz (Excel'de süzgeç bozulmasın); PDF'te "-" gösterilir.
        Assert.True(sayfa.Cell(7, 12).IsEmpty());
        var uygunsuz = wb.Worksheet("Uygunsuz Maddeler");
        Assert.Equal(["1", "PA-1", "7", "Fotoğraf ve arşiv", "Fotoğraf eksik", "Kalite Sorumlusu"],
            Enumerable.Range(1, 6).Select(c => uygunsuz.Cell(7, c).GetString()));
        Assert.True(uygunsuz.Cell(4, 1).IsEmpty());
        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
    }

    private static GunlukSandikTakibiService.RaporBolumu Bolum(string baslik, string[] basliklar, List<object?[]> satirlar,
        int toplam, string? not) => new(baslik, basliklar, satirlar, toplam, not);

    private static GunlukSandikTakibiService.RaporModeli Model(params GunlukSandikTakibiService.RaporBolumu[] bolumler) =>
        new(Gun, "Proje: görebildiğiniz bütün projeler", Gun.AddHours(18), new GunlukSandikOzeti
        {
            Tarih = Gun,
            KapananSayisi = bolumler[0].Toplam,
            OnayAlanSayisi = bolumler[1].Toplam,
            BekleyenSayisi = bolumler[2].Toplam,
            OlusturmaTarihi = Gun.AddHours(18)
        }, bolumler);
}
