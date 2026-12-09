using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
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
        catch (PostgresException ex) when (TabloYok(ex))
        {
            logger.LogWarning(
                "Grid sevk kayıtları tablosu ya da kolonu bulunamadı (betik 20261127_02_Grid_Seferleri uygulanmamış ya da eksik); ürün listesi sefer bilgisi olmadan döndü.");
            return Bos;
        }
    }

    public async Task<IReadOnlyDictionary<int, IReadOnlyList<GridIrsaliyesizKayit>>> IrsaliyesizKayitlarAsync(
        IReadOnlyCollection<int> cekiSatiriIdler, CancellationToken cancellationToken)
    {
        if (cekiSatiriIdler.Count == 0)
            return new Dictionary<int, IReadOnlyList<GridIrsaliyesizKayit>>();
        var idler = cekiSatiriIdler.Distinct().ToList();
        try
        {
            var kayitlar = await context.GridSevkKayitlari.AsNoTracking()
                .Where(GridIrsaliyeKurali.IrsaliyesizKayitIfadesi)
                .Where(k => idler.Contains(k.CekiSatiriId!.Value))
                .OrderBy(k => k.Id)
                .Select(k => new { SatirId = k.CekiSatiriId!.Value, k.Id, k.Miktar })
                .ToListAsync(cancellationToken);
            return kayitlar.GroupBy(k => k.SatirId).ToDictionary(
                g => g.Key, g => (IReadOnlyList<GridIrsaliyesizKayit>)g.Select(k => new GridIrsaliyesizKayit(k.Id, k.Miktar)).ToList());
        }
        catch (PostgresException ex) when (TabloYok(ex))
        {
            logger.LogWarning("Grid sevk kayıtları tablosu ya da kolonu bulunamadı; Grid Sahası irsaliyesiz kayıtlar olmadan döndü.");
            return new Dictionary<int, IReadOnlyList<GridIrsaliyesizKayit>>();
        }
    }

    public async Task<int> IrsaliyesizSevkSayisiAsync(ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken)
    {
        try
        {
            // Y-21: sayı, liste ile aynı kapsamdan (yalnız görünen projelerin kayıtları).
            return await context.GridSevkKayitlari.AsNoTracking()
                .ProjesiGorunenler(kapsam, k => k.Proje)
                .CountAsync(GridIrsaliyeKurali.IrsaliyesizKayitIfadesi, cancellationToken);
        }
        catch (PostgresException ex) when (TabloYok(ex))
        {
            logger.LogWarning("Grid sevk kayıtları tablosu ya da kolonu bulunamadı; Grid Sahası irsaliyesiz sevk sayısı 0 döndü.");
            return 0;
        }
    }

    private static bool TabloYok(PostgresException ex) =>
        ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn;
}

/// <summary>
/// Satır silme yolunun kayıt kapanışı: silinecek satırların açık kayıtları aynı kaydetmede kapanır (hiç teslim
/// alınmamış Geri Alındı, kısmen alınmış Eksik Teslim; <see cref="GridSevkKaydiKurali.SilinenSatirDurumu"/>). Kayıtlar
/// izlenen nesne olarak değiştirilir ve satır bağı boşaltılır (veritabanındaki SET NULL ile aynı), kopyalar kalır.
/// </summary>
internal sealed class GridSevkKaydiKapatici(
    AppDbContext context, ICurrentUserService currentUser, ILogger<GridSevkKaydiKapatici> logger) : IGridSevkKaydiKapatici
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
        var geriAlinanlar = new Dictionary<int, int>();
        foreach (var kayit in kayitlar)
        {
            if (kayit.Durum is GridSevkKaydiDurum.Yolda or GridSevkKaydiDurum.TeslimAlinmadi)
            {
                kayit.Durum = GridSevkKaydiKurali.SilinenSatirDurumu(kayit.Miktar, kayit.TeslimAlinanMiktar);
                if (kayit.Durum == GridSevkKaydiDurum.GeriAlindi)
                {
                    kayit.GeriAlinmaTarihi = TurkeyTime.Now;
                    if (kayit.GridSeferiId is { } seferId)
                        geriAlinanlar[seferId] = geriAlinanlar.GetValueOrDefault(seferId) + 1;
                }
            }
            kayit.PartiKapandi = true;
            // Bağ burada boşaltılır: EF, satırla ilişkisi izlenmeyen kayıtların FK'sini silmeden önce kendisi boşaltmaz.
            kayit.CekiSatiriId = null;
        }
        await GridSevkKaydiTablosu.IrsaliyeleriRevizeEtAsync(context, geriAlinanlar, logger, currentUser.IslemKullaniciId, cancellationToken);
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
        if (satirlar.Count == 0)
            return;
        // Uzlaştırmayla aynı sıra: önce tablo yazma kilidi, sonra danışma kilidi. İrsaliye komutu (tablo kilidini
        // tutarken danışma kilidi bekler) ile bu kapanış birbirini kilitlenmeye sokmaz.
        await GridSevkKaydiUzlastirici.YazmaKilidiAlAsync(context, cancellationToken);
        await GridSevkKaydiUzlastirici.SatirKilidiAlAsync(context, satirlar, cancellationToken);
    }

    /// <summary>
    /// Satır/proje silmede geri alınan seferli kayıtların yola çıkmış seferlerinde irsaliye revizyonu bir artar (sefer
    /// başına, kapatma başına bir) ve numarasız bilgi logu yazılır. Seferler silme transaction'ında kilitlenir. Satır silme
    /// izlenen nesneyle (çağıranın kaydetmesi yazar), proje silme <paramref name="hemenYaz"/> ile doğrudan (ExecuteUpdate) günceller.
    /// </summary>
    public static async Task IrsaliyeleriRevizeEtAsync(
        AppDbContext context, IReadOnlyDictionary<int, int> geriAlinanlar, ILogger logger, int? kullaniciId,
        CancellationToken cancellationToken, bool hemenYaz = false)
    {
        if (geriAlinanlar.Count == 0)
            return;
        var idler = geriAlinanlar.Keys.Order().ToArray();
        if (hemenYaz)
        {
            // Proje silme izlenen nesne kaydetmez (ExecuteDelete akışı): sefer satırı doğrudan güncellenir; geri alınan
            // kaydı olan her seferde artış birdir (GridIrsaliyeKurali.YeniRevizyonNo ile aynı).
            var simdi = TurkeyTime.Now;
            await context.GridSeferleri.Where(s => idler.Contains(s.Id) && s.Durum == GridSeferDurum.Yolda)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(s => s.IrsaliyeRevizyonNo, s => s.IrsaliyeRevizyonNo + 1)
                    .SetProperty(s => s.UpdatedDate, simdi), cancellationToken);
            var revizeler = await context.GridSeferleri.AsNoTracking()
                .Where(s => idler.Contains(s.Id) && s.Durum == GridSeferDurum.Yolda)
                .Select(s => new { s.Id, s.IrsaliyeRevizyonNo })
                .ToListAsync(cancellationToken);
            foreach (var r in revizeler)
                GridSevkKaydiUzlastirici.IrsaliyeRevizyonLogu(logger, r.Id, geriAlinanlar[r.Id], r.IrsaliyeRevizyonNo, kullaniciId);
            return;
        }
        var seferler = await context.GridSeferleri
            .FromSql($"SELECT *, xmin FROM \"GridSeferleri\" WHERE \"Id\" = ANY({idler}) AND \"Durum\" = 2 ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(cancellationToken);
        foreach (var sefer in seferler)
        {
            sefer.IrsaliyeRevizyonNo = GridIrsaliyeKurali.YeniRevizyonNo(sefer.IrsaliyeRevizyonNo, geriAlinanlar[sefer.Id]);
            sefer.UpdatedDate = TurkeyTime.Now;
            GridSevkKaydiUzlastirici.IrsaliyeRevizyonLogu(logger, sefer.Id, geriAlinanlar[sefer.Id], sefer.IrsaliyeRevizyonNo, kullaniciId);
        }
    }

    /// <summary>
    /// Projenin açık kayıtlarını toplu kapatır (proje silme, satırlar <c>ExecuteDelete</c> ile silindiği için interceptor
    /// ve EF bağı atlanır). Silme transaction'ı içinde, satırlar silinmeden önce çağrılır.
    /// </summary>
    public static async Task ProjeKayitlariniKapatAsync(
        AppDbContext context, int projeId, ILogger logger, int? kullaniciId, CancellationToken cancellationToken)
    {
        if (!await VarMiAsync(context, cancellationToken))
            return;
        var projeKayitlari = context.GridSevkKayitlari
            .Where(k => k.ProjeId == projeId || (k.CekiSatiri != null && k.CekiSatiri.Ceki.ProjeId == projeId));
        await AcikKayitliSatirlariKilitleAsync(context, projeKayitlari, cancellationToken);
        // Kapanışta geri alınacak (teslimsiz) seferli kayıtlar: yola çıkmış seferin irsaliyesi revize olur.
        var geriAlinanlar = (await projeKayitlari
                .Where(k => !k.PartiKapandi && k.GridSeferiId.HasValue && k.TeslimAlinanMiktar <= 0 &&
                            (k.Durum == GridSevkKaydiDurum.Yolda || k.Durum == GridSevkKaydiDurum.TeslimAlinmadi))
                .GroupBy(k => k.GridSeferiId!.Value)
                .Select(g => new { SeferId = g.Key, Sayi = g.Count() })
                .ToListAsync(cancellationToken))
            .ToDictionary(x => x.SeferId, x => x.Sayi);
        await IrsaliyeleriRevizeEtAsync(context, geriAlinanlar, logger, kullaniciId, cancellationToken, hemenYaz: true);
        var simdi = TurkeyTime.Now;
        await projeKayitlari
            .Where(k => !k.PartiKapandi)
            .ExecuteUpdateAsync(set => set
                .SetProperty(k => k.Durum, k =>
                    k.Durum != GridSevkKaydiDurum.Yolda && k.Durum != GridSevkKaydiDurum.TeslimAlinmadi ? k.Durum
                    : k.TeslimAlinanMiktar <= 0 ? GridSevkKaydiDurum.GeriAlindi
                    : k.TeslimAlinanMiktar < k.Miktar ? GridSevkKaydiDurum.EksikTeslim
                    : GridSevkKaydiDurum.TeslimAlindi)
                // Bu kapanışta geri alınan (teslimsiz açık) kayda geri alma anı; diğerlerininki değişmez.
                .SetProperty(k => k.GeriAlinmaTarihi, k =>
                    (k.Durum == GridSevkKaydiDurum.Yolda || k.Durum == GridSevkKaydiDurum.TeslimAlinmadi) && k.TeslimAlinanMiktar <= 0
                        ? simdi
                        : k.GeriAlinmaTarihi)
                .SetProperty(k => k.PartiKapandi, true)
                // ExecuteUpdate denetim alanını yazmaz; irsaliyenin "kesimden sonra geri alınan" bölümü bu tarihi okur.
                .SetProperty(k => k.UpdatedDate, simdi)
                // Bağlar burada boşaltılır (veritabanındaki SET NULL ile aynı): bu transaction'da güncellenmiş satırın
                // FK'si sonraki cascade adımında yeniden denetlenir ve silinmekte olan satıra işaret ederse ihlal olur.
                .SetProperty(k => k.CekiSatiriId, (int?)null)
                .SetProperty(k => k.ProjeId, (int?)null), cancellationToken);
    }
}
