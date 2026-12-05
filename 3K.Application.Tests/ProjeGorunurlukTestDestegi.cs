using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Testlerde sabit görünürlük kapsamı (Y-18/Y-21). <see cref="Tumu"/> davranışı değişmeyen eski akışlar içindir (bütün
/// projeleri gören kullanıcı); kapsamı sınırlı kullanıcı <see cref="Mudur"/> ile kurulur.
/// </summary>
internal sealed class SabitGorunurluk(ProjeGorunurlukKapsami kapsam) : IProjeGorunurlukService
{
    public static SabitGorunurluk Tumu { get; } = new(ProjeGorunurlukKapsami.Tumu);

    /// <summary>Yalnız müdürü <paramref name="kullaniciId"/> olan projeleri gören kapsam.</summary>
    public static SabitGorunurluk Mudur(int kullaniciId) => new(ProjeGorunurlukKapsami.Mudur(kullaniciId));

    public int Cagri { get; private set; }

    /// <summary>Son çağrıda aktarılan iptal belirteci (çağıranın belirteci taşıyıp taşımadığını sınamak için).</summary>
    public CancellationToken SonBelirtec { get; private set; }

    public Task<ProjeGorunurlukKapsami> KapsamAsync(CancellationToken cancellationToken = default)
    {
        Cagri++;
        SonBelirtec = cancellationToken;
        return Task.FromResult(kapsam);
    }
}
