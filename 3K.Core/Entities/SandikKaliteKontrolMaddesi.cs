using _3K.Core.Enums;
using _3K.Core.Helpers;

namespace _3K.Core.Entities
{
    /// <summary>
    /// Kalite kontrol personelinin sandıkta işaretlediği kontrol maddesi (C-20; maddeler <see cref="KaliteKontrolMaddeTanimi"/>
    /// tablosundadır) ve sonucu (Uygun / Uygun değil, C-21). Bütün aktif maddeler geçerli Uygun iken sandık Kapandı ise kalite
    /// onayı (<see cref="SandikKaliteOnayi"/>) yazılır; pasif tanımın işareti sayılmaz ama kayıt kalır.
    /// Geçerlilik kayıttan değil <c>SandikKaliteMaddeKurali.GecerliMi</c>'den okunur: sandık geri açılınca ya da içeriği
    /// değişince madde düşer. Kayıt silinmez; kaldırma, içerik değişmesi veya düzeltmeye açma kaydı kaldıran, tarih ve tür
    /// ile kapatır. Bir sandıkta her maddenin aynı anda tek açık kaydı olur. Sandık silinirse kayıtları da silinir.
    /// </summary>
    public class SandikKaliteKontrolMaddesi : BaseEntity
    {
        public int SandikId { get; set; }
        /// <summary>İşaretlenen madde tanımı (<see cref="KaliteKontrolMaddeTanimi"/>; tanım silinmez, pasifleşir).</summary>
        public int MaddeTanimId { get; set; }
        /// <summary>İşaret anındaki madde başlığının kopyası: tanım sonradan değişse de neyin işaretlendiği izde kalır.</summary>
        public string MaddeBasligi { get; set; } = string.Empty;
        /// <summary>
        /// Maddenin sonucu (C-21). Sonuç ya da açıklama değişince kayıt yerinde güncellenmez: "sonuç değişti" ile kapanır,
        /// yeni kayıt açılır. 50 numaralı betikten önceki kayıtlar Uygun sayılır (kolon varsayılanı).
        /// </summary>
        public SandikKaliteMaddeSonucu Sonuc { get; set; } = SandikKaliteMaddeSonucu.Uygun;
        /// <summary>Yalnız Uygun değil sonucunda dolu ve zorunlu (kırpılmış, en fazla 500 karakter).</summary>
        public string? UygunsuzlukAciklamasi { get; set; }
        /// <summary>
        /// İşaret anındaki <see cref="Sandik.KapanmaTarihi"/> kopyası. Boşsa madde sandık açıkken (ya da kapanma tarihi
        /// bilinmeyen eski kapanışta) işaretlenmiştir; geçerliliği işaretten sonraki "Açıldı" olayına bakar.
        /// </summary>
        public DateTime? KapanmaTarihi { get; set; }
        public int IsaretleyenKullaniciId { get; set; }
        public DateTime IsaretTarihi { get; set; } = TurkeyTime.Now;
        /// <summary>Kaydı kapatan kullanıcı (yalnız iz); arka plan işlerinde boş olabilir.</summary>
        public int? KaldiranKullaniciId { get; set; }
        /// <summary>Boşsa kayıt açıktır.</summary>
        public DateTime? KaldirmaTarihi { get; set; }
        /// <summary><see cref="Enums.SandikKaliteOnayKaldirmaTuru"/>; kaldırma tarihiyle birlikte dolar.</summary>
        public int? KaldirmaTuruId { get; set; }
        /// <summary>Yalnız elle kaldırmada saklanan gerekçe (onaylı sandıkta zorunlu, değilse isteğe bağlı).</summary>
        public string? KaldirmaGerekcesi { get; set; }
        /// <summary>
        /// PostgreSQL <c>xmin</c> (iyimser eşzamanlılık): eski okumayla yapılan kapatma, arada başka bir işlemin kapattığı
        /// kaydın izini (kaldıran, tür, gerekçe) ezemez; yazım eşzamanlılık hatasıyla reddedilir.
        /// </summary>
        public uint Version { get; set; }

        public virtual Sandik Sandik { get; set; } = null!;
        public virtual KaliteKontrolMaddeTanimi MaddeTanimi { get; set; } = null!;
        public virtual Kullanici IsaretleyenKullanici { get; set; } = null!;
    }
}
