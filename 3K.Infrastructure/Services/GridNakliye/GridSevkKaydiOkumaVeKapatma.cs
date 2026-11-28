using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// Ürün listelerinin sefer bilgisi: satırların aktif partisinin etkin kayıtları, tek sorguda. Kayıt tablosu yoksa
/// (betik 41 uygulanmamış) liste bozulmaz: boş döner ve uyarı loglanır.
/// </summary>
internal sealed class GridSatirSeferOkuyucu(AppDbContext context, ILogger<GridSatirSeferOkuyucu> logger) : IGridSatirSeferOkuyucu
{
    private static readonly IReadOnlyDictionary<int, IReadOnlyList<GridSatirSeferi>> Bos =
        new Dictionary<int, IReadOnlyList<GridSatirSeferi>>();

    public async Task<IReadOnlyDictionary<int, IReadOnlyList<GridSatirSeferi>>> SatirSeferleriAsync(
        IReadOnlyCollection<int> cekiSatiriIdler, CancellationToken cancellationToken)
    {
        if (cekiSatiriIdler.Count == 0)
            return Bos;

        var idler = cekiSatiriIdler.Distinct().ToList();
        var tumKayitlar = context.GridSevkKayitlari.AsNoTracking();
        try
        {
            // Aktif parti: satırda parti varken en büyük parti numarası; etkin (geri alınmamış), kapanmamış kayıtlar.
            var satirlar = await tumKayitlar
                .Where(k => k.CekiSatiriId.HasValue && idler.Contains(k.CekiSatiriId.Value) &&
                            k.Durum != GridSevkKaydiDurum.GeriAlindi && !k.PartiKapandi &&
                            k.CekiSatiri!.GridSevkMiktari > 0 &&
                            k.PartiNo == tumKayitlar.Where(x => x.CekiSatiriId == k.CekiSatiriId).Max(x => x.PartiNo))
                .OrderBy(k => k.Id)
                .Select(k => new
                {
                    CekiSatiriId = k.CekiSatiriId!.Value,
                    k.GridSeferiId,
                    SeferNo = k.GridSeferi != null ? k.GridSeferi.SeferNo : null,
                    AracPlaka = k.GridSeferi != null ? k.GridSeferi.AracPlaka : null,
                    k.Miktar,
                    k.TeslimAlinanMiktar,
                    k.Durum
                })
                .ToListAsync(cancellationToken);

            return satirlar
                .GroupBy(k => k.CekiSatiriId)
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<GridSatirSeferi>)g.Select(k => new GridSatirSeferi
                    {
                        SeferId = k.GridSeferiId,
                        SeferNo = k.SeferNo,
                        AracPlaka = k.AracPlaka is null ? null : GridSeferService.PlakaGosterim(k.AracPlaka),
                        Miktar = k.Miktar,
                        TeslimAlinanMiktar = k.TeslimAlinanMiktar,
                        Durum = k.Durum
                    }).ToList());
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn)
        {
            logger.LogWarning(
                "Grid sevk kayıtları tablosu ya da kolonu bulunamadı (betik 20261127_02_Grid_Seferleri uygulanmamış ya da eksik); ürün listesi sefer bilgisi olmadan döndü.");
            return Bos;
        }
    }
}

/// <summary>
/// Satır silme yolunun kayıt kapanışı: silinecek satırların açık kayıtları aynı kaydetmede kapanır (hiç teslim
/// alınmamış Geri Alındı, kısmen alınmış Eksik Teslim; <see cref="GridSevkKaydiKurali.SilinenSatirDurumu"/>). Kayıtlar
/// izlenen nesne olarak değiştirilir ve satır bağı boşaltılır (veritabanındaki SET NULL ile aynı), kopyalar kalır.
/// </summary>
internal sealed class GridSevkKaydiKapatici(AppDbContext context) : IGridSevkKaydiKapatici
{
    public async Task SatirKayitlariniKapatAsync(IReadOnlyCollection<int> cekiSatiriIdler, CancellationToken cancellationToken)
    {
        if (cekiSatiriIdler.Count == 0 || !await GridSevkKaydiTablosu.VarMiAsync(context, cancellationToken))
            return;
        var idler = cekiSatiriIdler.Distinct().ToList();
        await GridSevkKaydiTablosu.AcikKayitliSatirlariKilitleAsync(
            context, context.GridSevkKayitlari.Where(k => k.CekiSatiriId.HasValue && idler.Contains(k.CekiSatiriId.Value)),
            cancellationToken);
        var kayitlar = await context.GridSevkKayitlari
            .Where(k => k.CekiSatiriId.HasValue && idler.Contains(k.CekiSatiriId.Value) && !k.PartiKapandi)
            .ToListAsync(cancellationToken);
        foreach (var kayit in kayitlar)
        {
            if (kayit.Durum is GridSevkKaydiDurum.Yolda or GridSevkKaydiDurum.TeslimAlinmadi)
                kayit.Durum = GridSevkKaydiKurali.SilinenSatirDurumu(kayit.Miktar, kayit.TeslimAlinanMiktar);
            kayit.PartiKapandi = true;
            // Bağ burada boşaltılır: EF, satırla ilişkisi izlenmeyen kayıtların FK'sini silmeden önce kendisi boşaltmaz.
            kayit.CekiSatiriId = null;
        }
    }
}

/// <summary>Kayıt tablosu var mı (betik 41 uygulanmadan önce silme yolları bozulmasın).</summary>
internal static class GridSevkKaydiTablosu
{
    public static async Task<bool> VarMiAsync(AppDbContext context, CancellationToken cancellationToken) =>
        (await context.Database
            .SqlQueryRaw<bool>("SELECT to_regclass('\"GridSevkKayitlari\"') IS NOT NULL AS \"Value\"")
            .ToListAsync(cancellationToken)).Single();

    /// <summary>
    /// Açık kaydı olan satırları uzlaştırmayla aynı danışma kilidiyle (satır kimliği sırasıyla) kilitler: kapanış ile aynı
    /// satırın commit sonrası uzlaştırması birbirinin yazdığını ezmesin. Kilit yalnız açık bir transaction içinde anlamlıdır
    /// (transaction sonunda kalkar); satır silme yolu transaction'sız çağrılırsa alınmaz. Uzlaştırma silinmiş satırı
    /// okumadığı için o yolda kalan yarış yalnız aynı anda koşan bir uzlaştırmanın teslim durumunu ezmesidir.
    /// Yalnız açık kaydı olan satırlar kilitlenir (silinen projede genellikle birkaç satır): kilit tablosu taşmaz.
    /// </summary>
    public static async Task AcikKayitliSatirlariKilitleAsync(
        AppDbContext context, IQueryable<GridSevkKaydi> kayitlar, CancellationToken cancellationToken)
    {
        if (context.Database.CurrentTransaction is null)
            return;
        var satirlar = await kayitlar
            .Where(k => !k.PartiKapandi && k.CekiSatiriId.HasValue)
            .Select(k => k.CekiSatiriId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (satirlar.Count > 0)
            await GridSevkKaydiUzlastirici.SatirKilidiAlAsync(context, satirlar, cancellationToken);
    }

    /// <summary>
    /// Projenin açık kayıtlarını toplu kapatır (proje silme, satırlar <c>ExecuteDelete</c> ile silindiği için interceptor
    /// ve EF bağı atlanır). Silme transaction'ı içinde, satırlar silinmeden önce çağrılır.
    /// </summary>
    public static async Task ProjeKayitlariniKapatAsync(AppDbContext context, int projeId, CancellationToken cancellationToken)
    {
        if (!await VarMiAsync(context, cancellationToken))
            return;
        var projeKayitlari = context.GridSevkKayitlari
            .Where(k => k.ProjeId == projeId || (k.CekiSatiri != null && k.CekiSatiri.Ceki.ProjeId == projeId));
        await AcikKayitliSatirlariKilitleAsync(context, projeKayitlari, cancellationToken);
        await projeKayitlari
            .Where(k => !k.PartiKapandi)
            .ExecuteUpdateAsync(set => set
                .SetProperty(k => k.Durum, k =>
                    k.Durum != GridSevkKaydiDurum.Yolda && k.Durum != GridSevkKaydiDurum.TeslimAlinmadi ? k.Durum
                    : k.TeslimAlinanMiktar <= 0 ? GridSevkKaydiDurum.GeriAlindi
                    : k.TeslimAlinanMiktar < k.Miktar ? GridSevkKaydiDurum.EksikTeslim
                    : GridSevkKaydiDurum.TeslimAlindi)
                .SetProperty(k => k.PartiKapandi, true)
                // Bağlar burada boşaltılır (veritabanındaki SET NULL ile aynı): bu transaction'da güncellenmiş satırın
                // FK'si sonraki cascade adımında yeniden denetlenir ve silinmekte olan satıra işaret ederse ihlal olur.
                .SetProperty(k => k.CekiSatiriId, (int?)null)
                .SetProperty(k => k.ProjeId, (int?)null), cancellationToken);
    }
}
