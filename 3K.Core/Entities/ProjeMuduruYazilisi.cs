namespace _3K.Core.Entities;

/// <summary>
/// Hatırlanan proje müdürü yazılışı (Madde 2, K-065): çekide okunan bir adın (eşleme anahtarıyla) hangi sistem kullanıcısını
/// gösterdiği. Ekranı yoktur; projeye müdür elle atanırken projenin ham adı (<see cref="Proje.ProjeMuduru"/>) atanan
/// kullanıcıya bağlanarak yazılır, müdür kaldırılınca (yazılış o kullanıcıyı gösteriyorsa) silinir. Çeki yüklemesi ve
/// geçmiş doldurma adı önce burada arar (<see cref="Models.ProjeMuduruEslesmeKurali"/>), böylece kullanıcının
/// <c>AdSoyad</c>'ından farklı yazılan ad da (kısaltma, eski soyad) bir kez elle atandıktan sonra eşleşir. Kullanıcı
/// silinince yazılış da silinir (FK CASCADE).
/// </summary>
public class ProjeMuduruYazilisi : BaseEntity
{
    /// <summary>Eşleme anahtarı (<see cref="Models.ProjeMuduruAdKurali.Anahtar"/>); benzersizdir.</summary>
    public string AdAnahtari { get; set; } = string.Empty;

    /// <summary>Bu anahtarla son görülen yazılış (görünen ad); yalnız bilgi içindir.</summary>
    public string Ad { get; set; } = string.Empty;

    /// <summary>Yazılışın gösterdiği sistem kullanıcısı.</summary>
    public int KullaniciId { get; set; }

    /// <summary>PostgreSQL xmin ile iyimser eşzamanlılık.</summary>
    public uint Version { get; set; }

    public virtual Kullanici Kullanici { get; set; } = null!;
}
