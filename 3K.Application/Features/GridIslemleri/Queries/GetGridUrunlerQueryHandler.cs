using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.GridIslemleri.Queries
{
    public class GetGridUrunlerQueryHandler : IRequestHandler<GetGridUrunlerQuery, Result<List<GridUrunDto>>>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly GridUrunListesiOkuyucu _okuyucu;
        private readonly IGridSatirSeferOkuyucu _seferOkuyucu;

        public GetGridUrunlerQueryHandler(
            IUnitOfWork unitOfWork,
            ILookupCacheService lookupCache,
            ISahaTamamlamaService sahaTamamlamaService,
            IGridSatirSeferOkuyucu seferOkuyucu)
        {
            _unitOfWork = unitOfWork;
            _okuyucu = new GridUrunListesiOkuyucu(unitOfWork, lookupCache, sahaTamamlamaService);
            // Grid Nakliye: satırların sefer bilgisi tek ek sorguyla okunur; mevcut alanlar ve sıralama değişmez.
            _seferOkuyucu = seferOkuyucu;
        }

        public async Task<Result<List<GridUrunDto>>> Handle(GetGridUrunlerQuery request, CancellationToken cancellationToken)
        {
            var proje = await _unitOfWork.GetRepository<Proje>().GetByIdAsync(request.ProjeId);
            if (proje == null)
                return Result<List<GridUrunDto>>.Failure("Proje bulunamadı.", 404);

            var urunler = await _okuyucu.OkuAsync(proje, request.SandikId, request.SandikNo, cancellationToken);
            if (urunler == null)
                return Result<List<GridUrunDto>>.Failure("Bu projeye ait ürün bulunamadı.", 404);

            // Yalnız dönen satırlar (sandık süzgecinden sonra) sorgulanır; manuel saha içeriğinin satırı yoktur.
            var satirIdler = urunler.Where(u => u.CekiSatiriId > 0).Select(u => u.CekiSatiriId).Distinct().ToList();
            var seferler = await _seferOkuyucu.SatirSeferleriAsync(satirIdler, cancellationToken);
            foreach (var urun in urunler)
                if (seferler.TryGetValue(urun.CekiSatiriId, out var satirSeferleri))
                    urun.AktifSevkSeferleri = satirSeferleri;

            return Result<List<GridUrunDto>>.Success(urunler);
        }
    }
}
