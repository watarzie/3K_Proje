using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.PdfIslemleri;
using _3K.Application.Features.SevkiyatIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridSeferIslemleri.Queries;

/// <summary>
/// Sefer irsaliyesi PDF'i: yalnız yola çıkmış sefer (Yükleniyor/İptal 409). Belge şoförün tam TC kimlik numarasını içerir;
/// bu yüzden grid-sefer-irsaliye R ve grid-seferleri R birlikte gerekir. İrsaliye aracın tamamıdır: proje tipi sınırı
/// kalemlere uygulanmaz. Görünürlük (Y-21): kapsamı sınırlı kullanıcı için kapsamında hiç kalemi olmayan sefer yoktur (detayla
/// aynı 404); kapsamında kalemi olan seferin PDF'i bütün aracı gösterir. Sorgu durum değiştirmez; indirme numarasız uyarı logu
/// bırakır. Dışa aktarım hız sınırına tabidir.
/// </summary>
public sealed class GridSeferIrsaliyeQuery : IRequest<Result<DosyaIcerigi>>, ISecuredRequest, IRequiresMenuPermissions
{
    public int Id { get; set; }

    public IReadOnlyCollection<MenuPermissionRequirement> RequiredMenuPermissions =>
    [
        MenuPermissionRequirement.Read(YetkiKodlari.GridNakliye.GridSeferIrsaliye),
        MenuPermissionRequirement.Read(YetkiKodlari.GridNakliye.GridSeferleri)
    ];
}

/// <summary>
/// İrsaliye kalemleri Excel'i (grid-seferleri R; TC yok): kullanıcının "İrsaliye Kalem Ekleme" şablonuyla, yalnız yola
/// çıkmış sefer. <see cref="Revizyon"/> boşsa bütün etkin kalemler, doluysa (≥ 1) yalnız o revizyonda eklenenler. Kullanıcının
/// göremediği proje tipinden kalem varsa 409 (eksik irsaliye üretilmez). Dışa aktarım hız sınırına tabidir.
/// </summary>
public sealed class GridIrsaliyeExcelQuery : IRequest<Result<DosyaIcerigi>>, ISecuredRequest, IRequiresMenuPermission
{
    /// <summary>Rotadan gelir.</summary>
    public int Id { get; set; }

    public int? Revizyon { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>
/// Tek seferin raporu (grid-seferleri R, her durumda, TC'siz): kalemlerin teslim durumu, sevk eden, geri alınanlar ayrı
/// bölümde; kalemler yalnız kullanıcının Grid R'si olan proje tiplerinden (görünmeyenlerin yalnız sayısı).
/// </summary>
public sealed class GridSeferRaporuQuery : IRequest<Result<DosyaIcerigi>>, ISecuredRequest, IRequiresMenuPermission
{
    public int Id { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
}

/// <summary>
/// Sefer dönem raporu (grid-seferleri R): liste süzgeçleriyle (durum, oluşturma günü aralığı, arama) seçilen seferler, en
/// çok 1000 (aşarsa 400). <see cref="Format"/> "pdf" özet (kutular, araç ve şoför özeti, sefer tablosu), "excel" döküm
/// (Seferler, Projeler, Araçlar, Şoförler, Kalemler). TC kimlik numarası yoktur; kalemler görünürlük kuralına uyar.
/// </summary>
public sealed class GridSeferDonemRaporuQuery : IRequest<Result<DosyaIcerigi>>, ISecuredRequest, IRequiresMenuPermission
{
    /// <summary>Rotadan gelir.</summary>
    public string Format { get; set; } = SevkiyatRaporBicimleri.Pdf;

    public GridSeferDurum? Durum { get; set; }
    public DateTime? Baslangic { get; set; }
    public DateTime? Bitis { get; set; }
    public string? Arama { get; set; }

    public string RequiredMenuKod => YetkiKodlari.GridNakliye.GridSeferleri;
    public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;

    public GridSeferFiltresi Filtre() => new(Durum, Baslangic, Bitis, Arama, null, null);
}

/// <summary>Sefer belgelerini servisten okur ve dosyaya çevirir; dosya adları <see cref="TurkeyTime"/> damgalıdır.</summary>
public sealed class GridSeferRaporQueryHandlers(
    IGridSeferRaporService veri,
    IGridSeferRaporDosyaService dosyalar,
    IRolService rolService,
    ICurrentUserService currentUser,
    IProjeGorunurlukService gorunurluk) :
    IRequestHandler<GridSeferIrsaliyeQuery, Result<DosyaIcerigi>>,
    IRequestHandler<GridIrsaliyeExcelQuery, Result<DosyaIcerigi>>,
    IRequestHandler<GridSeferRaporuQuery, Result<DosyaIcerigi>>,
    IRequestHandler<GridSeferDonemRaporuQuery, Result<DosyaIcerigi>>
{
    public async Task<Result<DosyaIcerigi>> Handle(GridSeferIrsaliyeQuery request, CancellationToken cancellationToken)
    {
        var belge = await veri.IrsaliyeAsync(request.Id, await gorunurluk.KapsamAsync(cancellationToken), cancellationToken);
        return Result<DosyaIcerigi>.Success(DosyaIcerigi.Pdf(
            dosyalar.IrsaliyePdf(belge, TurkeyTime.Now), $"Irsaliye_{belge.IrsaliyeNo}_{RaporDosyaAdi.TarihSaat()}.pdf"));
    }

    public async Task<Result<DosyaIcerigi>> Handle(GridIrsaliyeExcelQuery request, CancellationToken cancellationToken)
    {
        var veriler = await veri.IrsaliyeKalemleriAsync(
            request.Id, request.Revizyon, await GorunurlukAsync(cancellationToken), cancellationToken);
        return Result<DosyaIcerigi>.Success(DosyaIcerigi.Excel(
            dosyalar.IrsaliyeKalemleriExcel(veriler),
            GridIrsaliyeExcelKurali.DosyaAdi(veriler.IrsaliyeNo, veriler.Revizyon, TurkeyTime.Now)));
    }

    public async Task<Result<DosyaIcerigi>> Handle(GridSeferRaporuQuery request, CancellationToken cancellationToken)
    {
        var belge = await veri.SeferRaporuAsync(
            request.Id, await GorunurlukAsync(cancellationToken), cancellationToken);
        return Result<DosyaIcerigi>.Success(DosyaIcerigi.Pdf(
            dosyalar.SeferRaporuPdf(belge, TurkeyTime.Now), $"Grid_Sefer_{belge.SeferNo}_{RaporDosyaAdi.TarihSaat()}.pdf"));
    }

    public async Task<Result<DosyaIcerigi>> Handle(GridSeferDonemRaporuQuery request, CancellationToken cancellationToken)
    {
        var format = SevkiyatRaporBicimleri.Coz(request.Format);
        if (format is null)
            return Result<DosyaIcerigi>.Failure(GridIrsaliyeKurali.RaporBicimiMesaji);
        var excel = format == SevkiyatRaporBicimleri.Excel;
        var rapor = await veri.DonemRaporuAsync(
            request.Filtre(), await GorunurlukAsync(cancellationToken), excel, cancellationToken);
        var dosyaAdi = $"Grid_Sefer_Donem_Raporu_{RaporDosyaAdi.TarihSaat()}";
        return Result<DosyaIcerigi>.Success(excel
            ? DosyaIcerigi.Excel(dosyalar.DonemExcel(rapor), dosyaAdi + ".xlsx")
            : DosyaIcerigi.Pdf(dosyalar.DonemPdf(rapor), dosyaAdi + ".pdf"));
    }

    private Task<GridKalemGorunurlugu> GorunurlukAsync(CancellationToken cancellationToken) =>
        GridSeferGorunurlugu.KalemGorunurluguAsync(rolService, currentUser, gorunurluk, cancellationToken);
}
