using FluentValidation;
using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.PdfIslemleri;
using _3K.Application.Features.YuklemePlanlamaIslemleri.DTOs;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.YuklemePlanlamaIslemleri.Queries;

/// <summary>Plan ekranının seçim listeleri: taşıma aileleri, yük türleri, lokasyonlar (yukleme-planlari R).</summary>
public sealed class YuklemePlaniTanimlariQuery : IRequest<Result<YuklemePlaniTanimlari>>, ISecuredRequest, IRequiresMenuPermission
{
    public string RequiredMenuKod => YetkiKodlari.YuklemePlanlama.Planlar;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>Plana eklenebilecek projeler (proje no veya müşteriyle süzülür), sayfalı.</summary>
public sealed class PlanProjeAdaylariQuery : IRequest<Result<SayfaliSonuc<PlanProjeAdayi>>>, ISecuredRequest, IRequiresMenuPermission
{
    public string? Arama { get; set; }
    public int? Sayfa { get; set; }
    public int? Boyut { get; set; }

    public string RequiredMenuKod => YetkiKodlari.YuklemePlanlama.Planlar;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>Yükleme planları, en son kaydedilen önce, sayfalı.</summary>
public sealed class YuklemePlanlariQuery : IRequest<Result<SayfaliSonuc<YuklemePlaniOzeti>>>, ISecuredRequest, IRequiresMenuPermission
{
    public string? Arama { get; set; }
    public int? Sayfa { get; set; }
    public int? Boyut { get; set; }

    public string RequiredMenuKod => YetkiKodlari.YuklemePlanlama.Planlar;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>Planın son revizyonu, yük listesi, sayaçlar ve güncel kaynakla farkları.</summary>
public sealed class YuklemePlaniGetirQuery : IRequest<Result<YuklemePlaniDetayi>>, ISecuredRequest, IRequiresMenuPermission
{
    public int PlanId { get; set; }

    public string RequiredMenuKod => YetkiKodlari.YuklemePlanlama.Planlar;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>
/// Hesaptan önce yük önizlemesi (yukleme-planlari R): seçilen projelerin plana gelecek sandıkları, hesapla ile aynı kaynak
/// ve sırayla, varsayılan izinlerle. Kullanıcı hangi sandıkların yükleneceğini ve izinleri bu listede seçer; hiçbir şey
/// kaydedilmez.
/// </summary>
public sealed class PlanYukOnizlemeQuery : IRequest<Result<PlanYukOnizlemesi>>, ISecuredRequest, IRequiresMenuPermission
{
    public List<int> ProjeIdleri { get; set; } = [];

    public string RequiredMenuKod => YetkiKodlari.YuklemePlanlama.Planlar;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

public sealed class YuklemePlaniQueryHandlers(IYuklemePlaniService service) :
    IRequestHandler<YuklemePlaniTanimlariQuery, Result<YuklemePlaniTanimlari>>,
    IRequestHandler<PlanProjeAdaylariQuery, Result<SayfaliSonuc<PlanProjeAdayi>>>,
    IRequestHandler<YuklemePlanlariQuery, Result<SayfaliSonuc<YuklemePlaniOzeti>>>,
    IRequestHandler<YuklemePlaniGetirQuery, Result<YuklemePlaniDetayi>>,
    IRequestHandler<PlanYukOnizlemeQuery, Result<PlanYukOnizlemesi>>
{
    public const string PlanBulunamadi = "Yükleme planı bulunamadı.";

    public async Task<Result<PlanYukOnizlemesi>> Handle(PlanYukOnizlemeQuery request, CancellationToken cancellationToken) =>
        Result<PlanYukOnizlemesi>.Success(await service.YukOnizlemeAsync(request.ProjeIdleri.Distinct().ToList(), cancellationToken));

    public async Task<Result<YuklemePlaniTanimlari>> Handle(YuklemePlaniTanimlariQuery request, CancellationToken cancellationToken) =>
        Result<YuklemePlaniTanimlari>.Success(await service.TanimlarAsync(cancellationToken));

    public async Task<Result<SayfaliSonuc<PlanProjeAdayi>>> Handle(PlanProjeAdaylariQuery request, CancellationToken cancellationToken) =>
        Result<SayfaliSonuc<PlanProjeAdayi>>.Success(
            await service.ProjeAdaylariAsync(request.Arama, request.Sayfa, request.Boyut, cancellationToken));

    public async Task<Result<SayfaliSonuc<YuklemePlaniOzeti>>> Handle(YuklemePlanlariQuery request, CancellationToken cancellationToken) =>
        Result<SayfaliSonuc<YuklemePlaniOzeti>>.Success(
            await service.PlanlarAsync(request.Arama, request.Sayfa, request.Boyut, cancellationToken));

    public async Task<Result<YuklemePlaniDetayi>> Handle(YuklemePlaniGetirQuery request, CancellationToken cancellationToken) =>
        await service.PlanGetirAsync(request.PlanId, cancellationToken) is { } plan
            ? Result<YuklemePlaniDetayi>.Success(plan)
            : Result<YuklemePlaniDetayi>.Failure(PlanBulunamadi, 404);
}

/// <summary>Excel ile toplu yük girişinin boş şablonu (yukleme-planlari R); dışa aktarım sınırı uygulanır.</summary>
public sealed class PlanYukSablonuQuery : IRequest<Result<DosyaIcerigi>>, ISecuredRequest, IRequiresMenuPermission
{
    public string RequiredMenuKod => YetkiKodlari.YuklemePlanlama.Planlar;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>
/// Excel yük dosyasının önizlemesi (yukleme-planlari W; hesabın ilk adımı olduğu için işlem izni ister): dosya okunur,
/// her satır elle yük kurallarıyla denetlenir, hiçbir şey kaydedilmez. Hepsi ya da hiçbiri: tek sorun varsa yük dönmez.
/// </summary>
public sealed class PlanYukExcelOnizleQuery : IRequest<Result<PlanYukExcelOnizlemesiDto>>, ISecuredRequest, IRequiresMenuPermission
{
    public Stream Dosya { get; set; } = Stream.Null;
    public string DosyaAdi { get; set; } = string.Empty;
    public long DosyaBoyutu { get; set; }

    public string RequiredMenuKod => YetkiKodlari.YuklemePlanlama.Planlar;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
}

/// <summary>
/// Excel ile toplu yük girişi (saha isteği, 4 Aralık 2026). Okunan her satır ekrandaki elle yükle aynı doğrulayıcıdan
/// geçer (kural ikinci kez yazılmaz); izinler <see cref="YuklemePlaniKurali.ExcelYukIzinleri"/> ile kurulur.
/// </summary>
public sealed class PlanYukExcelQueryHandlers(IYuklemePlaniService service, IValidator<PlanManuelYukDto> yukDogrulayici) :
    IRequestHandler<PlanYukSablonuQuery, Result<DosyaIcerigi>>,
    IRequestHandler<PlanYukExcelOnizleQuery, Result<PlanYukExcelOnizlemesiDto>>
{
    public async Task<Result<DosyaIcerigi>> Handle(PlanYukSablonuQuery request, CancellationToken cancellationToken) =>
        Result<DosyaIcerigi>.Success(DosyaIcerigi.Excel(
            await service.YukSablonuAsync(cancellationToken), $"Yukleme_Yukler_Sablon_{RaporDosyaAdi.TarihSaat()}.xlsx"));

    public async Task<Result<PlanYukExcelOnizlemesiDto>> Handle(PlanYukExcelOnizleQuery request, CancellationToken cancellationToken)
    {
        var okuma = await service.YukExcelOkuAsync(request.Dosya, cancellationToken);
        var sorunlar = okuma.Sorunlar.Select(s => new PlanYukExcelSorunuDto(s.Satir, s.Kod, s.Mesaj)).ToList();
        var yukler = new List<PlanManuelYukDto>();
        foreach (var satir in okuma.Satirlar)
        {
            var yuk = ManuelYuk(satir);
            var sonuc = await yukDogrulayici.ValidateAsync(yuk, cancellationToken);
            sorunlar.AddRange(sonuc.Errors.Select(e => e.ErrorMessage).Distinct()
                .Select(m => new PlanYukExcelSorunuDto(satir.Satir, YuklemePlaniKurali.ExcelMetniKisalt(satir.Kod), m)));
            yukler.Add(yuk);
        }
        if (sorunlar.Count == 0 && yukler.Sum(y => y.Adet) > YuklemePlaniKurali.EnFazlaYuk)
            sorunlar.Add(new PlanYukExcelSorunuDto(null, null, YuklemePlaniKurali.ExcelYukSiniriMesaji));

        // Hepsi ya da hiçbiri: sorunlu dosyadan hiçbir yük ekrana eklenmez. Sorun listesi sınırlıdır; fazlası tek özet
        // satırıyla bildirilir (binlerce hatalı satır yanıtı şişirmesin).
        var sirali = sorunlar.OrderBy(s => s.Satir ?? 0).ToList();
        if (sirali.Count > YuklemePlaniKurali.ExcelSorunEnFazla)
        {
            var kalan = sirali.Count - YuklemePlaniKurali.ExcelSorunEnFazla;
            sirali = [.. sirali.Take(YuklemePlaniKurali.ExcelSorunEnFazla), new PlanYukExcelSorunuDto(null, null, YuklemePlaniKurali.ExcelFazlaSorunMesaji(kalan))];
        }
        return Result<PlanYukExcelOnizlemesiDto>.Success(new PlanYukExcelOnizlemesiDto
        {
            Yukler = sorunlar.Count == 0 ? yukler : [],
            Sorunlar = sirali
        });
    }

    /// <summary>
    /// Satırı ekranın elle yük biçimine çevirir: projesiz, lokasyonsuz. E/H girilmişse her birim izinleri ve "elle değişti"
    /// bayrağıyla gönderilir (hesapta varsayılana dönmez); hiç girilmemişse birim gönderilmez, varsayılan uygulanır.
    /// </summary>
    private static PlanManuelYukDto ManuelYuk(PlanYukExcelSatiri s)
    {
        var (izinler, bayrak) = YuklemePlaniKurali.ExcelYukIzinleri(s.YukTuruId, s.BrutKg, s.DondurulebilirMi, s.UsteKonabilirMi, s.AltaKalabilirMi);
        var birimler = bayrak == PlanYukIzni.Yok || s.Adet is < 1 or > YuklemePlaniKurali.ManuelAdetEnFazla
            ? []
            : Enumerable.Range(1, s.Adet).Select(no => new PlanManuelYukBirimiDto(
                no, true, izinler.DondurulebilirMi, izinler.UsteKonabilirMi, izinler.AltaKalabilirMi, izinler.UstYukSiniriKg, bayrak)).ToList();
        return new PlanManuelYukDto(s.Kod, s.Aciklama, s.YukTuruId, s.BoyMm, s.EnMm, s.YukseklikMm, s.BrutKg, s.Adet,
            ProjeId: null, LokasyonId: null, OzelTasimaNotu: null, birimler);
    }
}
