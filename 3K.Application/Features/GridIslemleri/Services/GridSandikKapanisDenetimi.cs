using _3K.Application.Common;
using _3K.Core.Entities;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridIslemleri.Services
{
    /// <summary>
    /// Grid'den sandık kapatmanın (C-18) tek denetimi: sandık durumu (C-01), sahaya aktarılmış ürün (C-02) ve içerik kuralı
    /// (<see cref="GridSandikKapanisKurali"/>). Komut (<c>GridSandikKapatCommand</c>), tekil uygunluk sorgusu
    /// (<c>GetGridSandikKapanisDurumuQuery</c>) ve sandık görünümünün toplu uygunluk sorgusu
    /// (<c>GetGridSandikKapanisDurumlariQuery</c>) aynı karar fonksiyonunu (<see cref="EngellerAsync"/>) çağırır; böylece
    /// liste ve sandık görünümündeki düğme ile komutun kararı ayrışmaz. Yalnız okur; veri değiştirmez.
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
            // Tekil karar toplu kararın tek elemanlı hâlidir; kural iki yerde yazılmaz.
            var engeller = await EngellerAsync(unitOfWork, sahaTamamlamaService, [sandik], cancellationToken);
            return engeller[sandik.Id];
        }

        /// <summary>
        /// Her sandık için Grid'den kapatmayı engelleyen ilk neden (sandık kimliği → neden; boş = kapatılabilir). Engel sırası
        /// tekil kararla aynıdır: C-01 sandık durumu → C-02 sahaya aktarılmış ürün → içerik kuralı. Okumalar sandık sayısından
        /// bağımsızdır: içerikler, çeki satırları ve sahaya aktarım birer kez okunur.
        /// </summary>
        public static async Task<IReadOnlyDictionary<int, string?>> EngellerAsync(
            IUnitOfWork unitOfWork,
            ISahaTamamlamaService sahaTamamlamaService,
            IReadOnlyCollection<Sandik> sandiklar,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(sandiklar);
            var engeller = new Dictionary<int, string?>(sandiklar.Count);
            var denetlenecekler = new List<Sandik>(sandiklar.Count);
            foreach (var sandik in sandiklar)
            {
                // C-01 içerik okunmadan karar verir (sevkli ya da zaten kapalı sandığın içeriğine bakılmaz).
                if (SandikKapatmaIslemi.DurumEngeli(sandik.DurumId) is { } durumEngeli)
                    engeller[sandik.Id] = durumEngeli;
                else
                    denetlenecekler.Add(sandik);
            }
            if (denetlenecekler.Count == 0)
                return engeller;

            // İçerik sandık kimliğiyle bulunur (sandık numarasıyla değil); bölünmüş satırın her sandıktaki payı kendi kaydıdır.
            var sandikIdleri = denetlenecekler.Select(s => s.Id).Distinct().ToList();
            var icerikler = (await unitOfWork.GetRepository<SandikIcerik>()
                .FindAsync(i => sandikIdleri.Contains(i.SandikId))).ToList();
            var satirIdleri = icerikler
                .Where(i => i.CekiSatiriId.HasValue)
                .Select(i => i.CekiSatiriId!.Value)
                .Distinct()
                .ToList();
            var satirlar = satirIdleri.Count == 0
                ? []
                : (await unitOfWork.GetRepository<CekiSatiri>().FindAsync(s => satirIdleri.Contains(s.Id))).ToList();
            // C-02: aktif sahaya aktarılmış kaynak satırlar bütün sandıklar için tek çağrıda bulunur; bir sandık, kendi
            // içeriğindeki satırlardan biri bu kümedeyse kapatılamaz (tekil yoldaki "bu sandığın satırlarından biri" ile aynı).
            var aktarilanlar = satirlar.Count == 0
                ? []
                : await SahaAktarimBlokajHelper.GetAktarilanKaynakSatirIdleriAsync(sahaTamamlamaService, satirlar, cancellationToken);

            var gridDurumlari = satirlar.ToDictionary(s => s.Id, s => s.GridDurumuId);
            var sandikIcerikleri = icerikler.ToLookup(i => i.SandikId);
            foreach (var sandik in denetlenecekler)
            {
                var buSandik = sandikIcerikleri[sandik.Id].ToList();
                if (buSandik.Any(i => i.CekiSatiriId is int satirId && aktarilanlar.Contains(satirId)))
                {
                    engeller[sandik.Id] = SandikKapatmaIslemi.SahayaAktarilmisMesaji;
                    continue;
                }

                var durumlar = buSandik
                    .Select(i => new GridSandikIcerikDurumu(
                        i.CekiSatiriId,
                        i.CekiSatiriId is int satirId && gridDurumlari.TryGetValue(satirId, out var gridDurumu) ? gridDurumu : (int?)null))
                    .ToList();
                engeller[sandik.Id] = GridSandikKapanisKurali.UygunsuzlukNedeni(durumlar);
            }
            return engeller;
        }
    }
}
