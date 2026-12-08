using MediatR;
using _3K.Application.Common;
using _3K.Core.Enums;

namespace _3K.Application.Features.AmbalajIslemleri.Commands;

/// <summary>
/// Ambalaj işlemi: yalnız ait olduğu sekme(ler)in yazma (W) iznini ister; birden çok sekme verilirse herhangi birinin
/// izni yeter (<see cref="_3K.Core.Constants.AmbalajSekmeleri"/>). Kritik işlem izni (<c>ambalaj-kritik-islem</c>) kayda
/// bağlı olduğu için handler içinde <see cref="AmbalajKritikIslemDenetimi"/> ile ayrıca istenir.
/// </summary>
public abstract class AmbalajCommand<T> : IRequest<Result<T>>, ISecuredRequest, IRequiresMenuPermission, IRequiresMenuPermissions
{
    /// <summary>İşlemin ait olduğu sekme kodları (YetkiKodlari.Ambalaj.Sekme*).</summary>
    public abstract IReadOnlyList<string> Sekmeler { get; }
    public string RequiredMenuKod => Sekmeler[0];
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
    public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions => Sekmeler.Select(MenuPermissionRequirement.Write).ToArray();
    public MenuPermissionMatch PermissionMatch => MenuPermissionMatch.Any;
}

/// <inheritdoc cref="AmbalajCommand{T}"/>
public abstract class AmbalajCommand : IRequest<Result>, ISecuredRequest, IRequiresMenuPermission, IRequiresMenuPermissions
{
    /// <summary>İşlemin ait olduğu sekme kodları (YetkiKodlari.Ambalaj.Sekme*).</summary>
    public abstract IReadOnlyList<string> Sekmeler { get; }
    public string RequiredMenuKod => Sekmeler[0];
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
    public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions => Sekmeler.Select(MenuPermissionRequirement.Write).ToArray();
    public MenuPermissionMatch PermissionMatch => MenuPermissionMatch.Any;
}
