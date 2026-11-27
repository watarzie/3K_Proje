using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>Araç ekleme ve güncellemenin ortak alanları (ekrandan geldiği hâliyle; servis normalize eder).</summary>
public sealed record AracKaydi(string Plaka, AracTipi AracTipi, string? MarkaModel, decimal? AzamiYukKg, string? Aciklama);

/// <summary>Araç tanımı (liste satırı ve kayıt yanıtı).</summary>
public sealed class AracModeli
{
    public int Id { get; init; }

    /// <summary>Normalize plaka (boşluk ve tire yok, büyük harf).</summary>
    public string Plaka { get; init; } = string.Empty;

    /// <summary>Gösterim: Türk plakası biçimindeyse "34 ABC 123", değilse normalize hâli.</summary>
    public string PlakaGosterim { get; init; } = string.Empty;

    public AracTipi AracTipi { get; init; }
    public string? MarkaModel { get; init; }
    public decimal? AzamiYukKg { get; init; }
    public string? Aciklama { get; init; }
    public bool Aktif { get; init; }

    /// <summary>Eşzamanlılık sürümü (xmin); güncelleme isteğinde aynen geri gönderilir.</summary>
    public uint Version { get; init; }
}

/// <summary>
/// Şoför tanımı (liste satırı ve kayıt yanıtı). TC kimlik numarasının kendisi hiçbir yanıtta yoktur; yalnız maskeli
/// hâli ve kayıtlı olup olmadığı döner.
/// </summary>
public sealed class SoforModeli
{
    public int Id { get; init; }
    public string AdSoyad { get; init; } = string.Empty;

    /// <summary>"*********46" ya da kimlik kayıtlı değilse <c>null</c>.</summary>
    public string? TcKimlikNoMaskeli { get; init; }

    public bool KimlikVar { get; init; }
    public string? Aciklama { get; init; }
    public bool Aktif { get; init; }

    /// <summary>Eşzamanlılık sürümü (xmin); güncelleme ve kimlik silme isteğinde aynen geri gönderilir.</summary>
    public uint Version { get; init; }
}
