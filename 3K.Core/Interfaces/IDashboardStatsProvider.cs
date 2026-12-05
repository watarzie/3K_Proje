namespace _3K.Core.Interfaces
{
    /// <summary>
    /// Dashboard özet istatistiklerini SQL aggregate sorgularıyla hesaplar.
    /// Implementasyon Infrastructure katmanında, AppDbContext kullanır.
    /// </summary>
    public interface IDashboardStatsProvider
    {
        /// <summary>Özet; bütün sayılar <paramref name="kapsam"/> içindeki projelerden (Y-21).</summary>
        Task<Entities.DashboardOzetRawStats> GetOzetStatsAsync(Models.ProjeGorunurlukKapsami kapsam, CancellationToken ct = default);
    }
}
