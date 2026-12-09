using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.ProjeIslemleri.DTOs;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.ProjeIslemleri.Queries
{
    public class ProjeDropdownQueryHandler : IRequestHandler<ProjeDropdownQuery, Result<IEnumerable<ProjeDropdownDto>>>
    {
        private readonly IProjeRepository _projeRepository;
        private readonly IProjeGorunurlukService _gorunurluk;

        public ProjeDropdownQueryHandler(IProjeRepository projeRepository, IProjeGorunurlukService gorunurluk)
        {
            _projeRepository = projeRepository;
            _gorunurluk = gorunurluk;
        }

        public async Task<Result<IEnumerable<ProjeDropdownDto>>> Handle(ProjeDropdownQuery request, CancellationToken cancellationToken)
        {
            var hasFilter =
                request.ProjeTipiId.HasValue ||
                !string.IsNullOrWhiteSpace(request.SearchTerm) ||
                request.IsSevkEdilen.HasValue ||
                request.ProjeMuduruKullaniciId.HasValue ||
                request.IncludeIds.Count > 0;

            // Y-21: seçili kimlikler dahil yalnız görünen projeler.
            var kapsam = await _gorunurluk.KapsamAsync(cancellationToken);
            var projeler = hasFilter
                ? await _projeRepository.GetLightFilteredAsync(
                    request.ProjeTipiId,
                    request.SearchTerm,
                    request.IsSevkEdilen,
                    request.ProjeMuduruKullaniciId,
                    request.Take,
                    request.IncludeIds,
                    kapsam,
                    cancellationToken)
                : await _projeRepository.GetAllLightAsync(kapsam, cancellationToken);

            var result = projeler.Select(p => new ProjeDropdownDto
            {
                Id = p.Id,
                ProjeNo = p.ProjeNo,
                Musteri = p.Musteri,
                ProjeTipiId = p.ProjeTipiId,
                DurumId = p.DurumId,
                Lokasyon = p.Lokasyon
            });

            return Result<IEnumerable<ProjeDropdownDto>>.Success(result);
        }
    }
}
