using _3K.Application.Common;
using _3K.Application.Features.UcKIslemleri.DTOs;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Features.UcKIslemleri.Queries
{
    /// <summary>
    /// 3K Sahası görünümü, ürünler: 3K Sahası'nda bulunan (açık ve Kapandı sandıklara konan düşüldükten sonra, yani sandık
    /// dışında miktarı pozitif, <see cref="UcKSorgulari.SahadaGorunurIfadesi"/>; tahsissiz satırın sandığı Kapandı ise
    /// görünmez) ve sevk edilmemiş çeki satırları, proje tipinden bağımsız tek listede. Sevk kilidi Grid Sahası ile ortaktır
    /// (<see cref="GridSorgulari.SevkKilidiDisinda"/>; satır bazlıdır, bölünmüş satırın bir parçası sevkliyse satır düşer).
    /// "sandik-disi" kapsamı eski istemci için kabul edilir ve "tumu" ile aynı sonucu verir. Salt okunurdur; ekran kodu
    /// <c>uck-saha-gorunumu</c> R, proje bağlamı yoktur.
    /// </summary>
    public sealed class GetUcKSahaUrunleriQuery
        : PaginatedQuery<Result<UcKSahaUrunleriDto>>, ISecuredRequest, IRequiresMenuPermission
    {
        public string RequiredMenuKod => YetkiKodlari.Sandik.UcKSahaGorunumu;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;

        /// <summary><see cref="UcKSahaKapsami"/> değerlerinden biri; boşsa tümü.</summary>
        public string? Kapsam { get; set; }
        /// <summary>Proje no, müşteri, barkod, ürün açıklaması, ölçü resmi poz no ve sandık numarasında arar.</summary>
        public string? Arama { get; set; }
        public int? ProjeTipiId { get; set; }
        public int? ProjeId { get; set; }
        /// <summary>Satırın güncel 3K durumu; <see cref="UcKSahaKurali.ListeDurumlari"/> ile sınırlıdır.</summary>
        public int? UcKDurumuId { get; set; }
        /// <summary><see cref="UcKSahaSiralama"/> değerlerinden biri; boşsa proje.</summary>
        public string? Siralama { get; set; }
        public bool Azalan { get; set; }
        /// <summary>
        /// Son karşılama tarihi süzgeci (gün, iki uç dahil): satırın en son karşılaması bu aralıktaysa listelenir;
        /// karşılama kaydı olmayan satır süzgeç verilince düşer. Uçlardan biri boş bırakılabilir.
        /// </summary>
        public DateTime? KarsilamaBaslangic { get; set; }
        public DateTime? KarsilamaBitis { get; set; }

        /// <summary>Kabul edilen en eski / en yeni tarih (taşmayı önler).</summary>
        public static readonly DateTime EnErkenTarih = new(2000, 1, 1);
        public static readonly DateTime EnGecTarih = new(2100, 12, 31);
    }

    /// <summary>3K Sahası ürün listesinin kapsamı.</summary>
    public static class UcKSahaKapsami
    {
        /// <summary>3K'da bulunan bütün satırlar.</summary>
        public const string Tumu = "tumu";
        /// <summary>
        /// Eski kapsam (10.12.2026'dan beri <see cref="Tumu"/> ile aynı sonuç): 3K Sahası listesi zaten yalnız sandık dışında
        /// miktarı kalan satırlardır. Eski istemci kırılmasın diye doğrulamada kabul edilir.
        /// </summary>
        public const string SandikDisi = "sandik-disi";

        public static bool Gecerli(string? deger) =>
            string.IsNullOrWhiteSpace(deger) || deger.Trim().ToLowerInvariant() is Tumu or SandikDisi;
    }

    /// <summary>3K Sahası ürün listesinin sıralama alanları (istemciden gelen değer bu kümeyle sınırlıdır).</summary>
    public static class UcKSahaSiralama
    {
        public const string Proje = "proje";
        public const string Sandik = "sandik";
        /// <summary>3K Sahası'ndaki (sandığa konmamış) miktar.</summary>
        public const string Miktar = "miktar";
        /// <summary>Son karşılama tarihi (canlı ∪ arşiv); karşılama kaydı olmayan satırlar iki yönde de sondadır.</summary>
        public const string SonKarsilama = "son-karsilama";

        public static readonly IReadOnlyList<string> Hepsi = [Proje, Sandik, Miktar, SonKarsilama];

        public static bool Gecerli(string? deger) =>
            !string.IsNullOrWhiteSpace(deger) && Hepsi.Contains(deger.Trim().ToLowerInvariant());

        public static string Normalize(string? deger) =>
            Gecerli(deger) ? deger!.Trim().ToLowerInvariant() : Proje;
    }
}
