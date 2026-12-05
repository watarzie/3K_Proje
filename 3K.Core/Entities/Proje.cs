using _3K.Core.Enums;

namespace _3K.Core.Entities
{
    public class Proje : BaseEntity
    {
        public string ProjeNo { get; set; } = string.Empty;
        public string Musteri { get; set; } = string.Empty;
        public int DurumId { get; set; } = (int)ProjeDurum.Hazirlaniyor;
        public int ProjeTipiId { get; set; } = (int)ProjeTipi.Normal;
        public DateTime? PlanlananSevkTarihi { get; set; }
        public DateTime? GerceklesenSevkTarihi { get; set; }
        public string SorumluKisi { get; set; } = string.Empty;

        // Excel header'dan gelen teknik bilgiler
        public string? FBNo { get; set; }
        public string? Guc { get; set; }
        public string? Gerilim { get; set; }
        public string? Lokasyon { get; set; }
        public string? OlcuResmiNo { get; set; }
        public string? NakilOlcuResmiNo { get; set; }
        public string? SonMontajResmiNo { get; set; }

        /// <summary>
        /// Çekide okunan proje müdürü adının izi (ham metin, görünen biçimiyle). Proje görünürlüğü bu metinle değil
        /// <see cref="ProjeMuduruKullaniciId"/> ile belirlenir; metin gösterim, iz ve elle atamada yazılışın hatırlanması
        /// (<see cref="ProjeMuduruYazilisi"/>) içindir. Müdür elle kaldırılsa da kalır.
        /// </summary>
        public string? ProjeMuduru { get; set; }

        /// <summary>
        /// Projenin müdürü olan sistem kullanıcısı (Madde 2, Y-18); çekideki ad tek bir kullanıcıyla eşleşmediyse, çok
        /// kaynaklı saha ve yedek projede boştur. Kullanıcı silinince boşalır (FK SET NULL). Çeki revizyonu değiştirmez.
        /// </summary>
        public int? ProjeMuduruKullaniciId { get; set; }

        // Navigation Properties
        public virtual Kullanici? ProjeMuduruKullanici { get; set; }
        public virtual LookupProjeDurum? DurumLookup { get; set; }
        public virtual LookupProjeTipi? ProjeTipiLookup { get; set; }
        public virtual ICollection<Ceki> Cekiler { get; set; } = new List<Ceki>();
        public virtual ICollection<Sandik> Sandiklar { get; set; } = new List<Sandik>();
        public virtual ICollection<Sevkiyat> Sevkiyatlar { get; set; } = new List<Sevkiyat>();
        public virtual ICollection<HareketGecmisi> HareketGecmisleri { get; set; } = new List<HareketGecmisi>();
        public virtual ICollection<StokHareketi> StokHareketleri { get; set; } = new List<StokHareketi>();
        public virtual ICollection<ProjeFotografBaglantisi> FotografBaglantilari { get; set; } = new List<ProjeFotografBaglantisi>();
    }
}
