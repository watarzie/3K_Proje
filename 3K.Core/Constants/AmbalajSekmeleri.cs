namespace _3K.Core.Constants;

/// <summary>
/// Ambalaj yetkisi sekme düzeyindedir (<see cref="YetkiKodlari.Ambalaj"/>): sekmenin R izni sekmedeki bütün verileri,
/// W izni sekmedeki bütün işlemleri açar. Birden çok sekmede açılan ortak işlemler aşağıdaki kümelerden herhangi birinin
/// izniyle yapılır (Finans'taki <see cref="FinansSekmeleri"/> gibi).
/// </summary>
public static class AmbalajSekmeleri
{
    /// <summary>
    /// Üretim ve Özel Sandıklar: kayıt geçmişi, proje sandık seçenekleri, ilave sandık adayları ve talep eden kullanıcılar
    /// (özel sandık formu ve üretim planı ortak kullanır).
    /// </summary>
    public static readonly IReadOnlyList<string> UretimVeOzelSandik =
    [
        YetkiKodlari.Ambalaj.SekmeUretim,
        YetkiKodlari.Ambalaj.SekmeOzelSandik
    ];

    /// <summary>
    /// İç sandık tipi listesi: tip yönetimi (İç Sandık sekmesi) ile üretim planı ve özel sandık formundaki tip seçimi.
    /// </summary>
    public static readonly IReadOnlyList<string> IcSandikTipleri =
    [
        YetkiKodlari.Ambalaj.SekmeIcSandik,
        YetkiKodlari.Ambalaj.SekmeUretim,
        YetkiKodlari.Ambalaj.SekmeOzelSandik
    ];

    /// <summary>
    /// İç sandık tipi ekleme, güncelleme, pasife alma ve silme: İç Sandık sekmesi ile üretim planı penceresindeki
    /// "Tip kaydet"/sil. Eski tek kayıt düzenleme/silme kodu ikisini birlikte açtığı için hiçbir rol izin kaybetmesin.
    /// </summary>
    public static readonly IReadOnlyList<string> IcSandikTipiYazma =
    [
        YetkiKodlari.Ambalaj.SekmeIcSandik,
        YetkiKodlari.Ambalaj.SekmeUretim
    ];

    /// <summary>Özel sandık türü raporu (PDF): Raporlar sekmesi ve Özel Sandıklar sekmesindeki rapor düğmesi.</summary>
    public static readonly IReadOnlyList<string> OzelSandikRaporu =
    [
        YetkiKodlari.Ambalaj.SekmeRaporlar,
        YetkiKodlari.Ambalaj.SekmeOzelSandik
    ];

    /// <summary>
    /// Gerçekleşen üretim raporu ve dosyası: Raporlar sekmesi ile üretim planı ve özel sandık içindeki yaşam döngüsü
    /// bileşeni.
    /// </summary>
    public static readonly IReadOnlyList<string> GerceklesenRapor =
    [
        YetkiKodlari.Ambalaj.SekmeRaporlar,
        YetkiKodlari.Ambalaj.SekmeUretim,
        YetkiKodlari.Ambalaj.SekmeOzelSandik
    ];
}
