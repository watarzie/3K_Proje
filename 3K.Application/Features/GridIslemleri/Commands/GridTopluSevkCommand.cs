using MediatR;
using _3K.Application.Common;

namespace _3K.Application.Features.GridIslemleri.Commands
{
    /// <summary>
    /// Birden fazla ürünü tek seferde (int)GridDurum.SevkEdildi yapar.
    /// </summary>
    public class GridTopluSevkCommand : IRequest<Result>, ISecuredRequest
    {

        public int ProjeId { get; set; }
        public List<int> CekiSatiriIdler { get; set; } = new();
        public string? Aciklama { get; set; }

        /// <summary>
        /// İsteğe bağlı Grid seferi (Grid Nakliye): sevk edilen satırların kayıtları bu sefere yazılır. Sefer yoksa 404;
        /// iptal edilmiş ya da irsaliyesi 30 günden eski yola çıkmış seferse 409; denetim satırlara dokunmadan önce yapılır.
        /// Gönderilmezse komut bugünkü gibi çalışır.
        /// </summary>
        public int? GridSeferiId { get; set; }

        /// <summary>
        /// Seçilen sefer yola çıkmışsa ürünlerin kesilmiş irsaliyeye eklenmesinin açık onayı; <c>true</c> değilse 409
        /// (satırlar değişmez). Sefer seçilmemişse ya da yükleniyorsa yok sayılır.
        /// </summary>
        public bool? IrsaliyeyeEkOnayi { get; set; }
    }
}
