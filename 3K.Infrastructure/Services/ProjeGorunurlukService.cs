using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Infrastructure.Services;

/// <summary>
/// İstekteki kullanıcının proje görünürlük kapsamı (Madde 2, Y-18): <c>proje-tum-projeler</c> R olan bütün projeleri,
/// olmayan yalnız müdürü kendisi olan projeleri (<c>Projeler.ProjeMuduruKullaniciId</c>) görür. Scoped'dur: izin istek
/// içinde bir kez okunur, aynı istekteki sonraki çağrılar önbellekten döner. Önbellek okunduğu kullanıcıya bağlıdır: kapsam
/// başka bir kullanıcı için istenirse yeniden okunur, başka kullanıcının kapsamı dönmez. Kimliği belirsiz kullanıcı hiçbir
/// proje görmez (kapalı başarısız); arka plan işi bu servisi değil açıkça <see cref="ProjeGorunurlukKapsami.Tumu"/>'yu
/// (sistem kapsamı) kullanır.
/// </summary>
public sealed class ProjeGorunurlukService(IRolService rolService, ICurrentUserService currentUser)
    : IProjeGorunurlukService
{
    private ProjeGorunurlukKapsami? _kapsam;
    private int? _kapsamKullaniciId;

    public async Task<ProjeGorunurlukKapsami> KapsamAsync(CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not int kullaniciId)
            return ProjeGorunurlukKapsami.Hicbiri;

        if (_kapsam is not null && _kapsamKullaniciId == kullaniciId)
            return _kapsam;

        var kapsam = await rolService.HasUserPermissionAsync(
                kullaniciId, YetkiKodlari.Proje.TumProjeler, YetkiTipi.R, cancellationToken)
            ? ProjeGorunurlukKapsami.Tumu
            : ProjeGorunurlukKapsami.Mudur(kullaniciId);
        _kapsam = kapsam;
        _kapsamKullaniciId = kullaniciId;
        return kapsam;
    }
}
