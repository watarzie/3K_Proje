using MediatR;
using _3K.Application.Common;
using _3K.Core.Enums;

namespace _3K.Application.Features.AmbalajIslemleri.Queries;

/// <summary>
/// Ambalaj sorgusu: yalnız ait olduğu sekme(ler)in okuma (R) iznini ister; birden çok sekme verilirse herhangi birinin
/// izni yeter (<see cref="_3K.Core.Constants.AmbalajSekmeleri"/>). Sekmeyi görebilen kullanıcı sekmedeki bütün alanları
/// (ölçü, m³, sarf, kaynak) ve bütün üretim durumlarını görür; alan maskesi ve durum görünürlüğü izni yoktur.
/// </summary>
public abstract class AmbalajQuery<T> : IRequest<Result<T>>, ISecuredRequest, IRequiresMenuPermission, IRequiresMenuPermissions
{
    /// <summary>Sorgunun ait olduğu sekme kodları (YetkiKodlari.Ambalaj.Sekme*).</summary>
    public abstract IReadOnlyList<string> Sekmeler { get; }
    public string RequiredMenuKod => Sekmeler[0];
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
    public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions => Sekmeler.Select(MenuPermissionRequirement.Read).ToArray();
    public MenuPermissionMatch PermissionMatch => MenuPermissionMatch.Any;
}
