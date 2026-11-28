namespace _3K.Core.Enums
{
    /// <summary>
    /// Grid seferinin durumu (<c>GridSeferleri.Durum</c>). Sayılar API sözleşmesidir ve veritabanındaki değer kısıtıyla
    /// (1–3) aynıdır; değiştirilmez.
    /// </summary>
    public enum GridSeferDurum
    {
        /// <summary>Araç yükleniyor: sevk eklenebilir, sefer düzenlenebilir ya da iptal edilebilir.</summary>
        Yukleniyor = 1,

        /// <summary>Araç yola çıktı: yeni sevk eklenmez; geri alınmaz.</summary>
        Yolda = 2,

        /// <summary>Sefer iptal edildi (yalnız etkin kaydı yokken).</summary>
        Iptal = 3
    }

    /// <summary>
    /// Grid sevk kaydının durumu (<c>GridSevkKayitlari.Durum</c>). Kayıt Grid/3K sayaçlarının girdisi değildir; durum
    /// satırın aktif parti alanlarından türetilir. Sayılar API sözleşmesidir (veritabanı kısıtı 1–5).
    /// </summary>
    public enum GridSevkKaydiDurum
    {
        Yolda = 1,
        TeslimAlindi = 2,
        EksikTeslim = 3,
        TeslimAlinmadi = 4,

        /// <summary>Sevk geri alındı (miktar azaltıldı ya da parti temizlendi); sefer toplamlarına girmez.</summary>
        GeriAlindi = 5
    }

    /// <summary>
    /// Grid sevk partisinin türü (<c>GridSevkKayitlari.PartiTuru</c>): sevk komutunun devam kararından gelir; sevk
    /// komutu dışındaki yolda ilk partide <see cref="IlkSevk"/>, sonrakilerde <see cref="Bilinmiyor"/>. Sayılar API
    /// sözleşmesidir (veritabanı kısıtı 1–6).
    /// </summary>
    public enum GridSevkPartiTuru
    {
        IlkSevk = 1,
        ParcaliDevam = 2,
        EksikTamamlama = 3,
        YenidenSevk = 4,
        TransferTelafi = 5,
        Bilinmiyor = 6
    }
}
