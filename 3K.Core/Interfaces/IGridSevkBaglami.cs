using _3K.Core.Enums;

namespace _3K.Core.Interfaces;

/// <summary>
/// Grid sevk komutlarının kaydetmeden önce doldurduğu istek kapsamlı bağlam: seçilen sefer ve sevk edilen satırların
/// parti türü. Sevk kayıtları iş commit'inden sonra uzlaştırılır; bağlam yalnız yeni partinin seferini ve türünü
/// belirler. Bağlam boşsa kayıt sefersizdir. Komutun başka davranışı değişmez.
/// </summary>
public interface IGridSevkBaglami
{
    /// <summary>
    /// Seferi seçer. Sefer yoksa 404, Yükleniyor değilse 409 (satırlara dokunmadan önce çağrılır). Sefer satırı işlem
    /// sonuna kadar kilitlenir: aynı anda yola çıkarılan ya da iptal edilen sefere sevk eklenmez.
    /// </summary>
    Task SeferSecAsync(int gridSeferiId, CancellationToken cancellationToken);

    /// <summary>
    /// Sevk komutu bu satırın partisini gerçekten yazdı. Tür devam kararından gelir (<see cref="GridSevkPartiTuru.IlkSevk"/>
    /// = devam değil); <paramref name="oncekiGridSevkMiktari"/> satırın sevkten önceki (okunduğu andaki) parti miktarıdır.
    /// </summary>
    void SatirSevkEdildi(int cekiSatiriId, GridSevkPartiTuru partiTuru, decimal? oncekiGridSevkMiktari);
}
