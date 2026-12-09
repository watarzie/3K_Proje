using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.OnayIslemleri.DTOs;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.OnayIslemleri.Queries
{
    public class GetBekleyenOnaylarQueryHandler
        : IRequestHandler<GetBekleyenOnaylarQuery, Result<List<OnayBekleyenIslemDto>>>
    {
        private readonly IOnayIslemRepository _onayRepository;
        private readonly ICurrentUserService _currentUserService;
        private readonly IOnayYetkiService _onayYetkiService;
        private readonly IProjeGorunurlukService _gorunurluk;

        public GetBekleyenOnaylarQueryHandler(
            IOnayIslemRepository onayRepository,
            ICurrentUserService currentUserService,
            IOnayYetkiService onayYetkiService,
            IProjeGorunurlukService gorunurluk)
        {
            _onayRepository = onayRepository;
            _currentUserService = currentUserService;
            _onayYetkiService = onayYetkiService;
            _gorunurluk = gorunurluk;
        }

        public async Task<Result<List<OnayBekleyenIslemDto>>> Handle(
            GetBekleyenOnaylarQuery request,
            CancellationToken cancellationToken)
        {
            var kullaniciId = _currentUserService.UserId;
            if (!kullaniciId.HasValue)
                return Result<List<OnayBekleyenIslemDto>>.Failure("Kullanıcı bilgisi alınamadı.", 401);

            var erisimKapsami = await _onayYetkiService.GetErisimKapsamiAsync(
                kullaniciId.Value,
                cancellationToken);
            // Y-21: yalnız görünen projelerin (ve projesiz) bekleyen işlemleri.
            var bekleyenler = await _onayRepository.GetYetkiliBekleyenlerAsync(
                kullaniciId.Value,
                erisimKapsami,
                await _gorunurluk.KapsamAsync(cancellationToken),
                cancellationToken);

            return Result<List<OnayBekleyenIslemDto>>.Success(
                bekleyenler.Select(islem => new OnayBekleyenIslemDto
                {
                    Id = islem.Id,
                    IslemKodu = islem.IslemKodu,
                    IslemAciklamasi = islem.IslemAciklamasi,
                    TalepEdenKisi = islem.TalepEdenKisi,
                    OlusturulmaTarihi = islem.OlusturulmaTarihi,
                    Durum = islem.Durum
                }).ToList());
        }
    }
}
