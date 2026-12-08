using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Core.Models;
using _3K.Core.Constants;

namespace _3K.Application.Features.AmbalajIslemleri.Queries;

/// <summary>Projenin veya kaydın üretim formu sürümleri (Üretim sekmesi R).</summary>
public sealed class GetAmbalajFormSurumleriQuery : AmbalajQuery<IReadOnlyList<AmbalajFormSurumuDto>>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public int? ProjeId { get; set; }
    public int? KayitId { get; set; }
    public int? Id { get; set; }
}

/// <summary>Kayıtlı üretim formu sürümünün PDF veya Excel dosyası (Üretim sekmesi R).</summary>
public sealed class GetAmbalajFormSurumuDosyasiQuery : AmbalajQuery<DosyaIcerigi>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public int Id { get; set; }
    public string Format { get; set; } = "pdf";
}

/// <summary>Gerçekleşen üretim ve m³ raporu (Raporlar, Üretim ya da Özel Sandıklar sekmesi R).</summary>
public sealed class GetAmbalajGerceklesenRaporQuery : AmbalajQuery<AmbalajGerceklesenRaporDto>
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.GerceklesenRapor;
    public DateTime Baslangic { get; set; }
    public DateTime Bitis { get; set; }
    public int? ProjeId { get; set; }
}

/// <summary>Gerçekleşen üretim raporunun PDF veya Excel dosyası (Raporlar, Üretim ya da Özel Sandıklar sekmesi R).</summary>
public sealed class GetAmbalajGerceklesenRaporDosyasiQuery : AmbalajQuery<DosyaIcerigi>
{
    public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.GerceklesenRapor;
    public DateTime Baslangic { get; set; }
    public DateTime Bitis { get; set; }
    public int? ProjeId { get; set; }
    public string Format { get; set; } = "pdf";
}
