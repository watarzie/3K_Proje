using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Core.Entities;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.SandikIslemleri.Queries
{
    /// <summary>
    /// Sandığın kalite kontrol maddeleri (C-20): aktif madde tanımları sırasıyla, geçerli işaretleri (işaretleyen ve tarih) ve
    /// geçerli kalite onayı.
    /// Yetki: sandığın gerçek proje tipinin 3K/sandık okuma izni (kalite onayı geçmişiyle aynı); <c>sandik-kalite-onayi</c>
    /// istenmez, çünkü listeyi görmek işaretlemek değildir. Durum değiştirmez: düşmüş açık kayıt okurken kapatılmaz.
    /// </summary>
    public sealed class GetSandikKaliteKontrolQuery : IRequest<Result<SandikKaliteKontrolDto>>, ISecuredRequest
    {
        public int SandikId { get; set; }
    }

    public sealed class GetSandikKaliteKontrolQueryHandler(IUnitOfWork unitOfWork, IReadQueryExecutor readQueries)
        : IRequestHandler<GetSandikKaliteKontrolQuery, Result<SandikKaliteKontrolDto>>
    {
        public async Task<Result<SandikKaliteKontrolDto>> Handle(GetSandikKaliteKontrolQuery request,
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
    }
}
