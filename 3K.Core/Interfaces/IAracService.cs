using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>Şirketin kendi araç tanımları: sayfalı liste, ekleme ve güncelleme (pasife alma dahil). Silme yoktur.</summary>
public interface IAracService
{
    /// <summary>Plakaya göre sıralı sayfa; arama normalize plakada ve marka/modelde yapılır.</summary>
    Task<SayfaliSonuc<AracModeli>> ListeleAsync(string? arama, bool pasifleriGoster, int? sayfa, int? boyut, CancellationToken cancellationToken);

    /// <summary>Aynı normalize plakayla kayıt varsa 409.</summary>
    Task<AracModeli> EkleAsync(AracKaydi kayit, CancellationToken cancellationToken);

    /// <summary>Kayıt yoksa 404; <paramref name="version"/> güncel değilse ya da plaka başka araca aitse 409.</summary>
    Task<AracModeli> GuncelleAsync(int id, AracKaydi kayit, bool aktif, uint version, CancellationToken cancellationToken);
}
