using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Services;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.GridIslemleri.Commands
{
    /// <summary>
    /// Toplu Grid sevki. Uygulama <see cref="GridSevkIslemi"/>'dedir (tekil sevk ve Grid Sahası irsaliye komutlarıyla
    /// ortak sınıf); bu handler yalnız transaction'ı açar. Sevk kayıtları sefersiz yazılır.
    /// </summary>
    public class GridTopluSevkCommandHandler : IRequestHandler<GridTopluSevkCommand, Result>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly GridSevkIslemi _islem;

        public GridTopluSevkCommandHandler(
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

        public async Task<Result> Handle(GridTopluSevkCommand request, CancellationToken cancellationToken)
        {
            return await _unitOfWork.ExecuteInTransactionAsync(
                transactionCancellationToken => _islem.TopluSevkAsync(request, transactionCancellationToken),
                cancellationToken);
        }
    }
}
