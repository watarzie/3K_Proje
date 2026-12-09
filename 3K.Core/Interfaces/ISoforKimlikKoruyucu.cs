namespace _3K.Core.Interfaces;

/// <summary>
/// Şoförün TC kimlik numarasını saklamadan önce şifreler ve karşılaştırma için çözer. Şifreleme belirlenimci değildir:
/// aynı numara her seferinde farklı metin üretir, bu yüzden eşitlik şifreli metinle değil çözülmüş değerle aranır.
/// Düz metin yalnız bellekte tutulur; kolona, loga, yanıta ya da istisna mesajına yazılmaz.
/// </summary>
public interface ISoforKimlikKoruyucu
{
    string Sifrele(string tcKimlikNo);

    /// <summary>Çözülmüş numara; değer çözülemiyorsa (anahtar halkası değişmiş ya da metin bozuk) <c>null</c>.</summary>
    string? Coz(string sifreliDeger);
}
