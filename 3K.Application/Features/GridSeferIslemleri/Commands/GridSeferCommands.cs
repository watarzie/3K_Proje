using System.Text.Json.Serialization;
using MediatR;
using _3K.Application.Common;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridSeferIslemleri.Commands;

/// <summary>
/// Yeni Grid seferi (grid-seferleri W): araç aktif, şoför aktif ve kimliği kayıtlı olmalıdır (değilse 400). Sefer
/// Yükleniyor başlar; numara "GS-{yıl}-{sıra}" biçimindedir. Onaya bağlanmaz.
/// </summary>
public sealed class GridSeferOlusturCommand : IRequest<Result<GridSeferDetayi>>, ISecuredRequest, IRequiresMenuPermission
{
    public int AracId { get; set; }
    public int SoforId { get; set; }
    public string? Aciklama { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>
/// Sefer düzenleme (grid-seferleri W): yalnız Yükleniyor iken. Araç ya da şoför değiştiyse yenisi denetlenir ve kopyalar
/// yenilenir; değişmediyse yalnız açıklama değişir. <see cref="Version"/> ekranın okuduğu sürümdür; arada değiştiyse 409.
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
/// Sefer yola çıktı (grid-seferleri W): yalnız Yükleniyor iken ve en az bir Yolda kaydı varsa. <see cref="KalemSayisi"/>
/// ve <see cref="ToplamMiktar"/> ekranda görülen yüktür; seferinkiyle aynı değilse 409. Çıkış tarihi, çıkaran kullanıcı ve
/// irsaliye numarası/tarihi yazılır. Geri alınmaz; sonrasında sefere yalnız ek süresi içinde irsaliyeye ek olarak sevk
/// eklenir.
/// </summary>
public sealed class GridSeferYolaCiktiCommand : IRequest<Result<GridSeferDetayi>>, ISecuredRequest, IRequiresMenuPermission
{
    /// <summary>Rotadan gelir.</summary>
    [JsonIgnore]
    public int Id { get; set; }

    public uint Version { get; set; }
    public int? KalemSayisi { get; set; }
    public decimal? ToplamMiktar { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>Sefer iptali (grid-seferleri W): yalnız Yükleniyor iken ve etkin kaydı yokken; gerekçe 5–500 karakter.</summary>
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
/// Sefersiz sevk kayıtlarını sefere bağlama (grid-seferleri W): sevki sefer seçilmeden yapılmış ürünün sonradan araca
/// bağlanması. Sefer Yükleniyor ya da çıkışı ek süresi içindeki Yolda olmalıdır; hepsi ya da hiçbiri; en çok 200 kayıt.
/// Yola çıkmış sefere bağlanan kayıt kesilmiş irsaliyeye sonradan eklenir (irsaliye no değişmez, revizyon bir artar).
/// <see cref="Version"/> ekranın okuduğu sefer sürümüdür; arada değiştiyse 409. Seferden kayıt çıkarma yoktur.
/// </summary>
public sealed class GridSeferKayitBaglaCommand : IRequest<Result<GridSeferDetayi>>, ISecuredRequest, IRequiresMenuPermission
{
    /// <summary>Rotadan gelir.</summary>
    [JsonIgnore]
    public int Id { get; set; }

    public List<int> KayitIdler { get; set; } = [];
    public uint Version { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>
/// Sefer komutlarını <see cref="IGridSeferService"/> servisine aktarır; kural ve yazma servistedir. Dönen detaydaki
/// kayıtlar kullanıcının Grid R'si olan proje tipleriyle sınırlıdır (<see cref="GridSeferGorunurlugu"/>).
/// </summary>
public sealed class GridSeferCommandHandlers(IGridSeferService service, IRolService rolService, ICurrentUserService currentUser) :
    IRequestHandler<GridSeferOlusturCommand, Result<GridSeferDetayi>>,
    IRequestHandler<GridSeferGuncelleCommand, Result<GridSeferDetayi>>,
    IRequestHandler<GridSeferYolaCiktiCommand, Result<GridSeferDetayi>>,
    IRequestHandler<GridSeferIptalCommand, Result<GridSeferDetayi>>,
    IRequestHandler<GridSeferKayitBaglaCommand, Result<GridSeferDetayi>>
{
    public async Task<Result<GridSeferDetayi>> Handle(GridSeferKayitBaglaCommand request, CancellationToken cancellationToken) =>
        Result<GridSeferDetayi>.Success(await service.KayitBaglaAsync(
            request.Id, request.KayitIdler, request.Version, await TiplerAsync(cancellationToken), cancellationToken));

    public async Task<Result<GridSeferDetayi>> Handle(GridSeferOlusturCommand request, CancellationToken cancellationToken) =>
        Result<GridSeferDetayi>.Success(await service.OlusturAsync(
            request.AracId, request.SoforId, request.Aciklama, await TiplerAsync(cancellationToken), cancellationToken));

    public async Task<Result<GridSeferDetayi>> Handle(GridSeferGuncelleCommand request, CancellationToken cancellationToken) =>
        Result<GridSeferDetayi>.Success(await service.GuncelleAsync(
            request.Id, request.AracId, request.SoforId, request.Aciklama, request.Version, await TiplerAsync(cancellationToken),
            cancellationToken));

    public async Task<Result<GridSeferDetayi>> Handle(GridSeferYolaCiktiCommand request, CancellationToken cancellationToken) =>
        request is { KalemSayisi: { } kalem, ToplamMiktar: { } miktar }
            ? Result<GridSeferDetayi>.Success(await service.YolaCiktiAsync(
                request.Id, request.Version, kalem, miktar, await TiplerAsync(cancellationToken), cancellationToken))
            : Result<GridSeferDetayi>.Failure(GridSeferKurali.YolaCikisOzetMesaji, 400);

    public async Task<Result<GridSeferDetayi>> Handle(GridSeferIptalCommand request, CancellationToken cancellationToken) =>
        Result<GridSeferDetayi>.Success(await service.IptalAsync(
            request.Id, request.Gerekce, request.Version, await TiplerAsync(cancellationToken), cancellationToken));

    private Task<IReadOnlyCollection<int>> TiplerAsync(CancellationToken cancellationToken) =>
        GridSeferGorunurlugu.ProjeTipleriAsync(rolService, currentUser, cancellationToken);
}
