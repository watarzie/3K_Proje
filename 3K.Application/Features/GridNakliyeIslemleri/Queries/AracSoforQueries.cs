using MediatR;
using _3K.Application.Common;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridNakliyeIslemleri.Queries;

/// <summary>
/// Araç tanımları (arac-sofor-tanimlari R): plakaya göre sıralı, sayfalı. Arama normalize plakada ve marka/modelde
/// yapılır; pasif araçlar yalnız istenirse gelir.
/// </summary>
public sealed class AraclarQuery : IRequest<Result<SayfaliSonuc<AracModeli>>>, ISecuredRequest, IRequiresMenuPermission
{
    public string? Arama { get; set; }
    public bool PasifleriGoster { get; set; }
    public int? Sayfa { get; set; }
    public int? Boyut { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.AracSoforTanimlari;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>
/// Şoför tanımları (arac-sofor-tanimlari R): ad soyada göre sıralı, sayfalı. Arama yalnız ad soyadda yapılır; TC kimlik
/// numarasıyla arama yoktur ve yanıtta numaranın yalnız maskesi vardır.
/// </summary>
public sealed class SoforlerQuery : IRequest<Result<SayfaliSonuc<SoforModeli>>>, ISecuredRequest, IRequiresMenuPermission
{
    /// <summary>
    /// Yalnız ad soyadda aranır. Kullanıcı kutuya TC kimlik numarasını ya da bir kısmını yazabilir; başarısız isteğin
    /// logunda bu alanın rakamları gizlenir (yarım numara da kişiyi ele verir).
    /// </summary>
    [LogdaRakamGizle]
    public string? Arama { get; set; }

    public bool PasifleriGoster { get; set; }
    public int? Sayfa { get; set; }
    public int? Boyut { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.AracSoforTanimlari;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>Araç ve şoför listelerini servislerden okur; süzme, sıralama ve sayfalama veritabanındadır.</summary>
public sealed class AracSoforQueryHandlers(IAracService aracService, ISoforService soforService) :
    IRequestHandler<AraclarQuery, Result<SayfaliSonuc<AracModeli>>>,
    IRequestHandler<SoforlerQuery, Result<SayfaliSonuc<SoforModeli>>>
{
    public async Task<Result<SayfaliSonuc<AracModeli>>> Handle(AraclarQuery request, CancellationToken cancellationToken) =>
        Result<SayfaliSonuc<AracModeli>>.Success(await aracService.ListeleAsync(
            request.Arama, request.PasifleriGoster, request.Sayfa, request.Boyut, cancellationToken));

    public async Task<Result<SayfaliSonuc<SoforModeli>>> Handle(SoforlerQuery request, CancellationToken cancellationToken) =>
        Result<SayfaliSonuc<SoforModeli>>.Success(await soforService.ListeleAsync(
            request.Arama, request.PasifleriGoster, request.Sayfa, request.Boyut, cancellationToken));
}
