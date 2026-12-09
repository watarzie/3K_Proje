using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Core.Constants;

namespace _3K.Application.Features.AmbalajIslemleri.Queries;

/// <summary>Üretim sekmesinin proje listesi (bütün durum sekmeleri: bekleyen, üretimde, tamamlanan).</summary>
public sealed class GetAmbalajPlanlamaProjeleriQuery
    : AmbalajQuery<AmbalajPlanlamaProjeleriSayfasiDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public string? Arama { get; set; }
    public int? ProjeTipiId { get; set; }
    public int Grup { get; set; } = 1;
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 15;
    public bool IncludeSummary { get; set; } = true;
    /// <summary>
    /// true: yalnız üretimi tamamlanan projeler ("Üretimi Tamamlanan" sekmesi); false: tamamlananlar hariç
    /// (çam ihtiyacı özeti de böylece net kalan ihtiyacı gösterir); null: hepsi.
    /// </summary>
    public bool? Tamamlanan { get; set; }
    /// <summary>Proje geneli üretim durumu: 1 üretim bekliyor, 2 üretimde; boş: hepsi.</summary>
    public int? UretimDurumu { get; set; }
}

public sealed class GetAmbalajPlanlamaPlanQuery : AmbalajQuery<AmbalajPlanlamaPlanDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public int ProjeId { get; init; }
    public int? KaynakProjeTipiId { get; init; }
    public int? Grup { get; init; }
}

/// <summary>İç sandık tipleri: tip yönetimi ve plan/özel sandık formundaki tip seçimi ortak kullanır.</summary>
public sealed class GetAmbalajIcSandikSablonlariQuery
    : AmbalajQuery<IReadOnlyList<AmbalajIcSandikSablonDto>>
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.IcSandikTipleri;
}

public sealed class GetAmbalajTalepEdenKullanicilarQuery
    : AmbalajQuery<IReadOnlyList<AmbalajKullaniciSecenegiDto>>
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.UretimVeOzelSandik;
}

public sealed class GetAmbalajBagimsizSandiklarQuery
    : AmbalajQuery<AmbalajBagimsizSandiklarSayfasiDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeOzelSandik];
    public string? Arama { get; set; }
    public int? Tur { get; set; }
    /// <summary>Finans durumu: "bekleyen" (finansa aktarılmamış), "aktarilan" ya da boş (hepsi).</summary>
    public string? FinansDurumu { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public bool IncludeSummary { get; set; } = true;
}

public sealed class GetAmbalajIlaveSandikAdaylariQuery
    : AmbalajQuery<IReadOnlyList<AmbalajIlaveSandikAdayDto>>
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.UretimVeOzelSandik;
    public int ProjeId { get; init; }
    public int? MevcutKayitId { get; init; }
}

public sealed class GetAmbalajProjeSandikSecenekleriQuery
    : AmbalajQuery<IReadOnlyList<AmbalajSandikSecenegiDto>>
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.UretimVeOzelSandik;
    public int ProjeId { get; init; }
}
