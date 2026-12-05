using MediatR;
using _3K.Application.Behaviors;
using _3K.Application.Common;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.ProjeMuduruIslemleri.Queries;

/// <summary>
/// Proje listesinin müdür süzgeci (<c>GET api/Proje/proje-muduru-secenekleri</c>; Y-19): süzgecin bulunduğu listenin
/// projelerinde müdür olan kullanıcılar ({id, adSoyad}; az sayıda kayıt, sayfasız). İzin süzgecin bulunduğu proje listesinin
/// iznidir (<c>RequestMenuPermissionResolver</c>, <c>ProjeListeleQuery</c> ile aynı politika). <see cref="ProjeTipiId"/> ve
/// <see cref="IsSevkEdilen"/> hem bu izni seçer hem de sonucu proje listesiyle aynı tip/sevk koşuluyla süzer; seçenekler
/// ayrıca kullanıcının görünürlük kapsamıyla süzülür (Y-21): kapsamı sınırlı kullanıcı en fazla kendisini görür.
/// </summary>
public sealed class ProjeMuduruSecenekleriQuery : IRequest<Result<IReadOnlyList<ProjeMuduruSecenegi>>>, ISecuredRequest
{
    public int? ProjeTipiId { get; set; }
    public bool? IsSevkEdilen { get; set; }
}

/// <summary>
/// Atama penceresinin kullanıcı seçimi (<c>GET api/Proje/proje-muduru-adaylari</c>; Y-19): kullanıcılar adı soyadı
/// sırasıyla, en fazla 50; <see cref="Arama"/> adı soyadında aranır. Atamayla aynı izin: proje-mudurleri W ve
/// proje-tum-projeler R (kullanıcı listesini yalnız atama yapabilen görür).
/// </summary>
public sealed class ProjeMuduruAdaylariQuery
    : IRequest<Result<IReadOnlyList<ProjeMuduruAdayi>>>, ISecuredRequest, IRequiresMenuPermissions
{
    public string? Arama { get; set; }

    public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions =>
    [
        MenuPermissionRequirement.Write(YetkiKodlari.Proje.ProjeMudurleri),
        MenuPermissionRequirement.Read(YetkiKodlari.Proje.TumProjeler)
    ];
}

/// <summary>
/// Geçmiş projelere proje müdürü doldurma önizlemesi (<c>GET api/Proje/proje-muduru-gecmis-doldurma/onizle</c>; Y-20). Veri
/// değiştirmez. Bütün projeleri (proje numarası, okunan müdür adı) gösterdiği ve uygulaması görünürlük dağıttığı için iki
/// izin birlikte istenir: proje-mudurleri W ve proje-tum-projeler R. <see cref="Durum"/> yalnız sayfalanan satırları süzer.
/// <para>
/// Taranan plan kullanıcı başına kısa süre önbellekte tutulur: <see cref="Yenile"/> verilmezse sayfa ve süzgeç değişimi
/// önbellekten döner, dosya açmaz ve hız sınırından düşmez. Yalnız tarama yapan çağrı (önbellek yok ya da
/// <see cref="Yenile"/>) dışa aktarım kotasından düşer; bu yüzden istek <see cref="IDosyaOkuyanAgirIstek"/> ile değil,
/// handler içinde sınırlanır (önbelleğin durumu hattın önünde bilinmez).
/// </para>
/// </summary>
public sealed class ProjeMuduruGecmisDoldurmaOnizleQuery
    : IRequest<Result<ProjeMuduruDoldurmaOnizlemesi>>, ISecuredRequest, IRequiresMenuPermissions
{
    public int? Sayfa { get; set; }
    public int? Boyut { get; set; }
    public ProjeMuduruDoldurmaDurumu? Durum { get; set; }

    /// <summary>true ise önbellek kullanılmaz, küme yeniden taranır (ilk açılış ve "Yenile" düğmesi).</summary>
    public bool Yenile { get; set; }

    public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions =>
    [
        MenuPermissionRequirement.Write(YetkiKodlari.Proje.ProjeMudurleri),
        MenuPermissionRequirement.Read(YetkiKodlari.Proje.TumProjeler)
    ];
}

/// <summary>
/// Geçmiş doldurma önizlemesi: önce kullanıcının önbellekteki planı, yoksa (ya da <c>Yenile</c>) dışa aktarım kotasından
/// bir istek düşülerek tarama. Kota bitince tarama yapılmaz, 429 döner (<see cref="DisaAktarimHizSiniriBehavior{TRequest,TResponse}"/>
/// ile aynı ileti). Dosya okuma, plan ve önbellek servistedir.
/// </summary>
public sealed class ProjeMuduruGecmisDoldurmaQueryHandler(
    IProjeMuduruGecmisDoldurmaService service,
    ICurrentUserService currentUser,
    IDisaAktarimHizSiniri hizSiniri)
    : IRequestHandler<ProjeMuduruGecmisDoldurmaOnizleQuery, Result<ProjeMuduruDoldurmaOnizlemesi>>
{
    public async Task<Result<ProjeMuduruDoldurmaOnizlemesi>> Handle(
        ProjeMuduruGecmisDoldurmaOnizleQuery request, CancellationToken cancellationToken)
    {
        // Önbellek ve kota kullanıcı başınadır.
        if (currentUser.UserId is not int kullaniciId)
            return Result<ProjeMuduruDoldurmaOnizlemesi>.Failure("Oturum bulunamadı.", 401);

        if (!request.Yenile &&
            service.OnbellektenOnizle(kullaniciId, request.Sayfa, request.Boyut, request.Durum) is { } onbellekten)
            return Result<ProjeMuduruDoldurmaOnizlemesi>.Success(onbellekten);

        if (!hizSiniri.IzinVer(kullaniciId))
            return Result<ProjeMuduruDoldurmaOnizlemesi>.Failure(DisaAktarimHizSiniriBehavior<object, object>.Mesaj, 429);

        return Result<ProjeMuduruDoldurmaOnizlemesi>.Success(
            await service.OnizleAsync(kullaniciId, request.Sayfa, request.Boyut, request.Durum, cancellationToken));
    }
}

/// <summary>
/// Süzgeç seçeneklerini ve atama adaylarını servisten okur. Seçenekler kullanıcının görünürlük kapsamıyla süzülür (Y-21).
/// </summary>
public sealed class ProjeMuduruQueryHandlers(IProjeMuduruService service, IProjeGorunurlukService gorunurluk) :
    IRequestHandler<ProjeMuduruSecenekleriQuery, Result<IReadOnlyList<ProjeMuduruSecenegi>>>,
    IRequestHandler<ProjeMuduruAdaylariQuery, Result<IReadOnlyList<ProjeMuduruAdayi>>>
{
    public async Task<Result<IReadOnlyList<ProjeMuduruSecenegi>>> Handle(ProjeMuduruSecenekleriQuery request, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<ProjeMuduruSecenegi>>.Success(
            await service.SecenekleriAsync(
                request.ProjeTipiId, request.IsSevkEdilen, await gorunurluk.KapsamAsync(cancellationToken), cancellationToken));

    public async Task<Result<IReadOnlyList<ProjeMuduruAdayi>>> Handle(ProjeMuduruAdaylariQuery request, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<ProjeMuduruAdayi>>.Success(await service.AdaylariAsync(request.Arama, cancellationToken));
}
