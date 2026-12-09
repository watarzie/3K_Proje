using MediatR;
using _3K.Application.Common;

namespace _3K.Application.Features.GridIslemleri.Commands
{
    /// <summary>
    /// Grid'den sandık kapatma (C-18): içindeki bütün ürünler Grid Kapandı olan sandığı Grid personeli Grid modülünden
    /// 3K'nın normal Kapandı durumuna alır. Kapanma tarihi yazılır, olay "Grid" kaynağıyla kaydedilir; kalite onayı ve sevk
    /// akışı 3K kapatmasındaki gibi sürer. Grid'den geri açma yoktur (sandık 3K'nın mevcut açma akışıyla açılır); otomatik
    /// kapanma yoktur. İzin <see cref="RequestMenuPermissionResolver"/> kataloğundadır: sandığın gerçek proje tipinin Grid
    /// okuma izni ve <c>grid-sandik-kapat</c> W; sandık gövdedeki projeye ait olmalıdır.
    /// </summary>
    public class GridSandikKapatCommand : IRequest<Result>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public int SandikId { get; set; }
    }
}
