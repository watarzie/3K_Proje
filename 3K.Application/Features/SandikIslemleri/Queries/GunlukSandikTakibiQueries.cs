using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.PdfIslemleri;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Application.Features.SevkiyatIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Queries
{
    /// <summary>
    /// Günlük Sandık Takibi özeti (C-22): seçilen günün kapanan ve kalite onayı alan sandık sayıları ile şu an onay bekleyen
    /// sandık sayısı. <see cref="Tarih"/> boşsa bugündür; <see cref="ProjeId"/> boşsa kullanıcının gördüğü bütün projeler.
    /// Yetki: <c>gunluk-sandik-takibi</c> R (proje tipinden bağımsız tek izin). Seçili proje görünür olmalıdır (Y-21).
    /// </summary>
    public sealed class GunlukSandikTakibiOzetQuery : IRequest<Result<GunlukSandikOzeti>>, ISecuredRequest, IRequiresMenuPermission
    {
        public DateTime? Tarih { get; set; }
        public int? ProjeId { get; set; }

        public string RequiredMenuKod => YetkiKodlari.Sandik.GunlukSandikTakibi;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
    }

    /// <summary>
    /// Günlük Sandık Takibi listesi (C-22): <see cref="Liste"/> 1 kapanan, 2 onay alan, 3 bekleyen; sunucuda sayfalı
    /// (<see cref="Sayfa"/> 1'den, <see cref="Boyut"/> en fazla <see cref="SayfaKurali.EnFazlaBoyut"/>). Bekleyen listesi
    /// tarihten bağımsız olarak şu anı gösterir.
    /// </summary>
    public sealed class GunlukSandikTakibiListeQuery : IRequest<Result<SayfaliSonuc<GunlukSandikSatiri>>>, ISecuredRequest,
        IRequiresMenuPermission
    {
        public DateTime? Tarih { get; set; }
        public int? ProjeId { get; set; }
        public GunlukSandikListesi Liste { get; set; } = GunlukSandikListesi.Kapanan;
        public int? Sayfa { get; set; }
        public int? Boyut { get; set; }

        public string RequiredMenuKod => YetkiKodlari.Sandik.GunlukSandikTakibi;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
    }

    /// <summary>
    /// Günlük Sandık Takibi raporu (R-10; <see cref="Format"/> "pdf" / "excel"): özet, üç liste ve uygunsuz maddeler; iki
    /// biçim aynı içeriği taşır. Ekranla aynı izni ister (ayrı rapor izni yoktur). Durum değiştirmez.
    /// </summary>
    public sealed class GunlukSandikTakibiRaporQuery : IRequest<Result<DosyaIcerigi>>, ISecuredRequest, IRequiresMenuPermission
    {
        public DateTime? Tarih { get; set; }
        public int? ProjeId { get; set; }
        public string Format { get; set; } = SevkiyatRaporBicimleri.Pdf;

        public string RequiredMenuKod => YetkiKodlari.Sandik.GunlukSandikTakibi;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
    }

    /// <summary>
    /// Günlük Sandık Takibi ekranındaki salt okunur kalite detayı (C-22): <see cref="GetSandikKaliteKontrolQuery"/> ile aynı
    /// yanıt, ama yalnız <c>gunluk-sandik-takibi</c> R ister; sandığın projesi görünür olmalıdır (Y-21). Durum değiştirmez.
    /// </summary>
    public sealed class GetGunlukSandikKaliteDetayiQuery : IRequest<Result<SandikKaliteKontrolDto>>, ISecuredRequest,
        IRequiresMenuPermission
    {
        public int SandikId { get; set; }

        public string RequiredMenuKod => YetkiKodlari.Sandik.GunlukSandikTakibi;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
    }

    /// <summary>Günlük Sandık Takibi okumaları; liste ve sayaçlar Y-21 kapsamıyla (yalnız görünen projeler) süzülür.</summary>
    public sealed class GunlukSandikTakibiQueryHandlers(
        IGunlukSandikTakibiService service,
        IProjeGorunurlukService gorunurluk,
        IUnitOfWork unitOfWork,
        IReadQueryExecutor readQueries) :
        IRequestHandler<GunlukSandikTakibiOzetQuery, Result<GunlukSandikOzeti>>,
        IRequestHandler<GunlukSandikTakibiListeQuery, Result<SayfaliSonuc<GunlukSandikSatiri>>>,
        IRequestHandler<GunlukSandikTakibiRaporQuery, Result<DosyaIcerigi>>,
        IRequestHandler<GetGunlukSandikKaliteDetayiQuery, Result<SandikKaliteKontrolDto>>
    {
        public async Task<Result<GunlukSandikOzeti>> Handle(GunlukSandikTakibiOzetQuery request,
            CancellationToken cancellationToken) =>
            Result<GunlukSandikOzeti>.Success(await service.OzetAsync(
                Kriter(request.Tarih, request.ProjeId), await gorunurluk.KapsamAsync(cancellationToken), cancellationToken));

        public async Task<Result<SayfaliSonuc<GunlukSandikSatiri>>> Handle(GunlukSandikTakibiListeQuery request,
            CancellationToken cancellationToken) =>
            Result<SayfaliSonuc<GunlukSandikSatiri>>.Success(await service.SandiklarAsync(
                Kriter(request.Tarih, request.ProjeId), request.Liste, await gorunurluk.KapsamAsync(cancellationToken),
                request.Sayfa, request.Boyut, cancellationToken));

        public async Task<Result<DosyaIcerigi>> Handle(GunlukSandikTakibiRaporQuery request, CancellationToken cancellationToken)
        {
            var format = SevkiyatRaporBicimleri.Coz(request.Format);
            if (format is null)
                return Result<DosyaIcerigi>.Failure("Rapor biçimi pdf veya excel olmalıdır.");

            // Dosya adı proje numarasını taşır; seçili proje yoksa (silinmiş) rapor üretilmez.
            string? projeNo = null;
            if (request.ProjeId is { } projeId)
            {
                var proje = await RaporDosyaAdi.ProjeBulAsync(unitOfWork, projeId, cancellationToken);
                if (proje == null) return RaporDosyaAdi.ProjeBulunamadi;
                projeNo = proje.ProjeNo;
            }

            var kriter = Kriter(request.Tarih, request.ProjeId);
            var kapsam = await gorunurluk.KapsamAsync(cancellationToken);
            return Result<DosyaIcerigi>.Success(format == SevkiyatRaporBicimleri.Excel
                ? DosyaIcerigi.Excel(await service.ExcelOlusturAsync(kriter, kapsam, cancellationToken),
                    GunlukSandikTakibiKurali.DosyaAdi(kriter.Gun, projeNo, "xlsx"))
                : DosyaIcerigi.Pdf(await service.PdfOlusturAsync(kriter, kapsam, cancellationToken),
                    GunlukSandikTakibiKurali.DosyaAdi(kriter.Gun, projeNo, "pdf")));
        }

        public async Task<Result<SandikKaliteKontrolDto>> Handle(GetGunlukSandikKaliteDetayiQuery request,
            CancellationToken cancellationToken)
        {
            var sandik = (await readQueries.ToListAsync(readQueries.AsNoTracking(unitOfWork.GetRepository<Sandik>().Queryable())
                    .Where(s => s.Id == request.SandikId)
                    .Select(s => new { s.Id, s.SandikNo, s.DurumId, s.KapanmaTarihi }), cancellationToken))
                .FirstOrDefault();
            if (sandik == null)
                return Result<SandikKaliteKontrolDto>.Failure("Sandık bulunamadı.", 404);

            return Result<SandikKaliteKontrolDto>.Success(await SandikKaliteKontrolOkuyucu.OkuAsync(
                unitOfWork, readQueries, sandik.Id, sandik.SandikNo, sandik.DurumId, sandik.KapanmaTarihi, cancellationToken));
        }

        private static GunlukSandikKriteri Kriter(DateTime? tarih, int? projeId) =>
            new(GunlukSandikTakibiKurali.GunAraligi(tarih, TurkeyTime.Now).Baslangic, projeId);
    }
}
