using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.DTOs;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridIslemleri.Queries
{
    /// <summary>
    /// Grid Sahası görünümü, ürünler: Grid sahasına gelmiş ürünler (Tam/Eksik Geldi) ve sahada sonuçlananlar (Trafo
    /// Sevk, Grid Kapandı), proje tipinden bağımsız tek listede. Varsayılan kapsam Grid'de bekleyenler (3K'ya ulaşmamış
    /// miktarı olanlar; Trafo Sevk'in Grid'e gelen payı dahil, Grid Kapandı hariç); "tümü" dört durumdaki her ürünü
    /// gösterir; "irsaliyesiz" bunlardan irsaliyesiz sevk kaydı olanları. Sevk edilmiş sandık ya da proje satırları her
    /// kapsamda Grid iş listesindeki gibi dışarıdadır. Her satır irsaliyeye girebilir miktarı, engeli, irsaliyesiz miktarı ve
    /// aktif partinin sefer kayıtlarını taşır (Faz 5). Salt okunurdur; ekran kodu <c>grid-saha-gorunumu</c> R.
    /// </summary>
    public sealed class GetGridSahaUrunleriQuery
        : PaginatedQuery<Result<GridSahaUrunleriDto>>, ISecuredRequest, IRequiresMenuPermission
    {
        public string RequiredMenuKod => YetkiKodlari.Sandik.GridSahaGorunumu;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;

        /// <summary><see cref="GridSahaKapsami"/> değerlerinden biri; boşsa Grid'de bekleyenler.</summary>
        public string? Kapsam { get; set; }
        /// <summary>Proje no, müşteri, barkod, ürün açıklaması, ölçü resmi poz no ve sandık numarasında arar.</summary>
        public string? Arama { get; set; }
        public int? ProjeTipiId { get; set; }
        public int? ProjeId { get; set; }
        /// <summary>Tam Geldi (8), Eksik Geldi (9), Trafo Sevk (11) veya Grid Kapandı (14).</summary>
        public int? GridDurumuId { get; set; }
        /// <summary><see cref="GridSahaSiralama"/> değerlerinden biri; boşsa proje.</summary>
        public string? Siralama { get; set; }
        public bool Azalan { get; set; }
        /// <summary>
        /// Son mal kabul tarihi süzgeci (gün, iki uç dahil): satırın en son mal kabulü bu aralıktaysa listelenir; mal
        /// kabul kaydı olmayan satır süzgeç verilince düşer. Uçlardan biri boş bırakılabilir.
        /// </summary>
        public DateTime? MalKabulBaslangic { get; set; }
        public DateTime? MalKabulBitis { get; set; }

        /// <summary>Kabul edilen en eski / en yeni tarih (taşmayı önler).</summary>
        public static readonly DateTime EnErkenTarih = new(2000, 1, 1);
        public static readonly DateTime EnGecTarih = new(2100, 12, 31);
    }

    /// <summary>Grid Sahası ürün listesinin kapsamı.</summary>
    public static class GridSahaKapsami
    {
        /// <summary>Gelmiş ve 3K'ya ulaşmamış miktarı olan (Grid'de bekleyen) ürünler.</summary>
        public const string Bekleyen = "bekleyen";
        /// <summary>Grid'e gelmiş ve sahada sonuçlanmış bütün ürünler (3K'ya gönderilmiş, trafoya giden ve Grid'de kapanan dahil).</summary>
        public const string Tumu = "tumu";
        /// <summary>
        /// "Tümü" kapsamındaki satırlardan irsaliyesiz sevk kaydı olanlar (Grid ürünler ekranından irsaliyesiz sevk edilmiş;
        /// Grid Nakliye Faz 5).
        /// </summary>
        public const string Irsaliyesiz = "irsaliyesiz";

        public static bool Gecerli(string? deger) =>
            string.IsNullOrWhiteSpace(deger) || deger.Trim().ToLowerInvariant() is Bekleyen or Tumu or Irsaliyesiz;

        public static bool TumuMu(string? deger) => string.Equals(deger?.Trim(), Tumu, StringComparison.OrdinalIgnoreCase);

        public static bool IrsaliyesizMi(string? deger) => string.Equals(deger?.Trim(), Irsaliyesiz, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Grid Sahası'nın irsaliyesiz sevkleri (Grid Nakliye Faz 5): yolda irsaliyesiz sevk kayıtları
    /// (<c>GridIrsaliyeKurali.IrsaliyesizKayitIfadesi</c>: sefersiz, Yolda, teslim alınan 0, parti açık, projeli); bütün proje
    /// tipleri (G-111), en yeni sevk önce, sunucuda sayfalı; arama proje no, barkod ve ürün açıklamasında (en çok 100).
    /// İrsaliye penceresinin sepetine eklenir. Salt okunurdur; ekran kodu <c>grid-saha-gorunumu</c> R.
    /// </summary>
    public sealed class GetGridSahaIrsaliyesizSevklerQuery
        : IRequest<Result<SayfaliSonuc<GridSevkKaydiModeli>>>, ISecuredRequest, IRequiresMenuPermission
    {
        public string RequiredMenuKod => YetkiKodlari.Sandik.GridSahaGorunumu;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;

        public string? Arama { get; set; }
        public int? Sayfa { get; set; }
        public int? Boyut { get; set; }
    }

    /// <summary>
    /// İrsaliyesiz sevk listesini sefer servisinden okur (süzme, sıralama, sayfalama veritabanında); Y-21: yalnız görünen
    /// projelerin kayıtları.
    /// </summary>
    public sealed class GetGridSahaIrsaliyesizSevklerQueryHandler(IGridSeferService seferler, IProjeGorunurlukService gorunurluk)
        : IRequestHandler<GetGridSahaIrsaliyesizSevklerQuery, Result<SayfaliSonuc<GridSevkKaydiModeli>>>
    {
        public async Task<Result<SayfaliSonuc<GridSevkKaydiModeli>>> Handle(
            GetGridSahaIrsaliyesizSevklerQuery request, CancellationToken cancellationToken) =>
            Result<SayfaliSonuc<GridSevkKaydiModeli>>.Success(
                await seferler.IrsaliyesizSevklerAsync(
                    request.Arama, request.Sayfa, request.Boyut, await gorunurluk.KapsamAsync(cancellationToken), cancellationToken));
    }

    /// <summary>Grid Sahası ürün listesinin sıralama alanları (istemciden gelen değer bu kümeyle sınırlıdır).</summary>
    public static class GridSahaSiralama
    {
        public const string Proje = "proje";
        public const string Bekleyen = "bekleyen";
        public const string Sandik = "sandik";
        /// <summary>Son mal kabul tarihi (canlı ∪ arşiv); mal kabul kaydı olmayan satırlar iki yönde de sondadır.</summary>
        public const string SonMalKabul = "son-mal-kabul";

        public static readonly IReadOnlyList<string> Hepsi = [Proje, Bekleyen, Sandik, SonMalKabul];

        public static bool Gecerli(string? deger) =>
            !string.IsNullOrWhiteSpace(deger) && Hepsi.Contains(deger.Trim().ToLowerInvariant());

        public static string Normalize(string? deger) =>
            Gecerli(deger) ? deger!.Trim().ToLowerInvariant() : Proje;
    }
}
