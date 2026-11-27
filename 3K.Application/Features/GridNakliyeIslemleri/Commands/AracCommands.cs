using System.Text.Json.Serialization;
using MediatR;
using _3K.Application.Common;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridNakliyeIslemleri.Commands;

/// <summary>
/// Araç tanımının gövdesi (ekleme ve güncellemede aynı; doğrulama kuralları ortak). İzin arac-sofor-tanimlari W; onaya
/// bağlanmaz.
/// </summary>
public abstract class AracKaydiIstegi : IRequest<Result<AracModeli>>, ISecuredRequest, IRequiresMenuPermission
{
    public string Plaka { get; set; } = string.Empty;
    public AracTipi AracTipi { get; set; }
    public string? MarkaModel { get; set; }
    public decimal? AzamiYukKg { get; set; }
    public string? Aciklama { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.AracSoforTanimlari;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;

    public AracKaydi Kayit() => new(Plaka, AracTipi, MarkaModel, AzamiYukKg, Aciklama);
}

/// <summary>Yeni araç (arac-sofor-tanimlari W): plaka normalize saklanır; aynı normalize plakayla araç varsa 409.</summary>
public sealed class AracEkleCommand : AracKaydiIstegi;

/// <summary>
/// Araç güncelleme ve pasife alma (arac-sofor-tanimlari W). <see cref="Version"/> ekranın okuduğu sürümdür; kayıt arada
/// değiştiyse ya da plaka başka araca aitse 409. Silme yoktur: araç <see cref="Aktif"/> ile pasife alınır.
/// <see cref="Aktif"/> gövdede zorunludur: gönderilmeyen alan aracı sessizce pasife almaz (400).
/// </summary>
public sealed class AracGuncelleCommand : AracKaydiIstegi
{
    /// <summary>Rotadan gelir.</summary>
    [JsonIgnore]
    public int Id { get; set; }

    public bool? Aktif { get; set; }
    public uint Version { get; set; }
}

/// <summary>Araç komutlarını <see cref="IAracService"/> servisine aktarır; kural ve yazma servistedir.</summary>
public sealed class AracCommandHandlers(IAracService service) :
    IRequestHandler<AracEkleCommand, Result<AracModeli>>,
    IRequestHandler<AracGuncelleCommand, Result<AracModeli>>
{
    public async Task<Result<AracModeli>> Handle(AracEkleCommand request, CancellationToken cancellationToken) =>
        Result<AracModeli>.Success(await service.EkleAsync(request.Kayit(), cancellationToken));

    public async Task<Result<AracModeli>> Handle(AracGuncelleCommand request, CancellationToken cancellationToken) =>
        request.Aktif is { } aktif
            ? Result<AracModeli>.Success(await service.GuncelleAsync(request.Id, request.Kayit(), aktif, request.Version, cancellationToken))
            : Result<AracModeli>.Failure(NakliyeTanimKurali.AktifZorunluMesaji, 400);
}
