using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace _3K.Infrastructure.Services.Cekiler;

/// <summary>
/// Kayıtlı çeki dosyasından proje müdürünü (K-065) bütün çalışma kitabını ClosedXML'e yüklemeden okur. Geçmiş doldurma
/// (Y-20) yüzlerce dosya açar; ölçümde ClosedXML tam yüklemesi dosya başına 60–500 ms, Open XML akışıyla yalnız ilk
/// satırları okumak 2–3 ms sürdü. Kural yeniden yazılmaz: her sayfanın yalnız <see cref="CekiExcelOkuyucu.OkuProjeMuduru"/>'nun
/// bakabildiği alanı (ilk <see cref="CekiExcelOkuyucu.ProjeMuduruOkunanSatirSiniri"/> satır,
/// <see cref="CekiExcelOkuyucu.ProjeMuduruOkunanSutunSiniri"/> sütun) aynı adlı sayfalarla küçük bir bellek kitabına
/// kopyalanır ve aynı fonksiyon onun üzerinde çalışır.
/// <para>
/// Hücre değerleri: paylaşılan, satır içi ve formül metni metin olarak; mantıksal değer mantıksal; sayı ve tarih ham
/// sayısal değeriyle kopyalanır (biçim kopyalanmaz). Sayı ve tarih harf içermediği için iki yolda da geçerli ad
/// üretmez; sonuç aynıdır. Grafik sayfaları ClosedXML'de olduğu gibi atlanır.
/// </para>
/// </summary>
internal static class CekiProjeMuduruAkisOkuyucu
{
    /// <summary>
    /// Akıştaki çalışma kitabından müdürün ham adını okur; sayfa, etiket ya da değer yoksa <c>null</c>. Paket açılamazsa
    /// Open XML istisnası fırlatır (çağıran "okunamadı" sayar). Arşiv boyut denetimi çağırana aittir.
    /// </summary>
    internal static string? OkuProjeMuduru(Stream akis, CancellationToken cancellationToken)
    {
        using var belge = SpreadsheetDocument.Open(akis, false);
        var kitapParcasi = belge.WorkbookPart ?? throw new InvalidDataException("Çalışma kitabı parçası yok.");
        var sayfalar = kitapParcasi.Workbook.Sheets?.Elements<Sheet>().ToList() ?? [];

        using var kitap = new XLWorkbook();
        var paylasilanBekleyen = new List<(IXLCell Hucre, int Sira)>();
        foreach (var sayfa in sayfalar)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sayfa.Id?.Value is not { } parcaId ||
                kitapParcasi.GetPartById(parcaId) is not WorksheetPart sayfaParcasi ||
                sayfa.Name?.Value is not { } ad)
                continue;

            var hedef = kitap.AddWorksheet(ad);
            SayfaninIlkSatirlariniKopyala(sayfaParcasi, hedef, paylasilanBekleyen);
        }

        if (paylasilanBekleyen.Count > 0)
            PaylasilanMetinleriYaz(kitapParcasi.SharedStringTablePart, paylasilanBekleyen);

        return CekiExcelOkuyucu.OkuProjeMuduru(kitap);
    }

    private static void SayfaninIlkSatirlariniKopyala(
        WorksheetPart parca, IXLWorksheet hedef, List<(IXLCell Hucre, int Sira)> paylasilanBekleyen)
    {
        using var okuyucu = OpenXmlReader.Create(parca);
        var satirNo = 0;
        var devam = okuyucu.Read();
        while (devam)
        {
            if (okuyucu.ElementType != typeof(Row) || !okuyucu.IsStartElement)
            {
                devam = okuyucu.Read();
                continue;
            }

            // Satır numarası yazılmamışsa bir öncekinin devamıdır (Open XML kuralı). Satırlar artan sıradadır; alan
            // dışına çıkınca sayfanın kalanı okunmaz.
            var satir = (Row)okuyucu.LoadCurrentElement()!;
            satirNo = satir.RowIndex?.Value is { } r ? (int)r : satirNo + 1;
            if (satirNo > CekiExcelOkuyucu.ProjeMuduruOkunanSatirSiniri)
                break;

            var sutunNo = 0;
            foreach (var hucre in satir.Elements<Cell>())
            {
                sutunNo = SutunNo(hucre.CellReference?.Value) ?? sutunNo + 1;
                if (sutunNo > CekiExcelOkuyucu.ProjeMuduruOkunanSutunSiniri)
                    break;
                HucreyiKopyala(hucre, hedef.Cell(satirNo, sutunNo), paylasilanBekleyen);
            }

            // LoadCurrentElement okuyucuyu bir sonraki öğeye taşır; Read çağrılırsa bir satır atlanır.
            devam = !okuyucu.EOF;
        }
    }

    private static void HucreyiKopyala(Cell kaynak, IXLCell hedef, List<(IXLCell Hucre, int Sira)> paylasilanBekleyen)
    {
        var tur = kaynak.DataType?.Value;
        if (tur == CellValues.InlineString)
        {
            hedef.Value = MetinOgesi(kaynak.InlineString);
            return;
        }

        var deger = kaynak.CellValue?.Text;
        if (string.IsNullOrEmpty(deger))
            return;

        if (tur == CellValues.SharedString)
        {
            if (int.TryParse(deger, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sira))
                paylasilanBekleyen.Add((hedef, sira));
        }
        else if (tur == CellValues.Boolean)
            hedef.Value = deger == "1";
        else if (tur == CellValues.Date &&
                 DateTime.TryParse(deger, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var tarih))
            hedef.Value = tarih;
        else if (tur == CellValues.String || tur == CellValues.Error || tur == CellValues.Date)
            hedef.Value = deger;
        else if (double.TryParse(deger, NumberStyles.Float, CultureInfo.InvariantCulture, out var sayi))
            hedef.Value = sayi;
        else
            hedef.Value = deger;
    }

    /// <summary>Yalnız kopyalanan hücrelerin paylaşılan metinleri okunur; hepsi bulununca tablonun kalanı okunmaz.</summary>
    private static void PaylasilanMetinleriYaz(SharedStringTablePart? parca, List<(IXLCell Hucre, int Sira)> bekleyen)
    {
        if (parca is null)
            return;

        var gereken = bekleyen.Select(b => b.Sira).ToHashSet();
        var metinler = new Dictionary<int, string>();
        using var okuyucu = OpenXmlReader.Create(parca);
        var sira = 0;
        var devam = okuyucu.Read();
        while (devam && metinler.Count < gereken.Count)
        {
            if (okuyucu.ElementType != typeof(SharedStringItem) || !okuyucu.IsStartElement)
            {
                devam = okuyucu.Read();
                continue;
            }

            if (gereken.Contains(sira))
            {
                metinler[sira] = MetinOgesi((SharedStringItem)okuyucu.LoadCurrentElement()!);
                devam = !okuyucu.EOF;
            }
            else
            {
                okuyucu.Skip();
                devam = !okuyucu.EOF;
            }

            sira++;
        }

        foreach (var (hucre, s) in bekleyen)
        {
            if (metinler.TryGetValue(s, out var metin))
                hucre.Value = metin;
        }
    }

    /// <summary>Düz ya da zengin metnin görünen hâli; fonetik okuma (<c>rPh</c>) ClosedXML'de olduğu gibi atılır.</summary>
    private static string MetinOgesi(OpenXmlElement? oge)
    {
        if (oge is null)
            return string.Empty;

        var metin = new StringBuilder();
        foreach (var cocuk in oge.ChildElements)
        {
            if (cocuk is Text duz)
                metin.Append(duz.Text);
            else if (cocuk is Run calisma && calisma.Text is { } calismaMetni)
                metin.Append(calismaMetni.Text);
        }

        return metin.ToString();
    }

    /// <summary>"G9" → 7; başvuru yoksa ya da harf içermiyorsa <c>null</c>.</summary>
    private static int? SutunNo(string? basvuru)
    {
        if (string.IsNullOrEmpty(basvuru))
            return null;

        var no = 0;
        foreach (var harf in basvuru)
        {
            if (harf is >= 'A' and <= 'Z')
                no = no * 26 + (harf - 'A' + 1);
            else if (harf is >= 'a' and <= 'z')
                no = no * 26 + (harf - 'a' + 1);
            else
                break;
        }

        return no == 0 ? null : no;
    }
}
