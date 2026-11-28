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
    /// Seferi seçer. Sefer yoksa 404; iptal edilmiş ya da irsaliye ek süresini aşmış yola çıkmış seferse 409
    /// (<see cref="Models.GridIrsaliyeKurali.EkDurumu"/>; satırlara dokunmadan önce çağrılır). Ek süresi içindeki yola çıkmış
    /// sefere sevk kesilmiş irsaliyeye sonradan eklenir; bunun için <paramref name="irsaliyeyeEkOnayi"/> true olmalıdır
    /// (değilse 409: kullanıcı istemeden kesilmiş irsaliyeye ek yapmasın). Yükleniyor seferde onay yok sayılır. Sefer satırı
    /// işlem sonuna kadar kilitlenir: aynı anda iptal edilen ya da yola çıkarılan sefere sevk bu denetimi atlayamaz.
    /// </summary>
    Task SeferSecAsync(int gridSeferiId, bool irsaliyeyeEkOnayi, CancellationToken cancellationToken);

    /// <summary>
    /// Sevk komutu bu satırın partisini gerçekten yazdı. Tür devam kararından gelir (<see cref="GridSevkPartiTuru.IlkSevk"/>
    /// = devam değil); <paramref name="oncekiGridSevkMiktari"/> satırın sevkten önceki (okunduğu andaki) parti miktarıdır.
    /// </summary>
    void SatirSevkEdildi(int cekiSatiriId, GridSevkPartiTuru partiTuru, decimal? oncekiGridSevkMiktari);
}
