using _3K.Application.Common;
using _3K.Core.Models;

namespace _3K.Application.Features.GridIslemleri.DTOs
{
    /// <summary>Grid Sahası görünümü, ürünler sekmesi: KPI özeti ve sayfalı liste.</summary>
    public sealed class GridSahaUrunleriDto
    {
        public GridSahaOzetDto Ozet { get; init; } = new();
        public PaginatedList<GridSahaUrunDto> Liste { get; init; } = new([], 0, 1, 1);
    }

    /// <summary>Arama ve süzgeçlerden bağımsız özet: Grid'de bekleyen ürünler ve bugünkü mal kabul sayısı.</summary>
    public sealed class GridSahaOzetDto
    {
        /// <summary>Grid'de bekleyen (gelmiş, 3K'ya ulaşmamış miktarı olan) satır sayısı.</summary>
        public int BekleyenSatir { get; init; }
        public decimal BekleyenAdet { get; init; }
        public int ProjeSayisi { get; init; }
        /// <summary>Bekleyenlerden Eksik Geldi olanlar.</summary>
        public int EksikGelenSatir { get; init; }
        /// <summary>Bugün yapılan mal kabul kaydı sayısı (canlı ve arşiv hareketleri).</summary>
        public int BugunMalKabul { get; init; }
        /// <summary>Yolda irsaliyesiz sevk kaydı sayısı (<c>GridIrsaliyeKurali.IrsaliyesizKayitIfadesi</c>); bütün proje tipleri.</summary>
        public int IrsaliyesizSevkSayisi { get; init; }
    }

    /// <summary>Grid'e gelmiş tek çeki satırı (satır bazlı; sandık dağılımına bölünmez).</summary>
    public sealed class GridSahaUrunDto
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
        public decimal GridGelenAdet { get; init; }
        /// <summary>Sahadan doğrudan trafoya sevk edilen miktar (Trafo Sevk); Grid'e gelen adede girmez.</summary>
        public decimal TrafoSevkAdet { get; init; }
        /// <summary>3K'nın bütün partilerden teslim aldığı kümülatif miktar.</summary>
        public decimal UcKGelenMiktar { get; init; }
        /// <summary>Aktif sevk partisinin 3K tarafından henüz karşılanmamış bölümü.</summary>
        public decimal YoldakiMiktar { get; init; }
        /// <summary>Grid'de fiziksel bekleyen miktar (GridSahaBekleyenKurali).</summary>
        public decimal GriddeBekleyenMiktar { get; init; }
        public int GridDurumuId { get; init; }
        public string GridDurumuMetni { get; init; } = string.Empty;
        public int GridSevkDurumuId { get; init; }
        public string GridSevkDurumuMetni { get; init; } = string.Empty;
        /// <summary>En son mal kabul kaydının tarihi (hareket geçmişinden); kaydı olmayan eski satırda boş.</summary>
        public DateTime? SonMalKabulTarihi { get; init; }
        public string? SonMalKabulPersoneli { get; init; }
        /// <summary>Normal projenin kök satırı aktif saha aktarımına bağlıysa true; satır listeden düşmez, rozetle gösterilir.</summary>
        public bool SahayaAktarildiMi { get; init; }
        public string? GridAciklama { get; init; }
        /// <summary>
        /// Şimdi yeni sevkle irsaliyeye girebilir miktar (GridIrsaliyeGirebilirKurali; mevcut tekil Grid sevk kurallarıyla);
        /// engel varsa 0.
        /// </summary>
        public decimal IrsaliyeyeGirebilirMiktar { get; init; }
        /// <summary>Yeni sevkin engeli (kısa Türkçe neden); yoksa boş.</summary>
        public string? IrsaliyeEngeli { get; init; }
        /// <summary>Yolda irsaliyesiz sevk kayıtlarının (<c>GridIrsaliyeKurali.IrsaliyesizKayitIfadesi</c>) toplam miktarı; irsaliyeye bağlanabilir.</summary>
        public decimal IrsaliyesizYoldaMiktar { get; init; }
        /// <summary>
        /// İrsaliyesiz sevk kayıtlarının kimlikleri (kimlik sırasıyla; yoksa boş): irsaliye isteğinin <c>kayitIdler</c>'ine
        /// konur. Yeni sevki engelli satır da bu kayıtlarla irsaliyeye girebilir.
        /// </summary>
        public IReadOnlyList<int> IrsaliyesizKayitIdler { get; init; } = [];
        /// <summary>
        /// Aynı irsaliyesiz kayıtlar miktarlarıyla (kimlik sırasıyla): irsaliye isteğinin <c>kayitlar</c>'ında kayıttan en çok
        /// bu miktar seçilebilir; daha azı seçilirse gönderilmeyen kısmın sevki geri alınır ve Grid'de bekler (GN-43).
        /// </summary>
        public IReadOnlyList<GridIrsaliyesizKayit> IrsaliyesizKayitlar { get; init; } = [];
        /// <summary>Satırın aktif partisinin etkin kayıtları (Grid/3K ürün listeleriyle aynı model).</summary>
        public IReadOnlyList<GridSatirSeferi> AktifSevkSeferleri { get; init; } = [];
    }

    /// <summary>Grid Sahası görünümü, mal kabul sekmesi: uygulanan tarih aralığı, sayfalı hareketler ve personel özeti.</summary>
    public sealed class GridMalKabulGecmisiDto
    {
        public DateTime Baslangic { get; init; }
        public DateTime Bitis { get; init; }
        public PaginatedList<GridMalKabulHareketDto> Liste { get; init; } = new([], 0, 1, 1);
        public IReadOnlyList<GridMalKabulPersonelDto> PersonelOzeti { get; init; } = [];
    }

    public sealed class GridMalKabulPersonelDto
    {
        public int KullaniciId { get; init; }
        public string KullaniciAdi { get; init; } = string.Empty;
        public int IslemSayisi { get; init; }
    }

    /// <summary>Canlı veya arşiv tablosundan gelen tek Grid hareketi; ürün ve proje bilgisi çeki satırından tamamlanır.</summary>
    public sealed class GridMalKabulHareketDto
    {
        /// <summary>Ekranda satır kimliği: canlı ve arşiv kimlikleri çakışabildiği için kaynak öneklidir (C-12, A-12).</summary>
        public string Anahtar { get; init; } = string.Empty;
        public DateTime Tarih { get; init; }
        public int KullaniciId { get; init; }
        public string KullaniciAdi { get; init; } = string.Empty;
        public int ProjeId { get; init; }
        public string ProjeNo { get; init; } = string.Empty;
        /// <summary>Proje silinmişse boş.</summary>
        public int? ProjeTipiId { get; init; }
        /// <summary>İşlemin kısa adı: Tam Geldi, Eksik Geldi, Trafo Sevk, Grid Kapandı, Manuel ürün, Toplu sevk.</summary>
        public string IslemMetni { get; init; } = string.Empty;
        /// <summary>Kaydın yeni Grid durumu (8, 9, 11, 14); manuel ürün ve toplu sevk kaydında boş.</summary>
        public int? GridDurumuId { get; init; }
        /// <summary>Tekil ya da toplu (aynı anda birden çok ürün işaretlendi) kayıt.</summary>
        public bool TopluMu { get; init; }
        /// <summary>Hareketin çeki satırı; satır silinmişse veya toplu sevk kaydıysa boş.</summary>
        public int? CekiSatiriId { get; init; }
        public string UrunMetni { get; init; } = string.Empty;
        public string? SandikNo { get; init; }
        /// <summary>Önceki Grid durumunun lookup metni ("Gelmedi"); manuel ve toplu sevk kaydında boş.</summary>
        public string? OncekiDurumMetni { get; init; }
        /// <summary>
        /// Grid'e gelen adet: hareket açıklamasındaki "Gelen:" eki; eski kayıtta boş. <see cref="GuncelGridGelenAdet"/>
        /// satırın bugünkü değeridir.
        /// </summary>
        public decimal? GelenAdet { get; init; }
        /// <summary>Trafo Sevk kaydında trafoya giden adet ("Trafo:" eki); eski kayıtta ve diğer işlemlerde boş.</summary>
        public decimal? TrafoAdet { get; init; }
        /// <summary>Satırın bugünkü Grid gelen adedi; Grid Kapandı kaydında boş (kapanış miktar değiştirmez).</summary>
        public decimal? GuncelGridGelenAdet { get; init; }
        /// <summary>Toplu sevk kaydındaki ürün sayısı; tekil kayıtta boş.</summary>
        public int? TopluUrunSayisi { get; init; }
        public string? Aciklama { get; init; }
    }
}
