using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>İş kayıtları: seçim ve detay, özel iş oluşturma, iptal ve geri alma, finans tarihi ve fiyatlandırma.</summary>
public interface IFinansIsKaydiService
{
    Task<FinansSayfaliSonuc<FinansProjeSecenekModel>> ProjeSecenekleriAsync(string? arama, int pageNumber, int pageSize, CancellationToken cancellationToken);
    Task<IReadOnlyList<FinansIsKaydiModel>> IsKayitlariSecimAsync(IReadOnlyCollection<int> ids, CancellationToken cancellationToken);
    Task<FinansIsKaydiModel?> IsKaydiGetirAsync(int id, CancellationToken cancellationToken);
    Task<FinansIsKaydiModel> IsKaydiOlusturAsync(FinansIsKaydiKaydetModel model, CancellationToken cancellationToken);
    /// <summary>Münferit iş: ürünün iş tarihindeki tarifesiyle fiyatlanan özel iş; tarife yoksa 409.</summary>
    Task<FinansIsKaydiModel> MunferitIsOlusturAsync(FinansMunferitIsKaydetModel model, CancellationToken cancellationToken);
    Task<bool> IsKaydiIptalAsync(int id, string aciklama, CancellationToken cancellationToken);
    Task<bool> IsKaydiGeriAlAsync(int id, CancellationToken cancellationToken);
    Task<bool> OzelIsAylikDegerGuncelleAsync(int id, FinansAylikDegerModel model, CancellationToken cancellationToken);
    /// <summary>
    /// Tek seferlik (özel) işin sandık ölçüsü, kilosu ve açıklaması. Tutarı değiştirmez; PO açılmış işte de yapılır,
    /// iptal edilmiş işte yapılmaz. Özel iş değilse ya da yoksa <c>null</c>.
    /// </summary>
    Task<FinansIsKaydiModel?> OzelIsSandikBilgisiGuncelleAsync(int id, FinansOzelIsSandikBilgisiModel model, CancellationToken cancellationToken);
    Task<FinansIsKaydiModel?> FinansTarihiDegistirAsync(int id, FinansTarihiDegistirModel model, CancellationToken cancellationToken);
    Task<FinansIsKaydiModel?> FiyatlandirAsync(int id, FinansFiyatlandirmaModel model, CancellationToken cancellationToken);
    /// <summary>Ahşap/kontra m³'ü elle girer; bileşik toplam işin m³ miktarı olur, kayıt tarife fiyatlamasında kalır.</summary>
    Task<FinansIsKaydiModel?> HacimGirAsync(int id, FinansHacimModel model, CancellationToken cancellationToken);
}
