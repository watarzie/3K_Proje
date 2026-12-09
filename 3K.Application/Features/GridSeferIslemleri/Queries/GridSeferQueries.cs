using MediatR;
using _3K.Application.Common;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridSeferIslemleri.Queries;

/// <summary>
/// Grid seferleri (grid-seferleri R): en yeni önce, sayfalı. Durum, oluşturma günü aralığı ve arama (sefer no, irsaliye no,
/// plaka, şoför ad soyad; kayıtlardaki proje no yalnız kullanıcının Grid R'si olan proje tiplerinde) ile süzülür.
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
/// "Mevcut irsaliyeye ekle" seçenekleri (grid-seferleri W; Grid Sahası): çıkışı son 30 gün içindeki yola çıkmış seferler,
/// en yeni çıkış önce, en çok 100. Eki yapacak kullanıcı ayrıca satırların proje tiplerinin Grid W'sine ihtiyaç duyar (ek
/// komutunda denetlenir).
/// </summary>
public sealed class EklenebilirGridSeferleriQuery : IRequest<Result<IReadOnlyList<GridSeferEklenebilir>>>, ISecuredRequest, IRequiresMenuPermission
{
    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>
/// İrsaliye oluşturma ve sefer düzenleme pencerelerinin araç ve şoför seçenekleri (grid-seferleri W): yalnız aktif araçlar,
/// aktif ve kimliği kayıtlı şoförler. Araç/şoför tanımları ekranının iznini istemez; şoförde kimlik bilgisi yoktur.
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
public sealed class GridSeferQueryHandlers(
    IGridSeferService service, IRolService rolService, ICurrentUserService currentUser, IProjeGorunurlukService gorunurluk) :
    IRequestHandler<GridSeferleriQuery, Result<SayfaliSonuc<GridSeferOzeti>>>,
    IRequestHandler<EklenebilirGridSeferleriQuery, Result<IReadOnlyList<GridSeferEklenebilir>>>,
    IRequestHandler<GridSeferSecenekleriQuery, Result<GridSeferSecenekleri>>,
    IRequestHandler<GridSeferDetayQuery, Result<GridSeferDetayi>>
{
    public async Task<Result<SayfaliSonuc<GridSeferOzeti>>> Handle(GridSeferleriQuery request, CancellationToken cancellationToken) =>
        Result<SayfaliSonuc<GridSeferOzeti>>.Success(await service.ListeleAsync(
            request.Filtre(), await GorunurlukAsync(cancellationToken), cancellationToken));

    public async Task<Result<IReadOnlyList<GridSeferEklenebilir>>> Handle(EklenebilirGridSeferleriQuery request, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<GridSeferEklenebilir>>.Success(
            await service.EklenebilirSeferlerAsync(await gorunurluk.KapsamAsync(cancellationToken), cancellationToken));

    public async Task<Result<GridSeferSecenekleri>> Handle(GridSeferSecenekleriQuery request, CancellationToken cancellationToken) =>
        Result<GridSeferSecenekleri>.Success(await service.SeceneklerAsync(cancellationToken));

    public async Task<Result<GridSeferDetayi>> Handle(GridSeferDetayQuery request, CancellationToken cancellationToken) =>
        Result<GridSeferDetayi>.Success(await service.DetayAsync(
            request.Id, await GorunurlukAsync(cancellationToken), cancellationToken));

    private Task<GridKalemGorunurlugu> GorunurlukAsync(CancellationToken cancellationToken) =>
        GridSeferGorunurlugu.KalemGorunurluguAsync(rolService, currentUser, gorunurluk, cancellationToken);
}
