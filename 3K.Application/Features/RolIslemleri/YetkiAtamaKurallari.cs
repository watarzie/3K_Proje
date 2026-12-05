using _3K.Application.Common;
using _3K.Application.Features.RolIslemleri.DTOs;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.RolIslemleri;

/// <summary>
/// Rol izin listesinin doğrulanması ve ağaca göre normalleştirilmesi. Her kod aynı N/R/W
/// modelini kullanır; kaydedilen seviye üst düğümün seviyesiyle sınırlanmış etkin seviyedir.
/// </summary>
internal static class YetkiAtamaKurallari
{
    /// <summary>Bütün projeleri görme iznini (<c>proje-tum-projeler</c>) aktörün sahip olmadığı seviyede verme reddi.</summary>
    public const string TumProjelerVermeMesaji =
        "Bütün projeleri görme iznini yalnız bu izne aynı seviyede sahip kullanıcı verebilir.";

    public static async Task<Result<List<RolYetkiItemDto>>> DogrulaVeSinirlaAsync(IUnitOfWork unitOfWork, IRolService rolService,
        ICurrentUserService currentUser, int rolId, IReadOnlyCollection<RolYetkiItemDto> permissions,
        CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not int actor ||
            !await rolService.HasUserPermissionAsync(actor, YetkiKodlari.RolYonetimi, YetkiTipi.W, ct))
            return Result<List<RolYetkiItemDto>>.Failure("Rol izinlerini değiştirme yetkiniz bulunmuyor.", 403);
        if (permissions.Select(x => x.MenuTanimiId).Distinct().Count() != permissions.Count ||
            permissions.Any(x => !Enum.IsDefined((YetkiTipi)x.YetkiTipiId)))
            return Result<List<RolYetkiItemDto>>.Failure("Yinelenen veya geçersiz izin.", 400);

        var menus = (await unitOfWork.GetRepository<MenuTanimi>().GetAllAsync()).ToDictionary(x => x.Id);
        if (permissions.Any(x => !menus.ContainsKey(x.MenuTanimiId)))
            return Result<List<RolYetkiItemDto>>.Failure("Bilinmeyen izin.", 400);
        if (permissions.Any(x => HiyerarsiBozukMu(menus, x.MenuTanimiId)))
            return Result<List<RolYetkiItemDto>>.Failure("Geçersiz menü hiyerarşisi.", 400);

        var agac = new YetkiAgaci(menus.Values.Select(x => new YetkiDugumu(x.Id, x.Kod, x.ParentId)));
        var etkin = agac.RolSeviyeleri(permissions.ToDictionary(x => x.MenuTanimiId, x => x.YetkiTipiId));

        // Proje görünürlüğü (Y-18, Y-21): bütün projeleri görme izni görünürlük dağıtır. Rolün mevcut seviyesinin üstüne
        // (yeni verme ya da R'den W'ye) yalnız bu izne o seviyede sahip aktör çıkarabilir; kapsamı sınırlı rol yöneticisi
        // kendi rolüne ya da başka role vererek kapsamını genişletemez. Mevcut seviyeyi geri göndermek (rol ekranı bütün
        // izinleri gönderir) ve izni kaldırmak bu kurala girmez.
        var tumProjeler = menus.Values.FirstOrDefault(x => x.Kod == YetkiKodlari.Proje.TumProjeler);
        if (tumProjeler != null && etkin.TryGetValue(tumProjeler.Id, out var yeniSeviye) && yeniSeviye > YetkiTipi.N)
        {
            var mevcutSeviye = (await rolService.GetRolYetkileriAsync(rolId, ct))
                .Where(x => x.MenuTanimiId == tumProjeler.Id)
                .Select(x => (YetkiTipi)x.YetkiTipiId)
                .DefaultIfEmpty(YetkiTipi.N)
                .Max();
            if (yeniSeviye > mevcutSeviye &&
                !await rolService.HasUserPermissionAsync(actor, YetkiKodlari.Proje.TumProjeler, yeniSeviye, ct))
                return Result<List<RolYetkiItemDto>>.Failure(TumProjelerVermeMesaji, 403);
        }
        return Result<List<RolYetkiItemDto>>.Success(permissions.Select(permission => new RolYetkiItemDto
        {
            MenuTanimiId = permission.MenuTanimiId,
            YetkiTipiId = (int)etkin[permission.MenuTanimiId]
        }).ToList());
    }

    /// <summary>İzin verilen düğümün atalarında kayıp üst düğüm veya döngü varsa seviye anlamsızdır.</summary>
    private static bool HiyerarsiBozukMu(IReadOnlyDictionary<int, MenuTanimi> menus, int menuId)
    {
        var ziyaret = new HashSet<int>();
        for (var current = menus[menuId]; current.ParentId is int ustId; current = menus[ustId])
        {
            if (!menus.ContainsKey(ustId) || !ziyaret.Add(current.Id))
                return true;
        }
        return false;
    }
}
