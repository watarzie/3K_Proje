using System.Text.Json.Serialization;
using MediatR;
using _3K.Application.Common;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridSeferIslemleri.Commands;

/// <summary>
/// Sefer düzenleme (grid-seferleri W): araç, şoför ve açıklama; iptal edilmiş sefer 409. Araç ya da şoför değiştiyse yenisi
/// denetlenir ve kopyalar yenilenir; değişmediyse yalnız açıklama değişir. Yola çıkmış seferde (irsaliye kesilmiş) araç ya da
/// şoför değiştiyse irsaliye revizyonu bir artar (açıklama artırmaz; değişiklik yoksa sürüm de değişmez).
/// <see cref="Version"/> ekranın okuduğu sürümdür; arada değiştiyse 409.
/// </summary>
public sealed class GridSeferGuncelleCommand : IRequest<Result<GridSeferDetayi>>, ISecuredRequest, IRequiresMenuPermission
{
    /// <summary>Rotadan gelir.</summary>
    [JsonIgnore]
    public int Id { get; set; }

    public int AracId { get; set; }
    public int SoforId { get; set; }
    public string? Aciklama { get; set; }
    public uint Version { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>
/// Sefer iptali (grid-seferleri W): yalnız etkin (geri alınmamış) kaydı yokken; gerekçe 5–500 karakter. Verilmiş irsaliye
/// numarası iptal seferde kalır.
/// </summary>
public sealed class GridSeferIptalCommand : IRequest<Result<GridSeferDetayi>>, ISecuredRequest, IRequiresMenuPermission
{
    /// <summary>Rotadan gelir.</summary>
    [JsonIgnore]
    public int Id { get; set; }

    public string Gerekce { get; set; } = string.Empty;
    public uint Version { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>
/// Sefer komutlarını <see cref="IGridSeferService"/> servisine aktarır; kural ve yazma servistedir. Dönen detaydaki
/// kayıtlar kullanıcının Grid R'si olan proje tipleri ve Y-21 kapsamıyla sınırlıdır (<see cref="GridSeferGorunurlugu"/>);
/// kapsamı sınırlı kullanıcı yalnız bütün etkin kalemleri kapsamında olan seferi değiştirir.
/// </summary>
public sealed class GridSeferCommandHandlers(
    IGridSeferService service, IRolService rolService, ICurrentUserService currentUser, IProjeGorunurlukService gorunurluk) :
    IRequestHandler<GridSeferGuncelleCommand, Result<GridSeferDetayi>>,
    IRequestHandler<GridSeferIptalCommand, Result<GridSeferDetayi>>
{
    public async Task<Result<GridSeferDetayi>> Handle(GridSeferGuncelleCommand request, CancellationToken cancellationToken) =>
        Result<GridSeferDetayi>.Success(await service.GuncelleAsync(
            request.Id, request.AracId, request.SoforId, request.Aciklama, request.Version, await TiplerAsync(cancellationToken),
            cancellationToken));

    public async Task<Result<GridSeferDetayi>> Handle(GridSeferIptalCommand request, CancellationToken cancellationToken) =>
        Result<GridSeferDetayi>.Success(await service.IptalAsync(
            request.Id, request.Gerekce, request.Version, await TiplerAsync(cancellationToken), cancellationToken));

    private Task<GridKalemGorunurlugu> TiplerAsync(CancellationToken cancellationToken) =>
        GridSeferGorunurlugu.KalemGorunurluguAsync(rolService, currentUser, gorunurluk, cancellationToken);
}
