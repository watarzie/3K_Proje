using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using _3K.Core.Entities;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// Şirketin şoför tanımları. TC kimlik numarası kişisel veridir: yalnız şifreli yazılır, geri okunup döndürülmez; yanıtta
/// yalnız maskesi vardır. Numara hiçbir log satırına, istisna mesajına ya da hata gövdesine konmaz. Kayıt silinmez,
/// pasife alınır; pasif şoförün kimlik bilgisi silinebilir. Kimliğin değiştirilmesi ve silinmesi numarasız loglanır.
/// </summary>
internal sealed class SoforService(
    AppDbContext context,
    IUnitOfWork unitOfWork,
    ISoforKimlikKoruyucu koruyucu,
    ICurrentUserService currentUser,
    ILogger<SoforService> logger) : ISoforService
{
    /// <summary>Kimlik kilidinin advisory lock alanı (ASCII "3KSF"); anahtar numaranın son iki hanesidir.</summary>
    internal const int KimlikKilidiAlani = 860574534;

    /// <summary>
    /// Kilit anahtarı: geçerli numaranın son iki hanesi (0–99). Aynı numarayı yazan iki istek aynı anahtarda sıraya girer;
    /// aday kayıtlar da aynı son iki haneyle seçildiği için kilit tam denetlenen kümeyi korur.
    /// </summary>
    internal static int KimlikKilidiAnahtari(string gecerliTc) => (gecerliTc[^2] - '0') * 10 + (gecerliTc[^1] - '0');

    public async Task<SayfaliSonuc<SoforModeli>> ListeleAsync(
        string? arama, bool pasifleriGoster, int? sayfa, int? boyut, CancellationToken cancellationToken)
    {
        var sorgu = context.Soforler.AsNoTracking();
        if (!pasifleriGoster)
            sorgu = sorgu.Where(s => s.Aktif);
        // Arama yalnız ad soyaddadır: TC kimlik numarası şifrelidir ve aranmaz.
        if (NakliyeTanimKurali.MetinNormalize(arama) is { } metin)
        {
            var desen = NakliyeTanimSorgusu.IcerenDesen(metin);
            sorgu = sorgu.Where(s => EF.Functions.ILike(s.AdSoyad, desen, "\\"));
        }

        var toplam = await sorgu.CountAsync(cancellationToken);
        var sayfaBoyutu = SayfaKurali.Boyut(boyut);
        var gecerliSayfa = SayfaKurali.Sayfa(sayfa, sayfaBoyutu, toplam);
        // Şifreli değer listeye okunmaz; yalnız var olup olmadığı ve maskenin son iki hanesi gelir.
        var soforler = await sorgu
            .OrderBy(s => s.AdSoyad).ThenBy(s => s.Id)
            .Skip(SayfaKurali.Atlanan(gecerliSayfa, sayfaBoyutu)).Take(sayfaBoyutu)
            .Select(s => new
            {
                s.Id,
                s.AdSoyad,
                s.TcKimlikNoSonIki,
                KimlikVar = s.TcKimlikNoSifreli != null,
                s.Aciklama,
                s.Aktif,
                s.Version
            })
            .ToListAsync(cancellationToken);

        return new SayfaliSonuc<SoforModeli>
        {
            Items = soforler.Select(s => new SoforModeli
            {
                Id = s.Id,
                AdSoyad = s.AdSoyad,
                TcKimlikNoMaskeli = TcKimlikNoKurali.Maske(s.TcKimlikNoSonIki),
                KimlikVar = s.KimlikVar,
                Aciklama = s.Aciklama,
                Aktif = s.Aktif,
                Version = s.Version
            }).ToList(),
            PageNumber = gecerliSayfa,
            PageSize = sayfaBoyutu,
            TotalCount = toplam
        };
    }

    public async Task<SoforModeli> EkleAsync(string adSoyad, string tcKimlikNo, string? aciklama, CancellationToken cancellationToken)
    {
        Dogrula(adSoyad, aciklama);
        var tc = TcKimlikNoKurali.Normalize(tcKimlikNo) ?? throw new IsKuraliException(TcKimlikNoKurali.ZorunluMesaji);
        if (!TcKimlikNoKurali.Gecerli(tc))
            throw new IsKuraliException(TcKimlikNoKurali.GecersizMesaji);

        return await KimlikKilidiyleAsync(tc, async () =>
        {
            await KimlikBaskaSofordeYokAsync(tc, haricSoforId: null, cancellationToken);
            var sofor = new Sofor { Aktif = true };
            Uygula(sofor, adSoyad, aciklama);
            KimligiYaz(sofor, tc);
            context.Soforler.Add(sofor);
            await KaydetAsync(cancellationToken);
            return Model(sofor);
        }, cancellationToken);
    }

    public async Task<SoforModeli> GuncelleAsync(
        int id, string adSoyad, string? tcKimlikNo, string? aciklama, bool aktif, uint version, CancellationToken cancellationToken)
    {
        Dogrula(adSoyad, aciklama);
        // Boş numara "kimlik değişmesin" demektir; dolu numara yazılmadan önce doğrulanır.
        var tc = TcKimlikNoKurali.Normalize(tcKimlikNo);
        if (tc == null)
        {
            var sofor = await YukleAsync(id, version, cancellationToken);
            // Kimliği silinmiş şoför numarasız aktif edilmez: sefere atanacak şoförün kimliği kayıtlı olmalıdır.
            if (!SoforKurali.AktifEtmeKimligiGecerli(aktif, sofor.TcKimlikNoSifreli != null, tcKimlikNo))
                throw new IsKuraliException(SoforKurali.AktifEtmekIcinKimlikMesaji);
            Uygula(sofor, adSoyad, aciklama);
            sofor.Aktif = aktif;
            await KaydetAsync(cancellationToken);
            return Model(sofor);
        }

        if (!TcKimlikNoKurali.Gecerli(tc))
            throw new IsKuraliException(TcKimlikNoKurali.GecersizMesaji);

        var kimlikDegisti = false;
        var sonuc = await KimlikKilidiyleAsync(tc, async () =>
        {
            var sofor = await YukleAsync(id, version, cancellationToken);
            await KimlikBaskaSofordeYokAsync(tc, id, cancellationToken);
            // Aynı numara yeniden gönderildiyse şifreli değer yeniden üretilmez (satır gereksiz yere değişmesin).
            var mevcut = sofor.TcKimlikNoSifreli is { } sifreli ? koruyucu.Coz(sifreli) : null;
            if (!string.Equals(mevcut, tc, StringComparison.Ordinal))
            {
                KimligiYaz(sofor, tc);
                kimlikDegisti = true;
            }

            Uygula(sofor, adSoyad, aciklama);
            sofor.Aktif = aktif;
            await KaydetAsync(cancellationToken);
            return Model(sofor);
        }, cancellationToken);

        // Commit'ten sonra yazılır: geri alınan değişikliğin izi kalmaz.
        if (kimlikDegisti)
            KimlikIziYaz(id, "değiştirildi");
        return sonuc;
    }

    public async Task<SoforModeli> KimlikSilAsync(int id, uint version, CancellationToken cancellationToken)
    {
        var sofor = await YukleAsync(id, version, cancellationToken);
        // Silme yalnız pasife alınmış şoförde yapılır: çalışan şoförün kimliği yanlışlıkla silinmesin.
        if (sofor.Aktif)
            throw IsKuraliException.Cakisma(SoforKurali.KimlikSilAktifMesaji);
        // Silinecek kimlik yoksa hiçbir şey yazılmaz (satır ve sürüm değişmez) ve iz bırakılmaz.
        if (sofor.TcKimlikNoSifreli == null)
            return Model(sofor);

        sofor.TcKimlikNoSifreli = null;
        sofor.TcKimlikNoSonIki = null;
        await KaydetAsync(cancellationToken);
        KimlikIziYaz(sofor.Id, "silindi");
        return Model(sofor);
    }

    /// <summary>
    /// Kişisel verinin değiştirilmesi ve silinmesi kalıcı iz bırakır (Warning; servis logu): hangi şoför, hangi işlem,
    /// kim. Numaranın kendisi ya da maskesi yazılmaz.
    /// </summary>
    private void KimlikIziYaz(int soforId, string islem) =>
        logger.LogWarning(
            "Şoför {SoforId} kimlik bilgisi {Islem}; işlemi yapan kullanıcı {KullaniciId}.",
            soforId, islem, currentUser.UserId);

    /// <summary>
    /// Aynı numara denetimi ile yazmayı tek transaction'da ve numaranın son iki hanesine göre alınan advisory lock altında
    /// çalıştırır. Şifreleme belirlenimci olmadığı için benzersiz indeks kurulamaz; kilit olmadan aynı anda gelen iki
    /// istek denetimi birlikte geçip aynı numarayı iki şoföre yazabilirdi. Kilit transaction bitince kendiliğinden kalkar.
    /// Yalıtım READ COMMITTED olmalıdır: kilidi bekleyen istek, bekleme bittikten sonraki okumasında öndeki isteğin
    /// commit ettiği kaydı görmelidir (daha sıkı yalıtımda anlık görüntü beklemeden önce alınırdı).
    /// </summary>
    private async Task<SoforModeli> KimlikKilidiyleAsync(string gecerliTc, Func<Task<SoforModeli>> islem, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({KimlikKilidiAlani}, {KimlikKilidiAnahtari(gecerliTc)})", cancellationToken);
        var sonuc = await islem();
        await transaction.CommitAsync(cancellationToken);
        return sonuc;
    }

    private async Task<Sofor> YukleAsync(int id, uint version, CancellationToken cancellationToken)
    {
        var sofor = await context.Soforler.SingleOrDefaultAsync(s => s.Id == id, cancellationToken)
                    ?? throw new KayitBulunamadiException(SoforKurali.BulunamadiMesaji);
        // Ekranın okuduğu sürüm güncel değilse yazılmaz; okuma ile yazma arasındaki değişikliği xmin yakalar (KaydetAsync).
        if (sofor.Version != version)
            throw IsKuraliException.Cakisma(NakliyeTanimKurali.KayitDegistiMesaji);
        return sofor;
    }

    /// <summary>Validator ile aynı Core kuralları; servis doğrudan çağrılsa da geçersiz kayıt yazılmaz.</summary>
    private static void Dogrula(string adSoyad, string? aciklama)
    {
        if (!SoforKurali.AdSoyadGecerli(adSoyad))
            throw new IsKuraliException(SoforKurali.AdSoyadMesaji);
        if (!NakliyeTanimKurali.IstegeBagliMetinGecerli(aciklama, NakliyeTanimKurali.AciklamaEnFazla))
            throw new IsKuraliException(NakliyeTanimKurali.AciklamaMesaji);
    }

    private static void Uygula(Sofor sofor, string adSoyad, string? aciklama)
    {
        sofor.AdSoyad = NakliyeTanimKurali.MetinNormalize(adSoyad)!;
        sofor.Aciklama = NakliyeTanimKurali.MetinNormalize(aciklama);
    }

    private void KimligiYaz(Sofor sofor, string tc)
    {
        sofor.TcKimlikNoSifreli = koruyucu.Sifrele(tc);
        sofor.TcKimlikNoSonIki = TcKimlikNoKurali.SonIki(tc);
    }

    /// <summary>
    /// Aynı numara başka şoförde (pasif olsa da) kayıtlıysa 409. Şifreleme belirlenimci olmadığı için şifreli metinler
    /// karşılaştırılamaz: son iki hanesi tutan kayıtlar çözülüp bellekte karşılaştırılır. Çözülemeyen kayıt atlanır
    /// (anahtar halkası değişmiş olabilir) ve istek sürer; atlanan kayıt sayısı loglanır, numara loglanmaz. Kimlik
    /// kilidi altında çağrılır (<see cref="KimlikKilidiyleAsync"/>).
    /// </summary>
    private async Task KimlikBaskaSofordeYokAsync(string tc, int? haricSoforId, CancellationToken cancellationToken)
    {
        var sonIki = TcKimlikNoKurali.SonIki(tc);
        var adaylar = await context.Soforler.AsNoTracking()
            .Where(s => s.TcKimlikNoSifreli != null && s.TcKimlikNoSonIki == sonIki && (haricSoforId == null || s.Id != haricSoforId))
            .Select(s => s.TcKimlikNoSifreli!)
            .ToListAsync(cancellationToken);

        var cozulemeyen = 0;
        var kayitli = false;
        foreach (var sifreli in adaylar)
        {
            var mevcut = koruyucu.Coz(sifreli);
            if (mevcut == null)
                cozulemeyen++;
            else if (string.Equals(mevcut, tc, StringComparison.Ordinal))
                kayitli = true;
        }

        if (cozulemeyen > 0)
            logger.LogWarning(
                "Şoför kimlik karşılaştırmasında {CozulemeyenSayisi} kaydın şifreli değeri çözülemedi ve atlandı. Data Protection anahtar halkası kontrol edilmeli.",
                cozulemeyen);
        if (kayitli)
            throw IsKuraliException.Cakisma(SoforKurali.KimlikZatenVarMesaji);
    }

    private async Task KaydetAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException cakisma)
        {
            throw IsKuraliException.Cakisma(NakliyeTanimKurali.KayitDegistiMesaji, cakisma);
        }
    }

    private static SoforModeli Model(Sofor sofor) => new()
    {
        Id = sofor.Id,
        AdSoyad = sofor.AdSoyad,
        TcKimlikNoMaskeli = TcKimlikNoKurali.Maske(sofor.TcKimlikNoSonIki),
        KimlikVar = sofor.TcKimlikNoSifreli != null,
        Aciklama = sofor.Aciklama,
        Aktif = sofor.Aktif,
        Version = sofor.Version
    };
}
