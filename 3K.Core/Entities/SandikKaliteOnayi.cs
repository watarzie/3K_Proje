using _3K.Core.Helpers;

namespace _3K.Core.Entities
{
    /// <summary>
    /// Kalite kontrol personelinin kapalı sandığa verdiği onay. Bilgi amaçlıdır: sevki engellemez, sandık satırına yazılmaz
    /// (sandığın xmin'i oynamaz). Onayın geçerliliği kayıttan değil <c>SandikKaliteOnayKurali.GecerliMi</c>'den okunur:
    /// sandık geri açılınca kapanma tarihi değiştiği için onay kendiliğinden düşer. Kayıt silinmez; elle kaldırma, içerik
    /// değişmesi veya düzeltmeye açma kaydı kaldıran, tarih ve tür ile kapatır. Bir sandıkta aynı anda tek açık kayıt olur.
    /// Sandık silinirse bağ boşalır ve iz sandık numarası kopyasıyla kalır, proje silinirse kayıt da silinir.
    /// </summary>
    public class SandikKaliteOnayi : BaseEntity
    {
        public int ProjeId { get; set; }
        public int? SandikId { get; set; }
        /// <summary>Onay anındaki sandık numarasının kopyası (sandık silinse de kayıt okunur).</summary>
        public string SandikNo { get; set; } = string.Empty;
        /// <summary>Onay anındaki <see cref="Sandik.KapanmaTarihi"/> kopyası; eski kapanışlarda boş olabilir.</summary>
        public DateTime? KapanmaTarihi { get; set; }
        public int OnaylayanKullaniciId { get; set; }
        public DateTime OnayTarihi { get; set; } = TurkeyTime.Now;
        /// <summary>Kaydı kapatan kullanıcı (yalnız iz); arka plan işlerinde boş olabilir.</summary>
        public int? KaldiranKullaniciId { get; set; }
        /// <summary>Boşsa kayıt açıktır.</summary>
        public DateTime? KaldirmaTarihi { get; set; }
        /// <summary><see cref="Enums.SandikKaliteOnayKaldirmaTuru"/>; kaldırma tarihiyle birlikte dolar.</summary>
        public int? KaldirmaTuruId { get; set; }
        /// <summary>Yalnız elle kaldırmada zorunlu gerekçe.</summary>
        public string? KaldirmaGerekcesi { get; set; }

        public virtual Proje Proje { get; set; } = null!;
        public virtual Sandik? Sandik { get; set; }
        public virtual Kullanici OnaylayanKullanici { get; set; } = null!;
    }
}
