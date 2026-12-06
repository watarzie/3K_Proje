using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.DTOs;
using _3K.Application.Features.GridIslemleri.Services;
using _3K.Core.Entities;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.GridIslemleri.Queries
{
    /// <summary>
    /// Projenin bütün sandıklarının Grid'den kapatılıp kapatılamayacağı ve nedeni (C-18, G-116). Grid sandık görünümü
    /// kartlardaki "Sandığı kapat" düğmesi için tek istekte çağırır; karar tekil sorgu ve komutla aynı fonksiyondan
    /// (<see cref="GridSandikKapanisDenetimi.EngellerAsync"/>) gelir. İzin <see cref="RequestMenuPermissionResolver"/>
    /// kataloğundadır: projenin gerçek tipinin Grid okuma izni (tekil uygunluk sorgusuyla aynı). Salt okunurdur.
    /// </summary>
    public class GetGridSandikKapanisDurumlariQuery : IRequest<Result<List<GridSandikKapanisDurumuDto>>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
    }

    /// <summary>Projenin sandıklarını kimlik sırasıyla okuyup her biri için C-18 kapanış kararını tek seferde döner.</summary>
    public class GetGridSandikKapanisDurumlariQueryHandler(
        IUnitOfWork unitOfWork,
        ISahaTamamlamaService sahaTamamlamaService)
        : IRequestHandler<GetGridSandikKapanisDurumlariQuery, Result<List<GridSandikKapanisDurumuDto>>>
    {
        public async Task<Result<List<GridSandikKapanisDurumuDto>>> Handle(
            GetGridSandikKapanisDurumlariQuery request, CancellationToken cancellationToken)
        {
            // Sayfasız: tek projenin sandıklarıdır (GetProjeSandiklariQuery ile aynı sınıf, tek kaydın alt satırları); kartlar
            // bütün sandıkları birlikte gösterir ve karar okumaları sandık sayısıyla çoğalmaz (bkz. EngellerAsync).
            // İzlenmeyen okuma: sorgu durum değiştirmez.
            var sandiklar = (await unitOfWork.GetRepository<Sandik>().FindAsync(s => s.ProjeId == request.ProjeId))
                .OrderBy(s => s.Id)
                .ToList();
            if (sandiklar.Count == 0)
                return Result<List<GridSandikKapanisDurumuDto>>.Success([]);

            var engeller = await GridSandikKapanisDenetimi.EngellerAsync(
                unitOfWork, sahaTamamlamaService, sandiklar, cancellationToken);
            return Result<List<GridSandikKapanisDurumuDto>>.Success(sandiklar
                .Select(s => new GridSandikKapanisDurumuDto
                {
                    SandikId = s.Id,
                    SandikNo = s.SandikNo,
                    DurumId = s.DurumId,
                    Kapatilabilir = engeller[s.Id] is null,
                    Neden = engeller[s.Id]
                })
                .ToList());
        }
    }
}
