using System.Globalization;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Infrastructure.Services.Raporlar;

/// <summary>
/// Grid sefer belgeleri (Grid Nakliye Faz 3): irsaliye (A4 dikey, şoförün TC kimlik numarasıyla), sefer raporu (TC'siz)
/// ve dönem raporu (PDF özet, Excel döküm); Faz 5'ten beri irsaliye kalemleri Excel'i (kullanıcının şablonuyla). Hücre metinleri Core modelinden (<see cref="GridSeferBelgeKalemi"/>,
/// <see cref="GridSeferBelgeKurali"/>) olduğu gibi yazılır; enum adı yazılmaz (<see cref="GridSeferEtiketleri"/>). Görünüm
/// sevkiyat raporlarıyla aynı mavi başlık ve tablo stilindedir.
/// </summary>
public sealed class GridSeferRaporDosyaService : IGridSeferRaporDosyaService
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private const string Mavi = "#1565C0";
    private const string AcikMavi = "#E3F2FD";
    private const string Zebra = "#F8FAFE";
    private const string Kenar = "#D9E2EC";
    private const string Gri = "#64748B";
    private const string Turuncu = "#B45309";

    /// <summary>İrsaliye kalem tablosunun başlıkları (<see cref="GridSeferBelgeKalemi.IrsaliyeHucreleri"/> ile aynı sırada).</summary>
    public static readonly string[] IrsaliyeBasliklari = ["#", "BARKOD", "ÜRÜN AÇIKLAMASI", "SANDIK NO", "MİKTAR", "BİRİM"];

    /// <summary>Sefer raporu kalem tablosunun başlıkları (<see cref="GridSeferBelgeKalemi.RaporHucreleri"/> ile aynı sırada).</summary>
    public static readonly string[] RaporBasliklari =
        [.. IrsaliyeBasliklari, "TESLİM ALINAN", "DURUM", "SEVK EDEN", "SEVK TARİHİ"];

    public static readonly string[] SeferlerBasliklari =
    [
        "Sefer no", "İrsaliye no", "Rev.", "Durum", "Plaka", "Şoför", "Oluşturma", "Çıkış", "Proje sayısı", "Kalem sayısı",
        "Toplam miktar", "Teslim alınan", "Yolda kalem"
    ];

    public static readonly string[] AraclarBasliklari =
        ["Plaka", "Sefer sayısı", "Kalem sayısı", "Toplam miktar", "Teslim alınan", "İlk sefer", "Son sefer"];

    public static readonly string[] SoforlerBasliklari =
        ["Şoför", "Sefer sayısı", "Kalem sayısı", "Toplam miktar", "Teslim alınan", "İlk sefer", "Son sefer"];

    public static readonly string[] ProjelerBasliklari =
    [
        "Proje no", "Müşteri", "Sefer (irsaliye) sayısı", "Kalem sayısı", "Toplam miktar", "Teslim alınan", "İlk sevk", "Son sevk"
    ];

    public static readonly string[] KalemlerBasliklari =
    [
        "Sefer no", "İrsaliye no", "Rev.", "Proje no", "Barkod", "Ürün", "Sandık", "Parti", "Miktar", "Birim", "Teslim alınan",
        "3K teslim durumu", "Sonradan eklendi", "Eklendiği rev.", "Sevk eden", "Sevk tarihi"
    ];

    /// <summary>İrsaliye kalemleri şablonunun gömülü kaynak adı (kullanıcının "İrsaliye Kalem Ekleme" dosyası).</summary>
    internal const string IrsaliyeSablonKaynagi = "_3K.Infrastructure.Resources.Irsaliye.IrsaliyeKalemEkleme.xlsx";

    /// <summary>Üretilen irsaliye Excel'inin yazar ve son değiştiren bilgisi (kişi adı yazılmaz).</summary>
    public const string BelgeSahibi = "3K";

    /// <summary>Şablonun doldurulan sayfası; diğer sayfalar (BIRIM_KODLARI, gizli GIZLI_ALAN) olduğu gibi kalır.</summary>
    public const string IrsaliyeKalemSayfasi = "KALEMLER";

    // ===== İrsaliye kalemleri Excel'i =====

    public byte[] IrsaliyeKalemleriExcel(GridIrsaliyeExcelVerisi veri)
    {
        ArgumentNullException.ThrowIfNull(veri);
        using var sablon = typeof(GridSeferRaporDosyaService).Assembly.GetManifestResourceStream(IrsaliyeSablonKaynagi)
                           ?? throw new InvalidOperationException("İrsaliye kalem şablonu derlemede bulunamadı.");
        using var wb = new XLWorkbook(sablon);
        // Belge özellikleri kişi adı ya da kuruluş bilgisi taşımaz (Grid'e iletilen dosya).
        wb.Properties.Author = BelgeSahibi;
        wb.Properties.LastModifiedBy = BelgeSahibi;
        wb.Properties.Company = string.Empty;
        wb.Properties.Manager = string.Empty;
        foreach (var ozellik in wb.CustomProperties.ToList())
            wb.CustomProperties.Delete(ozellik.Name);
        var ws = wb.Worksheet(IrsaliyeKalemSayfasi);
        // Şablondaki örnek satırların yalnız içeriği temizlenir: hücre stilleri, sütun genişlikleri ve veri doğrulamaları
        // (MİKTAR/BİRİM FİYAT ondalık, BİRİM KODU listesi) kalır.
        var sonSatir = ws.LastRowUsed()?.RowNumber() ?? 1;
        if (sonSatir >= 2)
            ws.Range(2, 1, sonSatir, GridIrsaliyeExcelKurali.Basliklar.Count).Clear(XLClearOptions.Contents);
        var satir = 2;
        foreach (var kalem in veri.Satirlar)
        {
            ws.Cell(satir, 1).SetValue(kalem.SiraNo);
            ws.Cell(satir, 2).SetValue(kalem.Mal);
            ws.Cell(satir, 3).SetValue(kalem.Miktar);
            // Şablonun birim listesinde sayısal kodlar (Takım 11, Ton 26) sayı hücresidir; liste doğrulaması eşleşsin.
            if (int.TryParse(kalem.BirimKodu, NumberStyles.None, CultureInfo.InvariantCulture, out var sayisalKod))
                ws.Cell(satir, 4).SetValue(sayisalKod);
            else
                ws.Cell(satir, 4).SetValue(kalem.BirimKodu);
            ws.Cell(satir, 5).SetValue(GridIrsaliyeExcelKurali.BirimFiyat);
            satir++;
        }
        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        return stream.ToArray();
    }

    // ===== İrsaliye =====

    public byte[] IrsaliyePdf(GridSeferBelgesi belge, DateTime olusturmaTarihi)
    {
        ArgumentNullException.ThrowIfNull(belge);
        QuestPDF.Settings.License = LicenseType.Community;
        var rev = GridSeferBelgeKurali.RevizyonMetni(belge.IrsaliyeRevizyonNo);
        var irsaliyeEtiketi = string.IsNullOrEmpty(rev) ? Metin(belge.IrsaliyeNo) : $"{Metin(belge.IrsaliyeNo)} · {rev}";
        return Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(22);
            page.DefaultTextStyle(x => x.FontSize(8.5f));

            page.Header().Element(c => Baslik(c, "SEVK İRSALİYESİ", $"İrsaliye no: {irsaliyeEtiketi}",
                $"Belge tarihi: {GridSeferBelgeKurali.Tarih(olusturmaTarihi)}", $"Sefer: {belge.SeferNo}"));

            page.Content().PaddingTop(12).Column(col =>
            {
                col.Spacing(12);
                var bilgiler = new List<(string, string)>
                {
                    ("İrsaliye no", Metin(belge.IrsaliyeNo)),
                    ("İrsaliye tarihi", belge.IrsaliyeTarihi is { } t ? GridSeferBelgeKurali.Tarih(t) : "-")
                };
                if (!string.IsNullOrEmpty(rev))
                    bilgiler.Add(("Revizyon", rev));
                bilgiler.Add(("Sefer no", belge.SeferNo));
                bilgiler.Add(("Araç plakası", Metin(belge.AracPlaka)));
                bilgiler.Add(("Şoför", Metin(belge.SoforAdSoyad)));
                bilgiler.Add(("Şoför TC kimlik no", Metin(belge.SoforTcKimlikNo)));
                bilgiler.Add(("Çıkış yeri", GridIrsaliyeKurali.CikisYeri));
                bilgiler.Add(("Varış yeri", GridIrsaliyeKurali.VarisYeri));
                col.Item().Element(c => BilgiTablosu(c, bilgiler));
                if (belge.IrsaliyeRevizyonNo > 0)
                    col.Item().Text($"Bu irsaliye ilk kesimden sonra değişti ({rev}): sonradan eklenen kalemler \"Sonradan eklendi\" işaretlidir, geri alınan kalemler belgenin sonundadır.")
                        .FontSize(8).FontColor(Turuncu);

                foreach (var proje in belge.Projeler)
                    col.Item().EnsureSpace(80).Element(c => ProjeTablosu(c, proje, rapor: false));

                col.Item().Element(c => GenelToplam(c, belge.Toplamlar));

                // Kesimden sonra geri alınan kalemler (son miktarlarıyla) genel toplama girmez; revizyonla görünür.
                if (belge.GeriAlinanlar.Count > 0)
                {
                    col.Item().PaddingTop(4).Text(GridIrsaliyeKurali.GeriAlinanlarBasligi).Bold().FontSize(10).FontColor(Turuncu);
                    col.Item().Element(c => GeriAlinanlarTablosu(c, belge.GeriAlinanlar, rapor: false));
                }
            });

            page.Footer().Element(c => Altbilgi(c, GridIrsaliyeKurali.BelgeUyarisi));
        })).GeneratePdf();
    }

    // ===== Sefer raporu =====

    public byte[] SeferRaporuPdf(GridSeferBelgesi belge, DateTime olusturmaTarihi)
    {
        ArgumentNullException.ThrowIfNull(belge);
        QuestPDF.Settings.License = LicenseType.Community;
        var rev = GridSeferBelgeKurali.RevizyonMetni(belge.IrsaliyeRevizyonNo);
        return Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(20);
            page.DefaultTextStyle(x => x.FontSize(8));

            page.Header().Element(c => Baslik(c, "Grid Sefer Raporu", $"{belge.SeferNo} · {GridSeferEtiketleri.Durum(belge.Durum)}",
                $"Rapor tarihi: {GridSeferBelgeKurali.Tarih(olusturmaTarihi)}", Metin(belge.AracPlaka)));

            page.Content().PaddingTop(10).Column(col =>
            {
                col.Spacing(10);
                col.Item().Element(c => BilgiTablosu(c,
                [
                    ("Sefer no", belge.SeferNo),
                    ("Durum", GridSeferEtiketleri.Durum(belge.Durum)),
                    ("İrsaliye no", string.IsNullOrEmpty(rev) ? Metin(belge.IrsaliyeNo) : $"{Metin(belge.IrsaliyeNo)} · {rev}"),
                    ("İrsaliye tarihi", belge.IrsaliyeTarihi is { } t ? GridSeferBelgeKurali.Tarih(t) : "-"),
                    ("Araç plakası", Metin(belge.AracPlaka)),
                    ("Şoför", Metin(belge.SoforAdSoyad)),
                    ("Oluşturma", $"{GridSeferBelgeKurali.Tarih(belge.OlusturmaTarihi)} · {Metin(belge.Olusturan)}"),
                    ("Çıkış", belge.CikisTarihi is { } c2 ? $"{GridSeferBelgeKurali.Tarih(c2)} · {Metin(belge.Cikaran)}" : "-"),
                    ("Açıklama", Metin(belge.Aciklama)),
                    ("Toplam", GridSeferBelgeKurali.ToplamMetni(belge.Toplamlar))
                ]));
                if (belge.GizliKalemSayisi > 0)
                    col.Item().Text($"Görüntüleme yetkiniz olmayan proje tiplerinden {GridSeferBelgeKurali.Sayi(belge.GizliKalemSayisi)} kalem bu raporda yoktur; toplamlara dahil değildir.")
                        .FontSize(8).FontColor(Turuncu);

                foreach (var proje in belge.Projeler)
                    col.Item().EnsureSpace(80).Element(c => ProjeTablosu(c, proje, rapor: true));
                if (belge.Projeler.Count == 0)
                    col.Item().Text("Seferde gösterilecek etkin kalem yok.").FontColor(Gri);

                if (belge.GeriAlinanlar.Count > 0)
                {
                    col.Item().PaddingTop(4).Text("Geri alınan kayıtlar (sefer toplamlarına girmez)").Bold().FontSize(10).FontColor(Mavi);
                    col.Item().Element(c => GeriAlinanlarTablosu(c, belge.GeriAlinanlar, rapor: true));
                }
            });

            page.Footer().Element(c => Altbilgi(c, $"3K – Grid Sefer Raporu | {belge.SeferNo}"));
        })).GeneratePdf();
    }

    /// <summary>
    /// Geri alınan kayıtlar tablosu; ilk sütun proje no. İrsaliyede barkod, ürün, sandık, son miktar ve birim; sefer
    /// raporunda ayrıca teslim, durum, sevk eden ve sevk tarihi.
    /// </summary>
    private static void GeriAlinanlarTablosu(IContainer container, IReadOnlyList<GridSeferBelgeKalemi> kalemler, bool rapor)
    {
        container.Table(table =>
        {
            if (rapor)
                RaporSutunlari(table);
            else
                // İrsaliyede ilk sütun sıra değil proje no olduğu için daha geniştir.
                table.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(80);
                    c.ConstantColumn(90);
                    c.RelativeColumn();
                    c.ConstantColumn(56);
                    c.ConstantColumn(56);
                    c.ConstantColumn(46);
                });
            var basliklar = rapor ? RaporBasliklari : IrsaliyeBasliklari;
            Basliklar(table, ["PROJE", .. basliklar[1..]], i => i == 4 || (rapor && i == 6));
            var sira = 0;
            foreach (var kalem in kalemler)
            {
                var zebra = sira++ % 2 == 1;
                var hucreler = rapor ? kalem.RaporHucreleri(sira) : kalem.IrsaliyeHucreleri(sira);
                hucreler[0] = kalem.ProjeNo;
                for (var i = 0; i < hucreler.Length; i++)
                    Hucre(table.Cell(), hucreler[i], zebra, sag: i == 4 || (rapor && i == 6));
            }
        });
    }

    // ===== Dönem raporu =====

    public byte[] DonemPdf(GridSeferDonemRaporu rapor)
    {
        ArgumentNullException.ThrowIfNull(rapor);
        QuestPDF.Settings.License = LicenseType.Community;
        var araclar = rapor.AracOzetleri();
        var soforler = rapor.SoforOzetleri();
        return Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(18);
            page.DefaultTextStyle(x => x.FontSize(8));

            page.Header().Column(col =>
            {
                col.Item().Element(c => Baslik(c, "Grid Sefer Dönem Raporu", "Grid → 3K seferleri, araçlar ve şoförler",
                    $"Rapor tarihi: {GridSeferBelgeKurali.Tarih(rapor.OlusturmaTarihi)}", $"{GridSeferBelgeKurali.Sayi(rapor.Seferler.Count)} sefer"));
                col.Item().PaddingTop(6).Text(t =>
                {
                    t.Span("Süzgeç: ").SemiBold();
                    t.Span(rapor.SuzgecAciklamasi);
                });
            });

            page.Content().PaddingTop(10).Column(col =>
            {
                col.Spacing(10);
                col.Item().Row(row =>
                {
                    row.Spacing(8);
                    Kutu(row.RelativeItem(), "Sefer", GridSeferBelgeKurali.Sayi(rapor.Seferler.Count));
                    Kutu(row.RelativeItem(), "Araç", GridSeferBelgeKurali.Sayi(araclar.Count));
                    Kutu(row.RelativeItem(), "Kalem", GridSeferBelgeKurali.Sayi(rapor.KalemSayisi));
                    Kutu(row.RelativeItem(), "Toplam miktar", GridSeferBelgeKurali.Sayi(rapor.ToplamMiktar));
                    Kutu(row.RelativeItem(), "Teslim alınan", GridSeferBelgeKurali.Sayi(rapor.TeslimAlinanMiktar));
                });

                col.Item().Text("Araç özeti").Bold().FontSize(10).FontColor(Mavi);
                col.Item().Element(c => OzetTablosu(c, "ARAÇ PLAKASI", araclar));
                col.Item().Text("Şoför özeti").Bold().FontSize(10).FontColor(Mavi);
                col.Item().Element(c => OzetTablosu(c, "ŞOFÖR", soforler));

                col.Item().Text("Seferler").Bold().FontSize(10).FontColor(Mavi);
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(78);
                        c.ConstantColumn(92);
                        c.ConstantColumn(52);
                        c.ConstantColumn(66);
                        c.RelativeColumn();
                        c.ConstantColumn(70);
                        c.ConstantColumn(70);
                        c.ConstantColumn(36);
                        c.ConstantColumn(36);
                        c.ConstantColumn(56);
                        c.ConstantColumn(56);
                        c.ConstantColumn(36);
                    });
                    Basliklar(table, ["SEFER NO", "İRSALİYE", "DURUM", "PLAKA", "ŞOFÖR", "OLUŞTURMA", "ÇIKIŞ", "PROJE", "KALEM", "MİKTAR",
                        "TESLİM ALINAN", "YOLDA"], i => i >= 7);
                    var sira = 0;
                    foreach (var sefer in rapor.Seferler)
                    {
                        var zebra = sira++ % 2 == 1;
                        var hucreler = SeferPdfHucreleri(sefer);
                        for (var i = 0; i < hucreler.Length; i++)
                            Hucre(table.Cell(), hucreler[i], zebra, sag: i >= 7, kalin: i == 0, renk: i == 0 ? Mavi : null);
                    }
                    ToplamHucresi(table.Cell().ColumnSpan(8), "TOPLAM");
                    ToplamHucresi(table.Cell(), GridSeferBelgeKurali.Sayi(rapor.KalemSayisi), sag: true);
                    ToplamHucresi(table.Cell(), GridSeferBelgeKurali.Sayi(rapor.ToplamMiktar), sag: true);
                    ToplamHucresi(table.Cell(), GridSeferBelgeKurali.Sayi(rapor.TeslimAlinanMiktar), sag: true);
                    ToplamHucresi(table.Cell(), GridSeferBelgeKurali.Sayi(rapor.Seferler.Sum(s => s.YoldaKalemSayisi)), sag: true);
                });
                col.Item().Text(DonemNotu(rapor)).FontSize(7.5f).FontColor(Gri);
            });

            page.Footer().Element(c => Altbilgi(c, $"3K – Grid Sefer Dönem Raporu | {rapor.SuzgecAciklamasi}"));
        })).GeneratePdf();
    }

    /// <summary>Dönem PDF'inin sefer satırı (sefer no, irsaliye, durum, plaka, şoför, tarihler, sayılar).</summary>
    public static string[] SeferPdfHucreleri(GridSeferDonemSeferi sefer)
    {
        ArgumentNullException.ThrowIfNull(sefer);
        var rev = GridSeferBelgeKurali.RevizyonMetni(sefer.IrsaliyeRevizyonNo);
        return
        [
            sefer.SeferNo,
            sefer.IrsaliyeNo is null ? "-" : string.IsNullOrEmpty(rev) ? sefer.IrsaliyeNo : $"{sefer.IrsaliyeNo} {rev}",
            GridSeferEtiketleri.Durum(sefer.Durum), Metin(sefer.AracPlaka), Metin(sefer.SoforAdSoyad),
            GridSeferBelgeKurali.Tarih(sefer.OlusturmaTarihi), sefer.CikisTarihi is { } c ? GridSeferBelgeKurali.Tarih(c) : "-",
            GridSeferBelgeKurali.Sayi(sefer.ProjeSayisi), GridSeferBelgeKurali.Sayi(sefer.KalemSayisi),
            GridSeferBelgeKurali.Sayi(sefer.ToplamMiktar), GridSeferBelgeKurali.Sayi(sefer.TeslimAlinanMiktar),
            GridSeferBelgeKurali.Sayi(sefer.YoldaKalemSayisi)
        ];
    }

    /// <summary>Dönem raporunun açıklama notu: sayıların kaynağı ve görünmeyen kalemler.</summary>
    public static string DonemNotu(GridSeferDonemRaporu rapor)
    {
        ArgumentNullException.ThrowIfNull(rapor);
        var not = "Sefer sayıları aracın etkin (geri alınmamış) yükünün tamamıdır; miktarlar farklı birimlerin toplamı olabilir.";
        return rapor.GizliKalemSayisi > 0
            ? $"{not} Görüntüleme yetkiniz olmayan proje tiplerindeki {GridSeferBelgeKurali.Sayi(rapor.GizliKalemSayisi)} kalem toplamlara dahildir, kalem dökümünde yoktur."
            : not;
    }

    public byte[] DonemExcel(GridSeferDonemRaporu rapor)
    {
        ArgumentNullException.ThrowIfNull(rapor);
        using var wb = new XLWorkbook();
        Sayfa(wb, "Seferler", rapor, SeferlerBasliklari, rapor.Seferler.Select(SeferExcelSatiri));
        Sayfa(wb, "Projeler", rapor, ProjelerBasliklari, rapor.Projeler.Select(ProjeExcelSatiri));
        Sayfa(wb, "Araçlar", rapor, AraclarBasliklari, rapor.AracOzetleri().Select(OzetExcelSatiri));
        Sayfa(wb, "Şoförler", rapor, SoforlerBasliklari, rapor.SoforOzetleri().Select(OzetExcelSatiri));
        Sayfa(wb, "Kalemler", rapor, KalemlerBasliklari,
            rapor.Seferler.SelectMany(s => s.Kalemler.Select(k => KalemExcelSatiri(s, k))));
        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        return stream.ToArray();
    }

    public static object?[] SeferExcelSatiri(GridSeferDonemSeferi s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return
        [
            s.SeferNo, s.IrsaliyeNo, s.IrsaliyeRevizyonNo, GridSeferEtiketleri.Durum(s.Durum), s.AracPlaka, s.SoforAdSoyad,
            s.OlusturmaTarihi, s.CikisTarihi, s.ProjeSayisi, s.KalemSayisi, s.ToplamMiktar, s.TeslimAlinanMiktar, s.YoldaKalemSayisi
        ];
    }

    public static object?[] ProjeExcelSatiri(GridSeferDonemProjesi p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return [p.ProjeNo, p.Musteri, p.SeferSayisi, p.KalemSayisi, p.ToplamMiktar, p.TeslimAlinanMiktar, p.IlkSevk, p.SonSevk];
    }

    public static object?[] OzetExcelSatiri(GridSeferDonemOzeti o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return [o.Ad, o.SeferSayisi, o.KalemSayisi, o.ToplamMiktar, o.TeslimAlinanMiktar, o.IlkSefer, o.SonSefer];
    }

    public static object?[] KalemExcelSatiri(GridSeferDonemSeferi s, GridSeferBelgeKalemi k)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(k);
        return
        [
            s.SeferNo, s.IrsaliyeNo, s.IrsaliyeRevizyonNo, k.ProjeNo, k.BarkodNo, GridSeferBelgeKurali.UrunTrSatiri(k.UrunAciklama),
            k.SandikNo, k.PartiNo, k.Miktar, k.Birim, k.TeslimAlinanMiktar, GridSeferEtiketleri.KayitDurumu(k.Durum),
            k.IrsaliyeSonrasiEklendi, k.EklendigiRevizyonNo, k.SevkEden, k.SevkTarihi
        ];
    }

    /// <summary>Başlık (1), süzgeç ve rapor tarihi (2–3), tablo başlığı (5), veri (6+); otomatik süzgeç ve dondurma.</summary>
    private static void Sayfa(XLWorkbook wb, string ad, GridSeferDonemRaporu rapor, string[] basliklar, IEnumerable<object?[]> satirlar)
    {
        const int baslikSatiri = 5;
        var ws = wb.Worksheets.Add(ad);
        var sonSutun = basliklar.Length;
        // Kısaltılmış kalem dökümü ilk satırda söylenir (ilk RaporEnFazlaKalem kalem yazılır).
        ws.Cell(1, 1).Value = ad == "Kalemler" && rapor.KalemlerKisaltildi
            ? $"Grid Sefer Dönem Raporu – {ad} ({GridIrsaliyeKurali.KalemSiniriMetni}; süzgeci daraltın)"
            : $"Grid Sefer Dönem Raporu – {ad}";
        RaporExcelStilleri.StyleExcelTitle(ws, sonSutun);
        ws.Cell(2, 1).Value = $"Süzgeç: {rapor.SuzgecAciklamasi}";
        ws.Cell(3, 1).Value = $"Rapor tarihi: {GridSeferBelgeKurali.Tarih(rapor.OlusturmaTarihi)} · {DonemNotu(rapor)}";
        RaporExcelStilleri.StyleExcelInfoRows(ws, sonSutun);
        for (var i = 0; i < basliklar.Length; i++)
            ws.Cell(baslikSatiri, i + 1).Value = basliklar[i];
        RaporExcelStilleri.StyleExcelHeader(ws, baslikSatiri, sonSutun);

        var satir = baslikSatiri + 1;
        foreach (var degerler in satirlar)
        {
            for (var i = 0; i < degerler.Length; i++)
                Yaz(ws.Cell(satir, i + 1), degerler[i]);
            satir++;
        }
        var sonSatir = satir - 1;
        if (sonSatir > baslikSatiri)
            ws.Range(baslikSatiri, 1, sonSatir, sonSutun).SetAutoFilter();
        RaporExcelStilleri.FinalizeExcelWorksheet(ws, baslikSatiri, sonSatir, sonSutun);
        // Uzun bilgi satırları ilk sütunu genişletmesin.
        if (ws.Column(1).Width > 24)
            ws.Column(1).Width = 24;
    }

    private static void Yaz(IXLCell hucre, object? deger)
    {
        switch (deger)
        {
            case null:
                return;
            case string metin:
                hucre.SetValue(metin);
                break;
            case int sayi:
                hucre.SetValue(sayi);
                break;
            case decimal ondalik:
                hucre.SetValue(ondalik);
                hucre.Style.NumberFormat.Format = "#,##0.####";
                break;
            case DateTime tarih:
                hucre.SetValue(tarih);
                hucre.Style.DateFormat.Format = "dd.mm.yyyy hh:mm";
                break;
            case bool evet:
                hucre.SetValue(evet ? "Evet" : "Hayır");
                break;
            default:
                hucre.SetValue(Convert.ToString(deger, Tr));
                break;
        }
    }

    // ===== Ortak PDF parçaları =====

    private static void ProjeTablosu(IContainer container, GridSeferBelgeProjesi proje, bool rapor)
    {
        container.Column(pc =>
        {
            pc.Item().Background(AcikMavi).PaddingVertical(6).PaddingHorizontal(8).Row(row =>
            {
                row.RelativeItem().Text(t =>
                {
                    t.Span(proje.ProjeNo).Bold().FontSize(10).FontColor(Mavi);
                    t.Span($"   {proje.Musteri}").FontColor(Colors.Grey.Darken2);
                });
                row.AutoItem().AlignMiddle().Text(GridSeferBelgeKurali.ToplamMetni(proje.Toplamlar)).FontColor(Gri);
            });
            pc.Item().Table(table =>
            {
                if (rapor)
                    RaporSutunlari(table);
                else
                    IrsaliyeSutunlari(table);
                Basliklar(table, rapor ? RaporBasliklari : IrsaliyeBasliklari, i => i == 4 || (rapor && i == 6));
                var sira = 0;
                foreach (var kalem in proje.Kalemler)
                {
                    var zebra = sira++ % 2 == 1;
                    var hucreler = rapor ? kalem.RaporHucreleri(sira) : kalem.IrsaliyeHucreleri(sira);
                    for (var i = 0; i < hucreler.Length; i++)
                    {
                        if (i == 2)
                            UrunHucresi(table.Cell(), hucreler[i], kalem.EkIsareti, zebra);
                        else
                            Hucre(table.Cell(), hucreler[i], zebra, sag: i == 4 || (rapor && i == 6), kalin: i == 3, renk: i == 3 ? Mavi : null);
                    }
                }
                ToplamHucresi(table.Cell().ColumnSpan((uint)(rapor ? RaporBasliklari.Length : IrsaliyeBasliklari.Length)),
                    $"PROJE TOPLAMI · {GridSeferBelgeKurali.ToplamMetni(proje.Toplamlar)}");
            });
        });
    }

    private static void IrsaliyeSutunlari(TableDescriptor table) => table.ColumnsDefinition(c =>
    {
        c.ConstantColumn(24);
        c.ConstantColumn(90);
        c.RelativeColumn();
        c.ConstantColumn(56);
        c.ConstantColumn(56);
        c.ConstantColumn(46);
    });

    private static void RaporSutunlari(TableDescriptor table) => table.ColumnsDefinition(c =>
    {
        c.ConstantColumn(52);
        c.ConstantColumn(86);
        c.RelativeColumn();
        c.ConstantColumn(50);
        c.ConstantColumn(50);
        c.ConstantColumn(40);
        c.ConstantColumn(56);
        c.ConstantColumn(70);
        c.ConstantColumn(90);
        c.ConstantColumn(72);
    });

    /// <summary>Tablo başlığı; <paramref name="sag"/> sağa yaslanan (sayı) sütunları seçer.</summary>
    private static void Basliklar(TableDescriptor table, string[] basliklar, Func<int, bool>? sag = null) =>
        table.Header(h =>
        {
            for (var i = 0; i < basliklar.Length; i++)
                BaslikHucresi(h.Cell(), basliklar[i], sag: sag?.Invoke(i) ?? false);
        });

    private static void BilgiTablosu(IContainer container, IReadOnlyList<(string Etiket, string Deger)> bilgiler)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(95);
                c.RelativeColumn();
                c.ConstantColumn(95);
                c.RelativeColumn();
            });
            foreach (var (etiket, deger) in bilgiler)
            {
                table.Cell().Background(AcikMavi).Border(0.5f).BorderColor(Kenar).Padding(5).Text(etiket).SemiBold().FontColor(Mavi);
                table.Cell().Border(0.5f).BorderColor(Kenar).Padding(5).Text(deger);
            }
            if (bilgiler.Count % 2 == 1)
                table.Cell().ColumnSpan(2).Border(0.5f).BorderColor(Kenar).Padding(5).Text(string.Empty);
        });
    }

    private static void OzetTablosu(IContainer container, string adBasligi, IReadOnlyList<GridSeferDonemOzeti> ozetler)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.RelativeColumn();
                c.ConstantColumn(50);
                c.ConstantColumn(50);
                c.ConstantColumn(75);
                c.ConstantColumn(75);
                c.ConstantColumn(85);
                c.ConstantColumn(85);
            });
            Basliklar(table, [adBasligi, "SEFER", "KALEM", "MİKTAR", "TESLİM ALINAN", "İLK SEFER", "SON SEFER"], i => i is >= 1 and <= 4);
            var sira = 0;
            foreach (var o in ozetler)
            {
                var zebra = sira++ % 2 == 1;
                Hucre(table.Cell(), o.Ad, zebra, kalin: true);
                Hucre(table.Cell(), GridSeferBelgeKurali.Sayi(o.SeferSayisi), zebra, sag: true);
                Hucre(table.Cell(), GridSeferBelgeKurali.Sayi(o.KalemSayisi), zebra, sag: true);
                Hucre(table.Cell(), GridSeferBelgeKurali.Sayi(o.ToplamMiktar), zebra, sag: true);
                Hucre(table.Cell(), GridSeferBelgeKurali.Sayi(o.TeslimAlinanMiktar), zebra, sag: true);
                Hucre(table.Cell(), GridSeferBelgeKurali.Tarih(o.IlkSefer), zebra);
                Hucre(table.Cell(), GridSeferBelgeKurali.Tarih(o.SonSefer), zebra);
            }
        });
    }

    private static void GenelToplam(IContainer container, IReadOnlyList<GridBirimToplami> toplamlar)
    {
        container.Background(AcikMavi).Border(0.5f).BorderColor(Kenar).PaddingVertical(6).PaddingHorizontal(8).Text(t =>
        {
            t.Span("GENEL TOPLAM · ").Bold().FontColor(Mavi);
            t.Span(GridSeferBelgeKurali.ToplamMetni(toplamlar)).Bold();
        });
    }

    private static void Baslik(IContainer container, string baslik, string altBaslik, string sagUst, string sagAlt)
    {
        container.Background(Mavi).PaddingVertical(10).PaddingHorizontal(12).Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Text("3K").Bold().FontSize(22).FontColor(Colors.White);
                col.Item().Text("All Processes. One Flow.").FontSize(7).Italic().FontColor(Colors.Grey.Lighten3);
            });
            row.RelativeItem(2).AlignMiddle().Column(col =>
            {
                col.Item().AlignCenter().Text(baslik).Bold().FontSize(16).FontColor(Colors.White);
                col.Item().AlignCenter().Text(altBaslik).FontSize(8).FontColor(Colors.Grey.Lighten3);
            });
            row.RelativeItem().AlignMiddle().Column(col =>
            {
                col.Item().AlignRight().Text(sagUst).FontSize(8).FontColor(Colors.Grey.Lighten3);
                col.Item().AlignRight().Text(sagAlt).FontSize(8).FontColor(Colors.Grey.Lighten3);
            });
        });
    }

    private static void Kutu(IContainer container, string etiket, string deger)
    {
        container.Border(0.5f).BorderColor(Kenar).Background(Zebra).PaddingVertical(6).PaddingHorizontal(8).Column(col =>
        {
            col.Item().Text(etiket.ToUpper(Tr)).FontSize(7).SemiBold().FontColor(Gri);
            col.Item().Text(deger).Bold().FontSize(13).FontColor(Mavi);
        });
    }

    private static void BaslikHucresi(IContainer container, string metin, bool sag = false)
    {
        var hucre = container.Background(Mavi).Border(0.5f).BorderColor(Mavi).PaddingVertical(4).PaddingHorizontal(5);
        (sag ? hucre.AlignRight() : hucre).Text(metin).Bold().FontSize(7.5f).FontColor(Colors.White);
    }

    private static void Hucre(IContainer container, string metin, bool zebra, bool sag = false, bool kalin = false, string? renk = null)
    {
        var hucre = container.Background(zebra ? Zebra : Colors.White).Border(0.5f).BorderColor(Kenar).PaddingVertical(3).PaddingHorizontal(5);
        var yazi = (sag ? hucre.AlignRight() : hucre).Text(metin).FontColor(renk ?? Colors.Black);
        if (kalin)
            yazi.SemiBold();
    }

    /// <summary>Ürün açıklaması; irsaliyeye sonradan eklenen kalemde altında turuncu "Sonradan eklendi …" işareti.</summary>
    private static void UrunHucresi(IContainer container, string metin, string? ekIsareti, bool zebra)
    {
        container.Background(zebra ? Zebra : Colors.White).Border(0.5f).BorderColor(Kenar).PaddingVertical(3).PaddingHorizontal(5).Column(col =>
        {
            col.Item().Text(metin);
            if (ekIsareti is not null)
                col.Item().Text(ekIsareti).FontSize(7).SemiBold().FontColor(Turuncu);
        });
    }

    private static void ToplamHucresi(IContainer container, string metin, bool sag = false)
    {
        var hucre = container.Background(AcikMavi).Border(0.5f).BorderColor(Kenar).PaddingVertical(4).PaddingHorizontal(5);
        (sag ? hucre.AlignRight() : hucre).Text(metin).Bold();
    }

    private static void Altbilgi(IContainer container, string metin)
    {
        container.PaddingTop(4).Row(row =>
        {
            row.RelativeItem().Text(metin).FontSize(7).FontColor(Colors.Grey.Medium);
            row.AutoItem().Text(x =>
            {
                x.DefaultTextStyle(s => s.FontSize(7).FontColor(Colors.Grey.Medium));
                x.Span("Sayfa ");
                x.CurrentPageNumber();
                x.Span(" / ");
                x.TotalPages();
            });
        });
    }

    private static string Metin(string? metin) => GridSeferBelgeKurali.Metin(metin);
}
