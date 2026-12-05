using System.Text.Json.Serialization;
using MediatR;
using _3K.Application.Common;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.ProjeMuduruIslemleri.Commands;

/// <summary>
/// Projeye müdür olarak kullanıcı atar ya da (<see cref="KullaniciId"/> boş) müdürü kaldırır
/// (<c>PUT api/Proje/{id}/proje-muduru</c>; Y-19). İzin: projenin gerçek tipinin proje okuma izni, proje-mudurleri W ve
/// proje-tum-projeler R (<c>RequestMenuPermissionResolver</c>; müdür bağı görünürlüğü yönlendirir, bütün projeleri
/// görmeyen kullanıcı görünürlük dağıtamaz; proje yoksa 403). Kullanıcı yoksa 404. Projenin çekideki ham adı atanan
/// kullanıcıya bağlanarak hatırlanır; ham ad izi değişmez. Değişiklik hareket geçmişine yazılır. Sevk edilmiş projede de
/// çalışır (L-03). Onaya bağlanmaz.
/// </summary>
public sealed class ProjeMuduruAtaCommand : IRequest<Result<ProjeMuduruAtamaSonucu>>, ISecuredRequest
{
    /// <summary>Rotadan gelir.</summary>
    [JsonIgnore]
    public int ProjeId { get; set; }

    /// <summary>Müdür olacak kullanıcı; boşsa müdür kaldırılır.</summary>
    public int? KullaniciId { get; set; }
}

/// <summary>
/// Geçmiş projelere proje müdürü doldurmayı uygular (<c>POST api/Proje/proje-muduru-gecmis-doldurma</c>; Y-20). Plan sunucuda
/// yeniden kurulur; <see cref="PlanOzeti"/> önizlemedekiyle aynı değilse hiçbir şey yazılmadan 409 döner. Bir çağrıda en
/// fazla <see cref="EnFazlaProje"/> (varsayılan ve üst sınır 200) proje güncellenir; yalnız müdürü hâlâ boş olan projeye
/// atama yapılır, her atama hareket geçmişine yazılır. İzin ve hız sınırı önizlemeyle aynıdır. Onaya bağlanmaz.
/// </summary>
public sealed class ProjeMuduruGecmisDoldurCommand
    : IRequest<Result<ProjeMuduruDoldurmaSonucu>>, ISecuredRequest, IRequiresMenuPermissions, IDosyaOkuyanAgirIstek
{
    public string PlanOzeti { get; set; } = string.Empty;
    public int? EnFazlaProje { get; set; }

    public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions =>
    [
        MenuPermissionRequirement.Write(YetkiKodlari.Proje.ProjeMudurleri),
        MenuPermissionRequirement.Read(YetkiKodlari.Proje.TumProjeler)
    ];
}

/// <summary>Geçmiş doldurmayı servise aktarır; plan, özet karşılaştırması ve yazma servistedir.</summary>
public sealed class ProjeMuduruGecmisDoldurCommandHandler(
    IProjeMuduruGecmisDoldurmaService service,
    ICurrentUserService currentUser) : IRequestHandler<ProjeMuduruGecmisDoldurCommand, Result<ProjeMuduruDoldurmaSonucu>>
{
    public async Task<Result<ProjeMuduruDoldurmaSonucu>> Handle(
        ProjeMuduruGecmisDoldurCommand request, CancellationToken cancellationToken)
    {
        // Hareket kaydının kullanıcısı zorunludur.
        if (currentUser.UserId is not int aktor)
            return Result<ProjeMuduruDoldurmaSonucu>.Failure("Oturum bulunamadı.", 401);

        return Result<ProjeMuduruDoldurmaSonucu>.Success(await service.UygulaAsync(
            request.PlanOzeti,
            request.EnFazlaProje ?? ProjeMuduruGecmisDoldurmaKurali.EnFazlaProje,
            aktor,
            cancellationToken));
    }
}

/// <summary>Elle müdür atamasını <see cref="IProjeMuduruService"/> servisine aktarır; kural ve yazma servistedir.</summary>
public sealed class ProjeMuduruAtaCommandHandler(IProjeMuduruService service, ICurrentUserService currentUser)
    : IRequestHandler<ProjeMuduruAtaCommand, Result<ProjeMuduruAtamaSonucu>>
{
    public async Task<Result<ProjeMuduruAtamaSonucu>> Handle(ProjeMuduruAtaCommand request, CancellationToken cancellationToken)
    {
        // Hareket kaydının kullanıcısı zorunludur.
        if (currentUser.UserId is not int aktor)
            return Result<ProjeMuduruAtamaSonucu>.Failure("Oturum bulunamadı.", 401);

        return Result<ProjeMuduruAtamaSonucu>.Success(
            await service.ProjeyeAtaAsync(request.ProjeId, request.KullaniciId, aktor, cancellationToken));
    }
}
