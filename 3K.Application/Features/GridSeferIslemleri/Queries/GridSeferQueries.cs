using MediatR;
using _3K.Application.Common;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridSeferIslemleri.Queries;

/// <summary>
/// Grid seferleri (grid-seferleri R): en yeni önce, sayfalı. Durum, oluşturma günü aralığı ve arama (sefer no, plaka,
/// şoför ad soyad; kayıtlardaki proje no yalnız kullanıcının Grid R'si olan proje tiplerinde) ile süzülür.
/// </summary>
public sealed class GridSeferleriQuery : IRequest<Result<SayfaliSonuc<GridSeferOzeti>>>, ISecuredRequest, IRequiresMenuPermission
{
    public GridSeferDurum? Durum { get; set; }
    public DateTime? Baslangic { get; set; }
    public DateTime? Bitis { get; set; }
    public string? Arama { get; set; }
    public int? Sayfa { get; set; }
    public int? Boyut { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;

    public GridSeferFiltresi Filtre() => new(Durum, Baslangic, Bitis, Arama, Sayfa, Boyut);
}

/// <summary>
/// Sevk penceresindeki açık sefer seçenekleri (Yükleniyor, en yeni önce, en çok 100). Sevk eden Grid personeli sefer
/// ekranını görmeyebilir: grid-modulu, saha-grid-modulu ya da yedek-grid-modulu W'lerinden (sevk izni) ya da
/// grid-seferleri R'sinden biri yeterlidir.
/// </summary>
public sealed class AcikGridSeferleriQuery : IRequest<Result<IReadOnlyList<GridSeferSecenegi>>>, ISecuredRequest, IRequiresMenuPermissions
{
    public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions =>
    [
        MenuPermissionRequirement.Write(YetkiKodlari.Sandik.GridModulu),
        MenuPermissionRequirement.Write(YetkiKodlari.Saha.GridModulu),
        MenuPermissionRequirement.Write(YetkiKodlari.Yedek.GridModulu),
        MenuPermissionRequirement.Read(YetkiKodlari.GridNakliye.GridSeferleri)
    ];

    public MenuPermissionMatch PermissionMatch => MenuPermissionMatch.Any;
}

/// <summary>
/// Sefer açma/düzenleme penceresinin araç ve şoför seçenekleri (grid-seferleri W): yalnız aktif araçlar, aktif ve kimliği
/// kayıtlı şoförler. Araç/şoför tanımları ekranının iznini istemez; şoförde kimlik bilgisi yoktur.
/// </summary>
public sealed class GridSeferSecenekleriQuery : IRequest<Result<GridSeferSecenekleri>>, ISecuredRequest, IRequiresMenuPermission
{
    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>
/// Sefer detayı (grid-seferleri R): kayıtlar yalnız kullanıcının Grid R'si olan proje tiplerinden, geri alınanlar dahil,
/// sayfasız; görünmeyen etkin kayıtların sayısı ayrıca döner.
/// </summary>
public sealed class GridSeferDetayQuery : IRequest<Result<GridSeferDetayi>>, ISecuredRequest, IRequiresMenuPermission
{
    public int Id { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>Sefer sorgularını servisten okur; süzme, sıralama ve sayfalama veritabanındadır. Sorgular durum değiştirmez.</summary>
public sealed class GridSeferQueryHandlers(IGridSeferService service, IRolService rolService, ICurrentUserService currentUser) :
    IRequestHandler<GridSeferleriQuery, Result<SayfaliSonuc<GridSeferOzeti>>>,
    IRequestHandler<AcikGridSeferleriQuery, Result<IReadOnlyList<GridSeferSecenegi>>>,
    IRequestHandler<GridSeferSecenekleriQuery, Result<GridSeferSecenekleri>>,
    IRequestHandler<GridSeferDetayQuery, Result<GridSeferDetayi>>
{
    public async Task<Result<SayfaliSonuc<GridSeferOzeti>>> Handle(GridSeferleriQuery request, CancellationToken cancellationToken) =>
        Result<SayfaliSonuc<GridSeferOzeti>>.Success(await service.ListeleAsync(
            request.Filtre(), await GridSeferGorunurlugu.ProjeTipleriAsync(rolService, currentUser, cancellationToken), cancellationToken));

    public async Task<Result<IReadOnlyList<GridSeferSecenegi>>> Handle(AcikGridSeferleriQuery request, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<GridSeferSecenegi>>.Success(await service.AcikSeferlerAsync(cancellationToken));

    public async Task<Result<GridSeferSecenekleri>> Handle(GridSeferSecenekleriQuery request, CancellationToken cancellationToken) =>
        Result<GridSeferSecenekleri>.Success(await service.SeceneklerAsync(cancellationToken));

    public async Task<Result<GridSeferDetayi>> Handle(GridSeferDetayQuery request, CancellationToken cancellationToken) =>
        Result<GridSeferDetayi>.Success(await service.DetayAsync(
            request.Id, await GridSeferGorunurlugu.ProjeTipleriAsync(rolService, currentUser, cancellationToken), cancellationToken));
}
