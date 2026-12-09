using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Services;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.GridIslemleri.Commands
{
    /// <summary>
    /// Grid'den madde sonucu (C-23). Mantık kopyalanmaz: 3K işaretleme akışı (<see cref="SandikKaliteMaddesiIsaretleCommandHandler"/>;
    /// kalite kilidi, C-17/C-20/C-21 kuralları, saha kilidi, onay ve hareket kaydı) <see cref="GridSandikKaliteKapisi"/> ile
    /// çalıştırılır. Kapı kilit altında, kurallardan önce denetlenir; ret durumunda hiçbir şey yazılmaz. Onay ve madde kaydı
    /// 3K'dakiyle aynı tablolara, işlemi yapan kullanıcı adına yazılır.
    /// </summary>
    public sealed class GridSandikKaliteMaddesiIsaretleCommandHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        IReadQueryExecutor readQueries,
        ISahaTamamlamaService sahaTamamlama,
        ISandikKaliteOnayKilidi? kilit = null)
        : IRequestHandler<GridSandikKaliteMaddesiIsaretleCommand, Result<SandikKaliteKontrolDto>>
    {
        public Task<Result<SandikKaliteKontrolDto>> Handle(
            GridSandikKaliteMaddesiIsaretleCommand request, CancellationToken cancellationToken) =>
            new SandikKaliteMaddesiIsaretleCommandHandler(unitOfWork, currentUser, readQueries, sahaTamamlama, kilit)
                .YurutAsync(request.IsaretlemeKomutu(), GridSandikKaliteKapisi.Kur(unitOfWork, request.ProjeId), cancellationToken);
    }

    /// <summary>
    /// Grid'den kalite onayı (C-23): 3K tekil onay akışı (<see cref="SandikKaliteOnaylaCommandHandler"/>)
    /// <see cref="GridSandikKaliteKapisi"/> ile çalıştırılır.
    /// </summary>
    public sealed class GridSandikKaliteOnaylaCommandHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        ISahaTamamlamaService sahaTamamlama,
        ISandikKaliteOnayKilidi? kilit = null)
        : IRequestHandler<GridSandikKaliteOnaylaCommand, Result<SandikKaliteOnaySonucDto>>
    {
        public Task<Result<SandikKaliteOnaySonucDto>> Handle(
            GridSandikKaliteOnaylaCommand request, CancellationToken cancellationToken) =>
            new SandikKaliteOnaylaCommandHandler(unitOfWork, currentUser, sahaTamamlama, kilit)
                .YurutAsync(request.SandikId, GridSandikKaliteKapisi.Kur(unitOfWork, request.ProjeId), cancellationToken);
    }

    /// <summary>
    /// Grid'den kalite onayını kaldırma (C-23): 3K elle kaldırma akışı (<see cref="SandikKaliteOnayiKaldirCommandHandler"/>)
    /// <see cref="GridSandikKaliteKapisi"/> ile çalıştırılır.
    /// </summary>
    public sealed class GridSandikKaliteOnayiKaldirCommandHandler(
        IUnitOfWork unitOfWork,
        IHareketService hareketService,
        ICurrentUserService currentUser,
        ISandikKaliteOnayKilidi? kilit = null)
        : IRequestHandler<GridSandikKaliteOnayiKaldirCommand, Result>
    {
        public Task<Result> Handle(GridSandikKaliteOnayiKaldirCommand request, CancellationToken cancellationToken) =>
            new SandikKaliteOnayiKaldirCommandHandler(unitOfWork, hareketService, currentUser, kilit)
                .YurutAsync(request.SandikId, request.Gerekce, GridSandikKaliteKapisi.Kur(unitOfWork, request.ProjeId),
                    cancellationToken);
    }
}
