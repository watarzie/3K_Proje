using _3K.Core.Entities;
using _3K.Core.Enums;

namespace _3K.Core.Models
{
    /// <summary>
    /// Sandık kalite kontrol maddeleri kuralı (C-20, C-21). İşaretin geçerliliği, tamamlanma, sonuç verme ve kaldırma
    /// retleri, uygunsuzluk açıklaması yalnız buradadır; işaretleme komutu, kalite onayı komutları, sandık listesi, düzeltmeye açma ve commit sonrası içerik
    /// düşürmesi aynı fonksiyonları kullanır. Madde listesi parametriktir (<see cref="KaliteKontrolMaddeTanimi"/>; tanım
    /// kuralları <see cref="KaliteMaddeTanimKurali"/>).
    /// <para>
    /// Bütün AKTİF maddeler geçerli Uygun iken sandık Kapandı ise kalite onayı (C-17) yazılır; pasif tanımın kaydı
    /// sayılmaz. Onay yalnız Kapandı sandığa verildiği için maddeler açık sandıkta da işaretlenebilir ama son eksik aktif
    /// maddeyi tamamlayacak Uygun sonucu ancak sandık Kapandı iken verilir; Uygun değil sonucu açık sandıkta da verilir ve
    /// sandığın kalite durumunu (<see cref="SandikKaliteDurumuKurali"/>) Düzeltme Bekliyor yapar. Tanım eklemek ya da pasifleştirmek hiçbir sandığı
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
        /// Kontrol tamam mı: en az bir aktif madde var ve hepsi geçerli Uygun. Onay yazımı ve "x/N" sayacı aynı kuralı
        /// kullanır; Uygun değil sonucu tamamlamaz (C-21).
        /// </summary>
        /// <param name="gecerliUygunAktifSayisi">Geçerli Uygun AKTİF madde sayısı (pasif tanımın kaydı sayılmaz).</param>
        /// <param name="aktifMaddeSayisi">Aktif madde tanımı sayısı.</param>
        public static bool TamamlandiMi(int gecerliUygunAktifSayisi, int aktifMaddeSayisi) =>
            aktifMaddeSayisi > 0 && gecerliUygunAktifSayisi >= aktifMaddeSayisi;

        /// <summary>
        /// Maddeye yeni sonuç vermenin reddi: sevk edilmiş sandığa yeni sonuç konmaz; Uygun sonucu bütün aktif maddeleri
        /// tamamlayacaksa sandık Kapandı olmalıdır (onay yalnız Kapandı sandığa verilir). Uygun değil hiçbir şeyi tamamlamadığı
        /// için açık sandıkta da verilebilir (S-5).
        /// </summary>
        /// <param name="digerGecerliUygunAktifSayisi">Bu madde dışındaki geçerli Uygun aktif madde sayısı.</param>
        /// <param name="aktifMaddeSayisi">Aktif madde tanımı sayısı.</param>
        public static string? IsaretlemeHatasi(int sandikDurumId, SandikKaliteMaddeSonucu sonuc, int digerGecerliUygunAktifSayisi,
            int aktifMaddeSayisi)
        {
            if (sandikDurumId == (int)SandikDurum.Sevkedildi)
                return SevkliSandikMesaji;
            return sonuc == SandikKaliteMaddeSonucu.Uygun &&
                   TamamlandiMi(digerGecerliUygunAktifSayisi + 1, aktifMaddeSayisi) &&
                   sandikDurumId != (int)SandikDurum.Kapandi
                ? SonMaddeKapaliDegilMesaji
                : null;
        }

        /// <summary>Uygunsuzluk açıklamasının en fazla uzunluğu (kırpıldıktan sonra).</summary>
        public const int UygunsuzlukAciklamasiEnFazla = 500;

        public const string GecersizSonucMesaji = "Geçerli bir kontrol sonucu seçin.";
        public const string UygunsuzlukAciklamasiBosMesaji = "Uygun değil seçilen madde için uygunsuzluk açıklaması yazın.";
        public const string UygunsuzlukAciklamasiUzunMesaji = "Uygunsuzluk açıklaması en fazla 500 karakter olabilir.";
        public const string UygunsuzlukAciklamasiKontrolKarakteriMesaji =
            "Uygunsuzluk açıklaması satır sonu ve sekme dışında kontrol karakteri içeremez.";

        /// <summary>İstekteki sonuç geçerli mi: boş (sonucu kaldır), Uygun ya da Uygun değil.</summary>
        public static bool SonucGecerliMi(SandikKaliteMaddeSonucu? sonuc) =>
            sonuc is null || Enum.IsDefined(sonuc.Value);

        /// <summary>
        /// Saklanacak uygunsuzluk açıklaması: yalnız Uygun değil sonucunda, kırpılmış; boşsa yoktur. Uygun sonucunda istekteki
        /// açıklama yok sayılır.
        /// </summary>
        public static string? AciklamaNormalize(SandikKaliteMaddeSonucu? sonuc, string? aciklama)
        {
            if (sonuc != SandikKaliteMaddeSonucu.UygunDegil)
                return null;
            var temiz = aciklama?.Trim();
            return string.IsNullOrEmpty(temiz) ? null : temiz;
        }

        /// <summary>
        /// Uygun değil sonucunda açıklama zorunludur, kırpıldıktan sonra en fazla 500 karakterdir ve satır sonu/sekme dışında
        /// kontrol karakteri (NUL gibi; PostgreSQL'de 400 yerine 500 üretir) içermez. Diğer sonuçlarda açıklama yok sayılır.
        /// Doğrulayıcı ve işaretleme komutu aynı fonksiyonu kullanır.
        /// </summary>
        public static string? UygunsuzlukAciklamasiHatasi(SandikKaliteMaddeSonucu? sonuc, string? aciklama)
        {
            if (sonuc != SandikKaliteMaddeSonucu.UygunDegil)
                return null;
            var temiz = AciklamaNormalize(sonuc, aciklama);
            if (temiz is null)
                return UygunsuzlukAciklamasiBosMesaji;
            if (temiz.Length > UygunsuzlukAciklamasiEnFazla)
                return UygunsuzlukAciklamasiUzunMesaji;
            return temiz.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'))
                ? UygunsuzlukAciklamasiKontrolKarakteriMesaji
                : null;
        }

        /// <summary>
        /// Onaylı sandıkta bir madde Uygun değil yapılınca onay "elle kaldırıldı" türüyle kapanır; ayrı gerekçe sorulmaz,
        /// gerekçe uygunsuzluk açıklamasından üretilir (S-6). Onay gerekçesinin sınırına (500) kırpılır; sınır bir vekil
        /// çiftini (emoji gibi) bölüyorsa çift bütünüyle dışarıda kalır.
        /// </summary>
        public static string UygunsuzlukGerekcesi(string maddeBasligi, string aciklama)
        {
            var metin = $"Uygunsuzluk – {maddeBasligi}: {aciklama}";
            var sinir = SandikKaliteOnayKurali.GerekceEnFazlaUzunluk;
            if (metin.Length <= sinir)
                return metin;
            // Yarım kalan yüksek vekil geçersiz UTF-16 üretir; PostgreSQL'e UTF-8 yazılırken hata verir ya da bozuk karakter olur.
            var uzunluk = char.IsHighSurrogate(metin[sinir - 1]) ? sinir - 1 : sinir;
            return metin[..uzunluk];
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
