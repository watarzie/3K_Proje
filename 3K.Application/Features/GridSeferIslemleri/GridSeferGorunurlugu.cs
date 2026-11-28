using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.GridSeferIslemleri;

/// <summary>
/// Sefer ekranındaki kayıtların proje tipi sınırı: kullanıcı yalnız Grid R'si olan proje tiplerinin (grid-modulu,
/// saha-grid-modulu, yedek-grid-modulu) kayıtlarını görür. Bir araç birden çok projenin yükünü taşıyabildiği için sefer
/// ekranı izni tek başına proje tipinin Grid verisini açmaz. İzin rolden ve istek kapsamında okunur.
/// </summary>
public static class GridSeferGorunurlugu
{
    public static async Task<IReadOnlyCollection<int>> ProjeTipleriAsync(
        IRolService rolService, ICurrentUserService currentUser, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } kullaniciId)
            return [];
        var tipler = new List<int>();
        foreach (var tip in Enum.GetValues<ProjeTipi>())
        {
            if (ProjeTipiYetkiKodlari.Getir((int)tip) is { } kodlar &&
                await rolService.HasUserPermissionAsync(kullaniciId, kodlar.GridModulu, YetkiTipi.R, cancellationToken))
                tipler.Add((int)tip);
        }
        return tipler;
    }
}
