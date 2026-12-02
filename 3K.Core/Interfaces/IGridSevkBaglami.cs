using _3K.Core.Enums;

namespace _3K.Core.Interfaces;

/// <summary>
/// Grid sevk uygulamasının kaydetmeden önce doldurduğu istek kapsamlı bağlam: sevk edilen satırların parti türü ve
/// sevkten önceki parti miktarı. Sevk kayıtları iş commit'inden sonra uzlaştırılır; bağlam yalnız partinin yeni mi yoksa
/// aynı partinin düzeltmesi mi olduğunu belirler (devam partisi aynı miktarla da yeni partidir). Kayıt sefersizdir; sefere
/// (irsaliyeye) yalnız Grid Sahası'ndaki irsaliye komutları yazar. Grid/3K davranışını değiştirmez.
/// </summary>
public interface IGridSevkBaglami
{
    /// <summary>
    /// Sevk bu satırın partisini gerçekten yazdı. Tür devam kararından gelir (<see cref="GridSevkPartiTuru.IlkSevk"/>
    /// = devam değil); <paramref name="oncekiGridSevkMiktari"/> satırın sevkten önceki (okunduğu andaki) parti miktarıdır.
    /// </summary>
    void SatirSevkEdildi(int cekiSatiriId, GridSevkPartiTuru partiTuru, decimal? oncekiGridSevkMiktari);
}
