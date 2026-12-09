namespace _3K.Core.Enums
{
    /// <summary>
    /// Günlük Sandık Takibi ekranının listeleri (C-22). API sözleşmesi sayıdır, sayılar değiştirilmez.
    /// </summary>
    public enum GunlukSandikListesi
    {
        /// <summary>Seçilen gün Kapandı olayı alan sandıklar (sandık başına tek satır, günün son kapanışı).</summary>
        Kapanan = 1,

        /// <summary>Seçilen gün kalite onayı verilen sandıklar (sonradan kaldırılan ya da düşen onay dahil).</summary>
        OnayAlan = 2,

        /// <summary>Şu an Kapandı ve geçerli kalite onayı olmayan sandıklar (seçilen günden bağımsız).</summary>
        Bekleyen = 3
    }
}
