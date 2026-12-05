using System.IO.Compression;
using _3K.Core.Exceptions;

namespace _3K.Infrastructure.Services;

/// <summary>
/// .xlsx (Open XML) dosyasını ClosedXML'e vermeden önce zip arşivi olarak denetler: imza, girdi sayısı, tek girdinin ve
/// açılmış toplamın boyut sınırı (sıkıştırma bombası), "..", yinelenen girdi ve zorunlu çalışma kitabı parçaları. Yedek
/// çeki yüklemesi ile proje müdürü geçmiş doldurması (Y-20) aynı denetimi kullanır. Ret
/// <see cref="CekiImportValidationException"/> ile bildirilir; mesaj kullanıcıya gösterilebilir, dosya yolu içermez.
/// </summary>
internal static class OpenXmlArsivDogrulayici
{
    private const long MaksimumAcikArsivBoyutu = 128L * 1024 * 1024;
    private const long MaksimumArsivGirdiBoyutu = 64L * 1024 * 1024;
    private const int MaksimumArsivGirdiSayisi = 2_048;

    /// <summary>Arşiv geçerli değilse <see cref="CekiImportValidationException"/> fırlatır.</summary>
    internal static void Dogrula(byte[] dosyaBytes, CancellationToken cancellationToken)
    {
        if (!OpenXmlImzasiVarMi(dosyaBytes))
            throw new CekiImportValidationException("Dosya içeriği geçerli bir .xlsx (Open XML) dosyası değil.");

        try
        {
            using var stream = new MemoryStream(dosyaBytes, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

            if (archive.Entries.Count == 0)
                throw new CekiImportValidationException("Yüklenen .xlsx arşivi boş.");
            if (archive.Entries.Count > MaksimumArsivGirdiSayisi)
            {
                throw new CekiImportValidationException(
                    $"Yüklenen .xlsx en fazla {MaksimumArsivGirdiSayisi:N0} arşiv girdisi içerebilir.");
            }

            long toplamAcikBoyut = 0;
            var adlar = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var contentTypesVar = false;
            var workbookVar = false;
            var worksheetVar = false;

            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var normalizedName = entry.FullName.Replace('\\', '/').TrimStart('/');
                if (string.IsNullOrWhiteSpace(normalizedName))
                    continue;
                if (normalizedName.Split('/', StringSplitOptions.RemoveEmptyEntries).Contains(".."))
                    throw new CekiImportValidationException("Yüklenen .xlsx geçersiz bir arşiv yolu içeriyor.");
                if (!adlar.Add(normalizedName))
                    throw new CekiImportValidationException("Yüklenen .xlsx yinelenen arşiv girdileri içeriyor.");
                if (entry.Length > MaksimumArsivGirdiBoyutu)
                {
                    throw new CekiImportValidationException(
                        "Yüklenen .xlsx içindeki tek bir içerik güvenli boyut sınırını aşıyor.");
                }

                toplamAcikBoyut = checked(toplamAcikBoyut + entry.Length);
                if (toplamAcikBoyut > MaksimumAcikArsivBoyutu)
                {
                    throw new CekiImportValidationException(
                        "Yüklenen .xlsx açıldığında güvenli toplam boyut sınırını aşıyor.");
                }

                contentTypesVar |= string.Equals(
                    normalizedName,
                    "[Content_Types].xml",
                    StringComparison.OrdinalIgnoreCase);
                workbookVar |= string.Equals(
                    normalizedName,
                    "xl/workbook.xml",
                    StringComparison.OrdinalIgnoreCase);
                worksheetVar |= normalizedName.StartsWith(
                        "xl/worksheets/",
                        StringComparison.OrdinalIgnoreCase)
                    && normalizedName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
            }

            if (!contentTypesVar || !workbookVar || !worksheetVar)
            {
                throw new CekiImportValidationException(
                    "Yüklenen dosyada zorunlu Excel çalışma kitabı içerikleri bulunamadı.");
            }
        }
        catch (CekiImportValidationException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or OverflowException)
        {
            throw new CekiImportValidationException(
                "Yüklenen .xlsx arşivi bozuk veya güvenli boyut sınırlarını aşıyor.",
                exception);
        }
    }

    private static bool OpenXmlImzasiVarMi(IReadOnlyList<byte> bytes)
    {
        return bytes.Count >= 4
            && bytes[0] == 0x50
            && bytes[1] == 0x4B
            && (bytes[2] == 0x03 || bytes[2] == 0x05 || bytes[2] == 0x07)
            && (bytes[3] == 0x04 || bytes[3] == 0x06 || bytes[3] == 0x08);
    }
}
