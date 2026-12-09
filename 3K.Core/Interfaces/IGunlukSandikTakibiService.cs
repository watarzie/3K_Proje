using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Core.Interfaces
{
    /// <summary>
    /// Günlük Sandık Takibi (C-22) ve raporu (R-10): seçilen günün kapanan ve kalite onayı alan sandıkları ile şu an onay
    /// bekleyen sandıklar. Bütün okumalar yalnız <c>kapsam</c> içindeki projelerin sandıklarını sayar (Y-21; sayfalama ve
    /// toplamdan önce). Yalnız okur.
    /// </summary>
    public interface IGunlukSandikTakibiService
    {
        /// <summary>Üç sayaç.</summary>
        Task<GunlukSandikOzeti> OzetAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken);

        /// <summary>Seçilen liste, veritabanında süzülmüş, sıralanmış ve sayfalanmış.</summary>
        Task<SayfaliSonuc<GunlukSandikSatiri>> SandiklarAsync(GunlukSandikKriteri kriter, GunlukSandikListesi liste,
            ProjeGorunurlukKapsami kapsam, int? sayfa, int? boyut, CancellationToken cancellationToken);

        /// <summary>Özet, üç liste ve uygunsuz maddeler; PDF.</summary>
        Task<byte[]> PdfOlusturAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken);

        /// <summary>PDF ile aynı içerik; Excel.</summary>
        Task<byte[]> ExcelOlusturAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken);
    }
}
