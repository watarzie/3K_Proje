namespace _3K.Core.Models;

/// <summary>Proje listesinin müdür süzgeci seçeneği: kapsamdaki projelerde müdür olan kullanıcı (Madde 2, Y-19).</summary>
public sealed class ProjeMuduruSecenegi
{
    public int Id { get; init; }
    public string AdSoyad { get; init; } = string.Empty;
}

/// <summary>Elle atama penceresinde seçilebilen kullanıcı (Y-19).</summary>
public sealed class ProjeMuduruAdayi
{
    public int Id { get; init; }
    public string AdSoyad { get; init; } = string.Empty;

    /// <summary>Kullanıcının rolünün adı (aynı adlı iki kişiyi ayırt etmeye yardım eder).</summary>
    public string RolAdi { get; init; } = string.Empty;
}

/// <summary>Projeye elle müdür atamasının sonucu.</summary>
public sealed class ProjeMuduruAtamaSonucu
{
    public int ProjeId { get; init; }

    /// <summary>Projenin güncel müdürü; kaldırıldıysa boş.</summary>
    public int? KullaniciId { get; init; }

    /// <summary>Güncel müdürün adı soyadı; kaldırıldıysa boş.</summary>
    public string? KullaniciAdSoyad { get; init; }

    /// <summary>
    /// Projenin çekideki ham adı atanan kullanıcıya bağlanarak hatırlandı (sonraki çekilerde bu yazılış doğrudan eşleşir).
    /// Ham ad yoksa ya da müdür kaldırıldıysa <c>false</c>.
    /// </summary>
    public bool YazilisHatirlandi { get; init; }
}

/// <summary>Proje müdürü atama uçlarının kullanıcı mesajları ve sınırları (Y-19).</summary>
public static class ProjeMuduruKurali
{
    public const string ProjeBulunamadiMesaji = "Proje bulunamadı.";
    public const string KullaniciBulunamadiMesaji = "Kullanıcı bulunamadı.";

    /// <summary>Aday aramasının en fazla uzunluğu.</summary>
    public const int AramaEnFazla = 100;

    /// <summary>Aday listesinin en fazla satırı (AdSoyad sırasıyla ilk N).</summary>
    public const int AdayEnFazla = 50;

    public static readonly string AramaMesaji = $"Arama en fazla {AramaEnFazla} karakter olabilir.";
}
