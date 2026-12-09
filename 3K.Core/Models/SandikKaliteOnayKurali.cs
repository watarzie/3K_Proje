using _3K.Core.Entities;
using _3K.Core.Enums;

namespace _3K.Core.Models
{
    /// <summary>
    /// Sandık kalite onayı kuralı. Onayın geçerliliği, verilebilirliği, kaldırma gerekçesi ve hangi sandık içeriği
    /// değişikliğinin onayı düşürdüğü yalnız buradadır; tekil/toplu onay, elle kaldırma, sandık listesi ve kaydetme anındaki
    /// düşürme aynı fonksiyonları kullanır.
    /// <para>
    /// Geçerlilik yazımla değil durumla hesaplanır: sandığı geri açan ~20 yolun hepsi kapanma tarihini boşaltır
    /// (<see cref="SandikDurumOlayKurali.KapanmaTarihi"/>), yeniden kapanınca yeni tarih yazılır. Onay, verildiği kapanışın
    /// tarihini taşıdığı için sandık açıldığı anda geçersizleşir; o yollara onay kodu eklenmez. Sevk (Kapandı → Sevk
    /// edildi) ve sevkiyat geri alınarak kilit açma kapanma tarihini koruduğu için onay da korunur.
    /// </para>
    /// </summary>
    public static class SandikKaliteOnayKurali
    {
        /// <summary>Elle kaldırma gerekçesinin en fazla uzunluğu (kırpıldıktan sonra).</summary>
        public const int GerekceEnFazlaUzunluk = 500;

        /// <summary>Toplu onayda tek istekteki en fazla sandık.</summary>
        public const int TopluEnFazlaSandik = 250;

        public const string YalnizKapaliMesaji = "Yalnız kapalı sandık kalite onayı alabilir.";
        public const string GerekceBosMesaji = "Onayı kaldırmak için gerekçe yazın.";
        public const string GerekceUzunMesaji = "Gerekçe en fazla 500 karakter olabilir.";
        public const string GecerliOnayYokMesaji = "Kaldırılacak geçerli bir kalite onayı yok.";
        public const string EszamanliOnayMesaji = "Sandık bu sırada başka bir kullanıcı tarafından onaylandı.";

        /// <summary>
        /// Onay komutunun serileştirme hatası (409): aynı sandığa eşzamanlı onay da olabilir, malzeme listesi değişikliği
        /// (C-19) de; PostgreSQL hangisi olduğunu söylemez. Gerçekten başkası onayladığında (açık onay benzersiz indeksi)
        /// <see cref="EszamanliOnayMesaji"/> verilir.
        /// </summary>
        public const string EszamanliDegisiklikMesaji =
            "Sandık bu sırada değişti (kalite onayı ya da malzeme listesi); ekranı yenileyip tekrar deneyin.";

        /// <summary>
        /// Onay geçerli mi: kayıt açık, sandık Kapandı ya da Sevk edildi ve onayın taşıdığı kapanma tarihi sandığın şimdiki
        /// kapanma tarihiyle aynı. Eski kapanışlarda kapanma tarihi bilinmeyebilir; ikisi de boşsa aynı sayılır.
        /// </summary>
        public static bool GecerliMi(bool kayitAcik, DateTime? onayKapanmaTarihi, int sandikDurumId, DateTime? sandikKapanmaTarihi) =>
            kayitAcik &&
            sandikDurumId is (int)SandikDurum.Kapandi or (int)SandikDurum.Sevkedildi &&
            onayKapanmaTarihi == sandikKapanmaTarihi;

        /// <inheritdoc cref="GecerliMi(bool, DateTime?, int, DateTime?)"/>
        public static bool GecerliMi(SandikKaliteOnayi onay, int sandikDurumId, DateTime? sandikKapanmaTarihi) =>
            GecerliMi(onay.KaldirmaTarihi is null, onay.KapanmaTarihi, sandikDurumId, sandikKapanmaTarihi);

        /// <inheritdoc cref="GecerliMi(bool, DateTime?, int, DateTime?)"/>
        public static bool GecerliMi(SandikKaliteOnayi onay, Sandik sandik) =>
            GecerliMi(onay, sandik.DurumId, sandik.KapanmaTarihi);

        /// <summary>
        /// Sandığın kalite onayı geçmişi ucunun döndürdüğü en fazla kayıt (en yeniler). Bir sandıkta kayıt ancak onay,
        /// kaldırma ve yeniden kapanma döngüsüyle artar; sınır yalnız beklenmedik büyümeye karşı korumadır.
        /// </summary>
        public const int GecmisEnFazlaKayit = 200;

        /// <summary>
        /// Geçmişteki kaydın bugünkü durumu: kaldırma tarihi doluysa Kaldırıldı; açık kayıt <see cref="GecerliMi(SandikKaliteOnayi, int, DateTime?)"/>
        /// ise Geçerli, değilse sandık geri açıldığı için Düştü.
        /// </summary>
        public static SandikKaliteOnayGecmisDurumu GecmisDurumu(SandikKaliteOnayi onay, int sandikDurumId, DateTime? sandikKapanmaTarihi) =>
            onay.KaldirmaTarihi is not null
                ? SandikKaliteOnayGecmisDurumu.Kaldirildi
                : GecerliMi(onay, sandikDurumId, sandikKapanmaTarihi)
                    ? SandikKaliteOnayGecmisDurumu.Gecerli
                    : SandikKaliteOnayGecmisDurumu.Dustu;

        /// <summary>
        /// Onay yalnız Kapandı sandığa verilir; boş, hazırlanan ve sevk edilmiş sandık onay alamaz. Tadilattaki satır veya
        /// zorla (eksikli) kapatma engel değildir.
        /// </summary>
        public static string? VerilebilirlikHatasi(int sandikDurumId) =>
            sandikDurumId == (int)SandikDurum.Kapandi ? null : YalnizKapaliMesaji;

        public const string SahaUzerindenSevkKilitMesaji =
            "Sandık saha projesi üzerinden sevk edildi; kalite onayı verilemez ve kontrol maddesi işaretlenemez.";
        public const string SahayaAktarilmisKilitMesaji =
            "Sandık sahaya aktarıldı; kalite onayı verilemez ve kontrol maddesi işaretlenemez. Önce saha aktarımını geri alın.";
        public const string SevkEdilmisKilitMesaji =
            "Sandık sevk edildi; kalite onayı verilemez ve kontrol maddesi işaretlenemez.";

        /// <summary>
        /// 3K sandık listesindeki sandık kilidi (ön yüz <c>isSandikKilitli</c> ile birebir): saha projesi üzerinden sevk
        /// edilmiş ya da aktif sandık bazlı saha aktarımına bağlı (fiziksel olarak sevk edilmemiş) sandık ve düzeltmeye
        /// açık olmayan sevkli sandık kilitlidir. Kilitli sandığa kalite onayı (tekil, toplu, beşinci madde) ve yeni kontrol
        /// maddesi işareti verilmez; işaret ve onay kaldırma serbesttir. Saha durumu sunucuda okunur
        /// (<c>ISahaTamamlamaService.GetKaynakSandikSahaAktarimDurumuAsync</c>), istemciden alınmaz.
        /// </summary>
        public static string? SahaKilidiHatasi(int sandikDurumId, bool sevkiyatDuzeltmeAcik, bool sahaUzerindenSevkEdildi,
            bool aktifSahaAktarimiVar)
        {
            var fizikselSevkEdildi = sandikDurumId == (int)SandikDurum.Sevkedildi;
            if (!fizikselSevkEdildi && sahaUzerindenSevkEdildi)
                return SahaUzerindenSevkKilitMesaji;
            if (!fizikselSevkEdildi && aktifSahaAktarimiVar)
                return SahayaAktarilmisKilitMesaji;
            return fizikselSevkEdildi && !sevkiyatDuzeltmeAcik ? SevkEdilmisKilitMesaji : null;
        }

        /// <summary>Kullanıcının yazdığı gerekçe: boşluklar kırpılır, boşsa yoktur.</summary>
        public static string? GerekceNormalize(string? gerekce)
        {
            var temiz = gerekce?.Trim();
            return string.IsNullOrEmpty(temiz) ? null : temiz;
        }

        /// <summary>Elle kaldırmada gerekçe zorunludur ve kırpıldıktan sonra sınırı aşmaz.</summary>
        public static string? KaldirmaGerekcesiHatasi(string? gerekce)
        {
            var temiz = GerekceNormalize(gerekce);
            if (temiz is null)
                return GerekceBosMesaji;
            return temiz.Length > GerekceEnFazlaUzunluk ? GerekceUzunMesaji : null;
        }

        /// <summary>
        /// Açık kaydı kapatır: kaldıran, tarih ve tür yazılır; gerekçe yalnız elle kaldırmada saklanır. Kayıt silinmez.
        /// </summary>
        public static void Kapat(SandikKaliteOnayi onay, SandikKaliteOnayKaldirmaTuru tur, int? kullaniciId, DateTime tarih,
            string? gerekce = null)
        {
            onay.KaldirmaTarihi = tarih;
            onay.KaldirmaTuruId = (int)tur;
            onay.KaldiranKullaniciId = kullaniciId;
            onay.KaldirmaGerekcesi = tur == SandikKaliteOnayKaldirmaTuru.ElleKaldirildi ? GerekceNormalize(gerekce) : null;
        }

        /// <summary>
        /// Onayı düşüren içerik alanları: satırın sandığı, ürünü ve sandıktaki fiziksel miktarı. Kalite personeli fiziksel
        /// sandığı onaylar; planlama miktarı (<see cref="SandikIcerik.TahsisMiktari"/>) ve ondan türeyen
        /// <see cref="SandikIcerik.EksikAdet"/> fiziksel içeriği değiştirmediği için onayı düşürmez (planlama değişikliği
        /// fiziksel teslim üretmez). Ürün bilgisi (seri no, SKT, lot), açıklama, kaynak proje no ve karşılama kırılımları
        /// (stok/proje/tedarikçi, aktif Grid partisi sayacı) da düşürmez; kırılımlar zaten
        /// <see cref="SandikIcerik.KonulanAdet"/>'in parçasıdır.
        /// </summary>
        public static IReadOnlyList<string> IcerikAlanlari { get; } =
        [
            nameof(SandikIcerik.SandikId), nameof(SandikIcerik.CekiSatiriId), nameof(SandikIcerik.KonulanAdet),
            nameof(SandikIcerik.Miktar), nameof(SandikIcerik.BarkodNo), nameof(SandikIcerik.Isim), nameof(SandikIcerik.BirimId)
        ];

        /// <summary>Satırın <see cref="IcerikAlanlari"/> değerleri; iki özet farklıysa sandığın içeriği değişmiştir.</summary>
        public static SandikKaliteIcerikOzeti IcerikOzeti(SandikIcerik icerik) => new(
            icerik.SandikId, icerik.CekiSatiriId, icerik.KonulanAdet, icerik.Miktar, icerik.BarkodNo, icerik.Isim,
            icerik.BirimId);
    }

    /// <summary>Sandık içerik satırının kalite onayını ilgilendiren değerleri (<see cref="SandikKaliteOnayKurali.IcerikAlanlari"/>).</summary>
    public sealed record SandikKaliteIcerikOzeti(
        int SandikId,
        int? CekiSatiriId,
        decimal KonulanAdet,
        decimal Miktar,
        string? BarkodNo,
        string? Isim,
        int? BirimId);
}
