using MediatR;
using _3K.Application.Common;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Behaviors;

/// <summary>
/// Proje görünürlük kapısı (Madde 2, Y-21). Yetkiden sonra, doğrulamadan önce çalışır: proje, sandık, çeki satırı, sandık
/// içeriği, sevk kaydı, saha aktarımı ya da onay kaydı kimliğiyle gelen istekte kimlikler projelere çözülür
/// (<see cref="ProjeBaglamCozucu"/>) ve her proje kullanıcının görünürlük kapsamında (<see cref="ProjeGorunurlukKurali"/>)
/// olmalıdır. Görünmeyen, olmayan ya da çözülemeyen kayıt aynı 403'ü alır (<see cref="ProjeGorunurlukKurali.RetMesaji"/>);
/// kullanıcı başka projenin varlığını yanıttan çıkaramaz. Doğrulamadan önce durur ki doğrulama mesajı da kapsam dışı
/// kayıt hakkında bilgi vermesin.
/// <para>
/// Bütün projeleri gören kullanıcıda (<c>proje-tum-projeler</c> R) hiçbir sorgu atılmaz ve davranış değişmez. Onaylı
/// komutun yürütülmesi kapıdan muaf değildir: saklanan komutun kimlikleri yürütme anında onaylayanın kapsamıyla yeniden
/// çözülür. Kapı yalnız oturumlu (HTTP) isteklerde çalışır; oturumsuz sunucu içi komut sistem akışıdır ve kapıya takılmaz
/// (arka plan işleri MediatR hattını kullanmaz; kapsam gerekirse açıkça <see cref="ProjeGorunurlukKapsami.Tumu"/> verir).
/// Projeler arası listeler kapıdan değil kendi sorgu süzgecinden geçer (Faz 6).
/// </para>
/// </summary>
public sealed class ProjeGorunurlukBehavior<TRequest, TResponse>(
    ICurrentUserService currentUser,
    IProjeGorunurlukService gorunurluk,
    ProjeBaglamCozucu baglamCozucu) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (MenuAuthorizationExceptions.IsPublic(request) || MenuAuthorizationExceptions.IsOwnAuthenticatedData(request))
            return await next();

        if (!currentUser.IsAuthenticated || currentUser.UserId is null)
        {
            // Korumalı istek buraya oturumsuz gelemez (yetki adımı 401 verir); oturumsuz sunucu içi komut sistem akışıdır.
            return ProjeBaglamCozucu.Kimlikler(request) is null || MenuAuthorizationExceptions.IsServerInternal(request)
                ? await next()
                : Ret();
        }

        // Kapsam kimliklerden önce okunur: bütün projeleri gören kullanıcıda gövde hiç okunmaz (bozuk gövde doğrulayıcıya
        // ulaşır) ve sorgu atılmaz (kapsam yetki adımının izin önbelleğinden gelir).
        var kapsam = await gorunurluk.KapsamAsync(cancellationToken);
        if (kapsam.TumProjeler)
            return await next();

        var kimlikler = ProjeBaglamCozucu.Kimlikler(request);
        if (kimlikler is null)
            return await next();

        var projeler = await baglamCozucu.CozAsync(kimlikler, cancellationToken);
        if (projeler is null || projeler.Any(p => !ProjeGorunurlukKurali.Gorur(kapsam, p.ProjeMuduruKullaniciId)))
            return Ret();

        return await next();
    }

    private static TResponse Ret() =>
        PipelineResultFactory.TryCreateFailure<TResponse>(ProjeGorunurlukKurali.RetMesaji, 403, null, out var failure)
            ? failure
            : throw new UnauthorizedAccessException(ProjeGorunurlukKurali.RetMesaji);
}
