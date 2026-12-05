using MediatR;
using _3K.Application.Common;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.OnayIslemleri.Queries
{
    public class GetBekleyenSayisiQueryHandler : IRequestHandler<GetBekleyenSayisiQuery, Result<int>>
    {
        private readonly IOnayIslemRepository _onayRepository;
        private readonly ICurrentUserService _currentUserService;
        private readonly IOnayYetkiService _onayYetkiService;
        private readonly IProjeGorunurlukService _gorunurluk;

        public GetBekleyenSayisiQueryHandler(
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

        public async Task<Result<int>> Handle(
            GetBekleyenSayisiQuery request,
            CancellationToken cancellationToken)
        {
            var kullaniciId = _currentUserService.UserId;
            if (!kullaniciId.HasValue)
                return Result<int>.Failure("Kullanıcı bilgisi alınamadı.", 401);

            var erisimKapsami = await _onayYetkiService.GetErisimKapsamiAsync(
                kullaniciId.Value,
                cancellationToken);
            // Y-21: yalnız görünen projelerin (ve projesiz) bekleyen işlemleri.
            var sayi = await _onayRepository.GetYetkiliBekleyenSayisiAsync(
                kullaniciId.Value,
                erisimKapsami,
                await _gorunurluk.KapsamAsync(cancellationToken),
                cancellationToken);

            return Result<int>.Success(sayi);
        }
    }
}
