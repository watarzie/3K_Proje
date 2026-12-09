using System.Globalization;
using System.IO.Compression;
using ClosedXML.Excel;

namespace _3K.Infrastructure.Services.YuklemePlanlama;

/// <summary>
/// Yükleme simülasyonu Excel şablonlarının (ekipman kitaplığı, toplu yük girişi) ortak görünümü ve metin eşlemesi: iki
/// şablon aynı başlık/birim satırı düzeni ve aynı harf duyarsız etiket eşlemesiyle çalışır.
/// </summary>
internal static class YuklemeExcelOrtak
{
    public const int BaslikSatiri = 1;
    public const int IlkVeriSatiri = 3;

    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Yüklenen .xlsx arşivindeki girdilerin açılmış toplam boyutu en fazla (bayt).</summary>
    public const long AcikBoyutEnFazlaBayt = 100L * 1024 * 1024;

    /// <summary>Tek girdinin sıkıştırma oranı en fazla (açık / sıkıştırılmış).</summary>
    public const int SikistirmaOraniEnFazla = 100;

    /// <summary>
    /// Oran denetimi bu boyuttan büyük girdilere uygulanır: küçük XML parçaları (ör. boş sayfa) doğal olarak yüksek oranla
    /// sıkışır ama bomba olamaz.
    /// </summary>
    public const long OranDenetimiAltSiniriBayt = 1024 * 1024;

    /// <summary>
    /// Yüklenen dosyayı güvenle açar; açılamıyorsa ya da sıkıştırma bombası şüphesi varsa null döner (çağıran "Dosya
    /// okunamadı" der). ClosedXML dosyayı belleğe açtığı için önce zip girdileri taranır: açılmış toplam boyut
    /// <see cref="AcikBoyutEnFazlaBayt"/>'ı ya da büyük bir girdinin oranı <see cref="SikistirmaOraniEnFazla"/>'yı aşarsa
    /// dosya açılmaz. Akış taramadan sonra başlangıcına geri sarılır; aranamayan akış önce belleğe kopyalanır (dosya
    /// boyutu doğrulayıcıda 10 MB ile sınırlıdır).
    /// </summary>
    public static XLWorkbook? GuvenliAc(Stream dosya)
    {
        var akis = dosya;
        if (!akis.CanSeek)
        {
            var kopya = new MemoryStream();
            dosya.CopyTo(kopya);
            kopya.Position = 0;
            akis = kopya;
        }

        try
        {
            var baslangic = akis.Position;
            using (var arsiv = new ZipArchive(akis, ZipArchiveMode.Read, leaveOpen: true))
            {
                long toplam = 0;
                foreach (var girdi in arsiv.Entries)
                {
                    toplam += girdi.Length;
                    if (toplam > AcikBoyutEnFazlaBayt)
                        return null;
                    if (girdi.Length > OranDenetimiAltSiniriBayt &&
                        girdi.Length > SikistirmaOraniEnFazla * Math.Max(girdi.CompressedLength, 1))
                        return null;
                }
            }
            akis.Position = baslangic;
            return new XLWorkbook(akis);
        }
        catch (Exception)
        {
            // Zip olmayan, bozuk ya da Excel olarak açılamayan içerik: iç ayrıntı kullanıcıya dönmez.
            return null;
        }
    }

    /// <summary>
    /// Hücrenin değeri; formüllü hücrede Excel'in sakladığı son hesap değeri (formül sunucuda yeniden hesaplanmaz).
    /// </summary>
    public static XLCellValue Deger(IXLCell hucre) => hucre.HasFormula ? hucre.CachedValue : hucre.Value;

    /// <summary>
    /// Metin olarak okunabilen hücre: metin kırpılmış hâliyle, sayı Türkçe biçimle, boş hücre boş metinle döner. Hata
    /// (#REF! vb.), mantıksal (DOĞRU/YANLIŞ) ve tarih hücresi null'dır; çağıran satır numaralı sorun yazar.
    /// </summary>
    public static string? Metin(IXLCell hucre)
    {
        var deger = Deger(hucre);
        return deger.Type switch
        {
            XLDataType.Blank => string.Empty,
            XLDataType.Text => deger.GetText().Trim(),
            XLDataType.Number => deger.GetNumber().ToString(Tr),
            _ => null
        };
    }

    /// <summary>
    /// Veri sayfasını kurar: 1. satır başlık (zorunlu sütunda " *"), 2. satır birim/açıklama; iki satır dondurulur.
    /// </summary>
    public static IXLWorksheet SayfaKur(XLWorkbook wb, string ad, IReadOnlyList<(string Baslik, string Ipucu, bool Zorunlu)> sutunlar)
    {
        var ws = wb.Worksheets.Add(ad);
        for (var i = 0; i < sutunlar.Count; i++)
        {
            ws.Cell(BaslikSatiri, i + 1).Value = sutunlar[i].Baslik + (sutunlar[i].Zorunlu ? " *" : string.Empty);
            ws.Cell(BaslikSatiri + 1, i + 1).Value = sutunlar[i].Ipucu;
        }
        ws.Row(BaslikSatiri).Style.Font.Bold = true;
        ws.Row(BaslikSatiri).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F0EA");
        ws.Row(BaslikSatiri + 1).Style.Font.Italic = true;
        ws.Row(BaslikSatiri + 1).Style.Font.FontColor = XLColor.Gray;
        ws.SheetView.FreezeRows(BaslikSatiri + 1);
        ws.Columns(1, sutunlar.Count).Width = 18;
        return ws;
    }

    /// <summary>Türkçe harfleri ASCII karşılığına indirip küçültür; Excel'de "Sag", "SAĞ" ve "sağ" aynı etikettir.</summary>
    public static string Sadelestir(string metin)
    {
        var kucuk = metin.Trim().ToLower(Tr);
        return string.Create(kucuk.Length, kucuk, (hedef, kaynak) =>
        {
            for (var i = 0; i < kaynak.Length; i++)
            {
                hedef[i] = kaynak[i] switch
                {
                    'ç' => 'c', 'ğ' => 'g', 'ı' => 'i', 'ö' => 'o', 'ş' => 's', 'ü' => 'u',
                    var c => c
                };
            }
        });
    }
}
