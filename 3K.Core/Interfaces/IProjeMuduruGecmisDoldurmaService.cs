using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>
/// Müdürü olmayan geçmiş projelere proje müdürü doldurma (Madde 2 Faz 4, Y-20). Önizleme veri değiştirmez; uygulama
/// önizlemenin plan özetini ister, plan yeniden hesaplanır ve özet farklıysa hiçbir şey yazılmadan 409 döner
/// (<see cref="Exceptions.IsKuraliException.Cakisma"/>).
/// </summary>
public interface IProjeMuduruGecmisDoldurmaService
{
    /// <summary>
    /// Kullanıcının önbellekteki son taramasından (<see cref="OnizleAsync"/>) sayfa döner; dosya ve veritabanı okumaz.
    /// Önbellek yoksa ya da süresi dolduysa <c>null</c> (çağıran taramaya geçer).
    /// </summary>
    ProjeMuduruDoldurmaOnizlemesi? OnbellektenOnizle(
        int kullaniciId, int? sayfa, int? boyut, ProjeMuduruDoldurmaDurumu? durum);

    /// <summary>
    /// Bütün aday kümeyi (Normal ve Saha projeleri) tarar ve planı kullanıcı başına kısa süre önbelleğe yazar; özet ve
    /// plan özeti kümenin tamamından, satırlar sayfalı döner. <paramref name="durum"/> verilirse yalnız o durumdaki
    /// satırlar sayfalanır (özet değişmez). Başka bir tarama ya da uygulama sürüyorsa 409.
    /// </summary>
    Task<ProjeMuduruDoldurmaOnizlemesi> OnizleAsync(
        int kullaniciId, int? sayfa, int? boyut, ProjeMuduruDoldurmaDurumu? durum, CancellationToken cancellationToken);

    /// <summary>
    /// Planı doğrular (önbellekte aynı özetli plan varsa yalnız işlenecek projeleri yeniden değerlendirerek, yoksa bütün
    /// kümeyi yeniden tarayarak), <paramref name="planOzeti"/> ile karşılaştırır ve atanacak projelerin ilk
    /// <paramref name="enFazlaProje"/> tanesine (proje kimliği sırasıyla) müdür atar. Yalnız müdürü hâlâ boş olan
    /// proje güncellenir; her güncelleme hareket geçmişine <paramref name="aktorKullaniciId"/> ile yazılır.
    /// </summary>
    Task<ProjeMuduruDoldurmaSonucu> UygulaAsync(
        string planOzeti, int enFazlaProje, int aktorKullaniciId, CancellationToken cancellationToken);
}
