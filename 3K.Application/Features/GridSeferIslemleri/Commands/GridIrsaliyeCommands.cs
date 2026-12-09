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
/// kurallarıyla sevk edilir, irsaliyesiz sevk kayıtları bağlanır (bir kısmı seçilen kaydın gönderilmeyen kısmının sevki geri
/// alınır, GN-43), araç ve şoförle yola çıkmış sefer ve irsaliye numarası aynı işlemde açılır. Hepsi ya da hiçbiri; satır/kayıt bazında engel listesiyle 409. Aynı <see cref="IslemAnahtari"/> ve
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

    /// <summary>
    /// Tamamı bağlanacak irsaliyesiz sevk kayıtları (miktarları değişmez). <see cref="Kayitlar"/> ile birlikte en çok
    /// <see cref="GridIrsaliyeKurali.KayitEnFazla"/> kayıt; aynı kayıt iki listede birden seçilemez.
    /// </summary>
    public List<int> KayitIdler { get; set; } = [];

    /// <summary>
    /// Miktarıyla bağlanacak irsaliyesiz sevk kayıtları (GN-43): miktar kaydınkine eşitse tamamı, azsa gönderilmeyen kısmın
    /// sevki geri alınır ve Grid'de bekler.
    /// </summary>
    public List<GridIrsaliyeKayitSecimi> Kayitlar { get; set; } = [];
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

    /// <summary>Miktarıyla bağlanacak irsaliyesiz sevk kayıtları; kurallar <see cref="GridIrsaliyeOlusturCommand.Kayitlar"/> ile aynı.</summary>
    public List<GridIrsaliyeKayitSecimi> Kayitlar { get; set; } = [];

    public uint Version { get; set; }
}

/// <summary>
/// İrsaliye komutları: tek Serializable transaction'da (1) kayıt tablosu ve satır kilitleri, (2) tekrar anahtarı, (3) bütün
/// kalem ve kayıtların ön denetimi (<see cref="GridIrsaliyeGirebilirKurali"/>; engel varsa hiçbir şey yazılmaz), (4) her
/// kalem ve her kısmi kaydın sevk geri alması tekil Grid sevkinin kendisiyle (<see cref="GridSevkIslemi"/>), (5) sefer/ek ve
/// (6) kayıtlar aynı transaction'da.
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
        if (SecimHatasi(request.IslemAnahtari, request.Kalemler, request.KayitIdler, request.Kayitlar) is { } hata)
            return Result<GridSeferDetayi>.Failure(hata, 400);
        var hash = IstekHash(request);
        if (await TekrarAsync(kayitlar.SeferTekrariAsync, request.IslemAnahtari, hash, cancellationToken) is { } tekrar)
            return tekrar;
        var kayitIdler = GridIrsaliyeKurali.KayitIdleri(request.KayitIdler, request.Kayitlar);

        try
        {
            return await unitOfWork.ExecuteAtomicAsync(async ct =>
            {
                await kayitlar.KilitleAsync(request.Kalemler.Select(k => k.CekiSatiriId).ToList(), kayitIdler, ct);
                if (await TekrarAsync(kayitlar.SeferTekrariAsync, request.IslemAnahtari, hash, ct) is { } islemdeTekrar)
                    return islemdeTekrar;
                var hazirlik = await HazirlaAsync(request.Kalemler, kayitIdler, request.Kayitlar, ct);
                if (hazirlik.Engeller.Count > 0)
                    return Result<GridSeferDetayi>.Failure(GridIrsaliyeKurali.EngelMesaji, 409, hazirlik.Engeller);
                if (await UygulaAsync(hazirlik, ct) is { } uygulamaHatasi)
                    return uygulamaHatasi;
                var seferId = await kayitlar.SeferAcAsync(
                    request.AracId, request.SoforId, request.Aciklama, request.IslemAnahtari, hash, ct);
                await kayitlar.KayitlariYazAsync(seferId, hazirlik.Yazimlar, kayitIdler, hazirlik.KismiMiktarlar, 0, ct);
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
        if (SecimHatasi(request.IslemAnahtari, request.Kalemler, request.KayitIdler, request.Kayitlar) is { } hata)
            return Result<GridSeferDetayi>.Failure(hata, 400);
        var hash = IstekHash(request);
        if (await TekrarAsync(kayitlar.EkTekrariAsync, request.IslemAnahtari, hash, cancellationToken) is { } tekrar)
            return tekrar;
        var kayitIdler = GridIrsaliyeKurali.KayitIdleri(request.KayitIdler, request.Kayitlar);

        try
        {
            return await unitOfWork.ExecuteAtomicAsync(async ct =>
            {
                await kayitlar.KilitleAsync(request.Kalemler.Select(k => k.CekiSatiriId).ToList(), kayitIdler, ct);
                if (await TekrarAsync(kayitlar.EkTekrariAsync, request.IslemAnahtari, hash, ct) is { } islemdeTekrar)
                    return islemdeTekrar;
                // Y-21: kapsamında hiç kalemi olmayan sefer sınırlı kullanıcı için yoktur (var olmayanla aynı 404). Sürüm
                // karşılaştırmasından önce: yanlış sürüm 409'u görünmeyen seferin varlığını ve sürümünü sızdırmasın.
                await seferler.GorunurSeferiDenetleAsync(request.Id, await gorunurluk.KapsamAsync(ct), ct);
                // Sefer önce denetlenir (yoksa 404; sürüm, iptal, irsaliyesiz ya da 30 günü geçmiş 409): satırlara dokunulmaz.
                var revizyon = await kayitlar.EkAcAsync(request.Id, request.Version, request.IslemAnahtari, hash, ct);
                var hazirlik = await HazirlaAsync(request.Kalemler, kayitIdler, request.Kayitlar, ct);
                if (hazirlik.Engeller.Count > 0)
                    return Result<GridSeferDetayi>.Failure(GridIrsaliyeKurali.EngelMesaji, 409, hazirlik.Engeller);
                if (await UygulaAsync(hazirlik, ct) is { } uygulamaHatasi)
                    return uygulamaHatasi;
                await kayitlar.KayitlariYazAsync(request.Id, hazirlik.Yazimlar, kayitIdler, hazirlik.KismiMiktarlar, revizyon, ct);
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
    /// miktarı aşıyorsa satır bazında engel; kayıt bağlanamıyorsa, seçilen miktar kaydı aşıyorsa ya da kaydın bir kısmı geri
    /// alınamıyorsa kayıt bazında engel.
    /// </summary>
    private async Task<Hazirlik> HazirlaAsync(
        IReadOnlyList<GridIrsaliyeKalemi> kalemler, IReadOnlyCollection<int> kayitIdler,
        IReadOnlyCollection<GridIrsaliyeKayitSecimi> kayitSecimleri, CancellationToken cancellationToken)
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
        var kayitEngelleri = await kayitlar.KayitEngelleriAsync(kayitIdler, cancellationToken);
        engeller.AddRange(kayitEngelleri);
        var (kismiEngeller, geriAlmalar) = await KismiKayitlariHazirlaAsync(
            kayitSecimleri, kayitEngelleri.Select(e => e.KayitId).OfType<int>().ToHashSet(), cancellationToken);
        engeller.AddRange(kismiEngeller);
        return new Hazirlik(engeller, uygulamalar, geriAlmalar);
    }

    /// <summary>
    /// Miktarlı kayıt seçimlerinin ön denetimi (GN-43). Bağlanamayan kayıt zaten engellidir. Miktar kaydı aşarsa engel;
    /// kaydın tamamıysa bugünkü bağlamadır. Azsa gönderilmeyen kısım satır bazında toplanır (aynı satırın birden çok kaydı
    /// seçilebilir) ve <see cref="GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli"/> ile denetlenir; engel satırın seçilen
    /// her kaydına yazılır.
    /// </summary>
    private async Task<(List<GridIrsaliyeEngeli> Engeller, List<KismiGeriAlma> GeriAlmalar)> KismiKayitlariHazirlaAsync(
        IReadOnlyCollection<GridIrsaliyeKayitSecimi> secimler, IReadOnlySet<int> engelliKayitlar, CancellationToken cancellationToken)
    {
        var engeller = new List<GridIrsaliyeEngeli>();
        var geriAlmalar = new List<KismiGeriAlma>();
        if (secimler.Count == 0)
            return (engeller, geriAlmalar);

        var secimIdler = secimler.Select(s => s.KayitId).ToList();
        var kayitlarById = (await unitOfWork.GetRepository<GridSevkKaydi>().FindAsync(k => secimIdler.Contains(k.Id)))
            .ToDictionary(k => k.Id);
        var kismiler = new List<(GridIrsaliyeKayitSecimi Secim, GridSevkKaydi Kayit)>();
        foreach (var secim in secimler.OrderBy(s => s.KayitId))
        {
            if (engelliKayitlar.Contains(secim.KayitId) || !kayitlarById.TryGetValue(secim.KayitId, out var kayit))
                continue;
            if (secim.Miktar > kayit.Miktar)
                engeller.Add(new GridIrsaliyeEngeli { KayitId = kayit.Id, Mesaj = GridIrsaliyeKurali.KayitMiktarFazlaMesaji(kayit.Miktar) });
            else if (secim.Miktar < kayit.Miktar)
                kismiler.Add((secim, kayit));
        }
        if (kismiler.Count == 0)
            return (engeller, geriAlmalar);

        // İrsaliyesiz kaydın satırı vardır (satırı silinen kaydın projesi de boşalır ve KayitEngelleriAsync onu ayıklar); yine
        // de satırı okunamayan kayıt geri alınmaz.
        var satirIdler = kismiler.Select(x => x.Kayit.CekiSatiriId).OfType<int>().Distinct().ToList();
        var satirlar = (await unitOfWork.GetRepository<CekiSatiri>().FindAsync(s => satirIdler.Contains(s.Id))).ToDictionary(s => s.Id);
        var cekiIdler = satirlar.Values.Select(s => s.CekiId).Distinct().ToList();
        var projeler = (await unitOfWork.GetRepository<Ceki>().FindAsync(c => cekiIdler.Contains(c.Id)))
            .ToDictionary(c => c.Id, c => c.ProjeId);
        var girdiler = await GridIrsaliyeSatirOkuyucu.OkuAsync(
            unitOfWork, lookupCache, sahaTamamlama, satirlar.Values.ToList(), cancellationToken);
        foreach (var grup in kismiler.GroupBy(x => x.Kayit.CekiSatiriId).OrderBy(g => g.Key))
        {
            var geriAlinan = grup.Sum(x => x.Kayit.Miktar - x.Secim.Miktar);
            CekiSatiri? satir = null;
            var projeId = 0;
            var engel = grup.Key is not { } satirId || !satirlar.TryGetValue(satirId, out satir) ||
                        !projeler.TryGetValue(satir.CekiId, out projeId)
                ? GridIrsaliyeKurali.KayitBulunamadiMesaji
                : GridIrsaliyeGirebilirKurali.KismiGeriAlmaEngeli(satir, girdiler[satir.Id].Bayraklar, geriAlinan);
            if (engel is not null || satir is null)
            {
                engeller.AddRange(grup.Select(x => new GridIrsaliyeEngeli { KayitId = x.Kayit.Id, Mesaj = engel ?? GridIrsaliyeKurali.KayitBulunamadiMesaji }));
                continue;
            }
            geriAlmalar.Add(new KismiGeriAlma(satir.Id, projeId, geriAlinan, grup.ToDictionary(x => x.Kayit.Id, x => x.Secim.Miktar)));
        }
        return (engeller, geriAlmalar);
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

        // Kısmi kayıtlar (GN-43): gönderilmeyen kısım fiziksel olarak gitmediği için satırın sevki o kadar geri alınır. Bu,
        // tekil sevkin mutlak düzeltmesidir (G-031, G-033): yeni mutlak = güncel parti − gönderilmeyen; aynı satırın kalemi bu
        // istekte uygulandıysa onun eklediği dahildir. Grid durumu, Grid'e gelen ve Trafo payı aynen yeniden gönderilir; 3K
        // sayaçları, istenen, tahsis ve konulan miktarlar değişmez. Kaydın miktarı kayıt yazımında seçilen miktara iner;
        // böylece etkin kayıtların toplamı yine parti miktarıdır ve uzlaştırma başka (en yeni) bir kaydı azaltmaz.
        var satirRepo = unitOfWork.GetRepository<CekiSatiri>();
        foreach (var g in hazirlik.GeriAlmalar)
        {
            var satir = await satirRepo.GetByIdAsync(g.CekiSatiriId);
            var yeniParti = (satir?.GridSevkMiktari ?? 0m) - g.GeriAlinan;
            var sonuc = satir is null || yeniParti <= 0m
                ? Result.Failure(GridIrsaliyeKurali.KismiPartiUyusmuyorMesaji, 409)
                : await islem.IrsaliyeKalemiSevkEtAsync(new GridDurumGuncelleCommand
                {
                    CekiSatiriId = satir.Id,
                    ProjeId = g.ProjeId,
                    YeniDurumId = satir.GridDurumuId,
                    GridGelenAdet = satir.GridGelenAdet,
                    TrafoSevkAdet = satir.TrafoSevkAdet,
                    GridSevkDurumuId = (int)GridSevkDurum.SevkEdildi,
                    // Ölçekli değer (3,0000) hareket açıklamasına taşınmaz.
                    SevkMiktari = GridIrsaliyeGirebilir.OlcekTemizle(yeniParti),
                    Aciklama = satir.GridAciklama
                }, cancellationToken);
            if (!sonuc.IsSuccess)
                return Result<GridSeferDetayi>.Failure(
                    GridIrsaliyeKurali.EngelMesaji, sonuc.StatusCode is 404 ? 409 : sonuc.StatusCode,
                    g.KayitMiktarlari.Keys.Order()
                        .Select(id => new GridIrsaliyeEngeli { KayitId = id, Mesaj = sonuc.Error?.Message ?? GridIrsaliyeKurali.EngelMesaji })
                        .ToArray());
        }
        return null;
    }

    /// <summary>
    /// Doğrulayıcı atlansa da aynı Core kuralları (seçim sayısı, tekrarsızlık, miktar, anahtar) 400 verir. Kayıt sınırı ve
    /// tekrarsızlık miktarsız (<paramref name="kayitIdler"/>) ve miktarlı (<paramref name="kayitlar"/>) seçimin birleşimine
    /// uygulanır; miktarlı seçimin kaydın miktarını aşmaması kayda bağlı olduğu için komutta denetlenir (409).
    /// </summary>
    internal static string? SecimHatasi(
        Guid islemAnahtari, IReadOnlyCollection<GridIrsaliyeKalemi>? kalemler, IReadOnlyCollection<int>? kayitIdler,
        IReadOnlyCollection<GridIrsaliyeKayitSecimi>? kayitlar)
    {
        if (islemAnahtari == Guid.Empty)
            return GridIrsaliyeKurali.IslemAnahtariMesaji;
        if (kalemler is null || kalemler.Any(k => k is null) || kayitIdler is null || kayitlar is null || kayitlar.Any(k => k is null))
            return GridIrsaliyeKurali.SecimMesaji;
        var tumKayitlar = GridIrsaliyeKurali.KayitIdleri(kayitIdler, kayitlar);
        if (!GridIrsaliyeKurali.SecimGecerli(kalemler.Select(k => k.CekiSatiriId).ToList(), tumKayitlar))
            return GridIrsaliyeKurali.SecimMesaji;
        if (!GridIrsaliyeKurali.Tekrarsiz(kalemler.Select(k => k.CekiSatiriId).ToList()))
            return GridIrsaliyeKurali.TekrarliKalemMesaji;
        if (!GridIrsaliyeKurali.Tekrarsiz(tumKayitlar))
            return GridIrsaliyeKurali.TekrarliKayitMesaji;
        if (kalemler.Any(k => !GridIrsaliyeKurali.MiktarGecerli(k.Miktar)))
            return GridIrsaliyeKurali.MiktarMesaji;
        if (kayitlar.Any(k => !GridIrsaliyeKurali.MiktarGecerli(k.Miktar)))
            return GridIrsaliyeKurali.KayitMiktarMesaji;
        return null;
    }

    /// <summary>Yalnız miktarsız kayıt seçimli (eski gövde) istek için aynı denetim.</summary>
    internal static string? SecimHatasi(Guid islemAnahtari, IReadOnlyCollection<GridIrsaliyeKalemi>? kalemler, IReadOnlyCollection<int>? kayitIdler) =>
        SecimHatasi(islemAnahtari, kalemler, kayitIdler, []);

    /// <summary>
    /// İstek özeti: araç, şoför, açıklama, kalemler (satır sırasıyla), miktarsız kayıtlar (sıralı) ve miktarlı kayıtlar
    /// (kayıt sırasıyla); aynı anahtarla farklı istek 409. Miktarlı kayıt yoksa özet eski gövdeninkiyle aynıdır.
    /// </summary>
    internal static string IstekHash(GridIrsaliyeOlusturCommand request) =>
        Ozet($"olustur-v1|{request.AracId}|{request.SoforId}|{request.Aciklama?.Trim()}|{SecimMetni(request.Kalemler, request.KayitIdler, request.Kayitlar)}");

    internal static string IstekHash(GridIrsaliyeyeEkleCommand request) =>
        Ozet($"ekle-v1|{request.Id}|{request.Version}|{SecimMetni(request.Kalemler, request.KayitIdler, request.Kayitlar)}");

    private static string SecimMetni(
        IEnumerable<GridIrsaliyeKalemi> kalemler, IEnumerable<int> kayitIdler, IReadOnlyCollection<GridIrsaliyeKayitSecimi> kayitlar) =>
        string.Join(";", kalemler.OrderBy(k => k.CekiSatiriId).Select(k =>
            FormattableString.Invariant($"{k.CekiSatiriId}:{k.Miktar.ToString("0.####", CultureInfo.InvariantCulture)}"))) +
        "|" + string.Join(",", kayitIdler.Order().Select(id => id.ToString(CultureInfo.InvariantCulture))) +
        (kayitlar.Count == 0
            ? string.Empty
            : "|" + string.Join(";", kayitlar.OrderBy(k => k.KayitId).Select(k =>
                FormattableString.Invariant($"{k.KayitId}:{k.Miktar.ToString("0.####", CultureInfo.InvariantCulture)}"))));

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

    /// <summary>Bir satırın kısmi kayıtlarının sevk geri alması: gönderilmeyen toplam ve kayıt başına irsaliyeye giden miktar.</summary>
    private sealed record KismiGeriAlma(int CekiSatiriId, int ProjeId, decimal GeriAlinan, IReadOnlyDictionary<int, decimal> KayitMiktarlari);

    private sealed record Hazirlik(List<GridIrsaliyeEngeli> Engeller, List<Uygulama> Uygulamalar, List<KismiGeriAlma> GeriAlmalar)
    {
        /// <summary>Kısmi seçilen kayıtların irsaliyeye giden (yeni) miktarları; tamamı seçilen kayıt burada yoktur.</summary>
        public IReadOnlyDictionary<int, decimal> KismiMiktarlar => GeriAlmalar
            .SelectMany(g => g.KayitMiktarlari)
            .ToDictionary(x => x.Key, x => x.Value);


        public IReadOnlyCollection<GridIrsaliyeSatirYazimi> Yazimlar => Uygulamalar
            .Select(u => new GridIrsaliyeSatirYazimi(
                u.Satir.Id, u.Girebilir.Tur == GridIrsaliyeSevkTuru.AyniPartiyeEk ? u.Girebilir.MevcutPartiMiktari : 0m))
            .ToList();
    }
}
