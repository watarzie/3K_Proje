using _3K.Core.Enums;

namespace _3K.Core.Entities;

/// <summary>
/// Şirketin kendi aracı (Grid Nakliye tanımı). Plaka normalize saklanır ve benzersizdir (boşluk ve tire yok, büyük
/// harf; bkz. <see cref="Models.AracPlakaKurali"/>). Kayıt silinmez, pasife alınır.
/// </summary>
public class Arac : BaseEntity
{
    public string Plaka { get; set; } = string.Empty;
    public AracTipi AracTipi { get; set; }
    public string? MarkaModel { get; set; }

    /// <summary>Azami yük (kg); bilinmiyorsa boş.</summary>
    public decimal? AzamiYukKg { get; set; }

    public string? Aciklama { get; set; }
    public bool Aktif { get; set; } = true;

    /// <summary>PostgreSQL xmin ile iyimser eşzamanlılık: ekranın okuduğu sürümden sonra değişen kayıt güncellenmez (409).</summary>
    public uint Version { get; set; }
}

/// <summary>
/// Şirketin şoförü (Grid Nakliye tanımı). Sistem kullanıcısı değildir; <c>Kullanicilar</c> ile bağı yoktur. TC kimlik
/// numarası kişisel veridir: yalnız şifreli saklanır (<see cref="TcKimlikNoSifreli"/>), ekranda maske için son iki hane
/// ayrıca tutulur. Kayıt silinmez, pasife alınır; pasif şoförün kimlik bilgisi silinebilir.
/// </summary>
public class Sofor : BaseEntity
{
    public string AdSoyad { get; set; } = string.Empty;

    /// <summary>Şifreli TC kimlik numarası (<see cref="Interfaces.ISoforKimlikKoruyucu"/>); düz metin hiçbir kolonda yoktur.</summary>
    public string? TcKimlikNoSifreli { get; set; }

    /// <summary>TC kimlik numarasının son iki hanesi (maskeli gösterim için); şifreli değerle birlikte dolar ve boşalır.</summary>
    public string? TcKimlikNoSonIki { get; set; }

    public string? Aciklama { get; set; }
    public bool Aktif { get; set; } = true;

    /// <summary>PostgreSQL xmin ile iyimser eşzamanlılık: ekranın okuduğu sürümden sonra değişen kayıt güncellenmez (409).</summary>
    public uint Version { get; set; }
}
