using _3K.Core.Enums;

namespace _3K.Application.Features.CekiIslemleri.DTOs
{
    public class CekiYuklemeResultDto
    {
        public int CekiId { get; set; }
        public int ProjeId { get; set; }
        public string ProjeNo { get; set; } = string.Empty;
        public int SatirSayisi { get; set; }
        public int SandikSayisi { get; set; }

        /// <summary>Çekide okunan proje müdürü adı (görünen biçimiyle); çekide geçerli ad yoksa ya da yedek çekide boş (K-065).</summary>
        public string? ProjeMuduruAdi { get; set; }

        /// <summary>Projenin müdürü olan kullanıcının adı soyadı (atandıysa ya da korunduysa); müdürsüz projede boş.</summary>
        public string? ProjeMuduruKullaniciAdSoyad { get; set; }

        /// <summary>
        /// Müdür atamasının sonucu: 0 yok (yedek), 1 atandı, 2 kullanıcı bulunamadı, 3 çekide yok, 4 mevcut korundu, 5 birden
        /// çok kullanıcı. 2, 3 ve 5'te <see cref="Mesaj"/> açıklamayı içerir.
        /// </summary>
        public ProjeMuduruDurumu ProjeMuduruDurumu { get; set; }
        public string Mesaj { get; set; } = string.Empty;
    }
}
