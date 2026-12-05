namespace _3K.Core.Enums
{
    /// <summary>
    /// Çeki yüklemesinde projenin müdür atamasına ne olduğu (Madde 2, K-065). Sayılar API sözleşmesidir; değiştirilmez.
    /// </summary>
    public enum ProjeMuduruDurumu
    {
        /// <summary>Müdür okunmadı: yedek çeki yüklemesi (S-28) ya da durum bildirmeyen yükleme.</summary>
        Yok = 0,

        /// <summary>Çekideki ad tek bir kullanıcıyla eşleşti ve proje bu kullanıcıya atandı.</summary>
        Atandi = 1,

        /// <summary>Çekideki ad hiçbir kullanıcıyla eşleşmedi; proje müdürsüz yüklendi, ad iz olarak saklandı.</summary>
        KullaniciBulunamadi = 2,

        /// <summary>Çekide geçerli bir proje müdürü yok; proje müdürsüz yüklendi (hata değildir).</summary>
        CekideYok = 3,

        /// <summary>Bağlanılan projenin zaten bir müdürü vardı; çekideki ad onu değiştirmedi.</summary>
        MevcutKorundu = 4,

        /// <summary>Çekideki ad birden çok kullanıcının adıyla eşleşti; atama yapılmadı, ad iz olarak saklandı.</summary>
        BirdenCokKullanici = 5
    }

    /// <summary>
    /// Çekideki adın kullanıcıyla nasıl eşleştiği (Madde 2; geçmiş doldurma satırı). Sayılar API sözleşmesidir.
    /// </summary>
    public enum ProjeMuduruEslesmeTuru
    {
        /// <summary>Ad, tek bir kullanıcının <c>AdSoyad</c>'ıyla aynı anahtara iniyor.</summary>
        AdSoyad = 1,

        /// <summary>Ad, elle atamada hatırlanan bir yazılışla (<c>ProjeMuduruYazilislari</c>) eşleşti.</summary>
        HatirlananYazilis = 2,

        /// <summary>Saha projesi tek kaynak normal projesinin müdürünü devralır (S-28).</summary>
        KaynakProje = 3
    }
}
