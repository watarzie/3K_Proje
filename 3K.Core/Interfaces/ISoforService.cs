using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>
/// Şirketin şoför tanımları: sayfalı liste, ekleme, güncelleme (pasife alma dahil) ve pasif şoförün kimlik bilgisini
/// silme. TC kimlik numarası yazılır, geri okunmaz: hiçbir metot numaranın kendisini döndürmez.
/// </summary>
public interface ISoforService
{
    /// <summary>Ad soyada göre sıralı sayfa; arama yalnız ad soyadda yapılır (TC kimlik numarasıyla arama yoktur).</summary>
    Task<SayfaliSonuc<SoforModeli>> ListeleAsync(string? arama, bool pasifleriGoster, int? sayfa, int? boyut, CancellationToken cancellationToken);

    /// <summary>Aynı TC kimlik numarasıyla şoför varsa 409.</summary>
    Task<SoforModeli> EkleAsync(string adSoyad, string tcKimlikNo, string? aciklama, CancellationToken cancellationToken);

    /// <summary>
    /// <paramref name="tcKimlikNo"/> boşsa kimlik değişmez; doluysa değiştirilir. Kayıt yoksa 404; <paramref name="version"/>
    /// güncel değilse ya da numara başka şoföre aitse 409. Kimliği silinmiş şoför numara girilmeden aktif edilemez (400).
    /// </summary>
    Task<SoforModeli> GuncelleAsync(
        int id, string adSoyad, string? tcKimlikNo, string? aciklama, bool aktif, uint version, CancellationToken cancellationToken);

    /// <summary>Pasif şoförün şifreli kimlik değerini ve son iki hanesini boşaltır; şoför aktifse 409.</summary>
    Task<SoforModeli> KimlikSilAsync(int id, uint version, CancellationToken cancellationToken);
}
