using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SevkiyatIslemleri.Queries;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.PdfIslemleri.Queries
{
    /// <summary>
    /// Proje sandık malzeme raporu (R-09; <see cref="Format"/> "pdf" / "excel"): sandık sandık malzeme listesi ve malzeme +
    /// birim bazında proje toplamı; iki biçim aynı içeriği taşır. Malzeme verisi olduğu için ekranla aynı izni ister:
    /// <c>sandik-malzeme-kullanimi</c> R ve projenin gerçek tipinin 3K/sandık okuma izni (ayrı rapor izni yoktur).
    /// Durum değiştirmez.
    /// </summary>
    public sealed class GetSandikMalzemeRaporuQuery : IRequest<Result<DosyaIcerigi>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public string Format { get; set; } = SevkiyatRaporBicimleri.Pdf;
    }

    public sealed class GetSandikMalzemeRaporuQueryHandler(IUnitOfWork unitOfWork, ISandikMalzemeRaporService rapor)
        : IRequestHandler<GetSandikMalzemeRaporuQuery, Result<DosyaIcerigi>>
    {
        public async Task<Result<DosyaIcerigi>> Handle(GetSandikMalzemeRaporuQuery request, CancellationToken cancellationToken)
        {
            var format = SevkiyatRaporBicimleri.Coz(request.Format);
            if (format is null)
                return Result<DosyaIcerigi>.Failure("Rapor biçimi pdf veya excel olmalıdır.");
            var proje = await RaporDosyaAdi.ProjeBulAsync(unitOfWork, request.ProjeId, cancellationToken);
            if (proje == null) return RaporDosyaAdi.ProjeBulunamadi;

            var dosyaAdi = $"{proje.ProjeNo}_SandikMalzemeRaporu";
            return Result<DosyaIcerigi>.Success(format == SevkiyatRaporBicimleri.Excel
                ? DosyaIcerigi.Excel(await rapor.ExcelOlusturAsync(request.ProjeId, cancellationToken), dosyaAdi + ".xlsx")
                : DosyaIcerigi.Pdf(await rapor.PdfOlusturAsync(request.ProjeId, cancellationToken), dosyaAdi + ".pdf"));
        }
    }
}
