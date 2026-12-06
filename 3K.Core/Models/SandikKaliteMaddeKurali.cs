using _3K.Core.Entities;
using _3K.Core.Enums;

namespace _3K.Core.Models
{
    /// <summary>
    /// Sandık kalite kontrol maddeleri kuralı (C-20). İşaretin geçerliliği, tamamlanma, işaretleme ve kaldırma retleri
    /// yalnız buradadır; işaretleme komutu, kalite onayı komutları, sandık listesi, düzeltmeye açma ve commit sonrası içerik
    /// düşürmesi aynı fonksiyonları kullanır. Madde listesi parametriktir (<see cref="KaliteKontrolMaddeTanimi"/>; tanım
    /// kuralları <see cref="KaliteMaddeTanimKurali"/>).
    /// <para>
    /// Bütün AKTİF maddeler geçerli işaretliyken sandık Kapandı ise kalite onayı (C-17) yazılır; pasif tanımın işareti
    /// sayılmaz. Onay yalnız Kapandı sandığa verildiği için maddeler açık sandıkta da işaretlenebilir ama son eksik aktif
    /// maddeyi tamamlayacak işaret ancak sandık Kapandı iken konur. Tanım eklemek ya da pasifleştirmek hiçbir sandığı
    /// değiştirmez: geçerli onay onaylı kalır, yeni madde yalnız onaysız sandıkta tamamlanmayı bekletir.
    /// </para>
    /// <para>
    /// Geçerlilik yazımla değil durumla hesaplanır (C-17 onayıyla aynı yaklaşım): madde sandık kapalıyken işaretlendiyse
    /// kapanma tarihini taşır ve sandık açılınca kapanma tarihi boşaldığı için düşer. Sandık açıkken işaretlenen madde ise
    /// işaretten sonra sandığın "Açıldı" olayı (<see cref="SandikDurumOlayTuru.Acildi"/>) yazılmışsa düşer. Sandığı Kapandı'dan
    /// Hazırlanıyor/Boş'a döndüren her kaydetme bu olayı <c>SandikDurumOlayInterceptor</c> (ya da elle/toplu işlemde
    /// <c>SandikDurumOlayYazici</c>) ile yazar. Sevk Edildi'den Hazırlanıyor/Boş'a geçiş olay üretmez
    /// (<see cref="SandikDurumOlayKurali.OlayTuru"/>) ama böyle bir yol yoktur: sevk kilidi açma sevk öncesi Kapandı'ya döner,
    /// saha aktarımını geri alma (<c>SahaAktarimiGeriAlCommand</c>) sevk edilmiş ya da sevkiyat düzeltmesindeki sandığı 409
    /// ile reddeder ve yalnız sevk edilmemiş sandığı Boş'a çeker (Kapandı'dan ise Açıldı yazılır; içeriği silindiği için
    /// maddeler ayrıca içerik değişikliğiyle de düşer).
    /// </para>
    /// </summary>
    public static class SandikKaliteMaddeKurali
    {
        public const string GecersizMaddeMesaji = "Geçerli bir kontrol maddesi seçin.";
        public const string MaddeBulunamadiMesaji = "Kontrol maddesi bulunamadı.";
        /// <summary>Listeden kaldırılmış (pasif) maddeye yeni işaret konmaz, işareti de buradan kaldırılmaz (sayılmaz).</summary>
        public const string PasifMaddeMesaji = "Bu kontrol maddesi listeden kaldırılmış; ekranı yenileyip tekrar deneyin.";
        public const string SonMaddeKapaliDegilMesaji = "Son kontrol maddesi sandık kapandıktan sonra işaretlenebilir.";
        public const string SevkliSandikMesaji = "Sevk edilmiş sandıkta kontrol maddesi işaretlenemez.";

        /// <summary>
        /// İşaretleme komutunun eşzamanlılık reddi (409): aynı maddenin açık kaydı benzersiz indekse takıldı ya da
        /// PostgreSQL serileştirme hatası verdi (eşzamanlı işaret, onay ya da malzeme değişikliği).
        /// </summary>
        public const string EszamanliDegisiklikMesaji =
            "Sandığın kontrol maddeleri bu sırada başka bir kullanıcı tarafından değiştirildi; ekranı yenileyip tekrar deneyin.";

        /// <summary>
        /// Madde geçerli mi: kayıt açık ve
        /// <list type="bullet">
        /// <item>madde sandık kapalıyken işaretlendiyse (kapanma tarihi dolu) sandık Kapandı/Sevk edildi ve kapanma tarihi
        /// aynı (<see cref="SandikKaliteOnayKurali.GecerliMi(bool, DateTime?, int, DateTime?)"/> ile aynı mantık);</item>
        /// <item>açıkken işaretlendiyse (kapanma tarihi boş) işaretten sonra sandığın "Açıldı" olayı yok.</item>
        /// </list>
        /// </summary>
        /// <param name="sandikSonAcilmaTarihi">Sandığın en son "Açıldı" olayının tarihi; olay yoksa boş.</param>
        public static bool GecerliMi(bool kayitAcik, DateTime? maddeKapanmaTarihi, DateTime isaretTarihi, int sandikDurumId,
            DateTime? sandikKapanmaTarihi, DateTime? sandikSonAcilmaTarihi) =>
            kayitAcik &&
            (maddeKapanmaTarihi is not null
                ? SandikKaliteOnayKurali.GecerliMi(kayitAcik: true, maddeKapanmaTarihi, sandikDurumId, sandikKapanmaTarihi)
                : sandikSonAcilmaTarihi is null || sandikSonAcilmaTarihi <= isaretTarihi);

        /// <inheritdoc cref="GecerliMi(bool, DateTime?, DateTime, int, DateTime?, DateTime?)"/>
        public static bool GecerliMi(SandikKaliteKontrolMaddesi madde, int sandikDurumId, DateTime? sandikKapanmaTarihi,
            DateTime? sandikSonAcilmaTarihi) =>
            GecerliMi(madde.KaldirmaTarihi is null, madde.KapanmaTarihi, madde.IsaretTarihi, sandikDurumId, sandikKapanmaTarihi,
                sandikSonAcilmaTarihi);

        /// <inheritdoc cref="GecerliMi(bool, DateTime?, DateTime, int, DateTime?, DateTime?)"/>
        public static bool GecerliMi(SandikKaliteKontrolMaddesi madde, Sandik sandik, DateTime? sandikSonAcilmaTarihi) =>
            GecerliMi(madde, sandik.DurumId, sandik.KapanmaTarihi, sandikSonAcilmaTarihi);

        /// <summary>
        /// Kontrol tamam mı: en az bir aktif madde var ve hepsi geçerli işaretli. Onay yazımı ve "x/N" sayacı aynı kuralı
        /// kullanır.
        /// </summary>
        /// <param name="gecerliAktifSayisi">Geçerli işaretli AKTİF madde sayısı (pasif tanımın işareti sayılmaz).</param>
        /// <param name="aktifMaddeSayisi">Aktif madde tanımı sayısı.</param>
        public static bool TamamlandiMi(int gecerliAktifSayisi, int aktifMaddeSayisi) =>
            aktifMaddeSayisi > 0 && gecerliAktifSayisi >= aktifMaddeSayisi;

        /// <summary>
        /// Geçerli işareti olmayan aktif maddeyi işaretlemenin reddi: sevk edilmiş sandığa yeni işaret konmaz; işaret bütün
        /// aktif maddeleri tamamlayacaksa sandık Kapandı olmalıdır (onay yalnız Kapandı sandığa verilir).
        /// </summary>
        /// <param name="digerGecerliAktifSayisi">Bu madde dışındaki geçerli işaretli aktif madde sayısı.</param>
        /// <param name="aktifMaddeSayisi">Aktif madde tanımı sayısı.</param>
        public static string? IsaretlemeHatasi(int sandikDurumId, int digerGecerliAktifSayisi, int aktifMaddeSayisi)
        {
            if (sandikDurumId == (int)SandikDurum.Sevkedildi)
                return SevkliSandikMesaji;
            return TamamlandiMi(digerGecerliAktifSayisi + 1, aktifMaddeSayisi) && sandikDurumId != (int)SandikDurum.Kapandi
                ? SonMaddeKapaliDegilMesaji
                : null;
        }

        /// <summary>
        /// İşaret kaldırma gerekçesi: sandığın geçerli kalite onayı varsa işaret kaldırmak onayı kaldırmaktır, gerekçe
        /// zorunludur (<see cref="SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi"/>); yoksa isteğe bağlıdır ama sınırı aşmaz.
        /// </summary>
        public static string? KaldirmaGerekcesiHatasi(string? gerekce, bool onayKalkacak) =>
            onayKalkacak ? SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(gerekce) : GerekceUzunlukHatasi(gerekce);

        /// <summary>İsteğe bağlı gerekçe kırpıldıktan sonra en fazla 500 karakterdir.</summary>
        public static string? GerekceUzunlukHatasi(string? gerekce) =>
            SandikKaliteOnayKurali.GerekceNormalize(gerekce)?.Length > SandikKaliteOnayKurali.GerekceEnFazlaUzunluk
                ? SandikKaliteOnayKurali.GerekceUzunMesaji
                : null;

        /// <summary>
        /// Açık kaydı kapatır: kaldıran, tarih ve tür yazılır; gerekçe yalnız elle kaldırmada (kırpılmış) saklanır. Kayıt
        /// silinmez.
        /// </summary>
        public static void Kapat(SandikKaliteKontrolMaddesi madde, SandikKaliteOnayKaldirmaTuru tur, int? kullaniciId,
            DateTime tarih, string? gerekce = null)
        {
            madde.KaldirmaTarihi = tarih;
            madde.KaldirmaTuruId = (int)tur;
            madde.KaldiranKullaniciId = kullaniciId;
            madde.KaldirmaGerekcesi = tur == SandikKaliteOnayKaldirmaTuru.ElleKaldirildi
                ? SandikKaliteOnayKurali.GerekceNormalize(gerekce)
                : null;
        }
    }
}
