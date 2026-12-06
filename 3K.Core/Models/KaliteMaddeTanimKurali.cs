namespace _3K.Core.Models
{
    /// <summary>
    /// Kalite kontrol maddesi tanımlarının kuralı (C-20, parametrik liste): başlık ve açıklama sınırları, aktif madde sayısı
    /// (en az 1, en fazla <see cref="EnFazlaAktifMadde"/>) ve sıralama isteğinin biçimi. Doğrulayıcılar ve tanım komutları aynı
    /// fonksiyonları kullanır; veritabanı sınırları (kolon uzunlukları) da buradaki sabitlerden gelir.
    /// </summary>
    public static class KaliteMaddeTanimKurali
    {
        public const int BaslikEnFazlaUzunluk = 200;
        public const int AciklamaEnFazlaUzunluk = 1000;
        /// <summary>Kalite penceresinde tek bakışta okunabilecek ve sandık başına işaret sayısını sınırlayan üst sınır.</summary>
        public const int EnFazlaAktifMadde = 20;

        public const string BaslikBosMesaji = "Madde başlığı zorunludur.";
        public const string BaslikUzunMesaji = "Madde başlığı en fazla 200 karakter olabilir.";
        public const string AciklamaUzunMesaji = "Madde açıklaması en fazla 1000 karakter olabilir.";
        public const string EnFazlaMesaji = "En fazla 20 aktif kontrol maddesi olabilir.";
        public const string SonMaddeMesaji = "En az bir aktif kontrol maddesi kalmalıdır.";
        public const string SiralamaMesaji =
            "Sıralama bütün aktif kontrol maddelerini birer kez içermelidir; ekranı yenileyip tekrar deneyin.";
        public const string EszamanliDegisiklikMesaji =
            "Kontrol maddeleri bu sırada başka bir kullanıcı tarafından değiştirildi; ekranı yenileyip tekrar deneyin.";

        /// <summary>Başlık kırpılarak saklanır.</summary>
        public static string BaslikNormalize(string? baslik) => baslik?.Trim() ?? string.Empty;

        /// <summary>Açıklama kırpılarak saklanır; boşsa saklanmaz.</summary>
        public static string? AciklamaNormalize(string? aciklama) =>
            string.IsNullOrWhiteSpace(aciklama) ? null : aciklama.Trim();

        /// <summary>Başlık kırpıldıktan sonra boş olamaz ve en fazla 200 karakterdir.</summary>
        public static string? BaslikHatasi(string? baslik)
        {
            var temiz = BaslikNormalize(baslik);
            if (temiz.Length == 0)
                return BaslikBosMesaji;
            return temiz.Length > BaslikEnFazlaUzunluk ? BaslikUzunMesaji : null;
        }

        /// <summary>Açıklama isteğe bağlıdır; kırpıldıktan sonra en fazla 1000 karakterdir.</summary>
        public static string? AciklamaHatasi(string? aciklama) =>
            AciklamaNormalize(aciklama)?.Length > AciklamaEnFazlaUzunluk ? AciklamaUzunMesaji : null;

        /// <summary>Yeni madde eklenebilir mi: aktif madde sayısı üst sınırda değil.</summary>
        public static string? EklemeHatasi(int aktifMaddeSayisi) =>
            aktifMaddeSayisi >= EnFazlaAktifMadde ? EnFazlaMesaji : null;

        /// <summary>Madde kaldırılabilir mi: son aktif madde kaldırılamaz (boş listeyle hiçbir sandık tamamlanamazdı).</summary>
        public static string? KaldirmaHatasi(int aktifMaddeSayisi) =>
            aktifMaddeSayisi <= 1 ? SonMaddeMesaji : null;

        /// <summary>
        /// Sıralama isteğinin biçimi (veritabanısız): boş değil, tekrar yok, üst sınırı aşmıyor. Doğrulayıcı kullanır.
        /// </summary>
        public static bool SiralamaBicimiGecerli(IReadOnlyCollection<int>? tanimIdleri) =>
            tanimIdleri is { Count: > 0 and <= EnFazlaAktifMadde } && tanimIdleri.Distinct().Count() == tanimIdleri.Count;

        /// <summary>
        /// Sıralama isteği bütün aktif tanımları tam bir kez içeriyor mu; içermiyorsa (eksik, fazla, pasif ya da olmayan
        /// kimlik, tekrar) ret mesajı. Liste arada değiştiyse kullanıcı ekranı yenilemelidir.
        /// </summary>
        public static string? SiralamaHatasi(IReadOnlyCollection<int> aktifTanimIdleri, IReadOnlyCollection<int>? istenen) =>
            SiralamaBicimiGecerli(istenen) && istenen!.Count == aktifTanimIdleri.Count && istenen.All(aktifTanimIdleri.Contains)
                ? null
                : SiralamaMesaji;
    }
}
