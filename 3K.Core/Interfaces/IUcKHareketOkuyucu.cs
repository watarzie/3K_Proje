using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>
/// 3K Sahası görünümünün hareket okumaları (salt okunur). Canlı ve arşiv hareket tablolarını birlikte okur; karşılama
/// tarihi ve personeli (kim karşıladı) ayrıca saklanmadığı için buradan gelir.
/// </summary>
public interface IUcKHareketOkuyucu
{
    /// <summary>
    /// Süzgece uyan hareketler (yeniden eskiye, sayfalı) ve süzgecin personel özeti; yalnız <paramref name="kapsam"/>
    /// içindeki projelerin hareketleri (Y-21; toplam ve özet de bu kümeden).
    /// </summary>
    Task<UcKHareketSayfasi> KarsilamaHareketleriAsync(
        UcKHareketFiltresi filtre, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default);

    /// <summary>Verilen çeki satırlarının en son karşılama kaydı; kaydı olmayan satır sözlükte yoktur.</summary>
    Task<IReadOnlyDictionary<int, UcKSonKarsilama>> SonKarsilamalariAsync(
        IReadOnlyCollection<int> cekiSatiriIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Her çeki satırının en son karşılama tarihi (canlı ∪ arşiv, referans kimliğine göre gruplu) olarak birleştirilebilir
    /// sorgu; çalıştırılmaz. Aynı bağlamdaki çeki satırı sorgusuna sol birleştirmeyle eklenir (sıralama ve tarih süzgeci
    /// SQL'de yapılır). Tanım <see cref="SonKarsilamalariAsync"/> ile aynıdır.
    /// </summary>
    IQueryable<UcKSonKarsilamaTarihi> SonKarsilamaTarihleri();

    /// <summary>
    /// Aralıktaki karşılama kaydı sayısı (bitiş hariç; eski toplu kayıt sayılmaz); yalnız <paramref name="kapsam"/> içindeki
    /// projelerin.
    /// </summary>
    Task<int> KarsilamaSayisiAsync(
        DateTime baslangicDahil, DateTime bitisHaric, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default);
}
