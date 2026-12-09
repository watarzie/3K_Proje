using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridSeferIslemleri;

/// <summary>
/// Sefer ekranındaki kayıtların proje tipi sınırı: kullanıcı yalnız Grid R'si olan proje tiplerinin (grid-modulu,
/// saha-grid-modulu, yedek-grid-modulu) kayıtlarını görür. Bir araç birden çok projenin yükünü taşıyabildiği için sefer
/// ekranı izni tek başına proje tipinin Grid verisini açmaz. İzin rolden ve istek kapsamında okunur. Buna Y-21 proje
/// görünürlüğü eklenir: tum-projeler R'si olmayan kullanıcı yalnız görünür projelerinin kalemlerini görür.
/// </summary>
public static class GridSeferGorunurlugu
{
    /// <summary>Kalem görünürlüğünün iki parçası (tip ve proje kapsamı) tek modelde; servis ikisini birlikte uygular.</summary>
    public static async Task<GridKalemGorunurlugu> KalemGorunurluguAsync(
        IRolService rolService, ICurrentUserService currentUser, IProjeGorunurlukService gorunurluk,
        CancellationToken cancellationToken) =>
        new(await ProjeTipleriAsync(rolService, currentUser, cancellationToken),
            await gorunurluk.KapsamAsync(cancellationToken));

    private static async Task<IReadOnlyCollection<int>> ProjeTipleriAsync(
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
