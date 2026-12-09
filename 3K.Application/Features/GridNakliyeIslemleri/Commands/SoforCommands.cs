using System.Text.Json.Serialization;
using MediatR;
using _3K.Application.Common;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridNakliyeIslemleri.Commands;

/// <summary>
/// Yeni şoför (arac-sofor-tanimlari W). TC kimlik numarası zorunludur, doğrulanır ve yalnız şifreli saklanır; yanıtta
/// yalnız maskesi döner. Aynı numarayla şoför varsa 409. Onaya bağlanmaz (istek gövdesi onay kuyruğuna yazılmaz).
/// </summary>
public sealed class SoforEkleCommand : IRequest<Result<SoforModeli>>, ISecuredRequest, IRequiresMenuPermission
{
    public string AdSoyad { get; set; } = string.Empty;

    /// <summary>Kişisel veri: hata logunda <c>IstekGirdisi</c> "kimlik" parçasıyla maskeler.</summary>
    public string TcKimlikNo { get; set; } = string.Empty;

    public string? Aciklama { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.AracSoforTanimlari;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>
/// Şoför güncelleme ve pasife alma (arac-sofor-tanimlari W). <see cref="TcKimlikNo"/> boşsa kimlik değişmez; doluysa
/// doğrulanır ve değiştirilir. <see cref="Version"/> ekranın okuduğu sürümdür; kayıt arada değiştiyse ya da numara başka
/// şoföre aitse 409. Silme yoktur: şoför <see cref="Aktif"/> ile pasife alınır. <see cref="Aktif"/> gövdede zorunludur:
/// gönderilmeyen alan şoförü sessizce pasife almaz (400).
/// </summary>
public sealed class SoforGuncelleCommand : IRequest<Result<SoforModeli>>, ISecuredRequest, IRequiresMenuPermission
{
    /// <summary>Rotadan gelir.</summary>
    [JsonIgnore]
    public int Id { get; set; }

    public string AdSoyad { get; set; } = string.Empty;

    /// <summary>Kişisel veri: hata logunda <c>IstekGirdisi</c> "kimlik" parçasıyla maskeler.</summary>
    public string? TcKimlikNo { get; set; }

    public string? Aciklama { get; set; }
    public bool? Aktif { get; set; }
    public uint Version { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.AracSoforTanimlari;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>
/// Pasif şoförün kimlik bilgisini siler (arac-sofor-tanimlari W): şifreli değer ve son iki hane boşaltılır. Şoför
/// aktifse ya da kayıt arada değiştiyse 409.
/// </summary>
public sealed class SoforKimlikSilCommand : IRequest<Result<SoforModeli>>, ISecuredRequest, IRequiresMenuPermission
{
    /// <summary>Rotadan gelir.</summary>
    [JsonIgnore]
    public int Id { get; set; }

    public uint Version { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.AracSoforTanimlari;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>Şoför komutlarını <see cref="ISoforService"/> servisine aktarır; kural, şifreleme ve yazma servistedir.</summary>
public sealed class SoforCommandHandlers(ISoforService service) :
    IRequestHandler<SoforEkleCommand, Result<SoforModeli>>,
    IRequestHandler<SoforGuncelleCommand, Result<SoforModeli>>,
    IRequestHandler<SoforKimlikSilCommand, Result<SoforModeli>>
{
    public async Task<Result<SoforModeli>> Handle(SoforEkleCommand request, CancellationToken cancellationToken) =>
        Result<SoforModeli>.Success(await service.EkleAsync(request.AdSoyad, request.TcKimlikNo, request.Aciklama, cancellationToken));

    public async Task<Result<SoforModeli>> Handle(SoforGuncelleCommand request, CancellationToken cancellationToken) =>
        request.Aktif is { } aktif
            ? Result<SoforModeli>.Success(await service.GuncelleAsync(
                request.Id, request.AdSoyad, request.TcKimlikNo, request.Aciklama, aktif, request.Version, cancellationToken))
            : Result<SoforModeli>.Failure(NakliyeTanimKurali.AktifZorunluMesaji, 400);

    public async Task<Result<SoforModeli>> Handle(SoforKimlikSilCommand request, CancellationToken cancellationToken) =>
        Result<SoforModeli>.Success(await service.KimlikSilAsync(request.Id, request.Version, cancellationToken));
}
