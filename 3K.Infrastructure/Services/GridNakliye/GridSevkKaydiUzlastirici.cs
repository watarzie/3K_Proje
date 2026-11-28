using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// Grid sevk kayıtlarının commit sonrası uzlaştırması. Ayrı bir bağlantıda, en çok <see cref="ParcaBoyutu"/> satırlık
/// parçalar hâlinde kısa READ COMMITTED transaction'lar açar: satır başına <c>pg_advisory_xact_lock</c> (aynı satırı
/// uzlaştıran iki işlem sıraya girer; parça sınırı kilit tablosunu taşırmaz), satırların GÜNCEL parti değerlerini ve
/// aktif parti kayıtlarını okur, <see cref="GridSevkKaydiKurali.Uzlastir"/> ile yazar. Durum tabanlıdır: aynı uzlaştırma
/// ikinci kez koşarsa bir şey yazmaz. İş transaction'ının dışındadır; Grid/3K kilitlerine ve Serializable denetimine
/// katılmaz.
/// </summary>
internal static class GridSevkKaydiUzlastirici
{
    /// <summary>Uzlaştırma kilidinin advisory lock alanı (ASCII "3KGS"); anahtar çeki satırı kimliğidir.</summary>
    internal const int KilitAlani = 860571475;

    /// <summary>Bir transaction'da uzlaştırılan en çok satır (her satır bir danışma kilidi alır).</summary>
    internal const int ParcaBoyutu = 500;

    public static async Task UzlastirAsync(
        string baglanti, IReadOnlyDictionary<int, GridSevkIpucu> satirlar, ICurrentUserService currentUser, ILogger logger,
        CancellationToken cancellationToken)
    {
        if (satirlar.Count == 0)
            return;

        // İş bağlamının interceptor'ları (bu sınıfı tetikleyen dahil) eklenmez: uzlaştırma kendini yeniden tetiklemez.
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(baglanti)
            .AddInterceptors(new AuditInterceptor(currentUser))
            .Options;
        foreach (var parca in satirlar.Keys.Order().Chunk(ParcaBoyutu))
        {
            await using var db = new AppDbContext(options);
            await ParcayiUzlastirAsync(db, parca, satirlar, currentUser, logger, cancellationToken);
        }
    }

    private static async Task ParcayiUzlastirAsync(
        AppDbContext db, int[] idler, IReadOnlyDictionary<int, GridSevkIpucu> ipuclari, ICurrentUserService currentUser,
        ILogger logger, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await SatirKilidiAlAsync(db, idler, cancellationToken);

        var guncel = await db.CekiSatirlari.AsNoTracking()
            .Where(s => idler.Contains(s.Id))
            .Select(s => new GuncelSatir(
                s.Id, s.GridSevkMiktari, s.AktifGridSevkKarsilananMiktari, s.AktifGridSevkPartisiErkenSonuclandirildiMi,
                s.UcKDurumuId, s.GelenMiktar, s.BarkodNo, s.Aciklama, s.FiiliSandikNo ?? s.CekideGecenSandikNo, s.BirimId,
                s.Ceki.ProjeId, s.Ceki.Proje.ProjeNo, s.Ceki.Proje.ProjeTipiId))
            .ToListAsync(cancellationToken);
        var kayitlar = db.GridSevkKayitlari;
        var aktifKayitlar = (await kayitlar
                .Where(k => k.CekiSatiriId.HasValue && idler.Contains(k.CekiSatiriId.Value) &&
                            k.PartiNo == kayitlar.Where(x => x.CekiSatiriId == k.CekiSatiriId).Max(x => x.PartiNo))
                .ToListAsync(cancellationToken))
            .GroupBy(k => k.CekiSatiriId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var simdi = TurkeyTime.Now;
        var yeniKayitlar = new List<GridSevkKaydi>();
        foreach (var satir in guncel)
        {
            var degerler = new GridSevkPartiDegerleri(
                satir.GridSevkMiktari, satir.Karsilanan, satir.Erken, satir.UcKDurumuId, satir.GelenMiktar);
            var karar = GridSevkKaydiKurali.Uzlastir(degerler, aktifKayitlar.GetValueOrDefault(satir.Id) ?? [], ipuclari[satir.Id]);
            foreach (var kayit in karar.Yeni)
            {
                kayit.CekiSatiriId = satir.Id;
                kayit.ProjeId = satir.ProjeId;
                kayit.ProjeNo = satir.ProjeNo;
                kayit.ProjeTipiId = satir.ProjeTipiId;
                kayit.BarkodNo = satir.BarkodNo;
                kayit.UrunAciklama = satir.Aciklama;
                kayit.SandikNo = satir.SandikNo ?? string.Empty;
                kayit.BirimId = satir.BirimId;
                kayit.SevkTarihi = simdi;
                kayit.SevkEdenKullaniciId = currentUser.IslemKullaniciId;
                yeniKayitlar.Add(kayit);
            }
        }

        await SeferleriDenetleAsync(db, yeniKayitlar, simdi, logger, cancellationToken);
        db.GridSevkKayitlari.AddRange(yeniKayitlar);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Kimlik sırasıyla kilitlenir: aynı satırları uzlaştıran iki işlem birbirini kilitlenmeye (deadlock) sokmaz.</summary>
    internal static Task SatirKilidiAlAsync(AppDbContext db, IReadOnlyCollection<int> idler, CancellationToken cancellationToken)
    {
        var sirali = idler.Distinct().Order().ToArray();
        return db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({KilitAlani}, x) FROM (SELECT unnest({sirali}) AS x ORDER BY 1) AS sirali",
            cancellationToken);
    }

    /// <summary>
    /// Sevk commit'i ile bu uzlaştırma arasında sefer iptal edilmiş ya da yola çıkmış olabilir. Seferli yeni kayıtların
    /// seferleri <c>FOR UPDATE</c> ile okunur: Yükleniyor değilse kayıt sefersiz yazılır ve uyarı loglanır; Yükleniyor ise
    /// sefer satırına dokunulur (güncelleme tarihi) ki aynı anda iptal / yola çıkış yapan Serializable işlem eşzamanlılık
    /// hatasıyla (409) dursun ve kalem sayısı karşılaştırmasını güncel yükle yeniden yapsın.
    /// </summary>
    private static async Task SeferleriDenetleAsync(
        AppDbContext db, List<GridSevkKaydi> yeniKayitlar, DateTime simdi, ILogger logger, CancellationToken cancellationToken)
    {
        var seferIdler = yeniKayitlar.Where(k => k.GridSeferiId.HasValue).Select(k => k.GridSeferiId!.Value).Distinct().Order().ToArray();
        if (seferIdler.Length == 0)
            return;

        var seferler = await db.GridSeferleri
            .FromSql($"SELECT *, xmin FROM \"GridSeferleri\" WHERE \"Id\" = ANY({seferIdler}) ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(cancellationToken);
        var yukleniyor = seferler.Where(s => s.Durum == GridSeferDurum.Yukleniyor).Select(s => s.Id).ToHashSet();
        var sefersizKalan = 0;
        foreach (var kayit in yeniKayitlar.Where(k => k.GridSeferiId.HasValue && !yukleniyor.Contains(k.GridSeferiId.Value)))
        {
            kayit.GridSeferiId = null;
            sefersizKalan++;
        }
        if (sefersizKalan > 0)
            logger.LogWarning(
                "Grid sevk kaydının seferi sevk ile kayıt arasında iptal edildi ya da yola çıktı; {KayitSayisi} kayıt sefersiz yazıldı.",
                sefersizKalan);
        foreach (var sefer in seferler.Where(s => yukleniyor.Contains(s.Id)))
            sefer.UpdatedDate = simdi;
    }

    private sealed record GuncelSatir(
        int Id, decimal? GridSevkMiktari, decimal? Karsilanan, bool? Erken, int UcKDurumuId, decimal GelenMiktar,
        string BarkodNo, string Aciklama, string? SandikNo, int BirimId, int ProjeId, string ProjeNo, int ProjeTipiId);
}
