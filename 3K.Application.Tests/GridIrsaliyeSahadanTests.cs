using ClosedXML.Excel;
using _3K.Application.Common;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Services.GridNakliye;
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// Grid Nakliye Faz 5, veritabanısız: "irsaliyeye girebilir" miktarın tek kuralı (yeni parti, G-031 aynı partiye ek, devam
/// partileri, 3K işlemde engel, Tadilatta/sevkli sandık/saha/Grid Kapandı engelleri, kapasite, ondalık), kapasite üst
/// sınırının mevcut doğrulamayla eşdeğerliği, birim kodu eşlemesi, MAL metni, Excel satırları ve kullanıcının şablonunun
/// korunması, istek özeti. Veritabanı davranışı <see cref="GridSeferleriPostgresTests"/>.
/// </summary>
public sealed class GridIrsaliyeSahadanTests
{
    private static readonly GridIrsaliyeSatirBayraklari Serbest = new(false, false, false);

    /// <summary>İstenen 10; Grid durumu ve sayaçlar parametreyle; kendi sandığında 10 tahsisli tek içerik.</summary>
    private static (CekiSatiri Satir, IReadOnlyCollection<SandikIcerik> Icerikler) Satir(
        GridDurum grid = GridDurum.TamGeldi, decimal gridGelen = 10m, decimal trafo = 0m, decimal? sevk = null,
        GridSevkDurum sevkDurum = GridSevkDurum.SevkEdilmedi, decimal tahsis = 10m)
    {
        var satir = new CekiSatiri
        {
            Id = 1, IstenenAdet = 10m, GridDurumuId = (int)grid, GridGelenAdet = gridGelen, TrafoSevkAdet = trafo,
            GridSevkMiktari = sevk, GridSevkDurumuId = (int)sevkDurum,
            AktifGridSevkKarsilananMiktari = sevk.HasValue ? 0m : null, AktifGridSevkPartisiErkenSonuclandirildiMi = sevk.HasValue ? false : null
        };
        return (satir, [new SandikIcerik { Id = 1, CekiSatiriId = 1, TahsisMiktari = tahsis }]);
    }

    private static GridIrsaliyeGirebilir Hesapla((CekiSatiri Satir, IReadOnlyCollection<SandikIcerik> Icerikler) x, GridIrsaliyeSatirBayraklari? b = null) =>
        GridIrsaliyeGirebilirKurali.Hesapla(x.Satir, b ?? Serbest, x.Icerikler);

    [Fact]
    public void Girebilir_YeniVeAyniPartiyeEk_GriddeBekleyenleAyni_MutlakMiktarG031()
    {
        // Yeni sevk: Grid'e gelen 10, yolda yok → 10; tekil komuta giden mutlak = eklenen.
        var yeni = Hesapla(Satir());
        Assert.Equal((10m, (string?)null, GridIrsaliyeSevkTuru.AyniPartiyeEk, 0m, 7m), (yeni.Miktar, yeni.Engel, yeni.Tur, yeni.MevcutPartiMiktari, yeni.MutlakSevkMiktari(7m)));

        // Açık parti 6 yolda, 3K işlem yok: aynı partiye 4 eklenebilir, mutlak 6 + 4 = 10 (G-031; toplanmaz, üzerine yazılır).
        var (satir, icerikler) = Satir(sevk: 6m, sevkDurum: GridSevkDurum.SevkEdildi);
        var ek = GridIrsaliyeGirebilirKurali.Hesapla(satir, Serbest, icerikler);
        Assert.Equal((4m, GridIrsaliyeSevkTuru.AyniPartiyeEk, 6m, 10m), (ek.Miktar, ek.Tur, ek.MevcutPartiMiktari, ek.MutlakSevkMiktari(4m)));
        // Veritabanı ölçeği (6,0000) mutlak miktara taşınmaz: hareket açıklaması ekrandan girilen tekil sevkle aynı ("10").
        Assert.Equal("10", new GridIrsaliyeGirebilir(4m, null, GridIrsaliyeSevkTuru.AyniPartiyeEk, 6.0000m).MutlakSevkMiktari(4.00m)
            .ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("2.5", new GridIrsaliyeGirebilir(4m, null, GridIrsaliyeSevkTuru.DevamPartisi, 0m).MutlakSevkMiktari(2.5000m)
            .ToString(System.Globalization.CultureInfo.InvariantCulture));
        // Girebilir = Grid Sahası'ndaki "Grid'de bekleyen".
        Assert.Equal(GridSahaBekleyenKurali.BekleyenMiktar(satir), ek.Miktar);

        // Hepsi yolda: girebilir 0, engel yok (girecek miktar yok).
        var dolu = Hesapla(Satir(sevk: 10m, sevkDurum: GridSevkDurum.SevkEdildi));
        Assert.Equal((0m, (string?)null, GridIrsaliyeSevkTuru.Yok), (dolu.Miktar, dolu.Engel, dolu.Tur));

        // Eksik Geldi 6: girebilir 6; Trafo Sevk (trafo 3, Grid'e gelen 7): 7.
        Assert.Equal(6m, Hesapla(Satir(GridDurum.EksikGeldi, 6m)).Miktar);
        Assert.Equal(7m, Hesapla(Satir(GridDurum.TrafoSevk, 7m, trafo: 3m)).Miktar);
        // Ondalık: Eksik Geldi 2,5 ve yolda 1,25 → 1,25.
        Assert.Equal(1.25m, Hesapla(Satir(GridDurum.EksikGeldi, 2.5m, sevk: 1.25m, sevkDurum: GridSevkDurum.SevkEdildi)).Miktar);
    }

    [Fact]
    public void Girebilir_DevamPartileri_3KIslemdeEngel()
    {
        // Parçalı devam: ilk parti 6 tamamen teslim alındı (3K Tam Geldi); kalan 4 yeni partiyle.
        var (parcali, icerikler) = Satir(sevk: 6m, sevkDurum: GridSevkDurum.SevkEdildi);
        parcali.AktifGridSevkKarsilananMiktari = 6m;
        parcali.GelenMiktar = 6m;
        parcali.UcKDurumuId = (int)UcKDurum.TamGeldi;
        var devam = GridIrsaliyeGirebilirKurali.Hesapla(parcali, Serbest, icerikler);
        Assert.Equal((4m, GridIrsaliyeSevkTuru.DevamPartisi, 3m), (devam.Miktar, devam.Tur, devam.MutlakSevkMiktari(3m)));

        // Yeniden sevk: 3K Eksik Geldi 7 (parti erken sonuçlandı), borç 3.
        var (yeniden, i2) = Satir(sevk: 10m, sevkDurum: GridSevkDurum.YenidenSevkGerekli);
        yeniden.AktifGridSevkKarsilananMiktari = 7m;
        yeniden.AktifGridSevkPartisiErkenSonuclandirildiMi = true;
        yeniden.GelenMiktar = 7m;
        yeniden.UcKDurumuId = (int)UcKDurum.EksikGeldi;
        yeniden.YenidenSevkGerekliAdet = 3m;
        Assert.Equal((3m, GridIrsaliyeSevkTuru.DevamPartisi), (GridIrsaliyeGirebilirKurali.Hesapla(yeniden, Serbest, i2).Miktar, GridIrsaliyeGirebilirKurali.Hesapla(yeniden, Serbest, i2).Tur));

        // 3K işlemi başlamış, parti açık (teslim sürüyor): "Önceki sevk 3K'da işlemde".
        var (islemde, i3) = Satir(sevk: 10m, sevkDurum: GridSevkDurum.SevkEdildi);
        islemde.AktifGridSevkKarsilananMiktari = 4m;
        islemde.GelenMiktar = 4m;
        islemde.UcKDurumuId = (int)UcKDurum.EksikGeldi;
        var engel = GridIrsaliyeGirebilirKurali.Hesapla(islemde, Serbest, i3);
        Assert.Equal((0m, GridIrsaliyeGirebilirKurali.UcKIslemdeMesaji), (engel.Miktar, engel.Engel));

        // 3K tamamen karşıladı, devam yok: yeni parti açılamaz.
        var (bitti, i4) = Satir(sevk: 10m, sevkDurum: GridSevkDurum.SevkEdildi);
        bitti.AktifGridSevkKarsilananMiktari = 10m;
        bitti.GelenMiktar = 10m;
        bitti.UcKDurumuId = (int)UcKDurum.TamGeldi;
        Assert.Equal(GridIrsaliyeGirebilirKurali.UcKIslemYapilmisMesaji, GridIrsaliyeGirebilirKurali.Hesapla(bitti, Serbest, i4).Engel);
    }

    /// <summary>
    /// İrsaliye Grid'e gelen adedi ve Trafo payını asla değiştirmez: tekil komutun yeniden yazacağı değer satırınkinden
    /// farklıysa (revizyon sonrası Tam Geldi'de gelen ≠ istenen, Trafo payı) engel. Eksik tamamlama devamı Grid'e geleni
    /// yükselttiği için engel; diğer devamlarda girebilir = min(devam üst sınırı, Grid'de bekleyen).
    /// </summary>
    [Fact]
    public void Girebilir_GrideGeleniDegistirmez_DevamGriddeBekleyenleSinirli()
    {
        foreach (var istenen in new[] { 15m, 8m })
        {
            var (revize, i1) = Satir();
            revize.IstenenAdet = istenen;
            Assert.Equal(GridIrsaliyeGirebilirKurali.MiktarUyumsuzMesaji, GridIrsaliyeGirebilirKurali.Hesapla(revize, Serbest, i1).Engel);
        }
        Assert.Equal(GridIrsaliyeGirebilirKurali.MiktarUyumsuzMesaji, Hesapla(Satir(trafo: 1m)).Engel);
        Assert.Equal(GridIrsaliyeGirebilirKurali.MiktarUyumsuzMesaji, Hesapla(Satir(GridDurum.EksikGeldi, 6m, trafo: 2m)).Engel);
        Assert.Null(Hesapla(Satir(GridDurum.TrafoSevk, 7m, trafo: 3m)).Engel);

        // Eksik tamamlama: Eksik Geldi 6, parti 6 tamamen teslim alındı.
        var (eksik, i2) = Satir(GridDurum.EksikGeldi, 6m, sevk: 6m, sevkDurum: GridSevkDurum.SevkEdildi);
        eksik.AktifGridSevkKarsilananMiktari = 6m;
        eksik.GelenMiktar = 6m;
        eksik.UcKDurumuId = (int)UcKDurum.TamGeldi;
        Assert.Equal(GridIrsaliyeGirebilirKurali.EksikTamamlamaMesaji, GridIrsaliyeGirebilirKurali.Hesapla(eksik, Serbest, i2).Engel);

        // Transfer telafisi: üst sınır 3 (verilen), Grid'de bekleyen 0 → girebilir 0, gerekçesi "Grid'de bekleyen yok".
        var (kaynak, i3) = Satir(sevk: 10m, sevkDurum: GridSevkDurum.SevkEdildi);
        kaynak.AktifGridSevkKarsilananMiktari = 10m;
        kaynak.GelenMiktar = 10m;
        kaynak.ProjeGonderilen = 3m;
        kaynak.UcKDurumuId = (int)UcKDurum.TamGeldi;
        Assert.Equal(GridUcKDevamSevkTipi.ProjeTransferTelafi, GridUcKSevkPartisiKurali.DevamSevkiniDegerlendir(kaynak).Tip);
        var transfer = GridIrsaliyeGirebilirKurali.Hesapla(kaynak, Serbest, i3);
        Assert.Equal((0m, GridIrsaliyeGirebilirKurali.GriddeBekleyenYokMesaji), (transfer.Miktar, transfer.Engel));
        Assert.Equal(GridIrsaliyeGirebilirKurali.GriddeBekleyenYokMesaji, GridIrsaliyeGirebilirKurali.MiktarEngeli(transfer, 3m));
    }

    [Fact]
    public void Girebilir_KilitVeDurumEngelleri_TekilSevkSirasiyla_Kapasite()
    {
        Assert.Equal(GridIrsaliyeGirebilirKurali.TadilattaMesaji, Hesapla(Satir(), new(true, false, false)).Engel);
        Assert.Equal(GridIrsaliyeGirebilirKurali.SevkliSandikMesaji, Hesapla(Satir(), new(true, true, false)).Engel);
        Assert.Equal(GridIrsaliyeGirebilirKurali.SahayaAktarildiMesaji, Hesapla(Satir(), new(true, true, true)).Engel);
        foreach (var durum in new[] { GridDurum.GridKapandi, GridDurum.Iptal, GridDurum.Bekliyor, GridDurum.Gelmedi })
            Assert.Equal(GridIrsaliyeGirebilirKurali.GridDurumuMesaji, Hesapla(Satir(durum)).Engel);
        // Eksik Geldi gelen miktarı çekiyle uyumsuz (≥ istenen): tekil komut reddeder, engel önceden söylenir.
        Assert.Equal(GridIrsaliyeGirebilirKurali.MiktarUyumsuzMesaji, Hesapla(Satir(GridDurum.EksikGeldi, 10m)).Engel);
        // Kapasite (G-028): tahsis 7 → en çok 7; iki boş tahsis (kapasite 0) → engel.
        Assert.Equal(7m, Hesapla(Satir(tahsis: 7m)).Miktar);
        var (satir, _) = Satir();
        Assert.Equal(GridIrsaliyeGirebilirKurali.KapasiteMesaji, GridIrsaliyeGirebilirKurali.Hesapla(satir, Serbest,
            [new SandikIcerik { Id = 1, CekiSatiriId = 1 }, new SandikIcerik { Id = 2, CekiSatiriId = 1 }]).Engel);

        // Komut doğrulaması aynı sonucu kullanır.
        var girebilir = Hesapla(Satir());
        Assert.Null(GridIrsaliyeGirebilirKurali.MiktarEngeli(girebilir, 10m));
        Assert.Equal(GridIrsaliyeGirebilirKurali.FazlaMiktarMesaji(10m), GridIrsaliyeGirebilirKurali.MiktarEngeli(girebilir, 10.0001m));
        Assert.Equal("Miktar, irsaliyeye girebilir miktarı (2,5) aşıyor.", GridIrsaliyeGirebilirKurali.FazlaMiktarMesaji(2.5m));
    }

    /// <summary>Kapasite üst sınırı mevcut G-028 doğrulamasıyla eşdeğerdir: sınırda geçer, üstünde reddedilir.</summary>
    [Fact]
    public void KapasiteUstSiniri_MevcutDogrulamaylaEsdeger()
    {
        var rastgele = new Random(20261203);
        for (var i = 0; i < 500; i++)
        {
            var satir = new CekiSatiri
            {
                Id = 1, IstenenAdet = rastgele.Next(1, 20), GelenMiktar = rastgele.Next(0, 10), StokKarsilanan = rastgele.Next(0, 3),
                ProjeGonderilen = rastgele.Next(0, 2), TrafoSevkAdet = rastgele.Next(0, 3)
            };
            IReadOnlyCollection<SandikIcerik> icerikler = Enumerable.Range(0, rastgele.Next(1, 3))
                .Select(j => new SandikIcerik { Id = j + 1, TahsisMiktari = rastgele.Next(0, 12), KonulanAdet = rastgele.Next(0, 5) }).ToList();
            var ust = GridUcKSevkPartisiKurali.YeniSevkTahsisUstSiniri(satir, icerikler);
            if (ust is { } sinir)
            {
                if (sinir > 0m)
                    Assert.True(GridUcKSevkPartisiKurali.YeniSevkTahsisKapasitesiniDogrula(satir, icerikler, sinir).IsSuccess);
                Assert.False(GridUcKSevkPartisiKurali.YeniSevkTahsisKapasitesiniDogrula(satir, icerikler, sinir + 0.0001m).IsSuccess);
            }
            else
            {
                Assert.True(GridUcKSevkPartisiKurali.YeniSevkTahsisKapasitesiniDogrula(satir, icerikler, 1_000m).IsSuccess);
            }
        }
    }

    [Fact]
    public void BirimKodu_MalMetni_SatirlarBirlesirVeSiralanir_DosyaAdi()
    {
        Assert.Equal(
            [("C62", true), ("SET", true), ("MTR", true), ("KGM", true), ("LTR", true), ("11", true), ("PA", true), ("26", true), ("MTK", true), ("MTQ", true)],
            Enum.GetValues<Birim>().Select(b => GridIrsaliyeExcelKurali.BirimKodu((int)b)));
        // Bilinmeyen birim isteği bozmaz: adet kodu, bilinmiyor işaretli (çağıran uyarı loglar).
        Assert.Equal(("C62", false), GridIrsaliyeExcelKurali.BirimKodu(99));

        Assert.Equal("PA519-12 DEPO", GridIrsaliyeExcelKurali.Mal("PA519-12", "DEPO\n\\STORAGE"));
        Assert.Equal("PA519-12 BGV BORUSU", GridIrsaliyeExcelKurali.Mal(" PA519-12 ", "  BGV BORUSU  "));
        Assert.Equal("PA519-12", GridIrsaliyeExcelKurali.Mal("PA519-12", null));

        var satirlar = GridIrsaliyeExcelKurali.Satirlar(
        [
            new(5, 11, "PA-502", "1", 1, "Röle", (int)Birim.Adet, 2m),
            new(1, 10, "PA-500", "10", 3, "Kablo\n\\Cable", (int)Birim.Metre, 2.5m),
            new(2, 12, "PA-500", "2", 9, "Takım", (int)Birim.Takim, 1m),
            new(3, 10, "PA-500", "10", 3, "Kablo", (int)Birim.Metre, 1.5m),
            new(4, null, "PA-500", "2", null, "Silinmiş satır", 99, 1m)
        ]);
        Assert.Equal(
            [(1, "PA-500 Takım", 1m, "11"), (2, "PA-500 Silinmiş satır", 1m, "C62"), (3, "PA-500 Kablo", 4m, "MTR"), (4, "PA-502 Röle", 2m, "C62")],
            satirlar.Select(s => (s.SiraNo, s.Mal, s.Miktar, s.BirimKodu)));
        Assert.False(satirlar[1].BirimBilinen);

        var an = new DateTime(2026, 12, 3, 14, 5, 9);
        Assert.Equal("Irsaliye_Kalemleri_IRS-2026-000007_20261203_140509.xlsx", GridIrsaliyeExcelKurali.DosyaAdi("IRS-2026-000007", null, an));
        Assert.Equal("Irsaliye_Kalemleri_IRS-2026-000007_Rev2_20261203_140509.xlsx", GridIrsaliyeExcelKurali.DosyaAdi("IRS-2026-000007", 2, an));
    }

    /// <summary>
    /// Kullanıcının "İrsaliye Kalem Ekleme" şablonu korunur: sayfalar (gizli GIZLI_ALAN dahil), başlıklar, birim kodu
    /// listesi, sütun genişlikleri ve veri doğrulamaları aynıdır; yalnız KALEMLER'in örnek satırları temizlenip doldurulur.
    /// </summary>
    [Fact]
    public void IrsaliyeExcel_SablonKorunur_KalemlerYazilir()
    {
        using var sablon = new XLWorkbook(typeof(GridSeferRaporDosyaService).Assembly.GetManifestResourceStream(
            "_3K.Infrastructure.Resources.Irsaliye.IrsaliyeKalemEkleme.xlsx")!);
        var veri = new GridIrsaliyeExcelVerisi("IRS-2026-000001", null,
        [
            new(1, "PA-500 Kablo", 4m, "MTR", true),
            new(2, "PA-500 Takım", 1m, "11", true),
            new(3, "PA-502 Röle", 2.5m, "C62", true)
        ]);
        using var kitap = new XLWorkbook(new MemoryStream(new GridSeferRaporDosyaService().IrsaliyeKalemleriExcel(veri)));

        Assert.Equal(sablon.Worksheets.Select(w => (w.Name, w.Visibility)), kitap.Worksheets.Select(w => (w.Name, w.Visibility)));
        Assert.Equal(XLWorksheetVisibility.Hidden, kitap.Worksheet("GIZLI_ALAN").Visibility);
        var kalemler = kitap.Worksheet(GridSeferRaporDosyaService.IrsaliyeKalemSayfasi);
        Assert.Equal(GridIrsaliyeExcelKurali.Basliklar, Enumerable.Range(1, 5).Select(c => kalemler.Cell(1, c).GetString()));
        Assert.Equal(
            [(1, "PA-500 Kablo", 4m, "MTR", 0m), (2, "PA-500 Takım", 1m, "11", 0m), (3, "PA-502 Röle", 2.5m, "C62", 0m)],
            Enumerable.Range(2, 3).Select(r => (kalemler.Cell(r, 1).GetValue<int>(), kalemler.Cell(r, 2).GetString(),
                kalemler.Cell(r, 3).GetValue<decimal>(), kalemler.Cell(r, 4).GetString(), kalemler.Cell(r, 5).GetValue<decimal>())));
        // Miktar sayı hücresidir; sayısal birim kodu (Takım 11) listedeki gibi sayıdır.
        Assert.Equal((XLDataType.Number, XLDataType.Number, XLDataType.Text), (kalemler.Cell(2, 3).DataType, kalemler.Cell(3, 4).DataType, kalemler.Cell(2, 4).DataType));
        // Şablonun örnek satırlarından kalan yok.
        Assert.True(kalemler.Row(5).Cells(1, 5).All(c => c.IsEmpty()));
        Assert.DoesNotContain("PA519-12", string.Join("|", kalemler.CellsUsed().Select(c => c.GetString())));
        // Sütun genişlikleri ve veri doğrulamaları korunur.
        var sablonKalem = sablon.Worksheet(GridSeferRaporDosyaService.IrsaliyeKalemSayfasi);
        Assert.Equal(Enumerable.Range(1, 6).Select(c => sablonKalem.Column(c).Width), Enumerable.Range(1, 6).Select(c => kalemler.Column(c).Width));
        Assert.Equal(sablonKalem.DataValidations.Count(), kalemler.DataValidations.Count());
        Assert.True(kalemler.DataValidations.Count() >= 2);
        // Kişisel meta veri yok: yazar ve son değiştiren "3K", yönetici ve kuruluş boş, özel özellik yok; şablonda da (gömülü
        // kaynak) kişi adı, kayıt klasörü yolu, son yazdırma anı ve yazıcı ayarı yoktur.
        Assert.Equal(("3K", "3K", ""), (kitap.Properties.Author, kitap.Properties.LastModifiedBy, kitap.Properties.Company ?? ""));
        foreach (var paket in new[] { new GridSeferRaporDosyaService().IrsaliyeKalemleriExcel(veri), SablonBaytlari() })
        {
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(paket));
            string Parca(string ad) => new StreamReader(zip.GetEntry(ad)!.Open()).ReadToEnd();
            var core = System.Xml.Linq.XDocument.Parse(Parca("docProps/core.xml"));
            Assert.All(core.Root!.Elements().Where(e => e.Name.LocalName is "creator" or "lastModifiedBy"), e => Assert.Equal("3K", e.Value));
            Assert.DoesNotContain(core.Root.Elements(), e => e.Name.LocalName == "lastPrinted");
            var app = System.Xml.Linq.XDocument.Parse(Parca("docProps/app.xml"));
            Assert.All(app.Root!.Elements().Where(e => e.Name.LocalName is "Manager" or "Company"), e => Assert.Equal("", e.Value));
            // Özel özellikler (custom.xml) ya hiç yoktur ya da boştur: kişi adı ve e-posta taşıyamaz.
            if (zip.GetEntry("docProps/custom.xml") is not null)
            {
                var ozel = System.Xml.Linq.XDocument.Parse(Parca("docProps/custom.xml"));
                Assert.Empty(ozel.Root!.Elements());
            }
            Assert.DoesNotContain("absPath", Parca("xl/workbook.xml"));
            Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("printerSettings", StringComparison.OrdinalIgnoreCase));
        }
        // Birim kodu listesi aynen kalır.
        var sablonBirim = sablon.Worksheet("BIRIM_KODLARI");
        var birim = kitap.Worksheet("BIRIM_KODLARI");
        Assert.Equal(sablonBirim.CellsUsed().Select(c => (c.Address.ToString(), c.GetString())), birim.CellsUsed().Select(c => (c.Address.ToString(), c.GetString())));
    }

    /// <summary>
    /// Uzlaştırıcının yeniden deneme süzgeci: kilit bekleme sınırı (55P03) kilit komutunda doğrudan, kaydetmede
    /// DbUpdateException içine sarılı gelir; ikisi de yakalanır, başka hata yeniden denenmez.
    /// </summary>
    [Fact]
    public void UzlastiriciKilitBeklemesi_DogrudanVeDbUpdateExceptionIcinde_YakalanirBaskaHataDegil()
    {
        var kilit = new Npgsql.PostgresException("lock timeout", "ERROR", "ERROR", Npgsql.PostgresErrorCodes.LockNotAvailable);
        var baska = new Npgsql.PostgresException("serialize", "ERROR", "ERROR", Npgsql.PostgresErrorCodes.SerializationFailure);
        Assert.True(GridSevkKaydiUzlastirici.KilitBeklemesiAsildi(kilit));
        Assert.True(GridSevkKaydiUzlastirici.KilitBeklemesiAsildi(new Microsoft.EntityFrameworkCore.DbUpdateException("kaydet", kilit)));
        Assert.False(GridSevkKaydiUzlastirici.KilitBeklemesiAsildi(baska));
        Assert.False(GridSevkKaydiUzlastirici.KilitBeklemesiAsildi(new Microsoft.EntityFrameworkCore.DbUpdateException("kaydet", baska)));
        Assert.False(GridSevkKaydiUzlastirici.KilitBeklemesiAsildi(new InvalidOperationException("x", kilit)));
    }

    private static byte[] SablonBaytlari()
    {
        using var akis = typeof(GridSeferRaporDosyaService).Assembly.GetManifestResourceStream(
            "_3K.Infrastructure.Resources.Irsaliye.IrsaliyeKalemEkleme.xlsx")!;
        using var bellek = new MemoryStream();
        akis.CopyTo(bellek);
        return bellek.ToArray();
    }

    [Fact]
    public void IstekOzeti_SiraBagimsiz_GovdeDegisinceDegisir_SecimHatasi()
    {
        GridIrsaliyeOlusturCommand Komut(params GridIrsaliyeKalemi[] kalemler) =>
            new() { IslemAnahtari = Guid.NewGuid(), AracId = 1, SoforId = 2, Kalemler = [.. kalemler], KayitIdler = [9, 4] };
        var a = GridIrsaliyeCommandHandlers.IstekHash(Komut(new(1, 2m), new(3, 1.5m)));
        Assert.Equal(a, GridIrsaliyeCommandHandlers.IstekHash(Komut(new(3, 1.50m), new(1, 2m))));
        Assert.NotEqual(a, GridIrsaliyeCommandHandlers.IstekHash(Komut(new(1, 2m), new(3, 1.6m))));
        Assert.Equal(64, a.Length);

        Assert.Equal(GridIrsaliyeKurali.IslemAnahtariMesaji, GridIrsaliyeCommandHandlers.SecimHatasi(Guid.Empty, [new(1, 1m)], []));
        Assert.Equal(GridIrsaliyeKurali.SecimMesaji, GridIrsaliyeCommandHandlers.SecimHatasi(Guid.NewGuid(), [], []));
        Assert.Equal(GridIrsaliyeKurali.SecimMesaji, GridIrsaliyeCommandHandlers.SecimHatasi(Guid.NewGuid(), null, [1]));
        Assert.Null(GridIrsaliyeCommandHandlers.SecimHatasi(Guid.NewGuid(), [], [1]));
    }

    /// <summary>
    /// GN-43: irsaliyesiz kaydın bir kısmı seçilince gönderilmeyen kısım geri alınır; bu yalnız 3K'nın dokunmadığı, Grid'e
    /// geleni tekil komutla yeniden yazılabilen ve geri alındıktan sonra yolda pozitif miktar kalan açık partide olur.
    /// Engeller tekil sevkle aynı sırayla söylenir.
    /// </summary>
    [Fact]
    public void KismiGeriAlma_YalnizDokunulmamisAcikPartide_EngellerTekilSevkSirasiyla()
    {
        static CekiSatiri Yolda(GridDurum grid = GridDurum.TamGeldi, decimal gridGelen = 10m, decimal trafo = 0m, decimal sevk = 5m) =>
            Satir(grid, gridGelen, trafo, sevk, GridSevkDurum.SevkEdildi).Satir;

        // Uygun: Tam Geldi, Eksik Geldi ve Trafo Sevk satırlarında yoldaki 5'in 2'si geri alınabilir.
        Assert.Null(GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Yolda(), Serbest, 2m));
        Assert.Null(GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Yolda(GridDurum.EksikGeldi, 6m), Serbest, 2m));
        Assert.Null(GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Yolda(GridDurum.TrafoSevk, 7m, trafo: 3m), Serbest, 0.0001m));

        // Yolda pozitif miktar kalmalı; geri alınan pozitif; parti açık (Sevk Edildi).
        Assert.Equal(GridIrsaliyeKurali.KismiPartiUyusmuyorMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Yolda(), Serbest, 5m));
        Assert.Equal(GridIrsaliyeKurali.KismiPartiUyusmuyorMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Yolda(), Serbest, 0m));
        Assert.Equal(GridIrsaliyeKurali.KismiPartiUyusmuyorMesaji,
            GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Satir(sevk: 5m).Satir, Serbest, 2m));

        // 3K işlemi başlamış ya da devam partisi: 3K kilidi (G-036) — kaydın tamamı seçilmeli.
        var islemde = Yolda();
        islemde.AktifGridSevkKarsilananMiktari = 2m;
        islemde.GelenMiktar = 2m;
        islemde.UcKDurumuId = (int)UcKDurum.EksikGeldi;
        Assert.Equal(GridIrsaliyeKurali.KismiUcKIslemMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(islemde, Serbest, 1m));
        var devam = Yolda(sevk: 6m);
        devam.AktifGridSevkKarsilananMiktari = 6m;
        devam.GelenMiktar = 6m;
        devam.UcKDurumuId = (int)UcKDurum.TamGeldi;
        Assert.True(GridUcKSevkPartisiKurali.DevamSevkiniDegerlendir(devam).YeniPartiMi);
        Assert.Equal(GridIrsaliyeKurali.KismiUcKIslemMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(devam, Serbest, 1m));

        // Kilit ve durum engelleri: saha → sevkli sandık → Grid durumu → 3K → Tadilatta → Grid'e gelen uyumu.
        Assert.Equal(GridIrsaliyeGirebilirKurali.SahayaAktarildiMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(islemde, new(true, true, true), 1m));
        Assert.Equal(GridIrsaliyeGirebilirKurali.SevkliSandikMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Yolda(), new(true, true, false), 1m));
        Assert.Equal(GridIrsaliyeKurali.KismiUcKIslemMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(islemde, new(true, false, false), 1m));
        Assert.Equal(GridIrsaliyeGirebilirKurali.TadilattaMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Yolda(), new(true, false, false), 1m));
        foreach (var durum in new[] { GridDurum.GridKapandi, GridDurum.Iptal, GridDurum.Bekliyor, GridDurum.Gelmedi })
            Assert.Equal(GridIrsaliyeGirebilirKurali.GridDurumuMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Yolda(durum), Serbest, 1m));
        var revize = Yolda();
        revize.IstenenAdet = 15m;
        Assert.Equal(GridIrsaliyeGirebilirKurali.MiktarUyumsuzMesaji, GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(revize, Serbest, 1m));
        Assert.Equal(GridIrsaliyeGirebilirKurali.MiktarUyumsuzMesaji,
            GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(Yolda(GridDurum.EksikGeldi, 6m, trafo: 2m), Serbest, 1m));
    }

    /// <summary>
    /// Miktarlı kayıt seçimi (<c>kayitlar</c>) eski miktarsız seçimle (<c>kayitIdler</c>) birleşik sayılır: sınır ve
    /// tekrarsızlık ikisine birlikte uygulanır; miktar 0'dan büyük ve en çok 4 ondalık. Kayıt miktarını aşma komutta (409).
    /// </summary>
    [Fact]
    public void KayitSecimi_MiktarliVeMiktarsizBirlesik_SinirTekrarMiktar()
    {
        var anahtar = Guid.NewGuid();
        Assert.Null(GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [], [], [new(4, 3m)]));
        Assert.Null(GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [new(1, 1m)], [9], [new(4, 1.0001m)]));
        Assert.Equal(GridIrsaliyeKurali.SecimMesaji, GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [new(1, 1m)], [], null));
        Assert.Equal(GridIrsaliyeKurali.SecimMesaji, GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [new(1, 1m)], [], [null!]));
        Assert.Equal(GridIrsaliyeKurali.SecimMesaji, GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [], [], [new(0, 1m)]));
        Assert.Equal(GridIrsaliyeKurali.TekrarliKayitMesaji, GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [], [4], [new(4, 1m)]));
        Assert.Equal(GridIrsaliyeKurali.TekrarliKayitMesaji, GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [], [], [new(4, 1m), new(4, 2m)]));
        foreach (var miktar in new[] { 0m, -1m, 1.00001m })
            Assert.Equal(GridIrsaliyeKurali.KayitMiktarMesaji, GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [], [], [new(4, miktar)]));

        // Kayıt sınırı birleşime uygulanır: sınır kadar miktarsız + 1 miktarlı kayıt reddedilir.
        var sinir = Enumerable.Range(1, GridIrsaliyeKurali.KayitEnFazla).ToList();
        Assert.Null(GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [], sinir, []));
        Assert.Equal(GridIrsaliyeKurali.SecimMesaji,
            GridIrsaliyeCommandHandlers.SecimHatasi(anahtar, [], sinir, [new(GridIrsaliyeKurali.KayitEnFazla + 1, 1m)]));

        // Yetki ve kilit için kimlik listesi: ikisinin birleşimi, boş/null hoşgörülü.
        Assert.Equal([9, 4, 7], GridIrsaliyeKurali.KayitIdleri([9], [new(4, 1m), null, new(7, 2m)]));
        Assert.Empty(GridIrsaliyeKurali.KayitIdleri(null, null));
    }

    /// <summary>
    /// Tekrar anahtarı (GN-41) miktarlı kayıtları da özetler: miktarlı kayıt yoksa özet eski gövdeninkiyle birebir aynıdır
    /// (canlıdaki tekrarlar bozulmaz); miktar değişince farklı, sıra ve ondalık yazımı bağımsız.
    /// </summary>
    [Fact]
    public void IstekOzeti_MiktarliKayitlar_EskiGovdeyleUyumlu_MiktarDegisinceDegisir()
    {
        static string EskiOzet(string metin) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(metin)));
        GridIrsaliyeOlusturCommand Olustur(params GridIrsaliyeKayitSecimi[] kayitlar) =>
            new() { IslemAnahtari = Guid.NewGuid(), AracId = 1, SoforId = 2, Kalemler = [new(3, 1.5m), new(1, 2m)], KayitIdler = [9, 4], Kayitlar = [.. kayitlar] };
        GridIrsaliyeyeEkleCommand Ekle(params GridIrsaliyeKayitSecimi[] kayitlar) =>
            new() { IslemAnahtari = Guid.NewGuid(), Id = 5, Version = 7, Kalemler = [new(1, 2m)], KayitIdler = [4], Kayitlar = [.. kayitlar] };

        Assert.Equal(EskiOzet("olustur-v1|1|2||1:2;3:1.5|4,9"), GridIrsaliyeCommandHandlers.IstekHash(Olustur()));
        Assert.Equal(EskiOzet("ekle-v1|5|7|1:2|4"), GridIrsaliyeCommandHandlers.IstekHash(Ekle()));

        var kismi = GridIrsaliyeCommandHandlers.IstekHash(Olustur(new(12, 3m), new(11, 0.5m)));
        Assert.NotEqual(GridIrsaliyeCommandHandlers.IstekHash(Olustur()), kismi);
        Assert.Equal(kismi, GridIrsaliyeCommandHandlers.IstekHash(Olustur(new(11, 0.50m), new(12, 3.0000m))));
        Assert.NotEqual(kismi, GridIrsaliyeCommandHandlers.IstekHash(Olustur(new(12, 2m), new(11, 0.5m))));
        Assert.NotEqual(GridIrsaliyeCommandHandlers.IstekHash(Ekle()), GridIrsaliyeCommandHandlers.IstekHash(Ekle(new GridIrsaliyeKayitSecimi(8, 1m))));
    }
}
