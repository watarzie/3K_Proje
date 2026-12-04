using _3K.Application.Common;
using _3K.Application.Features.UcKIslemleri.DTOs;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Features.UcKIslemleri.Queries
{
    /// <summary>
    /// 3K Sahası görünümü, karşılama kayıtları: 3K personelinin yaptığı karşılamalar (kim, ne zaman, hangi ürün, kaç adet)
    /// canlı ve arşiv hareket tablolarından birlikte okunur. Varsayılan aralık son 30 gün, varsayılan tür yalnız karşılama
    /// (<see cref="UcKHareketTuru.Karsilama"/>); eski toplu durum güncellemesi istenirse eklenir. Salt okunurdur; ekran kodu
    /// <c>uck-saha-gorunumu</c> R, proje bağlamı yoktur.
    /// </summary>
    public sealed class GetUcKKarsilamaGecmisiQuery
        : PaginatedQuery<Result<UcKKarsilamaGecmisiDto>>, ISecuredRequest, IRequiresMenuPermission
    {
        /// <summary>Varsayılan aralık (gün): bitişten geriye.</summary>
        public const int VarsayilanGun = 30;

        public string RequiredMenuKod => YetkiKodlari.Sandik.UcKSahaGorunumu;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;

        public DateTime? Baslangic { get; set; }
        public DateTime? Bitis { get; set; }
        public int? KullaniciId { get; set; }
        /// <summary>Kaydın çeki satırının projesi (satır yoksa hareketin projesi).</summary>
        public int? ProjeId { get; set; }
        /// <summary>Proje no, ürün (referans metni), kullanıcı adı ve açıklamada arar.</summary>
        public string? Arama { get; set; }
        /// <summary><see cref="UcKKarsilamaTuru"/> değerlerinden biri; boşsa yalnız karşılama.</summary>
        public string? Tur { get; set; }

        /// <summary>Kabul edilen en eski / en yeni tarih (taşmayı ve sınırsız taramayı önler).</summary>
        public static readonly DateTime EnErkenTarih = new(2000, 1, 1);
        public static readonly DateTime EnGecTarih = new(2100, 12, 31);

        /// <summary>
        /// Uygulanan gün aralığı (iki uç dahil): bitiş verilmezse bugün, başlangıç verilmezse bitişten
        /// <see cref="VarsayilanGun"/> gün öncesi. Doğrulayıcı en fazla bir yıl sınırını bu aralıkla denetler; yalnız
        /// bir ucun verilmesi sınırı delmez.
        /// </summary>
        public (DateTime Baslangic, DateTime Bitis) EtkinAralik(DateTime bugun)
        {
            var bitis = (Bitis ?? bugun).Date;
            return ((Baslangic ?? bitis.AddDays(-VarsayilanGun)).Date, bitis);
        }
    }

    /// <summary>Karşılama kayıtlarının tür seçimi (istemciden gelen değer bu kümeyle sınırlıdır).</summary>
    public static class UcKKarsilamaTuru
    {
        public const string Karsilama = "karsilama";
        /// <summary>Eski toplu durum güncellemesi (tek kayıt, çok ürün).</summary>
        public const string Toplu = "toplu";
        public const string Hepsi = "hepsi";

        public static bool Gecerli(string? deger) =>
            string.IsNullOrWhiteSpace(deger) || deger.Trim().ToLowerInvariant() is Karsilama or Toplu or Hepsi;

        public static UcKHareketTuru Cevir(string? deger) => deger?.Trim().ToLowerInvariant() switch
        {
            Toplu => UcKHareketTuru.Toplu,
            Hepsi => UcKHareketTuru.Karsilama | UcKHareketTuru.Toplu,
            _ => UcKHareketTuru.Karsilama
        };
    }
}
