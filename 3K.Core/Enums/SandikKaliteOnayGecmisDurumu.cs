namespace _3K.Core.Enums
{
    /// <summary>
    /// Kalite onayı geçmişindeki bir kaydın bugünkü durumu (<c>SandikKaliteOnayKurali.GecmisDurumu</c>). Saklanmaz; kayıttan
    /// ve sandığın şimdiki durumundan hesaplanır. API sözleşmesi sayıdır, sayılar değiştirilmez.
    /// </summary>
    public enum SandikKaliteOnayGecmisDurumu
    {
        /// <summary>Kayıt açık ve sandığın şimdiki kapanışına ait: onay geçerli.</summary>
        Gecerli = 1,

        /// <summary>Kayıt kapatıldı (elle, içerik değişince, düzeltmeye açılınca ya da yeni onayla); kim/ne zaman kayıtta.</summary>
        Kaldirildi = 2,

        /// <summary>
        /// Kayıt açık ama sandık onaydan sonra geri açıldığı (kapanma tarihi değiştiği) için onay kendiliğinden düştü.
        /// Sandık yeniden onaylanınca kayıt <see cref="SandikKaliteOnayKaldirmaTuru.Gecersizlesti"/> ile kapanır.
        /// </summary>
        Dustu = 3
    }
}
