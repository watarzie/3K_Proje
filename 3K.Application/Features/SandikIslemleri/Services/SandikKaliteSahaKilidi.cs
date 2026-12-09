using _3K.Core.Entities;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Services
{
    /// <summary>
    /// Kalite onayı ve kontrol maddesi işaretinde sandık kilidi (<see cref="SandikKaliteOnayKurali.SahaKilidiHatasi"/>): saha
    /// durumu sandık sayısından bağımsız tek okumayla sunucuda hesaplanır (3K sandık listesinin kullandığı aynı kaynak),
    /// istemciden alınmaz. Tekil onay, toplu onay ve madde işaretleme aynı denetimi kullanır.
    /// </summary>
    internal static class SandikKaliteSahaKilidi
    {
        /// <summary>Kilitli sandıklar → ret mesajı; kilitsiz sandık sözlükte yoktur.</summary>
        public static async Task<Dictionary<int, string>> HatalarAsync(
            ISahaTamamlamaService sahaTamamlama, IReadOnlyCollection<Sandik> sandiklar, CancellationToken cancellationToken)
        {
            var hatalar = new Dictionary<int, string>();
            if (sandiklar.Count == 0)
                return hatalar;
            var saha = await sahaTamamlama.GetKaynakSandikSahaAktarimDurumuAsync(sandiklar.Select(s => s.Id), cancellationToken);
            foreach (var sandik in sandiklar)
            {
                if (SandikKaliteOnayKurali.SahaKilidiHatasi(sandik.DurumId, sandik.SevkiyatDuzeltmeAcikMi,
                        saha.SahaUzerindenSevkEdilenSandikIds.Contains(sandik.Id),
                        saha.AktifAktarimaBagliSandikIds.Contains(sandik.Id)) is { } hata)
                    hatalar[sandik.Id] = hata;
            }
            return hatalar;
        }
    }
}
