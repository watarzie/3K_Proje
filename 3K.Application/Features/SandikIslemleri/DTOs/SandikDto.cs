using _3K.Core.Enums;

namespace _3K.Application.Features.SandikIslemleri.DTOs
{
    public class SandikDto
    {
        public int Id { get; set; }
        public string SandikNo { get; set; } = string.Empty;
        public string? Ad { get; set; }
        public int DurumId { get; set; }
        public string DurumMetni { get; set; } = string.Empty;
        public bool SevkiyatDuzeltmeAcikMi { get; set; }
        public int DepoLokasyonId { get; set; }
        public string DepoLokasyonMetni { get; set; } = string.Empty;
        public int TipId { get; set; }
        public string TipMetni { get; set; } = string.Empty;
        /// <summary>Yük türü (Sandık, Trafo, Diğer özel yük); yükleme planlaması bu alanı okur.</summary>
        public int YukTuruId { get; set; }
        public string YukTuruMetni { get; set; } = string.Empty;
        public int UrunSayisi { get; set; }
        public bool IsManuelSandik { get; set; }
        /// <summary>
        /// Sandık numarası "Özellikleri Güncelle"de değiştirilemiyorsa nedeni (çekiden gelen, sevkli, 1 numara, Ambalaj
        /// üretimi); <c>null</c> ise numara değiştirilebilir.
        /// </summary>
        public string? SandikNoKilitNedeni { get; set; }
        public bool SilinebilirMi { get; set; }
        public bool DepodaSayilacakMi { get; set; }
        public bool SahayaAktarildiMi { get; set; }
        public bool SahaUzerindenSevkEdildiMi { get; set; }
        public decimal SahayaAktarilanMiktar { get; set; }
        /// <summary>Son kapanma zamanı; yalnız kapalı ve sevkli sandıkta doludur (eski kayıtlarda bilinmeyebilir).</summary>
        public DateTime? KapanmaTarihi { get; set; }
        /// <summary>Eksiği olan satır sayısı; sandık detayındaki satır eksiğiyle aynı hesaptır.</summary>
        public int EksikUrunSayisi { get; set; }
        /// <summary>Satır eksiklerinin toplamı (adet).</summary>
        public decimal EksikAdet { get; set; }
        /// <summary>
        /// Geçerli kalite onayı var mı (<c>SandikKaliteOnayKurali.GecerliMi</c>): sandık geri açılınca, içeriği değişince
        /// veya düzeltmeye açılınca düşer; sevkte korunur. Geçersizse tarih ve ad da boştur.
        /// </summary>
        public bool KaliteOnayliMi { get; set; }
        public DateTime? KaliteOnayTarihi { get; set; }
        public string? KaliteOnaylayanAdi { get; set; }
        /// <summary>
        /// Geçerli Uygun AKTİF kalite kontrol maddesi sayısı (C-20/C-21; <c>SandikKaliteMaddeKurali.GecerliMi</c>): sandık geri
        /// açılınca, içeriği değişince veya düzeltmeye açılınca düşer; pasif tanımın kaydı ve Uygun değil sonucu sayılmaz.
        /// </summary>
        public int KaliteMaddeSayisi { get; set; }
        /// <summary>Geçerli Uygun değil AKTİF kalite kontrol maddesi sayısı (C-21).</summary>
        public int KaliteUygunsuzSayisi { get; set; }
        /// <summary>
        /// Kalite durumu (C-21; <c>SandikKaliteDurumuKurali.Hesapla</c>): Onay Bekliyor, Düzeltme Bekliyor, Onaylandı ya da
        /// Onaysız sevk edildi; açık sandıkta boş.
        /// </summary>
        public SandikKaliteDurumu? KaliteDurumu { get; set; }
        /// <summary>
        /// Aktif kalite kontrol maddesi sayısı ("x/N" paydası; bütün sandıklarda aynı). Onaylı sandık sonradan eklenen madde
        /// yüzünden N'den az işaretle de onaylı kalır (<see cref="KaliteOnayliMi"/>). Yalnız proje sandık listesinde dolar.
        /// </summary>
        public int KaliteMaddeToplam { get; set; }
        /// <summary>
        /// Sandığı şimdiki kapanışında Grid mi kapattı (C-23; <c>SandikGridKapanisKurali</c>): Grid sandık kartındaki Kalite
        /// Kontrol düğmesi ve Grid kalite işlemleri yalnız bunda açılır. 3K açıp yeniden kapatınca düşer, sevkte korunur.
        /// Yalnız proje sandık listesinde dolar.
        /// </summary>
        public bool GridKapattiMi { get; set; }

        // Fiziksel Özellikler
        public decimal? En { get; set; }
        public decimal? Boy { get; set; }
        public decimal? Yukseklik { get; set; }
        public decimal? NetKg { get; set; }
        public decimal? GrossKg { get; set; }
    }
}
