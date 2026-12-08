using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Core.Constants;

namespace _3K.Application.Features.AmbalajIslemleri.Commands;

/// <summary>Gerekçe taşıyan ambalaj planlama işlemi; yetki sekme düzeyindedir (<see cref="AmbalajCommand{T}"/>).</summary>
public abstract class AmbalajPlanlamaCommand<T> : AmbalajCommand<T>
{
    public string? Gerekce { get; set; }
}

/// <inheritdoc cref="AmbalajPlanlamaCommand{T}"/>
public abstract class AmbalajPlanlamaCommand : AmbalajCommand
{
    public string? Gerekce { get; set; }
}

public sealed class AmbalajPlanKaydetCommand : AmbalajPlanlamaCommand<AmbalajPlanlamaPlanDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public int ProjeId { get; set; }
    public int? KaynakProjeTipiId { get; set; }
    public string? FirinPartiNo { get; init; }
    public IReadOnlyList<int> SeciliKaynakSandikIds { get; init; } = [];
    public int Grup { get; init; } = 1;
}

public sealed class AmbalajKarariKaydetCommand : AmbalajPlanlamaCommand<AmbalajPlanlamaPlanDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public int SandikId { get; set; }
    public bool AmbalajaDahilMi { get; init; }
}

public sealed class AmbalajPlanKalemKaydetCommand : AmbalajPlanlamaCommand<AmbalajPlanlamaKalemDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public int? KalemId { get; set; }
    public int? ProjeId { get; set; }
    public int Tur { get; init; }
    public int? UstKalemId { get; init; }
    public int? UstKaynakSandikId { get; init; }
    public int? IcSandikSablonId { get; init; }
    public bool UretimeAlindi { get; init; }
    public string SandikNo { get; init; } = string.Empty;
    public string? Ad { get; init; }
    public string SandikTipi { get; init; } = "Ahşap Kapalı";
    public int Adet { get; init; } = 1;
    public decimal Boy { get; init; }
    public decimal En { get; init; }
    public decimal Yukseklik { get; init; }
    public string? KullanimAmaci { get; init; }
    public string? TalimatVeren { get; init; }
    public string? Aciklama { get; init; }
}

public sealed class AmbalajPlanKalemSilCommand : AmbalajPlanlamaCommand
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public int KalemId { get; init; }
}

public sealed class AmbalajIcSandikSablonuEkleCommand
    : AmbalajPlanlamaCommand<AmbalajIcSandikSablonDto>
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.IcSandikTipiYazma;
    public string Ad { get; init; } = string.Empty;
    public string SandikTipi { get; init; } = "Ahşap Kapalı";
    public decimal Boy { get; init; }
    public decimal En { get; init; }
    public decimal Yukseklik { get; init; }
}

/// <summary>
/// Kayıtlı iç sandık tipini günceller. Tipten oluşturulmuş sandık kayıtları değerleri kopyaladığı için değişmez;
/// finans tarife eşleşmesi tipe kimlikle bağlıdır ve korunur.
/// </summary>
public sealed class AmbalajIcSandikSablonuGuncelleCommand
    : AmbalajPlanlamaCommand<AmbalajIcSandikSablonDto>
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.IcSandikTipiYazma;
    public int SablonId { get; set; }
    public string Ad { get; init; } = string.Empty;
    public string SandikTipi { get; init; } = "Ahşap Kapalı";
    public decimal Boy { get; init; }
    public decimal En { get; init; }
    public decimal Yukseklik { get; init; }
}

/// <summary>İç sandık tipini pasife alır veya yeniden aktif eder; pasif tip yeni kayda atanamaz.</summary>
public sealed class AmbalajIcSandikSablonuDurumCommand
    : AmbalajPlanlamaCommand<AmbalajIcSandikSablonDto>
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.IcSandikTipiYazma;
    public int SablonId { get; set; }
    public bool Aktif { get; init; }
}

/// <summary>Yalnız hiç kullanılmamış iç sandık tipini kalıcı siler; kullanılan tip 409 alır ve pasife alınır.</summary>
public sealed class AmbalajIcSandikSablonuSilCommand : AmbalajPlanlamaCommand
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.IcSandikTipiYazma;
    public int SablonId { get; init; }
}

public sealed class AmbalajBagimsizSandikKaydetCommand
    : AmbalajPlanlamaCommand<AmbalajBagimsizSandikDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeOzelSandik];
    public int? SandikId { get; set; }
    public int Tur { get; init; }
    public int ProjeId { get; init; }
    public int? KaynakSandikId { get; init; }
    public int? UstKaynakSandikId { get; init; }
    public int? IcSandikSablonId { get; init; }
    public bool UretimeAlindi { get; init; } = true;
    public string SandikNo { get; init; } = string.Empty;
    public string? Ad { get; init; }
    public string SandikTipi { get; init; } = "Ahşap Kapalı";
    public int Adet { get; init; } = 1;
    public decimal Boy { get; init; }
    public decimal En { get; init; }
    public decimal Yukseklik { get; init; }
    public string? TalimatVeren { get; init; }
    public string? Aciklama { get; init; }
}

public sealed class AmbalajBagimsizSandikSilCommand : AmbalajPlanlamaCommand
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeOzelSandik];
    public int SandikId { get; init; }
}

/// <summary>
/// Özel sandığı finansa aktarır (<see cref="Aktar"/> true) veya finanstan geri alır. Özel sandıkta üretim formu yoktur;
/// aktarım Finans iş kaydını açar. Özel Sandıklar sekmesinin W iznini ister; geri alma (durumu geri almak) ayrıca kritik
/// işlem iznini ister (ikisi birlikte).
/// </summary>
public sealed class AmbalajOzelSandikFinansCommand : IRequest<Result<AmbalajBagimsizSandikDto>>, ISecuredRequest,
    IRequiresMenuPermissions
{
    public int SandikId { get; set; }
    public bool Aktar { get; set; } = true;
    /// <summary>İsteğe bağlı finans tarihi; boşsa aktarım günü kullanılır.</summary>
    public DateTime? FinansTarihi { get; init; }
    public string? Gerekce { get; init; }
    public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions => Aktar
        ? [MenuPermissionRequirement.Write(YetkiKodlari.Ambalaj.SekmeOzelSandik)]
        : [MenuPermissionRequirement.Write(YetkiKodlari.Ambalaj.SekmeOzelSandik), MenuPermissionRequirement.Write(YetkiKodlari.Ambalaj.KritikIslem)];
}
