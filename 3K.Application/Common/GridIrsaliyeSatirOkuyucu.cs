using _3K.Core.Entities;
using _3K.Core.Interfaces;

namespace _3K.Application.Common;

/// <summary>Bir satırın irsaliyeye girebilirlik hesabının girdileri: kilit bayrakları ve sandık içerikleri (kapasite).</summary>
public sealed record GridIrsaliyeSatirGirdisi(GridIrsaliyeSatirBayraklari Bayraklar, IReadOnlyCollection<SandikIcerik> Icerikler);

/// <summary>
/// <see cref="GridIrsaliyeGirebilirKurali"/>'nın girdilerini satır listesi için toplu okur (Grid Sahası sayfası ve irsaliye
/// komutu aynı okuyucuyu kullanır). Kilitler tekil Grid sevkinin denetimleriyle aynı kaynaktandır: sevk edilmiş (düzeltmesi
/// kapalı) sandık içerikten ya da sandık numarasından (<see cref="SandikSevkKilidiHelper"/>), sahaya aktarılmış kaynak
/// satır saha tamamlamasından (<see cref="SahaAktarimBlokajHelper"/>), Tadilatta kalite lookup metninden. Durum değiştirmez.
/// </summary>
public static class GridIrsaliyeSatirOkuyucu
{
    public static async Task<IReadOnlyDictionary<int, GridIrsaliyeSatirGirdisi>> OkuAsync(
        IUnitOfWork unitOfWork,
        ILookupCacheService lookupCache,
        ISahaTamamlamaService sahaTamamlamaService,
        IReadOnlyCollection<CekiSatiri> satirlar,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(satirlar);
        if (satirlar.Count == 0)
            return new Dictionary<int, GridIrsaliyeSatirGirdisi>();

        var idler = satirlar.Select(s => s.Id).Distinct().ToList();
        var icerikler = (await unitOfWork.GetRepository<SandikIcerik>()
                .FindAsync(i => i.CekiSatiriId.HasValue && idler.Contains(i.CekiSatiriId.Value)))
            .GroupBy(i => i.CekiSatiriId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<SandikIcerik>)g.ToList());
        var sevkliSatirlar = await SevkliSandiktakilerAsync(unitOfWork, satirlar);
        var sahayaAktarilanlar = await SahaAktarimBlokajHelper.GetAktarilanKaynakSatirIdleriAsync(
            sahaTamamlamaService, satirlar, cancellationToken);

        return satirlar.ToDictionary(
            s => s.Id,
            s => new GridIrsaliyeSatirGirdisi(
                new GridIrsaliyeSatirBayraklari(
                    Tadilatta: s.KaliteDurumId.HasValue && lookupCache.GetDeger<LookupKaliteDurum>(s.KaliteDurumId.Value) == "Tadilatta",
                    SevkEdilmisSandikta: sevkliSatirlar.Contains(s.Id),
                    SahayaAktarildi: sahayaAktarilanlar.Contains(s.Id)),
                icerikler.GetValueOrDefault(s.Id) ?? Array.Empty<SandikIcerik>()));
    }

    /// <summary>
    /// <see cref="SandikSevkKilidiHelper.CekiSatiriSevkEdilmisSandiktaMiAsync"/>'in toplu hâli: içeriği sevk edilmiş
    /// sandıkta olan ya da fiili/çekideki sandık numarası projede sevk edilmiş (düzeltmesi kapalı) bir sandığa denk gelen satırlar.
    /// </summary>
    private static async Task<HashSet<int>> SevkliSandiktakilerAsync(IUnitOfWork unitOfWork, IReadOnlyCollection<CekiSatiri> satirlar)
    {
        var kilitli = await SandikSevkKilidiHelper.GetSevkEdilmisSandikCekiSatiriIdleriAsync(unitOfWork, satirlar.Select(s => s.Id));
        var cekiIdler = satirlar.Select(s => s.CekiId).Distinct().ToList();
        var projeler = (await unitOfWork.GetRepository<Ceki>().FindAsync(c => cekiIdler.Contains(c.Id)))
            .ToDictionary(c => c.Id, c => c.ProjeId);
        var adaylar = satirlar
            .Where(s => !kilitli.Contains(s.Id) && projeler.ContainsKey(s.CekiId))
            .Select(s => (s.Id, ProjeId: projeler[s.CekiId],
                SandikNo: string.IsNullOrWhiteSpace(s.FiiliSandikNo) ? s.CekideGecenSandikNo : s.FiiliSandikNo))
            .Where(x => !string.IsNullOrWhiteSpace(x.SandikNo))
            .ToList();
        if (adaylar.Count == 0)
            return kilitli;
        var projeIdler = adaylar.Select(x => x.ProjeId).Distinct().ToList();
        var numaralar = adaylar.Select(x => x.SandikNo).Distinct().ToList();
        var kilitliSandiklar = (await unitOfWork.GetRepository<Sandik>().FindAsync(s =>
                projeIdler.Contains(s.ProjeId) && numaralar.Contains(s.SandikNo)))
            .Where(SandikSevkKilidiHelper.SandikKilitliMi)
            .Select(s => (s.ProjeId, s.SandikNo))
            .ToHashSet();
        foreach (var aday in adaylar.Where(x => kilitliSandiklar.Contains((x.ProjeId, x.SandikNo))))
            kilitli.Add(aday.Id);
        return kilitli;
    }
}
