using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>Depodaki sandıkların raporları.</summary>
public interface IDepoSandikRaporService
{
    /// <summary>
    /// Depoda aktif görünen sandıkların detaylı PDF raporunu oluşturur; yalnız <paramref name="kapsam"/> içindeki
    /// projelerin sandıkları (Y-21).
    /// </summary>
    Task<byte[]> DepoSandikRaporuPdfOlusturAsync(ProjeGorunurlukKapsami kapsam, int? projeTipiId = null);

    Task<byte[]> ProjeDepoSandikRaporuPdfOlusturAsync(int projeId);

}
