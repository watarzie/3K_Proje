using _3K.Application.Common;
using _3K.Core.Entities;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridIslemleri.Services
{
    /// <summary>
    /// Grid'den sandık kapatmanın (C-18) tek denetimi: sandık durumu (C-01), sahaya aktarılmış ürün (C-02) ve içerik kuralı
    /// (<see cref="GridSandikKapanisKurali"/>). Komut (<c>GridSandikKapatCommand</c>) ve uygunluk sorgusu
    /// (<c>GetGridSandikKapanisDurumuQuery</c>) aynı denetimi çağırır; böylece ekrandaki düğme ile komutun kararı ayrışmaz.
    /// Yalnız okur; veri değiştirmez.
    /// </summary>
    public static class GridSandikKapanisDenetimi
    {
        /// <summary>Sandığın Grid'den kapatılmasını engelleyen ilk neden; kapatılabiliyorsa boş.</summary>
        public static async Task<string?> EngelAsync(
            IUnitOfWork unitOfWork,
            ISahaTamamlamaService sahaTamamlamaService,
            Sandik sandik,
            CancellationToken cancellationToken)
        {
            if (SandikKapatmaIslemi.DurumEngeli(sandik.DurumId) is { } durumEngeli)
                return durumEngeli;

            // İçerik sandık kimliğiyle bulunur (sandık numarasıyla değil); bölünmüş satırın bu sandıktaki payı kendi kaydıdır.
            var icerikler = (await unitOfWork.GetRepository<SandikIcerik>().FindAsync(i => i.SandikId == sandik.Id)).ToList();
            var satirIdleri = icerikler
                .Where(i => i.CekiSatiriId.HasValue)
                .Select(i => i.CekiSatiriId!.Value)
                .Distinct()
                .ToList();
            var satirlar = satirIdleri.Count == 0
                ? []
                : (await unitOfWork.GetRepository<CekiSatiri>().FindAsync(s => satirIdleri.Contains(s.Id))).ToList();

            if (satirlar.Count > 0 &&
                await SandikKapatmaIslemi.SahayaAktarilmisUrunVarMiAsync(sahaTamamlamaService, satirlar, cancellationToken))
                return SandikKapatmaIslemi.SahayaAktarilmisMesaji;

            var gridDurumlari = satirlar.ToDictionary(s => s.Id, s => s.GridDurumuId);
            var durumlar = icerikler
                .Select(i => new GridSandikIcerikDurumu(
                    i.CekiSatiriId,
                    i.CekiSatiriId is int satirId && gridDurumlari.TryGetValue(satirId, out var gridDurumu) ? gridDurumu : (int?)null))
                .ToList();
            return GridSandikKapanisKurali.UygunsuzlukNedeni(durumlar);
        }
    }
}
