namespace _3K.Application.Features.DashboardIslemleri.DTOs
{
    /// <summary>
    /// Dashboard genel bakışı. Bölüm <c>null</c> ise kullanıcının o bölüm için izni yoktur; ön yüz bölümü hiç çizmez.
    /// </summary>
    public class DashboardGenelBakisDto
    {
        /// <summary>Yanıtın üretildiği an (Türkiye saati).</summary>
        public DateTime OlusturmaZamani { get; set; }
        /// <summary>Proje okuma izni olan tipler (1 Normal, 2 Saha, 3 Yedek).</summary>
        public List<int> GorunenProjeTipleri { get; set; } = new();
        /// <summary>Görünen tip yoksa <c>null</c>.</summary>
        public DashboardOperasyonOzetiDto? Operasyon { get; set; }
        /// <summary>Görünen tip yoksa <c>null</c>.</summary>
        public DashboardSevkTakvimiDto? SevkTakvimi { get; set; }
        /// <summary><c>islem-onay-merkezi</c> R yoksa <c>null</c>.</summary>
        public DashboardOnayOzetiDto? Onaylar { get; set; }
        /// <summary><c>hareket-gecmisi</c> R yoksa ya da görünen tip yoksa <c>null</c>.</summary>
        public List<DashboardHareketDto>? SonHareketler { get; set; }
    }

    /// <summary>Görünen tiplerin ve görünen projelerin operasyon sayaçları.</summary>
    public class DashboardOperasyonOzetiDto
    {
        /// <summary>Durumu Hazırlanıyor, Devam ya da Beklemede olan projeler.</summary>
        public int AktifProje { get; set; }
        /// <summary>Planlanan sevk günü bugün ile bugün + 14 arasında olup sevk edilmemiş projeler.</summary>
        public int YaklasanSevk { get; set; }
        public int BugunKapananSandik { get; set; }
        /// <summary>Hafta Pazartesi başlar.</summary>
        public int BuHaftaKapananSandik { get; set; }
        public int GecenHaftaKapananSandik { get; set; }
        /// <summary>Sevkiyat tarihine göre, sandık başına bir kez.</summary>
        public int BugunSevkEdilenSandik { get; set; }
        /// <summary>Bugün dahil son 30 gün.</summary>
        public int Son30GunSevkEdilenSandik { get; set; }
        /// <summary>Son 30 günden önceki 30 gün.</summary>
        public int Onceki30GunSevkEdilenSandik { get; set; }
        /// <summary>Tam 12 hafta, eskiden yeniye; boş hafta 0.</summary>
        public List<DashboardHaftalikEgilimDto> HaftalikEgilim { get; set; } = new();
        /// <summary>Sandık durumu sırasıyla bütün durumlar (0'lar dahil).</summary>
        public List<DashboardSandikDurumDto> SandikDurumlari { get; set; } = new();
    }

    /// <summary>Haftalık eğilimin bir haftası: o hafta kapanan ve sevk edilen sandık sayısı.</summary>
    public class DashboardHaftalikEgilimDto
    {
        /// <summary>Haftanın Pazartesi 00:00'ı.</summary>
        public DateTime HaftaBaslangici { get; set; }
        public int KapananSandik { get; set; }
        public int SevkEdilenSandik { get; set; }
    }

    /// <summary>
    /// Yaklaşan (bugün ile bugün + 14 arası) sevkler. Planlanan günü geçmiş projeler dashboard'da gösterilmez (iş kararı
    /// 2026-12-13: gecikme bilgisi panoda yer almaz).
    /// </summary>
    public class DashboardSevkTakvimiDto
    {
        /// <summary>Yaklaşan proje sayısı (<see cref="DashboardOperasyonOzetiDto.YaklasanSevk"/> ile aynı).</summary>
        public int ToplamKayit { get; set; }
        /// <summary>En fazla 8 kayıt; planlanan sevk tarihi artan, sonra proje no.</summary>
        public List<DashboardYaklasanSevkDto> Kayitlar { get; set; } = new();
    }

    /// <summary>Sevk takviminde bir proje: planlanan sevk günü, kalan gün ve sandık hazırlığı.</summary>
    public class DashboardYaklasanSevkDto
    {
        public int ProjeId { get; set; }
        public string ProjeNo { get; set; } = string.Empty;
        public string Musteri { get; set; } = string.Empty;
        public int ProjeTipiId { get; set; }
        public int DurumId { get; set; }
        public string DurumMetni { get; set; } = string.Empty;
        public DateTime PlanlananSevkTarihi { get; set; }
        /// <summary>Planlanan güne kalan gün (0–14).</summary>
        public int KalanGun { get; set; }
        public int ToplamSandik { get; set; }
        /// <summary>Kapandı + Sevk edildi sandıklar.</summary>
        public int HazirSandik { get; set; }
    }

    /// <summary>Onay özeti; Finans ve Ambalaj onayları sayılmaz ve listelenmez.</summary>
    public class DashboardOnayOzetiDto
    {
        /// <summary>Kullanıcının kararını bekleyen kayıtlar.</summary>
        public int BekleyenSayisi { get; set; }
        /// <summary>En uzun bekleyen 5 kayıt.</summary>
        public List<DashboardOnayOgesiDto> IlkKayitlar { get; set; } = new();
        /// <summary>Kullanıcının kendi bekleyen talepleri.</summary>
        public int TaleplerimBekleyen { get; set; }
    }

    /// <summary>Kullanıcının kararını bekleyen bir onay kaydı (Finans/Ambalaj kaydı hiç gelmez).</summary>
    public class DashboardOnayOgesiDto
    {
        public int Id { get; set; }
        public string IslemKodu { get; set; } = string.Empty;
        public string IslemAciklamasi { get; set; } = string.Empty;
        public string TalepEdenKisi { get; set; } = string.Empty;
        public DateTime OlusturulmaTarihi { get; set; }
    }

    /// <summary>Son hareketlerde bir hareket geçmişi kaydı (görünen tip ve görünen proje).</summary>
    public class DashboardHareketDto
    {
        public int Id { get; set; }
        public int ProjeId { get; set; }
        public string ProjeNo { get; set; } = string.Empty;
        public int ProjeTipiId { get; set; }
        public string Islem { get; set; } = string.Empty;
        public string? ReferansMetni { get; set; }
        public string? Aciklama { get; set; }
        public string KullaniciAdi { get; set; } = string.Empty;
        public DateTime Tarih { get; set; }
    }
}
