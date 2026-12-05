using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>Projenin ana çekisini Excel dosyasından yükler.</summary>
public interface ICekiYuklemeService
{
    /// <summary>Çekiyi yükler; sonuç projenin müdür atamasını da taşır (Madde 2, K-065).</summary>
    Task<CekiYuklemeSonucu> CekiYukleAsync(Stream excelDosya, string dosyaAdi, CancellationToken cancellationToken = default);
}
