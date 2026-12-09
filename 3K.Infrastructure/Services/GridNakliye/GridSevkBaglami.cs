using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// İstek kapsamındaki Grid sevk bağlamının durumu: sevk komutunun partisini yazdığı satırlar (parti türü ve sevkten önceki
/// miktar) ve kayıtları irsaliye komutunun kendi transaction'ında yazılan satırlar. Bağımlılığı yoktur; böylece
/// <see cref="Data.Interceptors.GridSevkKaydiInterceptor"/> bunu, DbContext'e bağımlı olan servisler olmadan alabilir
/// (DbContext → interceptor → bağlam → DbContext döngüsü kurulmaz).
/// </summary>
public sealed class GridSevkBaglamDurumu
{
    private readonly Dictionary<int, SatirSevki> _satirlar = new();
    private readonly HashSet<int> _islemde = new();
    private readonly Dictionary<int, GridSevkIpucu> _islemIpuclari = new();

    internal void SatirEkle(int cekiSatiriId, GridSevkPartiTuru partiTuru, decimal? oncekiGridSevkMiktari) =>
        _satirlar[cekiSatiriId] = new SatirSevki(partiTuru, oncekiGridSevkMiktari);

    /// <summary>Sevk komutu bu satırın partisini yazdıysa türü ve sevkten önceki parti miktarı; yazmadıysa <c>null</c>.</summary>
    public SatirSevki? Satir(int cekiSatiriId) => _satirlar.GetValueOrDefault(cekiSatiriId);

    /// <summary>
    /// Satırın sevki yakalandı: aynı istekteki sonraki bir kaydetme (ör. sandık kontrolü) bunu ikinci kez saymasın.
    /// </summary>
    public void SatirIslendi(int cekiSatiriId) => _satirlar.Remove(cekiSatiriId);

    /// <summary>
    /// Bu satırların kayıtları irsaliye komutunun kendi transaction'ında yazılacak (Grid Nakliye Faz 5): interceptor bu
    /// satırların ipucunu commit sonrası uzlaştırmaya "değişmedi" olarak bırakır (uzlaştırma tutarlı bulur, yazmaz) ve
    /// gerçek ipucunu <see cref="IslemIpucu"/> için saklar.
    /// </summary>
    internal void IslemdeYazilacak(IEnumerable<int> cekiSatiriIdler) => _islemde.UnionWith(cekiSatiriIdler);

    /// <summary>Satırın kayıtları bu istekte irsaliye komutunun transaction'ında yazılıyor mu.</summary>
    public bool IslemdeMi(int cekiSatiriId) => _islemde.Contains(cekiSatiriId);

    /// <summary>İşlem içi yazılan satırın bu istekteki kaydetmelerinden birleşmiş ipucu (interceptor yazar).</summary>
    public void IslemIpucuEkle(int cekiSatiriId, GridSevkIpucu ipucu) =>
        _islemIpuclari[cekiSatiriId] = _islemIpuclari.TryGetValue(cekiSatiriId, out var onceki) ? onceki.Birlestir(ipucu) : ipucu;

    /// <summary>İşlem içi yazılan satırın ipucu; satır bu istekte kaydedilmediyse <c>null</c>.</summary>
    public GridSevkIpucu? IslemIpucu(int cekiSatiriId) => _islemIpuclari.GetValueOrDefault(cekiSatiriId);

    /// <summary>Sevk komutunun bir satır için bıraktığı ipucu.</summary>
    public sealed record SatirSevki(GridSevkPartiTuru PartiTuru, decimal? OncekiGridSevkMiktari);
}

/// <summary><see cref="IGridSevkBaglami"/>: sevk edilen satırları durum nesnesine yazar.</summary>
internal sealed class GridSevkBaglami(GridSevkBaglamDurumu durum) : IGridSevkBaglami
{
    public void SatirSevkEdildi(int cekiSatiriId, GridSevkPartiTuru partiTuru, decimal? oncekiGridSevkMiktari) =>
        durum.SatirEkle(cekiSatiriId, partiTuru, oncekiGridSevkMiktari);
}
