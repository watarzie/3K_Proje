namespace _3K.Core.Enums
{
    /// <summary>
    /// Geçmiş projelere proje müdürü doldurma önizlemesinde (Y-20) projenin durumu. Sayılar API sözleşmesidir; değiştirilmez.
    /// </summary>
    public enum ProjeMuduruDoldurmaDurumu
    {
        /// <summary>Kaynaklardan biri tek bir kullanıcıyla eşleşen ad verdi; uygulamada proje bu kullanıcıya atanır.</summary>
        Atanacak = 1,

        /// <summary>Projenin müdürü zaten var; dokunulmaz.</summary>
        ZatenAtanmis = 2,

        /// <summary>Çeki dosyası kaydı yok, yol Uploads altındaki proje klasöründe değil ya da dosya diskte yok.</summary>
        DosyaYok = 3,

        /// <summary>Dosya açıldı ama "ÇEKİ LİSTESİ" sayfası, müdür etiketi ya da geçerli ad yok.</summary>
        SatirYok = 4,

        /// <summary>Dosya var ama güvenli .xlsx arşivi değil (bozuk, boyut sınırı, sıkıştırma bombası) ya da açılamadı.</summary>
        Okunamadi = 5,

        /// <summary>
        /// Saha projesi: tek bir kaynak normal projesi yok (çok kaynaklı ya da kaynağı bilinmiyor) ya da tek kaynağın müdürü
        /// yok ve bu planda da atanmıyor (S-28).
        /// </summary>
        SahaKaynagiYok = 6,

        /// <summary>Okunan ad hiçbir kullanıcıyla (hatırlanan yazılış ya da <c>AdSoyad</c>) eşleşmedi.</summary>
        KullaniciBulunamadi = 7,

        /// <summary>Okunan ad birden çok kullanıcının <c>AdSoyad</c>'ıyla eşleşti; atanmaz.</summary>
        BirdenCokKullanici = 8
    }

    /// <summary>
    /// Geçmiş doldurmada adın okunduğu kaynak (Y-20). Sayılar API sözleşmesidir; değiştirilmez.
    /// </summary>
    public enum ProjeMuduruDoldurmaKaynagi
    {
        /// <summary>Ana çeki dosyası (<c>Ceki.OrijinalDosyaYolu</c>, çeki tipi Normal).</summary>
        AnaCeki = 1,

        /// <summary>En yeni revizyon çekisinin dosyası (<c>Uploads/&lt;projeId&gt;/Revizyonlar</c>).</summary>
        Revizyon = 2,

        /// <summary>Projede kayıtlı ham ad izi (<c>Projeler.ProjeMuduru</c>).</summary>
        HamMetin = 3,

        /// <summary>Saha projesinin tek kaynak normal projesinin müdürü (S-28).</summary>
        KaynakProje = 4
    }
}
