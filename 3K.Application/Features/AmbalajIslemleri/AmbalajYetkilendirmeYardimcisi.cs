using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Constants;

namespace _3K.Application.Features.AmbalajIslemleri;

/// <summary>
/// Ambalaj'da kayda bağlı izin denetimleri. Sekme izinleri pipeline'da (<see cref="Commands.AmbalajCommand{T}"/>,
/// <see cref="Queries.AmbalajQuery{T}"/>), kritik işlem izni <see cref="AmbalajKritikIslemDenetimi"/> içinde denetlenir.
/// Alan maskesi ve durum görünürlüğü izni yoktur: sekmeyi görebilen bütün alanları ve durumları görür.
/// </summary>
internal static class AmbalajYetkilendirmeYardimcisi
{
    public static bool KaynakliKayitMi(AmbalajUretimKaydi kayit) => kayit.KaynakKayitId.HasValue;

    public static async Task<bool> YetkiliMiAsync(
        IRolService rolService,
        ICurrentUserService currentUserService,
        string menuKodu,
        CancellationToken cancellationToken,
        YetkiTipi yetkiTipi = YetkiTipi.W)
    {
        var userId = currentUserService.IslemKullaniciId;
        return userId.HasValue && await rolService.HasUserPermissionAsync(
            userId.Value, menuKodu, yetkiTipi, cancellationToken);
    }

    /// <summary>
    /// Kaynak modülden gelen (kaynaklı) kayda müdahale Üretim sekmesinin W iznindedir; özel sandık işleminde de bu izin
    /// ayrıca aranır. Kaynaksız kayıt için izin gerekmez.
    /// </summary>
    public static async Task<bool> KaynakMudahalesineYetkiliMiAsync(
        AmbalajUretimKaydi kayit,
        IRolService rolService,
        ICurrentUserService currentUserService,
        CancellationToken cancellationToken) =>
        !KaynakliKayitMi(kayit) || await YetkiliMiAsync(
            rolService,
            currentUserService,
            YetkiKodlari.Ambalaj.SekmeUretim,
            cancellationToken);

    /// <summary>
    /// Birden çok sekmeden açılan sorguların satır süzgeci: proje (plan) kayıtları Üretim sekmesinin, özel sandıklar
    /// (<see cref="AmbalajUretimKaydi.BagimsizKayitMi"/>) Özel Sandıklar sekmesinin verisidir. Sorgunun sekme kümesindeki
    /// herhangi bir izin pipeline'ı geçirir; bu süzgeç kullanıcının yalnız R'si olan sekmenin kayıtlarını görmesini sağlar.
    /// <paramref name="raporlarHepsiniGorur"/> verilirse Raporlar sekmesi R'si her iki türü açar (raporlar bütün kayıtları
    /// kapsar). İzinler istek başına bir kez değerlendirilir.
    /// </summary>
    public static async Task<AmbalajKayitGorunurlugu> KayitGorunurluguAsync(
        IRolService rolService,
        ICurrentUserService currentUserService,
        bool raporlarHepsiniGorur,
        CancellationToken cancellationToken)
    {
        if (raporlarHepsiniGorur && await YetkiliMiAsync(
                rolService, currentUserService, YetkiKodlari.Ambalaj.SekmeRaporlar, cancellationToken, YetkiTipi.R))
            return new AmbalajKayitGorunurlugu(true, true);
        var uretim = await YetkiliMiAsync(
            rolService, currentUserService, YetkiKodlari.Ambalaj.SekmeUretim, cancellationToken, YetkiTipi.R);
        var ozelSandik = await YetkiliMiAsync(
            rolService, currentUserService, YetkiKodlari.Ambalaj.SekmeOzelSandik, cancellationToken, YetkiTipi.R);
        return new AmbalajKayitGorunurlugu(uretim, ozelSandik);
    }
}

/// <summary>Kullanıcının görebildiği Ambalaj kayıt türleri: proje (plan) kayıtları ve özel (bağımsız) sandıklar.</summary>
internal readonly record struct AmbalajKayitGorunurlugu(bool ProjeKayitlari, bool OzelSandiklar)
{
    /// <summary>Her iki tür de görünür: satır süzgeci gerekmez.</summary>
    public bool Hepsi => ProjeKayitlari && OzelSandiklar;

    /// <summary>Kayıt sorgusunu görünür türlere süzer (veritabanında çalışır); hiçbir tür görünmüyorsa boş döner.</summary>
    public IQueryable<AmbalajUretimKaydi> Suz(IQueryable<AmbalajUretimKaydi> kayitlar)
    {
        if (Hepsi) return kayitlar;
        bool ozel = OzelSandiklar, proje = ProjeKayitlari;
        return kayitlar.Where(k => (k.BagimsizKayitMi && ozel) || (!k.BagimsizKayitMi && proje));
    }
}
