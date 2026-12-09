using _3K.Core.Enums;

namespace _3K.Core.Models
{
    /// <summary>
    /// Günlük Sandık Takibi süzgeci (C-22): seçilen gün (saatsiz, Türkiye yerel günü) ve isteğe bağlı proje. Proje
    /// görünürlüğü (Y-21) ayrıca kapsamla uygulanır.
    /// </summary>
    public sealed record GunlukSandikKriteri(DateTime Gun, int? ProjeId);

    /// <summary>
    /// Ekranın üç sayacı. Kapanan ve Onay Alan seçilen güne aittir; Bekleyen her zaman şu andır (S-4). Hepsi sandık
    /// sayısıdır (aynı sandığın gün içindeki birden çok kapanışı ya da onayı bir sayılır).
    /// </summary>
    public sealed class GunlukSandikOzeti
    {
        public DateTime Tarih { get; init; }
        public int KapananSayisi { get; init; }
        public int OnayAlanSayisi { get; init; }
        public int BekleyenSayisi { get; init; }
        public DateTime OlusturmaTarihi { get; init; }
    }

    /// <summary>
    /// Günlük Sandık Takibi listesinin satırı (üç listede aynı şekil). Kalite durumu, sayılar, geçerli onay ve bekleme
    /// süresi sandığın şimdiki hâlidir; kapanış ve onay alanları listeye göre dolar:
    /// <list type="bullet">
    /// <item>Kapanan: kapanış alanları seçilen günün son kapanışıdır, <see cref="GunIcindeKapanmaSayisi"/> ve
    /// <see cref="SonradanAcildi"/> doludur; onay alanları sandığın geçerli onayıdır.</item>
    /// <item>Onay Alan: onay alanları seçilen günün son onay kaydıdır ve <see cref="OnayKaydiDurumu"/> o kaydın bugünkü
    /// durumudur (Geçerli / Kaldırıldı / Düştü); kapanış alanları sandığın son kapanışıdır.</item>
    /// <item>Bekleyen: kapanış alanları sandığın son kapanışıdır; onay alanları boştur.</item>
    /// </list>
    /// </summary>
    public sealed class GunlukSandikSatiri
    {
        public int SandikId { get; init; }
        public string SandikNo { get; init; } = string.Empty;
        public string? SandikAdi { get; init; }
        public int ProjeId { get; init; }
        public string ProjeNo { get; init; } = string.Empty;
        public string Musteri { get; init; } = string.Empty;
        public int ProjeTipiId { get; init; }
        public int SandikDurumId { get; init; }

        /// <summary>Sandığın şimdiki kapanma tarihi (açık sandıkta boş; eski kapanışta bilinmeyebilir).</summary>
        public DateTime? KapanmaTarihi { get; init; }
        /// <summary>
        /// Kapanış olayının kullanıcısının adı. Kullanıcısız olayda (arka plan işi, eski kayıt) ve kullanıcı bulunamadığında
        /// boştur, olay yoksa da boştur; ikisini <see cref="KapanisTarihi"/> ayırır (olay varsa doludur). Ekran boş adı kendi
        /// çevirisiyle gösterir; rapor "Sistem / bilinmiyor" yazar.
        /// </summary>
        public string? KapatanAdi { get; init; }
        public DateTime? KapanisTarihi { get; init; }
        public SandikDurumOlayKaynagi? KapanisKaynagi { get; init; }
        /// <summary>Yalnız Kapanan listesinde: seçilen gün içinde kaç kez kapandığı.</summary>
        public int? GunIcindeKapanmaSayisi { get; init; }
        /// <summary>Yalnız Kapanan listesinde: günün son kapanışından sonra sandık açıldı.</summary>
        public bool SonradanAcildi { get; init; }

        public SandikKaliteDurumu? KaliteDurumu { get; init; }
        /// <summary>Geçerli Uygun aktif madde sayısı ("x/N"'deki x).</summary>
        public int UygunSayisi { get; init; }
        /// <summary>Geçerli Uygun değil aktif madde sayısı.</summary>
        public int UygunsuzSayisi { get; init; }
        /// <summary>Aktif madde tanımı sayısı ("x/N"'deki N).</summary>
        public int ToplamMadde { get; init; }

        /// <summary>
        /// Onay kaydının onaylayan kullanıcısının adı; kullanıcı bulunamazsa ya da onay yoksa boş (<see cref="OnayTarihi"/> doluysa
        /// kayıt vardır). Ekran ve rapor <see cref="KapatanAdi"/> ile aynı ayrımı yapar.
        /// </summary>
        public string? OnaylayanAdi { get; init; }
        public DateTime? OnayTarihi { get; init; }
        /// <summary>Yalnız Onay Alan listesinde: günün onay kaydının bugünkü durumu.</summary>
        public SandikKaliteOnayGecmisDurumu? OnayKaydiDurumu { get; init; }

        /// <summary>Sandık şu an onay bekliyorsa kapanıştan beri geçen dakika; kapanma tarihi bilinmiyorsa boş.</summary>
        public int? BeklemeDakikasi { get; init; }
    }
}
