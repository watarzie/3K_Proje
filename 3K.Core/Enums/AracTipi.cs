namespace _3K.Core.Enums
{
    /// <summary>
    /// Şirketin kendi aracının tipi (<c>Araclar.AracTipi</c>). Sayılar API sözleşmesidir ve veritabanındaki değer
    /// kısıtıyla (1–4) aynıdır; değiştirilmez.
    /// </summary>
    public enum AracTipi
    {
        Kamyon = 1,
        Kamyonet = 2,
        Cekici = 3,
        Diger = 4
    }
}
