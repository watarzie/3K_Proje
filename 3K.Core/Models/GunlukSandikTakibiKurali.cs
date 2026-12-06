using _3K.Core.Enums;

namespace _3K.Core.Models
{
    /// <summary>
    /// Günlük Sandık Takibi kuralı (C-22): gün sınırı, tarih ve liste doğrulaması, "sonradan açıldı" işareti, bekleme süresi
    /// metni, rapor bölüm sınırı ve dosya adı. Doğrulayıcılar, sorgu servisi ve rapor aynı fonksiyonları kullanır.
    /// <para>
    /// Gün Türkiye yerel günüdür: [gün 00:00, ertesi gün 00:00). Tarih kolonları <c>timestamp without time zone</c> ve
    /// <c>TurkeyTime.Now</c> ile yazılır; dönüşüm yapılmaz. 23:59:59 kapanış o güne, 00:00:00 kapanış ertesi güne sayılır.
    /// </para>
    /// </summary>
    public static class GunlukSandikTakibiKurali
    {
        /// <summary>Raporun her bölümünde yazılan en fazla satır; aşılırsa bölümde bilgi notu yazılır (S-13).</summary>
        public const int RaporBolumSiniri = 5000;

        /// <summary>Kabul edilen en eski gün (taşmayı ve anlamsız sorguyu önler).</summary>
        public static readonly DateTime EnErkenGun = new(2000, 1, 1);

        public const string GelecekGunMesaji = "Gelecek bir gün seçilemez.";
        public const string GecersizTarihMesaji = "Geçerli bir tarih seçin.";
        public const string GecersizListeMesaji = "Geçerli bir liste seçin.";
        public const string GecersizProjeMesaji = "Geçerli bir proje seçin.";

        /// <summary>Seçilen günün aralığı; tarih boşsa bugündür (sunucunun Türkiye saati).</summary>
        public static (DateTime Baslangic, DateTime Bitis) GunAraligi(DateTime? tarih, DateTime simdi)
        {
            var gun = (tarih ?? simdi).Date;
            return (gun, gun.AddDays(1));
        }

        /// <summary>Tarih boş olabilir (bugün); gelecek gün ve 2000'den önceki gün reddedilir.</summary>
        public static string? TarihHatasi(DateTime? tarih, DateTime simdi)
        {
            if (tarih is not { } gun)
                return null;
            if (gun.Date < EnErkenGun)
                return GecersizTarihMesaji;
            return gun.Date > simdi.Date ? GelecekGunMesaji : null;
        }

        /// <summary>Liste değeri tanımlı mı (1 kapanan, 2 onay alan, 3 bekleyen); tanımsız sayı 400 alır.</summary>
        public static bool ListeGecerliMi(GunlukSandikListesi liste) => Enum.IsDefined(liste);

        /// <summary>
        /// O gün kapanan sandık daha sonra açıldı mı: günün son kapanışından sonra sandığın "Açıldı" olayı var. Sandığı
        /// Kapandı'dan Hazırlanıyor/Boş'a döndüren her yol bu olayı yazar (<see cref="SandikDurumOlayKurali.OlayTuru"/>).
        /// </summary>
        public static bool SonradanAcildiMi(DateTime? sonAcilmaTarihi, DateTime gununSonKapanisi) =>
            sonAcilmaTarihi is { } acilma && acilma > gununSonKapanisi;

        /// <summary>
        /// Raporda kapatan, onaylayan ya da işaretleyen kullanıcısı olmayan (arka plan işi, eski kayıt) ya da bulunamayan
        /// olayın adı. Ekran sözleşmesi bu metni taşımaz (ad boş döner, ön yüz çevirir); rapor Türkçe olduğu için burada yazılır.
        /// </summary>
        public const string SistemKullanicisi = "Sistem / bilinmiyor";

        /// <summary>Raporda bekleme süresi: "2 gün 3 sa", "3 sa 15 dk", "15 dk"; süre bilinmiyorsa "—".</summary>
        public static string BeklemeMetni(int? dakika)
        {
            if (dakika is not { } toplam)
                return "—";
            var gun = toplam / 1440;
            var saat = toplam % 1440 / 60;
            var dk = toplam % 60;
            if (gun > 0)
                return $"{gun} gün {saat} sa";
            return saat > 0 ? $"{saat} sa {dk} dk" : $"{dk} dk";
        }

        /// <summary>
        /// Rapor dosya adı: <c>GunlukSandikTakibi_yyyyMMdd[_ProjeNo].pdf|xlsx</c>. Proje numarasındaki harf, rakam, <c>-</c> ve
        /// <c>.</c> dışındaki karakterler <c>-</c> olur.
        /// </summary>
        public static string DosyaAdi(DateTime gun, string? projeNo, string uzanti)
        {
            var temiz = new string((projeNo ?? string.Empty).Trim()
                    .Select(c => char.IsLetterOrDigit(c) || c is '-' or '.' ? c : '-')
                    .ToArray())
                .Trim('-', '.');
            return $"GunlukSandikTakibi_{gun:yyyyMMdd}" + (temiz.Length > 0 ? $"_{temiz}" : string.Empty) + $".{uzanti}";
        }
    }
}
