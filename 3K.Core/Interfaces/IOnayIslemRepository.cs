using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Core.Interfaces
{
    public interface IOnayIslemRepository
    {
        Task<OnayBekleyenIslem?> GetByIdNoTrackingAsync(
            int id,
            CancellationToken cancellationToken = default);

        Task<bool> OnayKarariniAlVeCalistirmayiBaslatAsync(
            int id,
            int kararVerenKullaniciId,
            DateTime kararTarihi,
            CancellationToken cancellationToken = default);

        Task<bool> ReddetAsync(
            int id,
            int kararVerenKullaniciId,
            DateTime kararTarihi,
            string kararAciklamasi,
            CancellationToken cancellationToken = default);

        Task<bool> CalistirmayiTamamlaAsync(
            int id,
            int kararVerenKullaniciId,
            OnayCalistirmaDurumu durum,
            DateTime bitisTarihi,
            string? kullaniciyaGuvenliHata,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Onay geçmişi. Y-21: kullanıcının kendi talebi ve verdiği karar her zaman; onay yetkisiyle görülen bekleyen kayıt
        /// yalnız onay kuyruğuyla aynı görünürlük koşulunda (<paramref name="gorunurluk"/>) döner.
        /// <paramref name="tumKayitlariGorebilir"/> (<c>onay-gecmisi-tumu</c> R) başkasının talebini ve kararını da aynı
        /// görünürlük koşuluyla açar (Finans PO iş onayı hariç).
        /// </summary>
        Task<OnayGecmisiSayfaliSonuc> GetGecmisAsync(
            int kullaniciId,
            bool bekleyenleriGorebilir,
            bool tumKayitlariGorebilir,
            OnayErisimKapsami erisimKapsami,
            OnayGecmisiFiltresi filtre,
            ProjeGorunurlukKapsami gorunurluk,
            CancellationToken cancellationToken = default);

        /// <summary>Geçmiş kaydının detayı; listeyle aynı küme (görünmeyen kayıt olmayanla aynı: <c>null</c>).</summary>
        Task<OnayGecmisiKaydi?> GetGecmisDetayiAsync(
            int id,
            int kullaniciId,
            bool bekleyenleriGorebilir,
            bool tumKayitlariGorebilir,
            OnayErisimKapsami erisimKapsami,
            ProjeGorunurlukKapsami gorunurluk,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Kullanıcının onaylayabileceği bekleyen işlemler. Y-21: projeli kayıt yalnız <paramref name="gorunurluk"/>
        /// kapsamındaysa döner; projesiz kayıt (proje bağlamı olmayan işlem) onay yetkisine göre görünür kalır.
        /// </summary>
        Task<IReadOnlyList<OnayBekleyenSorguKaydi>> GetYetkiliBekleyenlerAsync(
            int kullaniciId,
            OnayErisimKapsami erisimKapsami,
            ProjeGorunurlukKapsami gorunurluk,
            CancellationToken cancellationToken = default);

        /// <summary>Aynı kümenin sayısı (<see cref="GetYetkiliBekleyenlerAsync"/>).</summary>
        Task<int> GetYetkiliBekleyenSayisiAsync(
            int kullaniciId,
            OnayErisimKapsami erisimKapsami,
            ProjeGorunurlukKapsami gorunurluk,
            CancellationToken cancellationToken = default);

        Task<CekiRevizyonOnizlemeKaydi?> GetRevizyonOnizlemeKaydiAsync(
            int talepId,
            int talepEdenKullaniciId,
            int? projeId,
            CancellationToken cancellationToken = default);
    }
}
