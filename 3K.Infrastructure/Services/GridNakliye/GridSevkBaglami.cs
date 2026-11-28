using Microsoft.EntityFrameworkCore;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// İstek kapsamındaki Grid sevk bağlamının durumu: seçilen sefer ve sevk komutunun partisini yazdığı satırlar. Bağımlılığı
/// yoktur; böylece <see cref="Data.Interceptors.GridSevkKaydiInterceptor"/> bunu, DbContext'e bağımlı olan
/// <see cref="GridSevkBaglami"/> olmadan alabilir (DbContext → interceptor → bağlam → DbContext döngüsü kurulmaz).
/// </summary>
public sealed class GridSevkBaglamDurumu
{
    private readonly Dictionary<int, SatirSevki> _satirlar = new();

    /// <summary>Sevk komutunda seçilen ve doğrulanan sefer; seçilmediyse kayıt sefersizdir.</summary>
    public int? SeciliSeferId { get; internal set; }

    internal void SatirEkle(int cekiSatiriId, GridSevkPartiTuru partiTuru, decimal? oncekiGridSevkMiktari) =>
        _satirlar[cekiSatiriId] = new SatirSevki(partiTuru, oncekiGridSevkMiktari);

    /// <summary>Sevk komutu bu satırın partisini yazdıysa türü ve sevkten önceki parti miktarı; yazmadıysa <c>null</c>.</summary>
    public SatirSevki? Satir(int cekiSatiriId) => _satirlar.GetValueOrDefault(cekiSatiriId);

    /// <summary>
    /// Satırın sevki yakalandı: aynı istekteki sonraki bir kaydetme (ör. sandık kontrolü) bunu ikinci kez saymasın.
    /// </summary>
    public void SatirIslendi(int cekiSatiriId) => _satirlar.Remove(cekiSatiriId);

    /// <summary>Sevk komutunun bir satır için bıraktığı ipucu.</summary>
    public sealed record SatirSevki(GridSevkPartiTuru PartiTuru, decimal? OncekiGridSevkMiktari);
}

/// <summary>
/// <see cref="IGridSevkBaglami"/>: sefer seçimini doğrular ve sefer satırını işlem sonuna kadar kilitler; sevk edilen
/// satırları durum nesnesine yazar.
/// </summary>
internal sealed class GridSevkBaglami(AppDbContext context, GridSevkBaglamDurumu durum) : IGridSevkBaglami
{
    public async Task SeferSecAsync(int gridSeferiId, bool irsaliyeyeEkOnayi, CancellationToken cancellationToken)
    {
        // FOR UPDATE: aynı anda yola çıkarılan ya da iptal edilen seferle yarışta biri bekler. Öteki sefer satırını
        // değiştirip commit ederse bekleyen Serializable sevk serileştirme hatasıyla (409) durur ve satıra dokunmaz;
        // değiştirmeden biterse bekleyen kilidi alır ve aynı durumu denetler. Kilit sevk transaction'ı bitince kalkar.
        // xmin (sürüm) "*" içinde gelmediği için ayrıca seçilir.
        var sefer = (await context.GridSeferleri
                .FromSql($"SELECT *, xmin FROM \"GridSeferleri\" WHERE \"Id\" = {gridSeferiId} FOR UPDATE")
                .AsNoTracking()
                .ToListAsync(cancellationToken))
            .SingleOrDefault() ?? throw new KayitBulunamadiException(GridSeferKurali.BulunamadiMesaji);
        // Yükleniyor sefere bugünkü gibi; yola çıkmış sefere ek süresi içinde (unutulmuş ürün aynı araçla gitmiş, kesilmiş
        // irsaliyeye sonradan eklenir; işaret ve revizyon commit sonrası uzlaştırmada yazılır). İptal ya da süresi geçmiş 409.
        // Kullanıcı yola çıkmış seferi açıkça seçmiş olmalıdır: yükleniyor sanılan sefer arada yola çıktıysa ek istemeden olmasın.
        if (GridIrsaliyeKurali.SevkRetMesaji(GridIrsaliyeKurali.EkDurumu(sefer.Durum, sefer.CikisTarihi, TurkeyTime.Now), irsaliyeyeEkOnayi) is { } ret)
            throw IsKuraliException.Cakisma(ret);
        durum.SeciliSeferId = gridSeferiId;
    }

    public void SatirSevkEdildi(int cekiSatiriId, GridSevkPartiTuru partiTuru, decimal? oncekiGridSevkMiktari) =>
        durum.SatirEkle(cekiSatiriId, partiTuru, oncekiGridSevkMiktari);
}
