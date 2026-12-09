namespace _3K.Infrastructure.Services;

/// <summary>
/// Geçmiş doldurmanın (Y-20) süreç genelindeki tek çalışma sınırı; DI'da tekil (singleton) kayıtlıdır. Tarama yüzlerce
/// dosya açar, uygulama tek transaction'da yüzlerce proje yazar: iki istek aynı anda koşarsa sunucu boşuna meşgul olur ve
/// Serializable yazmalar birbirini 409 ile düşürür. İkinci istek beklemez, hemen 409 alır. Önbellekten sayfalama bu
/// sınırı kullanmaz.
/// </summary>
internal sealed class ProjeMuduruGecmisDoldurmaKilidi
{
    private readonly SemaphoreSlim semafor = new(1, 1);

    /// <summary>Sınır boşsa alır ve <c>true</c> döner; doluysa beklemeden <c>false</c>.</summary>
    internal Task<bool> AlAsync() => semafor.WaitAsync(0);

    internal void Birak() => semafor.Release();
}
