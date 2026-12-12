using _3K.Core.Entities;
using _3K.Core.Models;

namespace _3K.Core.Interfaces
{
    /// <summary>
    /// Proje'ye özel repository — ilişkili verileri (Sandıklar, Cekiler→CekiSatırları)
    /// önceden yüklenmiş şekilde döndürür.
    /// EF Core Include detayları Infrastructure'da kalır. Liste metotları görünürlük kapsamını (Y-21) alır ve sayfalamadan
    /// önce uygular; bütün projeleri gören kapsamda sorgu değişmez.
    /// </summary>
    public interface IProjeRepository
    {
        Task<IEnumerable<Proje>> GetAllWithDetailsAsync(CancellationToken cancellationToken = default);
        Task<int> CountAsync(CancellationToken cancellationToken = default);
        Task<IEnumerable<Proje>> GetPagedWithDetailsAsync(int page, int pageSize, CancellationToken cancellationToken = default);

        /// <summary>
        /// Süzülmüş, sayfalı proje listesi (ilişkiler yüklü; müdür kullanıcısı yüklenmez, adı
        /// <see cref="ProjeMuduruAdlariAsync"/> ile okunur). <paramref name="projeMuduruKullaniciId"/> verilirse yalnız müdürü o
        /// kullanıcı olan projeler gelir (Madde 2).
        /// </summary>
        Task<(IEnumerable<Proje> Items, int TotalCount)> GetFilteredPagedAsync(
            int? projeTipiId, string? searchTerm, bool? isSevkEdilen, int? projeMuduruKullaniciId,
            int pageNumber, int pageSize, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default);

        /// <summary>
        /// Aynı liste, ayrıca yalnız <paramref name="tipKapsami"/> içindeki tipler (dashboard proje tipi izni). Bütün tipleri
        /// gören kümede sorgu yukarıdakiyle aynıdır.
        /// </summary>
        Task<(IEnumerable<Proje> Items, int TotalCount)> GetFilteredPagedAsync(
            int? projeTipiId, string? searchTerm, bool? isSevkEdilen, int? projeMuduruKullaniciId,
            int pageNumber, int pageSize, ProjeGorunurlukKapsami kapsam, ProjeTipiKapsami tipKapsami,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Verilen müdür kullanıcılarının adı soyadı (kullanıcı kimliği → ad). Yalnız ad okunur: kullanıcı varlığı (parola özeti,
        /// 2FA alanları) listeye yüklenmez. Silinmiş kullanıcı sözlükte yer almaz.
        /// </summary>
        Task<IReadOnlyDictionary<int, string>> ProjeMuduruAdlariAsync(
            IReadOnlyCollection<int> kullaniciIdleri, CancellationToken cancellationToken = default);

        /// <summary>
        /// Dropdown'lar için hafif proje listesi — Include yok, sadece Proje tablosu.
        /// </summary>
        Task<IEnumerable<Proje>> GetAllLightAsync(ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default);

        /// <summary>
        /// Süzülmüş hafif liste; <paramref name="projeMuduruKullaniciId"/> verilirse yalnız müdürü o kullanıcı olan projeler (seçili
        /// kimlikler <paramref name="includeIds"/> yine eklenir).
        /// </summary>
        Task<IEnumerable<Proje>> GetLightFilteredAsync(
            int? projeTipiId,
            string? searchTerm,
            bool? isSevkEdilen,
            int? projeMuduruKullaniciId,
            int take,
            IReadOnlyCollection<int>? includeIds,
            ProjeGorunurlukKapsami kapsam,
            CancellationToken cancellationToken = default);
    }
}
