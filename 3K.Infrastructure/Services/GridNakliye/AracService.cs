using Microsoft.EntityFrameworkCore;
using _3K.Core.Entities;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// Şirketin kendi araç tanımları. Plaka normalize saklanır ve benzersizdir; kayıt silinmez, pasife alınır. Güncelleme
/// ekranın okuduğu sürümle (xmin) yapılır.
/// </summary>
internal sealed class AracService(AppDbContext context, IUnitOfWork unitOfWork) : IAracService
{
    private const string PlakaIndeksi = "IX_Araclar_Plaka";

    public async Task<SayfaliSonuc<AracModeli>> ListeleAsync(
        string? arama, bool pasifleriGoster, int? sayfa, int? boyut, CancellationToken cancellationToken)
    {
        var sorgu = context.Araclar.AsNoTracking();
        if (!pasifleriGoster)
            sorgu = sorgu.Where(a => a.Aktif);
        if (NakliyeTanimKurali.MetinNormalize(arama) is { } metin)
        {
            var markaDeseni = NakliyeTanimSorgusu.IcerenDesen(metin);
            // Plaka normalize saklandığı için aranan metin de aynı kuralla normalize edilir ("34 abı" → "34ABI").
            var plakaDeseni = AracKurali.PlakaNormalize(metin) is { } plaka ? NakliyeTanimSorgusu.IcerenDesen(plaka) : null;
            sorgu = sorgu.Where(a => (plakaDeseni != null && EF.Functions.ILike(a.Plaka, plakaDeseni, "\\")) ||
                                     (a.MarkaModel != null && EF.Functions.ILike(a.MarkaModel, markaDeseni, "\\")));
        }

        var toplam = await sorgu.CountAsync(cancellationToken);
        var sayfaBoyutu = SayfaKurali.Boyut(boyut);
        var gecerliSayfa = SayfaKurali.Sayfa(sayfa, sayfaBoyutu, toplam);
        var araclar = await sorgu
            .OrderBy(a => a.Plaka).ThenBy(a => a.Id)
            .Skip(SayfaKurali.Atlanan(gecerliSayfa, sayfaBoyutu)).Take(sayfaBoyutu)
            .ToListAsync(cancellationToken);

        return new SayfaliSonuc<AracModeli>
        {
            Items = araclar.Select(Model).ToList(),
            PageNumber = gecerliSayfa,
            PageSize = sayfaBoyutu,
            TotalCount = toplam
        };
    }

    public async Task<AracModeli> EkleAsync(AracKaydi kayit, CancellationToken cancellationToken)
    {
        var plaka = DogrulaVePlakayiNormalizeEt(kayit);
        if (await context.Araclar.AnyAsync(a => a.Plaka == plaka, cancellationToken))
            throw IsKuraliException.Cakisma(AracKurali.PlakaZatenVarMesaji);

        var arac = new Arac { Aktif = true };
        Uygula(arac, plaka, kayit);
        context.Araclar.Add(arac);
        await KaydetAsync(cancellationToken);
        return Model(arac);
    }

    public async Task<AracModeli> GuncelleAsync(int id, AracKaydi kayit, bool aktif, uint version, CancellationToken cancellationToken)
    {
        var plaka = DogrulaVePlakayiNormalizeEt(kayit);
        var arac = await context.Araclar.SingleOrDefaultAsync(a => a.Id == id, cancellationToken)
                   ?? throw new KayitBulunamadiException(AracKurali.BulunamadiMesaji);
        // Ekranın okuduğu sürüm güncel değilse yazılmaz; okuma ile yazma arasındaki değişikliği xmin yakalar (KaydetAsync).
        if (arac.Version != version)
            throw IsKuraliException.Cakisma(NakliyeTanimKurali.KayitDegistiMesaji);
        if (arac.Plaka != plaka && await context.Araclar.AnyAsync(a => a.Id != id && a.Plaka == plaka, cancellationToken))
            throw IsKuraliException.Cakisma(AracKurali.PlakaZatenVarMesaji);

        Uygula(arac, plaka, kayit);
        arac.Aktif = aktif;
        await KaydetAsync(cancellationToken);
        return Model(arac);
    }

    /// <summary>Validator ile aynı Core kuralları; servis doğrudan çağrılsa da geçersiz kayıt yazılmaz.</summary>
    private static string DogrulaVePlakayiNormalizeEt(AracKaydi kayit)
    {
        if (!AracKurali.PlakaGecerli(kayit.Plaka) || AracKurali.PlakaNormalize(kayit.Plaka) is not { } plaka)
            throw new IsKuraliException(AracKurali.PlakaMesaji);
        if (!AracKurali.AracTipiGecerli(kayit.AracTipi))
            throw new IsKuraliException(AracKurali.AracTipiMesaji);
        if (!AracKurali.MarkaModelGecerli(kayit.MarkaModel))
            throw new IsKuraliException(AracKurali.MarkaModelMesaji);
        if (!AracKurali.AzamiYukGecerli(kayit.AzamiYukKg))
            throw new IsKuraliException(AracKurali.AzamiYukMesaji);
        if (!NakliyeTanimKurali.IstegeBagliMetinGecerli(kayit.Aciklama, NakliyeTanimKurali.AciklamaEnFazla))
            throw new IsKuraliException(NakliyeTanimKurali.AciklamaMesaji);
        return plaka;
    }

    private static void Uygula(Arac arac, string plaka, AracKaydi kayit)
    {
        arac.Plaka = plaka;
        arac.AracTipi = kayit.AracTipi;
        arac.MarkaModel = NakliyeTanimKurali.MetinNormalize(kayit.MarkaModel);
        arac.AzamiYukKg = kayit.AzamiYukKg;
        arac.Aciklama = NakliyeTanimKurali.MetinNormalize(kayit.Aciklama);
    }

    private async Task KaydetAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException ihlal) when (ihlal.ConstraintName == PlakaIndeksi)
        {
            // Aynı plaka aynı anda iki istekle eklenirse ön denetimi ikisi de geçer; benzersiz indeks ikincisini durdurur.
            throw IsKuraliException.Cakisma(AracKurali.PlakaZatenVarMesaji, ihlal);
        }
        catch (ConcurrencyConflictException cakisma)
        {
            throw IsKuraliException.Cakisma(NakliyeTanimKurali.KayitDegistiMesaji, cakisma);
        }
    }

    private static AracModeli Model(Arac arac) => new()
    {
        Id = arac.Id,
        Plaka = arac.Plaka,
        PlakaGosterim = AracPlakaKurali.Bicimle(arac.Plaka) ?? arac.Plaka,
        AracTipi = arac.AracTipi,
        MarkaModel = arac.MarkaModel,
        AzamiYukKg = arac.AzamiYukKg,
        Aciklama = arac.Aciklama,
        Aktif = arac.Aktif,
        Version = arac.Version
    };
}
