using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.DashboardIslemleri.DTOs;
using _3K.Core.Enums;

namespace _3K.Application.Features.DashboardIslemleri.Queries
{
    public class DashboardOzetQuery : IRequest<Result<DashboardOzetDto>>, ISecuredRequest
    {
    }

    /// <summary>
    /// Dashboard genel bakışı (<c>GET api/dashboard/genel-bakis</c>): operasyon özeti, sevk takvimi, onay özeti ve son
    /// hareketler. İstek <c>dashboard</c> R ister; her bölüm ayrıca kendi izniyle (görünen proje tipleri, onay merkezi,
    /// hareket geçmişi) ve proje görünürlüğüyle (Y-21) süzülür; izni olmayan bölüm <c>null</c> döner. Finans ve Ambalaj
    /// verisi hiçbir bölümde yer almaz. Durum değiştirmez.
    /// </summary>
    public class DashboardGenelBakisQuery : IRequest<Result<DashboardGenelBakisDto>>, ISecuredRequest
    {
    }

    public class DashboardProjelerQuery :IRequest<Result<DashboardPagedResultDto<DashboardProjeItemDto>>>, ISecuredRequest
    {
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
        public int? ProjeTipiId { get; set; }
    }

    public class DashboardKritikEksiklerQuery : IRequest<Result<DashboardPagedResultDto<DashboardKritikProjeDto>>>, ISecuredRequest
    {
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }

    public class DashboardEksikSiralamaQuery : IRequest<Result<DashboardPagedResultDto<DashboardEksikSiralamaDto>>>, ISecuredRequest
    {
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }

    public class DashboardSahayaAktarilanSandiklarQuery : IRequest<Result<DashboardPagedResultDto<DashboardSahayaAktarilanSandikDto>>>, ISecuredRequest
    {
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 12;
        public int? ProjeId { get; set; }
    }

    public class DashboardProjeFilterOptionsQuery : IRequest<Result<List<DashboardProjeFilterOptionDto>>>, ISecuredRequest
    {
        public int? ProjeTipiId { get; set; }
        public string? SearchTerm { get; set; }
        public bool SadeceSandikAktarimli { get; set; }
        public int Take { get; set; } = 30;
    }

    public class DashboardProjeSandikDurumQuery : IRequest<Result<DashboardProjeSandikDurumDto>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
    }

    public class DashboardProjeSandiklariDrillDownQuery
        : IRequest<Result<DashboardPagedResultDto<DashboardSandikDrillDownDto>>>, ISecuredRequest, IRequiresMenuPermission
    {
        public string RequiredMenuKod => "dashboard";
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.R;
        public int ProjeId { get; set; }
        public int DurumId { get; set; }
        public string? SearchTerm { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }
}
