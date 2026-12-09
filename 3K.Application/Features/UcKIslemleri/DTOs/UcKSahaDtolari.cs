using _3K.Application.Common;

namespace _3K.Application.Features.UcKIslemleri.DTOs
{
    /// <summary>3K Sahası görünümü, ürünler sekmesi: KPI özeti ve sayfalı liste.</summary>
    public sealed class UcKSahaUrunleriDto
    {
        public UcKSahaOzetDto Ozet { get; init; } = new();
        public PaginatedList<UcKSahaUrunDto> Liste { get; init; } = new([], 0, 1, 1);
    }

    /// <summary>Arama ve süzgeçlerden bağımsız özet: 3K'da bulunan bütün ürünler ve bugünkü karşılama sayısı.</summary>
    public sealed class UcKSahaOzetDto
    {
        /// <summary>3K Sahası'nda bulunan (sandık dışında miktarı pozitif, sevk edilmemiş) satır sayısı.</summary>
        public int SatirSayisi { get; init; }
        /// <summary>Bu satırların 3K Sahası'ndaki miktar toplamı (<see cref="UcKSahaUrunDto.UcKMevcutMiktar"/>).</summary>
        public decimal ToplamMiktar { get; init; }
        public int ProjeSayisi { get; init; }
        /// <summary>Eski alan, <see cref="SatirSayisi"/> ile aynı: listedeki her satırın sandık dışında miktarı vardır.</summary>
        public int SandikDisiSatir { get; init; }
        /// <summary>Bugün yapılan karşılama kaydı sayısı (canlı ve arşiv hareketleri; eski toplu kayıt sayılmaz).</summary>
        public int BugunKarsilama { get; init; }
    }

    /// <summary>3K'da bulunan tek çeki satırı (satır bazlı; sandık dağılımına bölünmez).</summary>
    public sealed class UcKSahaUrunDto
    {
        public int CekiSatiriId { get; init; }
        public int ProjeId { get; init; }
        public string ProjeNo { get; init; } = string.Empty;
        public int ProjeTipiId { get; init; }
        public string Musteri { get; init; } = string.Empty;
        public string SandikNo { get; init; } = string.Empty;
        public int SiraNo { get; init; }
        public string BarkodNo { get; init; } = string.Empty;
        public string? OlcuResmiPozNo { get; init; }
        public string Aciklama { get; init; } = string.Empty;
        /// <summary>Birim lookup metni (enum adı değil).</summary>
        public string Birim { get; init; } = string.Empty;
        public decimal IstenenAdet { get; init; }
        /// <summary>3K'ya fiziksel gelen miktar (tüm partiler).</summary>
        public decimal GelenMiktar { get; init; }
        public decimal StokKarsilanan { get; init; }
        public decimal ProjeKarsilanan { get; init; }
        public decimal TedarikciKarsilanan { get; init; }
        /// <summary>Başka projeye verilen miktar; 3K'daki miktardan düşer.</summary>
        public decimal ProjeGonderilen { get; init; }
        /// <summary>
        /// 3K Sahası'ndaki miktar, yani sandığa konmamış miktar: 3K'daki miktar (<c>CekiSatiri.KumulatifToplam</c>, K-001)
        /// − <see cref="KapaliSandiktakiMiktar"/> − <see cref="SandigaKonanMiktar"/>, en az 0
        /// (<c>UcKSahaKurali.SahadakiMiktar</c>, U-257). Adına rağmen ham 3K'daki miktar (<c>KumulatifToplam</c>) değildir;
        /// ad ön yüz sözleşmesi için korunur.
        /// </summary>
        public decimal UcKMevcutMiktar { get; init; }
        /// <summary>
        /// Açık (Boş, Hazırlanıyor) ya da sevkiyat düzeltmesi açık sandıklara konan miktar; Kapandı sandık girmez.
        /// <see cref="UcKMevcutMiktar"/>'dan düşülmüştür.
        /// </summary>
        public decimal SandigaKonanMiktar { get; init; }
        /// <summary>Eski alan, <see cref="UcKMevcutMiktar"/> ile aynı (sandık dışında kalan miktar).</summary>
        public decimal SandikDisiMiktar { get; init; }
        /// <summary>
        /// Satırın Kapandı sandıklara konan miktarı (<c>KonulanAdet</c> toplamı, U-257); bölünmüş satırda yalnız Kapandı
        /// sandıktaki kısım. Ön yüz kaynak dökümünü (gelen + stok + proje + tedarikçi − gönderilen) bununla ve
        /// <see cref="SandigaKonanMiktar"/> ile <see cref="UcKMevcutMiktar"/>'a bağlar. Tahsissiz satır numarasıyla Kapandı sandığa eşleşirse zaten listelenmez.
        /// </summary>
        public decimal KapaliSandiktakiMiktar { get; init; }
        /// <summary>Çekinin henüz karşılanmamış miktarı (<c>CekiSatiri.KalanMiktar</c>).</summary>
        public decimal KalanMiktar { get; init; }
        public int GridDurumuId { get; init; }
        public string GridDurumuMetni { get; init; } = string.Empty;
        public int UcKDurumuId { get; init; }
        public string UcKDurumuMetni { get; init; } = string.Empty;
        /// <summary>Son karşılamanın tipi (3K durum kimliği); karşılama tipi Bekliyor ise boş.</summary>
        public int? UcKKarsilamaTipiId { get; init; }
        public string? UcKKarsilamaTipiMetni { get; init; }
        /// <summary>En son karşılama kaydının tarihi (hareket geçmişinden); kaydı olmayan eski satırda boş.</summary>
        public DateTime? SonKarsilamaTarihi { get; init; }
        public string? SonKarsilamaPersoneli { get; init; }
        /// <summary>Normal projenin kök satırı aktif saha aktarımına bağlıysa true; satır listeden düşmez, rozetle gösterilir.</summary>
        public bool SahayaAktarildiMi { get; init; }
        public string? UcKAciklama { get; init; }
    }

    /// <summary>3K Sahası görünümü, karşılama sekmesi: uygulanan tarih aralığı, sayfalı hareketler ve personel özeti.</summary>
    public sealed class UcKKarsilamaGecmisiDto
    {
        public DateTime Baslangic { get; init; }
        public DateTime Bitis { get; init; }
        public PaginatedList<UcKKarsilamaHareketDto> Liste { get; init; } = new([], 0, 1, 1);
        public IReadOnlyList<UcKKarsilamaPersonelDto> PersonelOzeti { get; init; } = [];
    }

    /// <summary>Süzgeçteki kayıtların personel bazında özeti; personel süzgecinden bağımsızdır.</summary>
    public sealed class UcKKarsilamaPersonelDto
    {
        public int KullaniciId { get; init; }
        public string KullaniciAdi { get; init; } = string.Empty;
        public int KayitSayisi { get; init; }
        /// <summary>"Karşılanan" eklerinin toplamı; eki olan kayıt yoksa boş (eski kayıtlarda miktar saklanmamıştır).</summary>
        public decimal? KarsilananAdet { get; init; }
    }

    /// <summary>Canlı veya arşiv tablosundan gelen tek 3K hareketi; ürün ve proje bilgisi çeki satırından tamamlanır.</summary>
    public sealed class UcKKarsilamaHareketDto
    {
        /// <summary>Ekranda satır kimliği: canlı ve arşiv kimlikleri çakışabildiği için kaynak öneklidir (C-12, A-12).</summary>
        public string Anahtar { get; init; } = string.Empty;
        public DateTime Tarih { get; init; }
        public int KullaniciId { get; init; }
        public string KullaniciAdi { get; init; } = string.Empty;
        /// <summary>Kaydın çeki satırının projesi; satır yoksa hareketin projesi.</summary>
        public int ProjeId { get; init; }
        public string ProjeNo { get; init; } = string.Empty;
        /// <summary>Proje silinmişse boş.</summary>
        public int? ProjeTipiId { get; init; }
        /// <summary>İşlemin kısa adı (3K durum lookup metni; eski toplu kayıtta "Toplu Tam Geldi").</summary>
        public string IslemMetni { get; init; } = string.Empty;
        /// <summary>Kaydın yeni 3K durumu (2, 3, 8, 9, 10, 14); eski toplu kayıtta boş.</summary>
        public int? UcKDurumuId { get; init; }
        /// <summary>Tekil ya da toplu (aynı anda birden çok ürün işaretlendi) kayıt.</summary>
        public bool TopluMu { get; init; }
        /// <summary>Hareketin çeki satırı; satır silinmişse veya eski toplu kayıtsa boş.</summary>
        public int? CekiSatiriId { get; init; }
        public string UrunMetni { get; init; } = string.Empty;
        public string? SandikNo { get; init; }
        /// <summary>Önceki 3K durumunun lookup metni; eski toplu kayıtta boş.</summary>
        public string? OncekiDurumMetni { get; init; }
        /// <summary>O işlemde karşılanan adet: hareket açıklamasındaki "Karşılanan:" eki; eski kayıtta boş.</summary>
        public decimal? KarsilananAdet { get; init; }
        /// <summary>Eski toplu kayıttaki ürün sayısı; tekil kayıtta boş.</summary>
        public int? TopluUrunSayisi { get; init; }
        public string? Aciklama { get; init; }
    }
}
