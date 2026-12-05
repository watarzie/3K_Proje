using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Services;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridSeferIslemleri.Commands;

/// <summary>
/// Grid Sahası'ndan irsaliye oluşturma (Grid Nakliye Faz 5; sefer = irsaliye): seçilen satırlar mevcut tekil Grid sevk
/// kurallarıyla sevk edilir, irsaliyesiz sevk kayıtları bağlanır, araç ve şoförle yola çıkmış sefer ve irsaliye numarası
/// aynı işlemde açılır. Hepsi ya da hiçbiri; satır/kayıt bazında engel listesiyle 409. Aynı <see cref="IslemAnahtari"/> ve
/// aynı gövde ikinci sefer açmaz (aynı seferi döndürür), farklı gövde 409. İzin: grid-seferleri W ve her satırın (ve
/// bağlanan kaydın) proje tipinin Grid W'si (<see cref="RequestMenuPermissionResolver"/>; tip veritabanından). Onaya bağlanmaz.
/// </summary>
public sealed class GridIrsaliyeOlusturCommand : IRequest<Result<GridSeferDetayi>>, ISecuredRequest
{
    public Guid IslemAnahtari { get; set; }
    public int AracId { get; set; }
    public int SoforId { get; set; }
    public string? Aciklama { get; set; }

    /// <summary>Yeni sevk: çeki satırı ve bu irsaliyede gidecek miktar (en çok <see cref="GridIrsaliyeKurali.KalemEnFazla"/>).</summary>
    public List<GridIrsaliyeKalemi> Kalemler { get; set; } = [];

    /// <summary>Bağlanacak irsaliyesiz sevk kayıtları (en çok <see cref="GridIrsaliyeKurali.KayitEnFazla"/>); miktarları değişmez.</summary>
    public List<int> KayitIdler { get; set; } = [];
}

/// <summary>
/// Kesilmiş (yola çıkmış) irsaliyeye ek: yalnız çıkıştan sonraki 30 gün içinde; irsaliye numarası değişmez, revizyon bu
/// işlemde bir artar, eklenenler "sonradan eklendi" ve eklendiği revizyonla işaretlenir. Kurallar, izin, hepsi-ya-hiçbiri
/// ve tekrar anahtarı <see cref="GridIrsaliyeOlusturCommand"/> ile aynıdır; <see cref="Version"/> ekranın okuduğu sefer
/// sürümüdür (değiştiyse 409).
/// </summary>
public sealed class GridIrsaliyeyeEkleCommand : IRequest<Result<GridSeferDetayi>>, ISecuredRequest
{
    /// <summary>Rotadan gelir.</summary>
    [JsonIgnore]
    public int Id { get; set; }

    public Guid IslemAnahtari { get; set; }
    public List<GridIrsaliyeKalemi> Kalemler { get; set; } = [];
    public List<int> KayitIdler { get; set; } = [];
    public uint Version { get; set; }
}

/// <summary>
/// İrsaliye komutları: tek Serializable transaction'da (1) kayıt tablosu ve satır kilitleri, (2) tekrar anahtarı, (3) bütün
/// kalem ve kayıtların ön denetimi (<see cref="GridIrsaliyeGirebilirKurali"/>; engel varsa hiçbir şey yazılmaz), (4) her
/// kalem tekil Grid sevkinin kendisiyle (<see cref="GridSevkIslemi"/>), (5) sefer/ek ve (6) kayıtlar aynı transaction'da.
/// </summary>
public sealed class GridIrsaliyeCommandHandlers(
    IUnitOfWork unitOfWork,
    IGridIrsaliyeKayitService kayitlar,
    IGridSeferService seferler,
    ICurrentUserService currentUser,
    IDurumHesaplaService durumHesapla,
    IHareketService hareket,
    ILookupCacheService lookupCache,
    ISahaTamamlamaService sahaTamamlama,
    IGridSevkBaglami sevkBaglami,
    IRolService rolService,
    IProjeGorunurlukService gorunurluk) :
    IRequestHandler<GridIrsaliyeOlusturCommand, Result<GridSeferDetayi>>,
    IRequestHandler<GridIrsaliyeyeEkleCommand, Result<GridSeferDetayi>>
{
    private const string SeferIslemAnahtariIndeksi = "IX_GridSeferleri_IslemAnahtari";
    private const string EkIslemAnahtariIndeksi = "IX_GridIrsaliyeEkleri_IslemAnahtari";

    public async Task<Result<GridSeferDetayi>> Handle(GridIrsaliyeOlusturCommand request, CancellationToken cancellationToken)
    {
        if (SecimHatasi(request.IslemAnahtari, request.Kalemler, request.KayitIdler) is { } hata)
            return Result<GridSeferDetayi>.Failure(hata, 400);
        var hash = IstekHash(request);
        if (await TekrarAsync(kayitlar.SeferTekrariAsync, request.IslemAnahtari, hash, cancellationToken) is { } tekrar)
            return tekrar;

        try
        {
            return await unitOfWork.ExecuteAtomicAsync(async ct =>
            {
                await kayitlar.KilitleAsync(request.Kalemler.Select(k => k.CekiSatiriId).ToList(), request.KayitIdler, ct);
                if (await TekrarAsync(kayitlar.SeferTekrariAsync, request.IslemAnahtari, hash, ct) is { } islemdeTekrar)
                    return islemdeTekrar;
                var hazirlik = await HazirlaAsync(request.Kalemler, request.KayitIdler, ct);
                if (hazirlik.Engeller.Count > 0)
                    return Result<GridSeferDetayi>.Failure(GridIrsaliyeKurali.EngelMesaji, 409, hazirlik.Engeller);
                if (await UygulaAsync(hazirlik, ct) is { } uygulamaHatasi)
                    return uygulamaHatasi;
                var seferId = await kayitlar.SeferAcAsync(
                    request.AracId, request.SoforId, request.Aciklama, request.IslemAnahtari, hash, ct);
                await kayitlar.KayitlariYazAsync(seferId, hazirlik.Yazimlar, request.KayitIdler, 0, ct);
                return Result<GridSeferDetayi>.Success(await seferler.DetayAsync(seferId, await TiplerAsync(ct), ct));
            }, cancellationToken);
        }
        catch (Exception ex) when (EsZamanlilik(ex, SeferIslemAnahtariIndeksi))
        {
            return await TekrarAsync(kayitlar.SeferTekrariAsync, request.IslemAnahtari, hash, cancellationToken)
                   ?? Result<GridSeferDetayi>.Failure(GridIrsaliyeKurali.EsZamanliMesaji, 409);
        }
    }

    public async Task<Result<GridSeferDetayi>> Handle(GridIrsaliyeyeEkleCommand request, CancellationToken cancellationToken)
    {
        if (SecimHatasi(request.IslemAnahtari, request.Kalemler, request.KayitIdler) is { } hata)
            return Result<GridSeferDetayi>.Failure(hata, 400);
        var hash = IstekHash(request);
        if (await TekrarAsync(kayitlar.EkTekrariAsync, request.IslemAnahtari, hash, cancellationToken) is { } tekrar)
            return tekrar;

        try
        {
            return await unitOfWork.ExecuteAtomicAsync(async ct =>
            {
                await kayitlar.KilitleAsync(request.Kalemler.Select(k => k.CekiSatiriId).ToList(), request.KayitIdler, ct);
                if (await TekrarAsync(kayitlar.EkTekrariAsync, request.IslemAnahtari, hash, ct) is { } islemdeTekrar)
                    return islemdeTekrar;
                // Y-21: kapsamında hiç kalemi olmayan sefer sınırlı kullanıcı için yoktur (var olmayanla aynı 404). Sürüm
                // karşılaştırmasından önce: yanlış sürüm 409'u görünmeyen seferin varlığını ve sürümünü sızdırmasın.
                await seferler.GorunurSeferiDenetleAsync(request.Id, await gorunurluk.KapsamAsync(ct), ct);
                // Sefer önce denetlenir (yoksa 404; sürüm, iptal, irsaliyesiz ya da 30 günü geçmiş 409): satırlara dokunulmaz.
                var revizyon = await kayitlar.EkAcAsync(request.Id, request.Version, request.IslemAnahtari, hash, ct);
                var hazirlik = await HazirlaAsync(request.Kalemler, request.KayitIdler, ct);
                if (hazirlik.Engeller.Count > 0)
                    return Result<GridSeferDetayi>.Failure(GridIrsaliyeKurali.EngelMesaji, 409, hazirlik.Engeller);
                if (await UygulaAsync(hazirlik, ct) is { } uygulamaHatasi)
                    return uygulamaHatasi;
                await kayitlar.KayitlariYazAsync(request.Id, hazirlik.Yazimlar, request.KayitIdler, revizyon, ct);
                return Result<GridSeferDetayi>.Success(await seferler.DetayAsync(request.Id, await TiplerAsync(ct), ct));
            }, cancellationToken);
        }
        catch (Exception ex) when (EsZamanlilik(ex, EkIslemAnahtariIndeksi))
        {
            return await TekrarAsync(kayitlar.EkTekrariAsync, request.IslemAnahtari, hash, cancellationToken)
                   ?? Result<GridSeferDetayi>.Failure(GridIrsaliyeKurali.EsZamanliMesaji, 409);
        }
    }

    /// <summary>
    /// Bütün kalemlerin ve kayıtların ön denetimi (hiçbir şey yazılmaz): satır yoksa, engeli varsa ya da miktar girebilir
    /// miktarı aşıyorsa satır bazında engel; kayıt bağlanamıyorsa kayıt bazında engel.
    /// </summary>
    private async Task<Hazirlik> HazirlaAsync(
        IReadOnlyList<GridIrsaliyeKalemi> kalemler, IReadOnlyCollection<int> kayitIdler, CancellationToken cancellationToken)
    {
        var engeller = new List<GridIrsaliyeEngeli>();
        var idler = kalemler.Select(k => k.CekiSatiriId).ToList();
        var satirlar = (await unitOfWork.GetRepository<CekiSatiri>().FindAsync(s => idler.Contains(s.Id)))
            .ToDictionary(s => s.Id);
        var cekiIdler = satirlar.Values.Select(s => s.CekiId).Distinct().ToList();
        var projeler = (await unitOfWork.GetRepository<Ceki>().FindAsync(c => cekiIdler.Contains(c.Id)))
            .ToDictionary(c => c.Id, c => c.ProjeId);
        var girdiler = await GridIrsaliyeSatirOkuyucu.OkuAsync(
            unitOfWork, lookupCache, sahaTamamlama, satirlar.Values.ToList(), cancellationToken);

        var uygulamalar = new List<Uygulama>();
        foreach (var kalem in kalemler.OrderBy(k => k.CekiSatiriId))
        {
            if (!satirlar.TryGetValue(kalem.CekiSatiriId, out var satir) || !projeler.TryGetValue(satir.CekiId, out var projeId))
            {
                engeller.Add(new GridIrsaliyeEngeli { CekiSatiriId = kalem.CekiSatiriId, Mesaj = "Ürün bulunamadı." });
                continue;
            }
            var girdi = girdiler[satir.Id];
            var girebilir = GridIrsaliyeGirebilirKurali.Hesapla(satir, girdi.Bayraklar, girdi.Icerikler);
            if (GridIrsaliyeGirebilirKurali.MiktarEngeli(girebilir, kalem.Miktar) is { } engel)
            {
                engeller.Add(new GridIrsaliyeEngeli { CekiSatiriId = satir.Id, Mesaj = engel });
                continue;
            }
            uygulamalar.Add(new Uygulama(satir, projeId, girebilir, kalem.Miktar));
        }
        engeller.AddRange(await kayitlar.KayitEngelleriAsync(kayitIdler, cancellationToken));
        return new Hazirlik(engeller, uygulamalar);
    }

    /// <summary>
    /// Her kalem tekil Grid sevkinin kendisiyle uygulanır: satırın bugünkü Grid durumu ve miktarları aynen yeniden
    /// gönderilir, sevk mutlak miktarla (aynı partiye ekte mevcut parti + eklenen). Grid açıklaması korunur (tekil komut onu
    /// isteğin açıklamasıyla yazar; irsaliye kalemi harekete "Not:" yazmaz). Ön denetimi geçen kalemin tekil komutu yine de
    /// reddederse işlem geri alınır.
    /// </summary>
    private async Task<Result<GridSeferDetayi>?> UygulaAsync(Hazirlik hazirlik, CancellationToken cancellationToken)
    {
        var islem = new GridSevkIslemi(unitOfWork, currentUser, durumHesapla, hareket, lookupCache, sahaTamamlama, sevkBaglami);
        foreach (var u in hazirlik.Uygulamalar)
        {
            var sonuc = await islem.IrsaliyeKalemiSevkEtAsync(new GridDurumGuncelleCommand
            {
                CekiSatiriId = u.Satir.Id,
                ProjeId = u.ProjeId,
                YeniDurumId = u.Satir.GridDurumuId,
                GridGelenAdet = u.Satir.GridGelenAdet,
                TrafoSevkAdet = u.Satir.TrafoSevkAdet,
                GridSevkDurumuId = (int)GridSevkDurum.SevkEdildi,
                SevkMiktari = u.Girebilir.MutlakSevkMiktari(u.Miktar),
                Aciklama = u.Satir.GridAciklama
            }, cancellationToken);
            if (!sonuc.IsSuccess)
                return Result<GridSeferDetayi>.Failure(
                    GridIrsaliyeKurali.EngelMesaji, sonuc.StatusCode is 404 ? 409 : sonuc.StatusCode,
                    new[] { new GridIrsaliyeEngeli { CekiSatiriId = u.Satir.Id, Mesaj = sonuc.Error?.Message ?? GridIrsaliyeKurali.EngelMesaji } });
        }
        return null;
    }

    /// <summary>Doğrulayıcı atlansa da aynı Core kuralları (seçim sayısı, tekrarsızlık, miktar, anahtar) 400 verir.</summary>
    internal static string? SecimHatasi(Guid islemAnahtari, IReadOnlyCollection<GridIrsaliyeKalemi>? kalemler, IReadOnlyCollection<int>? kayitIdler)
    {
        if (islemAnahtari == Guid.Empty)
            return GridIrsaliyeKurali.IslemAnahtariMesaji;
        if (kalemler is null || kalemler.Any(k => k is null) || kayitIdler is null ||
            !GridIrsaliyeKurali.SecimGecerli(kalemler.Select(k => k.CekiSatiriId).ToList(), kayitIdler))
            return GridIrsaliyeKurali.SecimMesaji;
        if (!GridIrsaliyeKurali.Tekrarsiz(kalemler.Select(k => k.CekiSatiriId).ToList()))
            return GridIrsaliyeKurali.TekrarliKalemMesaji;
        if (!GridIrsaliyeKurali.Tekrarsiz(kayitIdler))
            return GridIrsaliyeKurali.TekrarliKayitMesaji;
        if (kalemler.Any(k => !GridIrsaliyeKurali.MiktarGecerli(k.Miktar)))
            return GridIrsaliyeKurali.MiktarMesaji;
        return null;
    }

    /// <summary>İstek özeti: araç, şoför, açıklama, kalemler (satır sırasıyla) ve kayıtlar (sıralı); aynı anahtarla farklı istek 409.</summary>
    internal static string IstekHash(GridIrsaliyeOlusturCommand request) =>
        Ozet($"olustur-v1|{request.AracId}|{request.SoforId}|{request.Aciklama?.Trim()}|{SecimMetni(request.Kalemler, request.KayitIdler)}");

    internal static string IstekHash(GridIrsaliyeyeEkleCommand request) =>
        Ozet($"ekle-v1|{request.Id}|{request.Version}|{SecimMetni(request.Kalemler, request.KayitIdler)}");

    private static string SecimMetni(IEnumerable<GridIrsaliyeKalemi> kalemler, IEnumerable<int> kayitIdler) =>
        string.Join(";", kalemler.OrderBy(k => k.CekiSatiriId).Select(k =>
            FormattableString.Invariant($"{k.CekiSatiriId}:{k.Miktar.ToString("0.####", CultureInfo.InvariantCulture)}"))) +
        "|" + string.Join(",", kayitIdler.Order().Select(id => id.ToString(CultureInfo.InvariantCulture)));

    private static string Ozet(string metin) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metin)));

    /// <summary>Aynı anahtarla önceki istek: aynı kullanıcı ve aynı gövdeyse seferin güncel detayı, değilse 409.</summary>
    private async Task<Result<GridSeferDetayi>?> TekrarAsync(
        Func<Guid, CancellationToken, Task<GridIrsaliyeTekrari?>> bul, Guid anahtar, string hash, CancellationToken cancellationToken)
    {
        var onceki = await bul(anahtar, cancellationToken);
        if (onceki is null)
            return null;
        if (onceki.KullaniciId != currentUser.UserId || !string.Equals(onceki.IstekHash, hash, StringComparison.Ordinal))
            return Result<GridSeferDetayi>.Failure(GridIrsaliyeKurali.TekrarFarkliMesaji, 409);
        return Result<GridSeferDetayi>.Success(await seferler.DetayAsync(onceki.SeferId, await TiplerAsync(cancellationToken), cancellationToken));
    }

    /// <summary>
    /// Serileştirme/kilitlenme (Serializable; irsaliye komutları ve aynı satırları değiştiren Grid/3K işlemleri) ya da aynı
    /// anahtarla eşzamanlı istek: tekrar denetlenir, değilse anlaşılır 409.
    /// </summary>
    private static bool EsZamanlilik(Exception ex, string anahtarIndeksi) =>
        ex is ConcurrencyConflictException ||
        ex is UniqueConstraintViolationException u && u.ConstraintName == anahtarIndeksi;

    private Task<GridKalemGorunurlugu> TiplerAsync(CancellationToken cancellationToken) =>
        GridSeferGorunurlugu.KalemGorunurluguAsync(rolService, currentUser, gorunurluk, cancellationToken);

    private sealed record Uygulama(CekiSatiri Satir, int ProjeId, GridIrsaliyeGirebilir Girebilir, decimal Miktar);

    private sealed record Hazirlik(List<GridIrsaliyeEngeli> Engeller, List<Uygulama> Uygulamalar)
    {
        public IReadOnlyCollection<GridIrsaliyeSatirYazimi> Yazimlar => Uygulamalar
            .Select(u => new GridIrsaliyeSatirYazimi(
                u.Satir.Id, u.Girebilir.Tur == GridIrsaliyeSevkTuru.AyniPartiyeEk ? u.Girebilir.MevcutPartiMiktari : 0m))
            .ToList();
    }
}
