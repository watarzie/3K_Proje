using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using _3K.Core.Common;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services.Raporlar;

/// <summary>
/// Proje sandık malzeme raporu (R-09). PDF ve Excel aynı modelden (<see cref="ModelAsync"/>) yazılır; içerik ve sıra
/// aynıdır. Bölüm 1 sandık sandık malzemeler (sandıklar doğal numara sırasıyla, R-04; sandık içinde ekrandaki sıra),
/// bölüm 2 malzeme + birim bazında proje toplamı (<see cref="SandikMalzemeKurali.ProjeToplamlari"/>). Malzemesi olmayan
/// proje boş tablolarla ve notla raporlanır. Kalite onayı raporda yoktur (C-17). Salt okunurdur.
/// </summary>
internal sealed class SandikMalzemeRaporService(AppDbContext context) : ISandikMalzemeRaporService
{
    /// <summary>Bölüm 1'de yazılan en fazla malzeme satırı; fazlası yazılmaz ama proje toplamına girer (notta belirtilir).</summary>
    internal const int EnFazlaSandikSatiri = 10_000;

    /// <summary>
    /// Notta adı yazılan en fazla malzemesiz sandık numarası; fazlası "ve N sandık daha" olur. Not, Excel'de tek hücre ve
    /// PDF'te tek paragraftır; yüzlerce numara okunmaz ve sayfayı doldurur.
    /// </summary>
    internal const int EnFazlaNotSandikNo = 30;

    internal const string Baslik = "Sandık Malzeme Raporu";
    internal const string SandikSayfasi = "Sandık Malzemeleri";
    internal const string ToplamSayfasi = "Proje Toplamı";

    internal static readonly string[] SandikBasliklari = ["#", "Sandık No", "Sandık Adı / Crate Name", "Durum", "Malzeme Adı", "Miktar", "Birim", "Açıklama"];
    internal static readonly string[] ToplamBasliklari = ["#", "Malzeme Adı", "Birim", "Toplam Miktar", "Sandık Sayısı"];

    private static readonly string HeaderBg = Colors.Blue.Darken3;
    private static readonly string HeaderText = Colors.White;
    private static readonly string TableBorderColor = Colors.Grey.Lighten2;
    private const string AltRowBg = "#F8FAFE";

    internal sealed record RaporSatiri(int Sira, string SandikNo, string SandikAdi, string Durum, string MalzemeAdi, decimal Miktar,
        string Birim, string Aciklama);

    internal sealed record RaporToplami(int Sira, string MalzemeAdi, string Birim, decimal ToplamMiktar, int SandikSayisi);

    internal sealed record RaporModeli(
        string ProjeNo,
        string Musteri,
        string RaporTarihi,
        int ToplamSandik,
        int MalzemeliSandik,
        IReadOnlyList<RaporSatiri> Satirlar,
        IReadOnlyList<RaporToplami> Toplamlar,
        string Not);

    public async Task<byte[]> PdfOlusturAsync(int projeId, CancellationToken cancellationToken) =>
        Pdf(await ModelAsync(projeId, cancellationToken));

    public async Task<byte[]> ExcelOlusturAsync(int projeId, CancellationToken cancellationToken) =>
        Excel(await ModelAsync(projeId, cancellationToken));

    /// <summary>İki biçimin ortak içeriği: satırlar ve toplamlar burada sıralanır, biçimler yalnız yazar.</summary>
    internal async Task<RaporModeli> ModelAsync(int projeId, CancellationToken cancellationToken)
    {
        var proje = await context.Projeler.AsNoTracking()
            .Where(p => p.Id == projeId)
            .Select(p => new { p.ProjeNo, p.Musteri })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new KayitBulunamadiException("Proje bulunamadı.");

        var sandiklar = (await context.Sandiklar.AsNoTracking()
                .Include(s => s.DurumLookup)
                .Where(s => s.ProjeId == projeId)
                .ToListAsync(cancellationToken))
            .OrderBy(s => s.SandikNo, SandikNumarasiComparer.Instance)
            .ThenBy(s => s.Id)
            .ToList();
        var malzemeler = await context.SandikMalzemeKullanimlari.AsNoTracking()
            .Where(m => m.Sandik.ProjeId == projeId)
            .Select(m => new
            {
                m.Id, m.SandikId, m.MalzemeAdi, m.BirimId, Birim = m.BirimLookup != null ? m.BirimLookup.Deger : null, m.Miktar,
                m.Aciklama, m.Sira
            })
            .ToListAsync(cancellationToken);
        var sandikIdleri = sandiklar.Select(s => s.Id).ToHashSet();
        // Okumalar arasında eklenen sandığın satırı (sandık listede yok) rapora girmez; iki bölüm aynı kümeyi kullanır.
        malzemeler = malzemeler.Where(m => sandikIdleri.Contains(m.SandikId)).ToList();
        var birimAdlari = malzemeler.GroupBy(m => m.BirimId).ToDictionary(g => g.Key, g => g.First().Birim ?? "-");

        var sandigaGore = malzemeler.ToLookup(m => m.SandikId);
        var satirlar = new List<RaporSatiri>();
        var malzemesiz = new List<string>();
        var toplamSatir = 0;
        foreach (var sandik in sandiklar)
        {
            var sandiginSatirlari = sandigaGore[sandik.Id].OrderBy(m => m.Sira).ThenBy(m => m.Id).ToList();
            if (sandiginSatirlari.Count == 0)
            {
                malzemesiz.Add(sandik.SandikNo);
                continue;
            }
            foreach (var m in sandiginSatirlari)
            {
                toplamSatir++;
                if (satirlar.Count < EnFazlaSandikSatiri)
                {
                    satirlar.Add(new RaporSatiri(satirlar.Count + 1, sandik.SandikNo, RaporBicimleri.GetRaporSandikAdi(sandik),
                        sandik.DurumLookup?.Deger ?? "-", m.MalzemeAdi, m.Miktar, m.Birim ?? "-", RaporBicimleri.RaporMetni(m.Aciklama)));
                }
            }
        }

        var toplamlar = SandikMalzemeKurali.ProjeToplamlari(
                malzemeler.Select(m => new SandikMalzemeRaporSatiri(m.SandikId, m.MalzemeAdi, m.BirimId, m.Miktar)))
            .Select((t, i) => new RaporToplami(i + 1, t.MalzemeAdi, birimAdlari[t.BirimId], t.ToplamMiktar, t.SandikSayisi))
            .ToList();

        var malzemeliSandik = sandiklar.Count - malzemesiz.Count;
        return new RaporModeli(proje.ProjeNo, RaporBicimleri.RaporMetni(proje.Musteri), TurkeyTime.Now.ToString("dd.MM.yyyy HH:mm"),
            sandiklar.Count, malzemeliSandik, satirlar, toplamlar, Not(sandiklar.Count, malzemeliSandik, malzemesiz, toplamSatir));
    }

    /// <summary>
    /// Kapsam notu: kaç sandıkta malzeme var, malzemesiz sandık numaraları (verilen sırayla ilk
    /// <see cref="EnFazlaNotSandikNo"/> tanesi, fazlası sayıyla) ve satır sınırı aşıldıysa bilgisi.
    /// </summary>
    internal static string Not(int toplamSandik, int malzemeliSandik, IReadOnlyList<string> malzemesiz, int toplamSatir)
    {
        if (malzemeliSandik == 0)
            return toplamSandik == 0 ? "Projede sandık yok." : "Projede malzeme girilmiş sandık yok.";
        var not = $"{toplamSandik} sandıktan {malzemeliSandik} sandıkta malzeme girildi.";
        if (malzemesiz.Count > EnFazlaNotSandikNo)
            not += $" Malzeme girilmemiş sandıklar: {string.Join(", ", malzemesiz.Take(EnFazlaNotSandikNo))} ve " +
                $"{malzemesiz.Count - EnFazlaNotSandikNo} sandık daha.";
        else if (malzemesiz.Count > 0)
            not += $" Malzeme girilmemiş sandıklar: {string.Join(", ", malzemesiz)}.";
        if (toplamSatir > EnFazlaSandikSatiri)
            not += $" {toplamSatir} malzeme satırından ilk {EnFazlaSandikSatiri} tanesi listelendi; proje toplamı bütün satırlardandır.";
        return not;
    }

    internal static byte[] Excel(RaporModeli model)
    {
        using var workbook = new XLWorkbook();
        const int headerRow = 6;

        var sandikSheet = workbook.Worksheets.Add(SandikSayfasi);
        BilgiSatirlariniYaz(sandikSheet, SandikBasliklari.Length, model);
        BasliklariYaz(sandikSheet, headerRow, SandikBasliklari);
        var row = headerRow + 1;
        foreach (var satir in model.Satirlar)
        {
            sandikSheet.Cell(row, 1).SetValue(satir.Sira);
            sandikSheet.Cell(row, 2).Value = satir.SandikNo;
            sandikSheet.Cell(row, 3).Value = satir.SandikAdi;
            sandikSheet.Cell(row, 4).Value = satir.Durum;
            sandikSheet.Cell(row, 5).Value = satir.MalzemeAdi;
            RaporExcelStilleri.SetDecimalCell(sandikSheet.Cell(row, 6), satir.Miktar);
            sandikSheet.Cell(row, 7).Value = satir.Birim;
            sandikSheet.Cell(row, 8).Value = satir.Aciklama;
            if (satir.Sira % 2 == 0)
                sandikSheet.Range(row, 1, row, SandikBasliklari.Length).Style.Fill.BackgroundColor = XLColor.FromHtml(AltRowBg);
            row++;
        }
        sandikSheet.Column(5).Style.Alignment.WrapText = true;
        sandikSheet.Column(8).Style.Alignment.WrapText = true;
        RaporExcelStilleri.FinalizeExcelWorksheet(sandikSheet, headerRow, row - 1, SandikBasliklari.Length);

        var toplamSheet = workbook.Worksheets.Add(ToplamSayfasi);
        BilgiSatirlariniYaz(toplamSheet, ToplamBasliklari.Length, model);
        BasliklariYaz(toplamSheet, headerRow, ToplamBasliklari);
        row = headerRow + 1;
        foreach (var toplam in model.Toplamlar)
        {
            toplamSheet.Cell(row, 1).SetValue(toplam.Sira);
            toplamSheet.Cell(row, 2).Value = toplam.MalzemeAdi;
            toplamSheet.Cell(row, 3).Value = toplam.Birim;
            RaporExcelStilleri.SetDecimalCell(toplamSheet.Cell(row, 4), toplam.ToplamMiktar);
            toplamSheet.Cell(row, 5).SetValue(toplam.SandikSayisi);
            if (toplam.Sira % 2 == 0)
                toplamSheet.Range(row, 1, row, ToplamBasliklari.Length).Style.Fill.BackgroundColor = XLColor.FromHtml(AltRowBg);
            row++;
        }
        toplamSheet.Column(2).Style.Alignment.WrapText = true;
        RaporExcelStilleri.FinalizeExcelWorksheet(toplamSheet, headerRow, row - 1, ToplamBasliklari.Length);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>Excel sayfasının başlık, proje bilgisi ve not satırları (satır 1–4); iki sayfada aynıdır.</summary>
    private static void BilgiSatirlariniYaz(IXLWorksheet sheet, int lastColumn, RaporModeli model)
    {
        sheet.Cell(1, 1).Value = Baslik;
        RaporExcelStilleri.StyleExcelTitle(sheet, lastColumn);
        sheet.Cell(2, 1).Value = "Proje No";
        sheet.Cell(2, 2).Value = model.ProjeNo;
        sheet.Cell(2, 3).Value = "Müşteri";
        sheet.Cell(2, 4).Value = model.Musteri;
        sheet.Cell(3, 1).Value = "Malzemeli Sandık";
        sheet.Cell(3, 2).Value = $"{model.MalzemeliSandik} / {model.ToplamSandik}";
        sheet.Cell(3, 3).Value = "Rapor Tarihi";
        sheet.Cell(3, 4).Value = model.RaporTarihi;
        RaporExcelStilleri.SetNotSatiri(sheet, 4, lastColumn, model.Not);
        RaporExcelStilleri.StyleExcelInfoRows(sheet, lastColumn);
    }

    private static void BasliklariYaz(IXLWorksheet sheet, int headerRow, string[] basliklar)
    {
        for (var i = 0; i < basliklar.Length; i++)
            sheet.Cell(headerRow, i + 1).Value = basliklar[i];
        RaporExcelStilleri.StyleExcelHeader(sheet, headerRow, basliklar.Length);
    }

    internal static byte[] Pdf(RaporModeli model)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(8));

                page.Header().Column(headerCol =>
                {
                    headerCol.Item().Background(HeaderBg).Padding(12).Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text("3K").Bold().FontSize(22).FontColor(HeaderText);
                            col.Item().Text("All Processes. One Flow.").FontSize(7).FontColor(Colors.Grey.Lighten3).Italic();
                        });
                        row.RelativeItem(2).AlignCenter().Column(col =>
                        {
                            col.Item().Text(Baslik).Bold().FontSize(16).FontColor(HeaderText);
                            col.Item().Text("3K Sevkiyat Yönetim Sistemi - Sandıklarda Kullanılan Malzemeler").FontSize(7)
                                .FontColor(Colors.Grey.Lighten3);
                        });
                        row.RelativeItem().AlignRight().Column(col =>
                        {
                            col.Item().Text($"Rapor Tarihi: {model.RaporTarihi}").FontSize(8).FontColor(Colors.Grey.Lighten3);
                        });
                    });

                    headerCol.Item().PaddingTop(10).PaddingBottom(5).Row(row =>
                    {
                        row.RelativeItem().Border(1).BorderColor(TableBorderColor).Padding(8).Column(col =>
                        {
                            col.Item().Text("PROJE").Bold().FontSize(7).FontColor(Colors.Blue.Darken1);
                            col.Item().PaddingTop(3).Text(model.ProjeNo).Bold().FontSize(13);
                            col.Item().Text($"Müşteri: {model.Musteri}").FontSize(8);
                        });

                        row.ConstantItem(10);

                        row.RelativeItem().Border(1).BorderColor(TableBorderColor).Padding(8).Column(col =>
                        {
                            col.Item().Text("MALZEME ÖZETİ").Bold().FontSize(7).FontColor(Colors.Blue.Darken1);
                            col.Item().PaddingTop(3).Text($"{model.MalzemeliSandik} / {model.ToplamSandik} sandık").Bold().FontSize(13);
                            col.Item().Text($"{model.Toplamlar.Count} farklı malzeme").FontSize(8);
                        });
                    });

                    headerCol.Item().PaddingTop(5).LineHorizontal(1).LineColor(TableBorderColor);
                });

                page.Content().PaddingVertical(8).Column(content =>
                {
                    content.Item().PaddingBottom(6).Text(model.Not).FontSize(8).Italic().FontColor(Colors.Grey.Darken2);

                    content.Item().PaddingBottom(4).Text($"1. {SandikSayfasi}").Bold().FontSize(11).FontColor(Colors.Blue.Darken3);
                    content.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(30);
                            columns.ConstantColumn(56);
                            columns.RelativeColumn(1.6f);
                            columns.ConstantColumn(62);
                            columns.RelativeColumn(2.2f);
                            columns.ConstantColumn(56);
                            columns.ConstantColumn(52);
                            columns.RelativeColumn(1.8f);
                        });
                        table.Header(header =>
                        {
                            foreach (var baslik in SandikBasliklari)
                                HeaderCell(header.Cell(), baslik);
                        });
                        foreach (var satir in model.Satirlar)
                        {
                            var bg = satir.Sira % 2 == 0 ? AltRowBg : "#FFFFFF";
                            DataCell(table.Cell(), bg, satir.Sira.ToString());
                            DataCell(table.Cell(), bg, satir.SandikNo, bold: true);
                            DataCell(table.Cell(), bg, satir.SandikAdi);
                            DataCell(table.Cell(), bg, satir.Durum);
                            DataCell(table.Cell(), bg, satir.MalzemeAdi, bold: true);
                            DataCell(table.Cell(), bg, RaporBicimleri.FormatAdet(satir.Miktar), bold: true);
                            DataCell(table.Cell(), bg, satir.Birim);
                            DataCell(table.Cell(), bg, satir.Aciklama);
                        }
                        if (model.Satirlar.Count == 0)
                            table.Cell().ColumnSpan((uint)SandikBasliklari.Length).Element(c => BosSatir(c));
                    });

                    content.Item().PageBreak();
                    content.Item().PaddingBottom(4).Text($"2. {ToplamSayfasi}").Bold().FontSize(11).FontColor(Colors.Blue.Darken3);
                    content.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(30);
                            columns.RelativeColumn(3);
                            columns.ConstantColumn(80);
                            columns.ConstantColumn(90);
                            columns.ConstantColumn(80);
                        });
                        table.Header(header =>
                        {
                            foreach (var baslik in ToplamBasliklari)
                                HeaderCell(header.Cell(), baslik);
                        });
                        foreach (var toplam in model.Toplamlar)
                        {
                            var bg = toplam.Sira % 2 == 0 ? AltRowBg : "#FFFFFF";
                            DataCell(table.Cell(), bg, toplam.Sira.ToString());
                            DataCell(table.Cell(), bg, toplam.MalzemeAdi, bold: true);
                            DataCell(table.Cell(), bg, toplam.Birim);
                            DataCell(table.Cell(), bg, RaporBicimleri.FormatAdet(toplam.ToplamMiktar), bold: true);
                            DataCell(table.Cell(), bg, toplam.SandikSayisi.ToString());
                        }
                        if (model.Toplamlar.Count == 0)
                            table.Cell().ColumnSpan((uint)ToplamBasliklari.Length).Element(c => BosSatir(c));
                    });
                });

                page.Footer().Row(footer =>
                {
                    footer.RelativeItem().Text($"3K Ambalaj - {Baslik} | Proje: {model.ProjeNo}").FontSize(7).FontColor(Colors.Grey.Medium);
                    footer.RelativeItem().AlignRight().Text(x =>
                    {
                        x.Span("Sayfa ").FontSize(7).FontColor(Colors.Grey.Medium);
                        x.CurrentPageNumber().FontSize(7).FontColor(Colors.Grey.Medium);
                        x.Span(" / ").FontSize(7).FontColor(Colors.Grey.Medium);
                        x.TotalPages().FontSize(7).FontColor(Colors.Grey.Medium);
                    });
                });
            });
        });

        using var pdfStream = new MemoryStream();
        document.GeneratePdf(pdfStream);
        return pdfStream.ToArray();
    }

    private static void HeaderCell(IContainer c, string text) =>
        c.Border(0.5f).BorderColor(HeaderBg).Background(HeaderBg).Padding(4).Text(text).Bold().FontSize(7).FontColor(HeaderText);

    private static void DataCell(IContainer c, string bg, string text, bool bold = false)
    {
        var cell = c.Background(bg).Border(0.5f).BorderColor(TableBorderColor).Padding(3);
        if (bold)
            cell.Text(text).FontSize(7).Bold();
        else
            cell.Text(text).FontSize(7);
    }

    private static void BosSatir(IContainer c) =>
        c.Border(0.5f).BorderColor(TableBorderColor).Padding(4).Text("Malzeme kaydı yok.").FontSize(7).Italic().FontColor(Colors.Grey.Darken1);
}
