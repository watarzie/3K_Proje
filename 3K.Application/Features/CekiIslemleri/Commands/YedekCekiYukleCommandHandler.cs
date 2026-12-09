using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.BildirimIslemleri.Events;
using _3K.Application.Features.CekiIslemleri.DTOs;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.CekiIslemleri.Commands;

public sealed class YedekCekiYukleCommandHandler
    : IRequestHandler<YedekCekiYukleCommand, Result<CekiYuklemeResultDto>>
{
    private readonly IYedekCekiImportService _importService;
    private readonly IPublisher _publisher;
    private readonly IProjeGorunurlukService _gorunurluk;

    public YedekCekiYukleCommandHandler(
        IYedekCekiImportService importService,
        IPublisher publisher,
        IProjeGorunurlukService gorunurluk)
    {
        _importService = importService;
        _publisher = publisher;
        _gorunurluk = gorunurluk;
    }

    public async Task<Result<CekiYuklemeResultDto>> Handle(
        YedekCekiYukleCommand request,
        CancellationToken cancellationToken)
    {
        // Yedek proje müdürsüzdür (S-28) ve müdürsüz proje yalnız bütün projeleri görenlere görünür (Y-18): kapsamı sınırlı
        // kullanıcı ne var olan yedek projeyi görebilir ne de yükleyeceği projeyi görecektir. Dosya okunmadan reddedilir;
        // ret yedek proje numarasının varlığını sızdırmaz (Y-21).
        if (!(await _gorunurluk.KapsamAsync(cancellationToken)).TumProjeler)
            return Result<CekiYuklemeResultDto>.Failure(ProjeGorunurlukKurali.YedekCekiKapsamMesaji, 403);

        try
        {
            var import = await _importService.ImportAsync(
                request.ExcelDosya,
                request.DosyaAdi,
                request.KullaniciId,
                cancellationToken);

            var result = new CekiYuklemeResultDto
            {
                CekiId = import.CekiId,
                ProjeId = import.ProjeId,
                ProjeNo = import.ProjeNo,
                SatirSayisi = import.SatirSayisi,
                SandikSayisi = import.SandikSayisi,
                Mesaj = $"{import.SatirSayisi} yedek ürün satırı okundu ve 1 numaralı sandığa tahsis edildi."
            };

            await _publisher.Publish(new CekiDosyasiYuklendiEvent(
                import.CekiId,
                import.ProjeId,
                import.ProjeNo,
                request.DosyaAdi,
                request.KullaniciId,
                RevizyonMu: false,
                SatirSayisi: import.SatirSayisi,
                SandikSayisi: import.SandikSayisi,
                ProjeTipiId: (int)ProjeTipi.Yedek), CancellationToken.None);

            return Result<CekiYuklemeResultDto>.Success(result);
        }
        catch (CekiImportValidationException exception)
        {
            return Result<CekiYuklemeResultDto>.Failure(exception.Message, 400);
        }
        catch (CekiImportConflictException exception)
        {
            return Result<CekiYuklemeResultDto>.Failure(exception.Message, 409);
        }
    }
}
