using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;

namespace _3K.Application.Features.SandikIslemleri.Queries
{
    /// <summary>
    /// Projeye ait sandıkları listeler. İzin <see cref="RequestMenuPermissionResolver"/> kataloğundadır: projenin gerçek
    /// tipinin sandık okuma politikası (CrateRead: tipin Sandıklar, Proje Yönetimi, 3K ya da Grid modülü okuma izni ya da
    /// depo-durumu / sahaya-aktar okuma izninden biri); proje kimliği taşıdığı için proje görünürlüğü kapısındadır (Y-21).
    /// </summary>
    public class GetProjeSandiklariQuery : IRequest<Result<IEnumerable<SandikDto>>>, ISecuredRequest
    {
        public int ProjeId { get; set; }
    }
}
