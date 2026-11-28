using MediatR;
using _3K.Application.Common;

namespace _3K.Application.Features.GridIslemleri.Commands
{
    /// <summary>
    /// Grid personeli ürün durumunu günceller.
    /// Yeni durum seçenekleri: TamGeldi, EksikGeldi, Gelmedi, TrafoSevk, Iptal, Sipariste
    /// </summary>
    public class GridDurumGuncelleCommand : IRequest<Result>, ISecuredRequest
    {

        public int CekiSatiriId { get; set; }
        public int ProjeId { get; set; }
        public int YeniDurumId { get; set; }

        /// <summary>
        /// EksikGeldi durumunda zorunlu. TamGeldi'de otomatik miktar kadar.
        /// </summary>
        public decimal? GridGelenAdet { get; set; }

        /// <summary>
        /// Sadece TrafoSevk durumunda zorunlu.
        /// </summary>
        public decimal? TrafoSevkAdet { get; set; }

        /// <summary>
        /// Grid Sevk Durumu: SevkEdildi, Bekliyor, SevkEdilmedi
        /// </summary>
        public int? GridSevkDurumuId { get; set; }

        /// <summary>
        /// Grid'den 3K'ya sevk edilen adet.
        /// </summary>
        public decimal? SevkMiktari { get; set; }

        public string? Aciklama { get; set; }

        /// <summary>
        /// İsteğe bağlı Grid seferi (Grid Nakliye): sevk kaydı bu sefere yazılır. Sefer yoksa 404; iptal edilmiş ya da
        /// irsaliyesi 30 günden eski yola çıkmış seferse 409; denetim satıra dokunmadan önce yapılır. Gönderilmezse komut
        /// bugünkü gibi çalışır, kayıt sefersizdir.
        /// </summary>
        public int? GridSeferiId { get; set; }

        /// <summary>
        /// Seçilen sefer yola çıkmışsa ürünün kesilmiş irsaliyeye eklenmesinin açık onayı; <c>true</c> değilse 409 (satır
        /// değişmez). Sefer seçilmemişse ya da yükleniyorsa yok sayılır.
        /// </summary>
        public bool? IrsaliyeyeEkOnayi { get; set; }
    }
}
