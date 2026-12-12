using Microsoft.EntityFrameworkCore;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Repositories
{
    public class ProjeRepository : IProjeRepository
    {
        private readonly AppDbContext _context;

        public ProjeRepository(AppDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// S-11 liste görünürlüğü. Sevk edilenler kayıtlı Sevk Edildi/Kısmi Sevk durumundaki veya fiziksel sevkli
        /// sandığı olan projelerdir. Aktif liste yalnız kayıtlı tam Sevk Edildi durumunu dışlar; Kısmi Sevk iki
        /// listede de bulunur. G1: sevkiyat kilidi kayıt korunarak açılmış (düzeltmesi açık sevkli sandığı olan)
        /// saha/yedek projesi, durumu Sevk Edildi kalsa da kendi modül listesine döner.
        /// </summary>
        internal static IQueryable<Proje> SevkFiltresi(IQueryable<Proje> query, bool isSevkEdilen) => isSevkEdilen
            ? query.Where(p =>
                p.DurumId == (int)ProjeDurum.SevkEdildi ||
                p.DurumId == (int)ProjeDurum.EksikSevkEdildi ||
                p.Sandiklar.Any(s => s.DurumId == (int)SandikDurum.Sevkedildi))
            : query.Where(p =>
                p.DurumId != (int)ProjeDurum.SevkEdildi ||
                ((p.ProjeTipiId == (int)ProjeTipi.Saha || p.ProjeTipiId == (int)ProjeTipi.Yedek) &&
                 p.Sandiklar.Any(s => s.DurumId == (int)SandikDurum.Sevkedildi && s.SevkiyatDuzeltmeAcikMi)));

        /// <summary>
        /// Proje listesinin tip, sevk ve görünürlük süzgeci (Y-21, S-11). Liste, açılır liste ve müdür süzgecinin seçenekleri
        /// (<c>ProjeMuduruService.SecenekleriAsync</c>) aynı ifadeyi kullanır ki seçenekte görünen müdür listede de bulunsun.
        /// </summary>
        internal static IQueryable<Proje> ListeSuzgeci(
            IQueryable<Proje> query, int? projeTipiId, bool? isSevkEdilen, ProjeGorunurlukKapsami kapsam)
        {
            query = query.Gorunenler(kapsam);
            if (projeTipiId.HasValue)
                query = query.Where(p => p.ProjeTipiId == projeTipiId.Value);
            if (isSevkEdilen.HasValue)
                query = SevkFiltresi(query, isSevkEdilen.Value);
            return query;
        }

        public async Task<IEnumerable<Proje>> GetAllWithDetailsAsync(CancellationToken cancellationToken = default)
        {
            return await _context.Projeler
                .Include(p => p.Sandiklar)
                    .ThenInclude(s => s.SandikIcerikleri)
                        .ThenInclude(si => si.CekiSatiri)
                .Include(p => p.Cekiler)
                    .ThenInclude(c => c.CekiSatirlari)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync(cancellationToken);
        }

        public async Task<int> CountAsync(CancellationToken cancellationToken = default)
        {
            return await _context.Projeler.CountAsync(cancellationToken);
        }

        public async Task<IEnumerable<Proje>> GetPagedWithDetailsAsync(int page, int pageSize, CancellationToken cancellationToken = default)
        {
            var safePage = Math.Max(page, 1);
            var safePageSize = Math.Clamp(pageSize, 1, 100);

            return await _context.Projeler
                .OrderByDescending(p => p.CreatedDate)
                .ThenByDescending(p => p.Id)
                .Skip((safePage - 1) * safePageSize)
                .Take(safePageSize)
                .Include(p => p.Sandiklar)
                    .ThenInclude(s => s.SandikIcerikleri)
                        .ThenInclude(si => si.CekiSatiri)
                .Include(p => p.Cekiler)
                    .ThenInclude(c => c.CekiSatirlari)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync(cancellationToken);
        }

        public Task<(IEnumerable<Proje> Items, int TotalCount)> GetFilteredPagedAsync(
            int? projeTipiId, string? searchTerm, bool? isSevkEdilen, int? projeMuduruKullaniciId,
            int pageNumber, int pageSize, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default) =>
            GetFilteredPagedAsync(projeTipiId, searchTerm, isSevkEdilen, projeMuduruKullaniciId, pageNumber, pageSize, kapsam,
                ProjeTipiKapsami.Tumu, cancellationToken);

        public async Task<(IEnumerable<Proje> Items, int TotalCount)> GetFilteredPagedAsync(
            int? projeTipiId, string? searchTerm, bool? isSevkEdilen, int? projeMuduruKullaniciId,
            int pageNumber, int pageSize, ProjeGorunurlukKapsami kapsam, ProjeTipiKapsami tipKapsami,
            CancellationToken cancellationToken = default)
        {
            // Y-21 liste süzgeci: Count ve sayfa aynı süzülmüş kümeden. Tip kapsamı bütün tiplerde sorguyu değiştirmez.
            var query = tipKapsami.Suz(
                ListeSuzgeci(_context.Projeler.AsQueryable(), projeTipiId, isSevkEdilen, kapsam), p => p.ProjeTipiId);

            if (projeMuduruKullaniciId.HasValue)
                query = query.Where(p => p.ProjeMuduruKullaniciId == projeMuduruKullaniciId.Value);

            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                var lower = searchTerm.ToLower();
                query = query.Where(p =>
                    p.ProjeNo.ToLower().Contains(lower) ||
                    p.Musteri.ToLower().Contains(lower));
            }

            var totalCount = await query.CountAsync(cancellationToken);

            var safePage = Math.Max(pageNumber, 1);
            var safePageSize = Math.Clamp(pageSize, 1, 100);

            var items = await query
                .OrderByDescending(p => p.CreatedDate)
                .ThenByDescending(p => p.Id)
                .Skip((safePage - 1) * safePageSize)
                .Take(safePageSize)
                .Include(p => p.Sandiklar)
                    .ThenInclude(s => s.SandikIcerikleri)
                        .ThenInclude(si => si.CekiSatiri)
                .Include(p => p.Cekiler)
                    .ThenInclude(c => c.CekiSatirlari)
                .Include(p => p.FotografBaglantilari)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync(cancellationToken);

            return (items, totalCount);
        }

        public async Task<IReadOnlyDictionary<int, string>> ProjeMuduruAdlariAsync(
            IReadOnlyCollection<int> kullaniciIdleri, CancellationToken cancellationToken = default)
        {
            if (kullaniciIdleri.Count == 0)
                return new Dictionary<int, string>();

            // Yalnız ad projekte edilir; kullanıcı varlığı (parola özeti, 2FA alanları) belleğe alınmaz.
            return await _context.Kullanicilar
                .AsNoTracking()
                .Where(k => kullaniciIdleri.Contains(k.Id))
                .ToDictionaryAsync(k => k.Id, k => k.AdSoyad, cancellationToken);
        }

        /// <summary>
        /// Dropdown'lar için hafif proje listesi — Include yok, sadece Proje tablosu.
        /// </summary>
        public async Task<IEnumerable<Proje>> GetAllLightAsync(ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default)
        {
            return await _context.Projeler
                .AsNoTracking()
                .Gorunenler(kapsam)
                .ToListAsync(cancellationToken);
        }

        public async Task<IEnumerable<Proje>> GetLightFilteredAsync(
            int? projeTipiId,
            string? searchTerm,
            bool? isSevkEdilen,
            int? projeMuduruKullaniciId,
            int take,
            IReadOnlyCollection<int>? includeIds,
            ProjeGorunurlukKapsami kapsam,
            CancellationToken cancellationToken = default)
        {
            var safeTake = Math.Clamp(take, 1, 100);
            var query = ListeSuzgeci(_context.Projeler.AsNoTracking().AsQueryable(), projeTipiId, isSevkEdilen, kapsam);

            if (projeMuduruKullaniciId.HasValue)
                query = query.Where(p => p.ProjeMuduruKullaniciId == projeMuduruKullaniciId.Value);

            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                var lower = searchTerm.Trim().ToLower();
                query = query.Where(p =>
                    p.ProjeNo.ToLower().Contains(lower) ||
                    p.Musteri.ToLower().Contains(lower) ||
                    (p.Lokasyon != null && p.Lokasyon.ToLower().Contains(lower)));
            }

            var filtered = await query
                .OrderByDescending(p => p.CreatedDate)
                .ThenByDescending(p => p.Id)
                .Take(safeTake)
                .ToListAsync(cancellationToken);

            var selectedIds = includeIds?
                .Where(id => id > 0)
                .Distinct()
                .ToArray() ?? [];

            if (selectedIds.Length == 0)
                return filtered;

            var mevcutIds = filtered.Select(p => p.Id).ToHashSet();
            var eksikSeciliIds = selectedIds.Where(id => !mevcutIds.Contains(id)).ToArray();
            if (eksikSeciliIds.Length == 0)
                return filtered;

            // Seçili kimlikler de süzülür: istemcinin verdiği kimlik görünmeyen projeyi listeye sokmaz.
            var included = await _context.Projeler
                .AsNoTracking()
                .Gorunenler(kapsam)
                .Where(p => eksikSeciliIds.Contains(p.Id))
                .ToListAsync(cancellationToken);

            return filtered
                .Concat(included)
                .GroupBy(p => p.Id)
                .Select(g => g.First())
                .OrderByDescending(p => p.CreatedDate)
                .ThenByDescending(p => p.Id)
                .ToList();
        }
    }
}
