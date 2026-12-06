using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Core.Constants;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.SandikIslemleri.Queries
{
    /// <summary>
    /// Aktif kalite kontrol maddesi tanımları, sıra sırasıyla (C-20, parametrik liste; pasif tanım dönmez). Yetki:
    /// <c>sandik-kalite-maddeleri</c> R ya da <c>sandik-kalite-onayi</c> R (biri yeter): listeyi yöneten ve kalite onaylayan
    /// okur. Kalite penceresi tanımları sandığın okuma izniyle <see cref="GetSandikKaliteKontrolQuery"/> içinde alır; bu uç
    /// sandıktan bağımsız düzenleme ekranı içindir. Durum değiştirmez.
    /// </summary>
    public sealed class GetKaliteMaddeTanimlariQuery : IRequest<Result<List<KaliteMaddeTanimiDto>>>, ISecuredRequest,
        IRequiresMenuPermissions
    {
        public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions { get; } =
        [
            MenuPermissionRequirement.Read(YetkiKodlari.Sandik.KaliteMaddeleri),
            MenuPermissionRequirement.Read(YetkiKodlari.Sandik.KaliteOnayi)
        ];

        public MenuPermissionMatch PermissionMatch => MenuPermissionMatch.Any;
    }

    public sealed class GetKaliteMaddeTanimlariQueryHandler(IUnitOfWork unitOfWork)
        : IRequestHandler<GetKaliteMaddeTanimlariQuery, Result<List<KaliteMaddeTanimiDto>>>
    {
        public async Task<Result<List<KaliteMaddeTanimiDto>>> Handle(GetKaliteMaddeTanimlariQuery request,
            CancellationToken cancellationToken) =>
            Result<List<KaliteMaddeTanimiDto>>.Success(
                KaliteMaddeTanimiOkuyucu.Dtolar(await new SandikKaliteMaddeIslemi(unitOfWork).AktifTanimlarAsync()));
    }
}
