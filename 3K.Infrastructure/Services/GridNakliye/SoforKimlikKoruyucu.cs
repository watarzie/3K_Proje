using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using _3K.Core.Interfaces;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// Şoförün TC kimlik numarasını ASP.NET Core Data Protection ile şifreler. Anahtar halkası 2FA ile ortaktır
/// (<c>TwoFactor:DataProtectionKeysPath</c>); amaç metni ayrıdır, böylece başka amaçla şifrelenmiş değer burada çözülmez.
/// Halka kaybolursa saklanan numaralar çözülemez: şoförün numarası yeniden girilir.
/// </summary>
internal sealed class SoforKimlikKoruyucu(IDataProtectionProvider saglayici) : ISoforKimlikKoruyucu
{
    /// <summary>Sürüm eki amaç metninin parçasıdır; değişirse eski değerler çözülemez.</summary>
    public const string Amac = "3K.Sofor.TcKimlikNo.v1";

    private readonly IDataProtector _koruyucu = saglayici.CreateProtector(Amac);

    public string Sifrele(string tcKimlikNo) => _koruyucu.Protect(tcKimlikNo);

    public string? Coz(string sifreliDeger)
    {
        try
        {
            return _koruyucu.Unprotect(sifreliDeger);
        }
        catch (CryptographicException)
        {
            // Sözleşme gereği "çözülemedi" null'dır: karşılaştırma bu kaydı atlar, istek çökmez. Çağıran atlanan kayıt
            // sayısını loglar; değer ya da istisna ayrıntısı loga yazılmaz.
            return null;
        }
    }
}
