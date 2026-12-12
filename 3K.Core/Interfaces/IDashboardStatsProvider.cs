namespace _3K.Core.Interfaces
{
    /// <summary>
    /// Dashboard özet istatistiklerini SQL aggregate sorgularıyla hesaplar.
    /// Implementasyon Infrastructure katmanında, AppDbContext kullanır.
    /// </summary>
    public interface IDashboardStatsProvider
    {
        /// <summary>
        /// Özet; bütün sayılar <paramref name="kapsam"/> içindeki projelerden (Y-21) ve yalnız <paramref name="projeTipleri"/>
        /// tiplerinden. Proje tipi özetleri yalnız görünen tipler için döner; bütün tipleri gören kümede sorgular değişmez.
        /// </summary>
        Task<Entities.DashboardOzetRawStats> GetOzetStatsAsync(
            Models.ProjeGorunurlukKapsami kapsam,
            Models.ProjeTipiKapsami projeTipleri,
            CancellationToken ct = default);
    }
}
