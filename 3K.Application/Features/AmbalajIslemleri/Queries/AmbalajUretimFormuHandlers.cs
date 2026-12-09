using MediatR;
using _3K.Application.Common;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.AmbalajIslemleri.Queries
{
    public sealed class GetAmbalajUretimFormuDosyasiQueryHandler
        : IRequestHandler<GetAmbalajUretimFormuDosyasiQuery, Result<DosyaIcerigi>>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IAmbalajRaporDosyaService _dosyaService;

        public GetAmbalajUretimFormuDosyasiQueryHandler(
            IUnitOfWork unitOfWork,
            IAmbalajRaporDosyaService dosyaService)
        {
            _unitOfWork = unitOfWork;
            _dosyaService = dosyaService;
        }

        public async Task<Result<DosyaIcerigi>> Handle(
            GetAmbalajUretimFormuDosyasiQuery request,
            CancellationToken cancellationToken)
        {
            var guncel = await AmbalajYasamDongusuYardimcisi.GuncelFormAsync(
                _unitOfWork, request.ProjeId, request.Tur, request.BagimsizKayitMi, cancellationToken);
            if (guncel == null)
                return Result<DosyaIcerigi>.Failure(
                    "Üretim formu oluşturulmuş sandık bulunamadı. Önce Üretim Formu Oluştur işlemini kullanınız.", 404);
            if (!guncel.IsSuccess)
                return Result<DosyaIcerigi>.Failure(guncel.Error!.Message, guncel.StatusCode);
            var form = guncel.Value!;

            var guvenliProjeNo = string.Concat((form.ProjeNo.Length == 0 ? "bagimsiz" : form.ProjeNo)
                .Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '-' : character));
            var zaman = TurkeyTime.Now.ToString("yyyyMMdd-HHmmss");
            return Result<DosyaIcerigi>.Success(new DosyaIcerigi(
                _dosyaService.UretimFormuPdfOlustur(form),
                "application/pdf",
                $"ambalaj-uretim-formu-{guvenliProjeNo}-{zaman}.pdf"));
        }
    }
}
