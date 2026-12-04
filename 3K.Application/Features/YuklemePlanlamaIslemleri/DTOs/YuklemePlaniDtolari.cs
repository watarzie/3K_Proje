using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Features.YuklemePlanlamaIslemleri.DTOs;

/// <summary>Plan kaydında sandık yükünün kullanıcı seçimleri; ölçü ve ağırlık istemciden alınmaz.</summary>
public sealed record PlanSandikYukuDto(
    int SandikId,
    bool Dahil,
    bool DondurulebilirMi,
    bool UsteKonabilirMi,
    bool AltaKalabilirMi,
    decimal? UstYukSiniriKg,
    PlanYukIzni ElleDegisenIzinler)
{
    public PlanSandikYukuKaydi Model() =>
        new(SandikId, Dahil, DondurulebilirMi, UsteKonabilirMi, AltaKalabilirMi, UstYukSiniriKg, ElleDegisenIzinler);
}

/// <summary>Elle eklenen yükün bir biriminin seçimleri.</summary>
public sealed record PlanManuelYukBirimiDto(
    int BirimNo,
    bool Dahil,
    bool DondurulebilirMi,
    bool UsteKonabilirMi,
    bool AltaKalabilirMi,
    decimal? UstYukSiniriKg,
    PlanYukIzni ElleDegisenIzinler)
{
    public PlanManuelYukBirimi Model() =>
        new(BirimNo, Dahil, DondurulebilirMi, UsteKonabilirMi, AltaKalabilirMi, UstYukSiniriKg, ElleDegisenIzinler);
}

/// <summary>Elle eklenen yük (isterler 4): ortak bilgiler, adet ve birim seçimleri.</summary>
public sealed record PlanManuelYukDto(
    string Kod,
    string? Aciklama,
    int YukTuruId,
    decimal? BoyMm,
    decimal? EnMm,
    decimal? YukseklikMm,
    decimal? BrutKg,
    int Adet,
    int? ProjeId,
    int? LokasyonId,
    string? OzelTasimaNotu,
    IReadOnlyList<PlanManuelYukBirimiDto>? Birimler)
{
    public PlanManuelYukKaydi Model() =>
        new(Kod.Trim(), string.IsNullOrWhiteSpace(Aciklama) ? null : Aciklama.Trim(), YukTuruId, BoyMm, EnMm, YukseklikMm,
            BrutKg, Adet, ProjeId, LokasyonId, string.IsNullOrWhiteSpace(OzelTasimaNotu) ? null : OzelTasimaNotu.Trim(),
            (Birimler ?? []).Select(b => b.Model()).ToList());
}

/// <summary>Excel yük dosyasındaki sorun: satır numarası (dosya düzeyinde boş), varsa yük kodu ve mesaj.</summary>
public sealed record PlanYukExcelSorunuDto(int? Satir, string? Kod, string Mesaj);

/// <summary>
/// Excel ile toplu yük girişinin önizlemesi (saha isteği, 4 Aralık 2026): yükler elle yük biçimindedir ve ekranın elle yük
/// listesine eklenip tek adımlı hesaba gönderilir. Hepsi ya da hiçbiri: tek sorun varsa <see cref="Yukler"/> boştur ve
/// bütün sorunlar satır numarasıyla listelenir. Hiçbir şey kaydedilmez.
/// </summary>
public sealed class PlanYukExcelOnizlemesiDto
{
    public IReadOnlyList<PlanManuelYukDto> Yukler { get; init; } = [];
    public IReadOnlyList<PlanYukExcelSorunuDto> Sorunlar { get; init; } = [];
}
