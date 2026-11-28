namespace _3K.Core.Enums
{
    /// <summary>
    /// Sandık kalite onayı kaydının neden kapandığı (<c>SandikKaliteOnaylari.KaldirmaTuruId</c>). Onay bilgi amaçlıdır;
    /// kayıt silinmez, kapanınca kim/ne zaman/neden iz olarak kalır.
    /// </summary>
    public enum SandikKaliteOnayKaldirmaTuru
    {
        /// <summary>Kalite personeli onayı gerekçesiyle elle kaldırdı.</summary>
        ElleKaldirildi = 1,

        /// <summary>
        /// Sandık geri açıldığı için onay zaten geçersizdi; sandık yeniden kapanıp yeni onay verilirken eski kayıt kapatıldı.
        /// </summary>
        Gecersizlesti = 2,

        /// <summary>Sandık açılmadan içeriği (ürün/miktar) değişti.</summary>
        IcerikDegisti = 3,

        /// <summary>Sevkli sandık, sevkiyat kaydı korunarak düzeltmeye açıldı.</summary>
        DuzeltmeyeAcildi = 4
    }
}
