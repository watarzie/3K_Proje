namespace _3K.Core.Interfaces;

/// <summary>
/// Grid'den sandık kapatmanın (C-18) satır kilidi. Uygunluk okunmadan önce sandıktaki içeriğin bağlı olduğu çeki satırlarını
/// (kimlik sırasıyla) ve ardından sandık satırını transaction sonuna kadar kilitler. Böylece kapatma ile eşzamanlı Grid durum
/// değişikliği (ör. satırın Grid Kapandı'dan İptal'e çekilmesi) ve sandığa yeni içerik bağlanması sessizce iç içe geçemez:
/// kilitten önce commit edilmiş değişiklik Serializable kapatmayı serileştirme hatasıyla (409) durdurur, kilitten sonra gelen
/// yazar kapatma bitene kadar bekler. Danışma kilidi kullanmaz; kalite onayı kilidini (<see cref="ISandikKaliteOnayKilidi"/>)
/// almaz ve beklemez. Açık transaction gerektirir.
/// </summary>
public interface IGridSandikKapanisKilidi
{
    Task KilitleAsync(int sandikId, CancellationToken cancellationToken);
}
