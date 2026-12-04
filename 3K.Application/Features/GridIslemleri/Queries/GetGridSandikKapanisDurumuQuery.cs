using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.DTOs;
using _3K.Application.Features.GridIslemleri.Services;
using _3K.Core.Entities;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.GridIslemleri.Queries
{
    /// <summary>
    /// Seçili sandığın Grid'den kapatılıp kapatılamayacağı ve nedeni (C-18). Grid ürün ekranı sandık süzgecinde düğmeyi
    /// göstermek için çağırır. İzin <see cref="RequestMenuPermissionResolver"/> kataloğundadır: sandığın gerçek proje tipinin
    /// Grid okuma izni; sandık gövdedeki projeye ait olmalıdır. Salt okunurdur.
    /// </summary>
    public class GetGridSandikKapanisDurumuQuery : IRequest<Result<GridSandikKapanisDurumuDto>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public int SandikId { get; set; }
    }

    public class GetGridSandikKapanisDurumuQueryHandler(
        IUnitOfWork unitOfWork,
        ISahaTamamlamaService sahaTamamlamaService)
        : IRequestHandler<GetGridSandikKapanisDurumuQuery, Result<GridSandikKapanisDurumuDto>>
    {
        public async Task<Result<GridSandikKapanisDurumuDto>> Handle(
            GetGridSandikKapanisDurumuQuery request, CancellationToken cancellationToken)
        {
            // İzlenmeyen okuma: sorgu durum değiştirmez.
            var sandik = (await unitOfWork.GetRepository<Sandik>()
                .FindAsync(s => s.Id == request.SandikId && s.ProjeId == request.ProjeId)).SingleOrDefault();
            if (sandik == null)
                return Result<GridSandikKapanisDurumuDto>.Failure("Sandık bulunamadı.", 404);

            var engel = await GridSandikKapanisDenetimi.EngelAsync(unitOfWork, sahaTamamlamaService, sandik, cancellationToken);
            return Result<GridSandikKapanisDurumuDto>.Success(new GridSandikKapanisDurumuDto
            {
                SandikId = sandik.Id,
                SandikNo = sandik.SandikNo,
                DurumId = sandik.DurumId,
                Kapatilabilir = engel is null,
                Neden = engel
            });
        }
    }
}
