using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.GridIslemleri.Queries
{
    /// <summary>
    /// Grid kalite penceresinin verisi (C-23): 3K'daki <see cref="GetSandikKaliteKontrolQuery"/> ile aynı yanıt (aktif maddeler,
    /// geçerli sonuçları, geçerli onay ve kalite durumu). İzin <see cref="RequestMenuPermissionResolver"/> kataloğundadır:
    /// sandığın gerçek proje tipinin Grid okuma izni; sandık rotadaki projeye ait olmalıdır. Okuma sandığı Grid'in kapatmasını
    /// istemez (Grid'in kapattığı sandık 3K'da açılıp yeniden kapanınca da sonuçlar görünür); işlem komutları ister.
    /// Durum değiştirmez.
    /// </summary>
    public sealed class GetGridSandikKaliteKontrolQuery : IRequest<Result<SandikKaliteKontrolDto>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public int SandikId { get; set; }
    }

    /// <summary>
    /// Grid kalite penceresindeki onay geçmişi (C-23): 3K'daki <see cref="GetSandikKaliteOnayGecmisiQuery"/> ile aynı yanıt.
    /// İzin: sandığın gerçek proje tipinin Grid okuma izni; sandık rotadaki projeye ait olmalıdır. Durum değiştirmez.
    /// </summary>
    public sealed class GetGridSandikKaliteOnayGecmisiQuery : IRequest<Result<SandikKaliteOnayGecmisiDto>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public int SandikId { get; set; }
    }

    /// <summary>
    /// Grid kalite sorguları 3K sorgu akışını paylaşır; yalnız sandığın rotadaki projeye ait olduğunu (değilse 404) önceden
    /// izlenmeden denetler.
    /// </summary>
    public sealed class GetGridSandikKaliteQueryHandlers(IUnitOfWork unitOfWork, IReadQueryExecutor readQueries)
        : IRequestHandler<GetGridSandikKaliteKontrolQuery, Result<SandikKaliteKontrolDto>>,
          IRequestHandler<GetGridSandikKaliteOnayGecmisiQuery, Result<SandikKaliteOnayGecmisiDto>>
    {
        public async Task<Result<SandikKaliteKontrolDto>> Handle(GetGridSandikKaliteKontrolQuery request,
            CancellationToken cancellationToken) =>
            await ProjedeMiAsync(request.ProjeId, request.SandikId, cancellationToken)
                ? await new GetSandikKaliteKontrolQueryHandler(unitOfWork, readQueries)
                    .Handle(new GetSandikKaliteKontrolQuery { SandikId = request.SandikId }, cancellationToken)
                : Result<SandikKaliteKontrolDto>.Failure("Sandık bulunamadı.", 404);

        public async Task<Result<SandikKaliteOnayGecmisiDto>> Handle(GetGridSandikKaliteOnayGecmisiQuery request,
            CancellationToken cancellationToken) =>
            await ProjedeMiAsync(request.ProjeId, request.SandikId, cancellationToken)
                ? await new GetSandikKaliteOnayGecmisiQueryHandler(unitOfWork, readQueries)
                    .Handle(new GetSandikKaliteOnayGecmisiQuery { SandikId = request.SandikId }, cancellationToken)
                : Result<SandikKaliteOnayGecmisiDto>.Failure("Sandık bulunamadı.", 404);

        // Başka projenin sandığı bu projede yokmuş gibi davranır (yetki çözümleyicisi de reddeder).
        private async Task<bool> ProjedeMiAsync(int projeId, int sandikId, CancellationToken cancellationToken) =>
            await readQueries.CountAsync(readQueries.AsNoTracking(unitOfWork.GetRepository<Sandik>().Queryable())
                .Where(s => s.Id == sandikId && s.ProjeId == projeId), cancellationToken) > 0;
    }
}
