using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Services;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.GridIslemleri.Commands
{
    /// <summary>
    /// Grid'den sandık kapatma (C-18). Denetim (<see cref="GridSandikKapanisDenetimi"/>) ve kapatma
    /// (<see cref="SandikKapatmaIslemi.KapatAsync"/>) 3K tekil kapatmasıyla ortaktır; fark olay kaynağı (Grid) ve hareket
    /// metnidir. İşlem tek Serializable transaction'dadır ve uygunluk, içerikteki çeki satırları ile sandık satırı kilitlendikten
    /// sonra okunur (<see cref="IGridSandikKapanisKilidi"/>): kapatma başlamadan sonra commit edilen Grid durum ya da sandık
    /// değişikliği kapatmayı eşzamanlılık hatasıyla (409) geri alır; kilitten sonra gelen Grid durum güncellemesi ve sandığa
    /// içerik bağlayan yazar kapatma bitene kadar bekler. Ret durumunda hiçbir şey yazılmaz.
    /// </summary>
    public class GridSandikKapatCommandHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUserService,
        IHareketService hareketService,
        ISahaTamamlamaService sahaTamamlamaService,
        IGridSandikKapanisKilidi kapanisKilidi)
        : IRequestHandler<GridSandikKapatCommand, Result>
    {
        public Task<Result> Handle(GridSandikKapatCommand request, CancellationToken cancellationToken) =>
            unitOfWork.ExecuteAtomicAsync(token => KapatAsync(request, token), cancellationToken);

        private async Task<Result> KapatAsync(GridSandikKapatCommand request, CancellationToken cancellationToken)
        {
            var sandik = await unitOfWork.GetRepository<Sandik>().GetByIdAsync(request.SandikId);
            // Başka projenin sandığı bu projede yokmuş gibi davranır (yetki çözümleyicisi de reddeder).
            if (sandik == null || sandik.ProjeId != request.ProjeId)
                return Result.Failure("Sandık bulunamadı.", 404);

            // Serializable tek başına yetmez: Serializable olmayan içerik ekleme yolları SSI denetimine girmez. Kilit, uygunluk
            // okumasından önce alınır ki karar kilit altındaki satırlara dayansın.
            await kapanisKilidi.KilitleAsync(sandik.Id, cancellationToken);

            if (await GridSandikKapanisDenetimi.EngelAsync(unitOfWork, sahaTamamlamaService, sandik, cancellationToken) is { } engel)
                return Result.Failure(engel);

            await SandikKapatmaIslemi.KapatAsync(unitOfWork, hareketService, sandik, SandikDurumOlayKaynagi.Grid,
                currentUserService.UserId, "Grid Sandık Kapatma",
                $"Sandık {sandik.SandikNo} içindeki bütün ürünler Grid Kapandı olduğu için Grid tarafından kapatıldı.",
                cancellationToken);
            return Result.Success();
        }
    }
}
