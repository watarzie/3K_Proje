using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Common
{
    /// <summary>
    /// Kullanıcının görebildiği proje tipleri: tipin proje okuma politikası
    /// (<see cref="RequestMenuPermissionResolver.ProjectPolicy"/>, <see cref="ProjectMenuOperation.ProjectRead"/> R)
    /// sağlanıyorsa tip görünür. Dashboard uçlarının hepsi sayıları, listeleri ve tekil proje ayrıntısını bu kümeyle süzer
    /// (saha/yedek okuma izni olmayan kullanıcı o tiplerin sayılarını görmez). Kural tek yerdedir; uçlar burayı çağırır.
    /// </summary>
    public static class GorunenProjeTipleri
    {
        /// <summary>Aynı istekte sorulan izinleri tekrar sormayan değerlendiriciyle hesaplar.</summary>
        public static async Task<ProjeTipiKapsami> HesaplaAsync(MenuIzinDegerlendirici izin, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(izin);
            var tipler = new List<int>();
            foreach (var tip in ProjeTipiKapsami.TumTipler)
            {
                if (await izin.SaglarMiAsync(
                        RequestMenuPermissionResolver.ProjectPolicy(tip, ProjectMenuOperation.ProjectRead, YetkiTipi.R),
                        cancellationToken))
                    tipler.Add(tip);
            }
            return ProjeTipiKapsami.Yalniz(tipler);
        }

        /// <summary>Oturumdaki kullanıcı için hesaplar; kimliksiz çağrıda hiçbir tip görünmez (kapalı başarısız).</summary>
        public static Task<ProjeTipiKapsami> HesaplaAsync(
            IRolService rolService, ICurrentUserService currentUser, CancellationToken cancellationToken) =>
            currentUser.UserId is int kullaniciId
                ? HesaplaAsync(new MenuIzinDegerlendirici(rolService, kullaniciId), cancellationToken)
                : Task.FromResult(ProjeTipiKapsami.Yalniz([]));
    }
}
