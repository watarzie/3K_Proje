using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>
/// Proje müdürü = sistem kullanıcısı (Madde 2, Y-19): çekideki adın kullanıcıyla eşleşmesi, projeye elle atama ve proje
/// listesi/atama penceresi seçenekleri. Retler <see cref="Exceptions.KayitBulunamadiException"/> (404) ile bildirilir.
/// </summary>
public interface IProjeMuduruService
{
    /// <summary>
    /// Eşleşme kuralını (<see cref="ProjeMuduruEslesmeKurali"/>) güncel hatırlanan yazılışlar ve kullanıcılarla kurar.
    /// Çağıran aynı örneği bir istek boyunca birden çok ad için kullanabilir (geçmiş doldurma).
    /// </summary>
    Task<ProjeMuduruEslesmeKurali> EslesmeKuraliAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Projeye müdür atar ya da (<paramref name="kullaniciId"/> boş) kaldırır. Atamada projenin çekideki ham adı varsa
    /// yazılış → kullanıcı kaydı eklenir ya da güncellenir; kaldırmada o yazılış kaydı bu projenin eski müdürünü
    /// gösteriyorsa silinir. Değişiklik varsa hareket geçmişine <paramref name="aktorKullaniciId"/> ile yazılır. Sevk
    /// edilmiş projede de çalışır (kilit yalnız müdür alanı için açıktır, L-03). Proje ya da kullanıcı yoksa 404.
    /// </summary>
    Task<ProjeMuduruAtamaSonucu> ProjeyeAtaAsync(
        int projeId, int? kullaniciId, int aktorKullaniciId, CancellationToken cancellationToken);

    /// <summary>
    /// Proje listesi süzgeci: proje listesiyle aynı tip (<paramref name="projeTipiId"/>), sevk (<paramref name="isSevkEdilen"/>)
    /// ve görünürlük (<paramref name="kapsam"/>) koşulundaki projelerde müdür olan kullanıcılar, adı soyadı sırasıyla
    /// (kapsamı sınırlı kullanıcıda en fazla kendisi).
    /// </summary>
    Task<IReadOnlyList<ProjeMuduruSecenegi>> SecenekleriAsync(
        int? projeTipiId, bool? isSevkEdilen, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken);

    /// <summary>
    /// Atama penceresi adayları: bütün kullanıcılar adı soyadı sırasıyla, en fazla <see cref="ProjeMuduruKurali.AdayEnFazla"/>
    /// satır; <paramref name="arama"/> verilirse adı soyadında (Türkçe karakter ve büyük/küçük harf duyarsız) geçenler.
    /// </summary>
    Task<IReadOnlyList<ProjeMuduruAdayi>> AdaylariAsync(string? arama, CancellationToken cancellationToken);
}
