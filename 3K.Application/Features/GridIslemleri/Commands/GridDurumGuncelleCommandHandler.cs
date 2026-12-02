using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Services;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.GridIslemleri.Commands
{
    /// <summary>
    /// Tekil Grid durum güncellemesi ve sevki. Uygulama <see cref="GridSevkIslemi"/>'dedir (Grid Sahası irsaliye komutlarıyla
    /// ortak); bu handler yalnız transaction'ı açar. Sevk kaydı sefersiz yazılır (irsaliyeye Grid Sahası'ndan eklenir).
    /// </summary>
    public class GridDurumGuncelleCommandHandler : IRequestHandler<GridDurumGuncelleCommand, Result>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly GridSevkIslemi _islem;

        public GridDurumGuncelleCommandHandler(
            IUnitOfWork unitOfWork,
            ICurrentUserService currentUserService,
            IDurumHesaplaService durumHesaplaService,
            IHareketService hareketService,
            ILookupCacheService lookupCache,
            ISahaTamamlamaService sahaTamamlamaService,
            IGridSevkBaglami sevkBaglami)
        {
            _unitOfWork = unitOfWork;
            _islem = new GridSevkIslemi(
                unitOfWork, currentUserService, durumHesaplaService, hareketService, lookupCache, sahaTamamlamaService, sevkBaglami);
        }

        public async Task<Result> Handle(GridDurumGuncelleCommand request, CancellationToken cancellationToken)
        {
            return await _unitOfWork.ExecuteInTransactionAsync(
                transactionCancellationToken => _islem.DurumGuncelleAsync(request, transactionCancellationToken),
                cancellationToken);
        }
    }
}
