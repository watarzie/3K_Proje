using System.Data;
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
/// Grid sevk kayıtlarının commit sonrası uzlaştırması. Ayrı bir bağlantıda, en çok <see cref="ParcaBoyutu"/> satırlık
/// parçalar hâlinde kısa READ COMMITTED transaction'lar açar: önce kayıt tablosunda yazma kilidi (ROW EXCLUSIVE; irsaliye
/// komutu tabloyu kendi transaction'ı boyunca SHARE ROW EXCLUSIVE ile tuttuğu için onun bitmesini bekler, uzlaştırmalar
/// birbirini beklemez), sonra satır başına <c>pg_advisory_xact_lock</c> (aynı satırı uzlaştıran iki işlem sıraya girer;
/// parça sınırı kilit tablosunu taşırmaz), satırların GÜNCEL parti değerlerini ve aktif parti kayıtlarını okur,
/// <see cref="GridSevkKaydiKurali.Uzlastir"/> ile yazar. Yeni kayıt sefersizdir (sefere yalnız irsaliye komutları yazar).
/// Durum tabanlıdır: aynı uzlaştırma ikinci kez koşarsa bir şey yazmaz. İş transaction'ının dışındadır; Grid/3K
/// kilitlerine ve Serializable denetimine katılmaz.
/// </summary>
internal static class GridSevkKaydiUzlastirici
{
    /// <summary>Uzlaştırma kilidinin advisory lock alanı (ASCII "3KGS"); anahtar çeki satırı kimliğidir.</summary>
    internal const int KilitAlani = 860571475;

    /// <summary>Bir transaction'da uzlaştırılan en çok satır (her satır bir danışma kilidi alır).</summary>
    internal const int ParcaBoyutu = 500;

    /// <summary>
    /// Tablo yazma kilidi ve danışma kilitleri için en uzun bekleme (PostgreSQL <c>lock_timeout</c>; kalite onayı
    /// uzlaştırmasıyla aynı kalıp). Bir irsaliye komutu tabloyu tutarken iş isteği uzun süre takılmasın: aşılırsa parça bir
    /// kez yeniden denenir, yine olmazsa hata çağırana döner (interceptor numarasız Error loglar; eksik kayıt yalnız
    /// satırın sonraki Grid sevk miktarı değişikliğinde yeniden kurulur, 3K teslimi onarmaz).
    /// </summary>
    internal const string KilitBeklemeSiniri = "5s";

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
        // Kesilmiş irsaliyenin içerik değişikliği bu uzlaştırmada seferin revizyonunu bir kez artırır; parçalar ayrı
        // transaction olduğu için artan seferler parçalar boyunca izlenir.
        var revizyonuArtanlar = new HashSet<int>();
        foreach (var parca in satirlar.Keys.Order().Chunk(ParcaBoyutu))
        {
            for (var deneme = 1; ; deneme++)
            {
                // Başarısız denemenin işaretlediği revizyonlar yazılmadı: yeniden denemede yeniden sayılabilsin.
                var oncekiRevizyonlar = new HashSet<int>(revizyonuArtanlar);
                try
                {
                    await using var db = new AppDbContext(options);
                    await ParcayiUzlastirAsync(db, parca, satirlar, currentUser, revizyonuArtanlar, logger, cancellationToken);
                    break;
                }
                catch (Exception ex) when (deneme == 1 && KilitBeklemesiAsildi(ex))
                {
                    // Kilit bekleme sınırı aşıldı (ör. uzun bir irsaliye komutu): transaction geri alındı, bir kez daha denenir.
                    revizyonuArtanlar.Clear();
                    revizyonuArtanlar.UnionWith(oncekiRevizyonlar);
                    logger.LogWarning(
                        "Grid sevk kayıtlarının uzlaştırması kilit beklemesini aştı ({SatirSayisi} satır); bir kez yeniden deneniyor.",
                        parca.Length);
                }
            }
        }
    }

    /// <summary>
    /// Kilit bekleme sınırı aşıldı mı (PostgreSQL 55P03): kilit komutlarında doğrudan <see cref="PostgresException"/>,
    /// <c>SaveChangesAsync</c> sırasında ise <see cref="DbUpdateException"/> içine sarılı gelir.
    /// </summary>
    internal static bool KilitBeklemesiAsildi(Exception ex) =>
        ex is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable } ||
        ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable } };

    private static async Task ParcayiUzlastirAsync(
        AppDbContext db, int[] idler, IReadOnlyDictionary<int, GridSevkIpucu> ipuclari, ICurrentUserService currentUser,
        HashSet<int> revizyonuArtanlar, ILogger logger, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '" + KilitBeklemeSiniri + "'", cancellationToken);
        await YazmaKilidiAlAsync(db, cancellationToken);
        await SatirKilidiAlAsync(db, idler, cancellationToken);

        var simdi = TurkeyTime.Now;
        var guncel = await GuncelSatirlarAsync(db, idler, cancellationToken);
        var aktifKayitlar = await AktifPartiKayitlariAsync(db, idler, cancellationToken);
        var yeniKayitlar = new List<GridSevkKaydi>();
        foreach (var satir in guncel)
        {
            // Commit sonrası yazılan kayıt her zaman sefersizdir: sefere (irsaliyeye) yalnız irsaliye komutu kendi
            // transaction'ında yazar. İpucunda sefer olsa da yok sayılır.
            var ipucu = ipuclari[satir.Id] with { SeferId = null };
            var karar = GridSevkKaydiKurali.Uzlastir(satir.Degerler, aktifKayitlar.GetValueOrDefault(satir.Id) ?? [], ipucu);
            foreach (var kayit in karar.Yeni)
            {
                YeniKaydiDoldur(kayit, satir, simdi, currentUser.IslemKullaniciId);
                yeniKayitlar.Add(kayit);
            }
        }

        GeriAlmaTarihleriniYaz(db, simdi);
        await IcerikRevizyonlariniYazAsync(db, simdi, currentUser.IslemKullaniciId, revizyonuArtanlar, logger, cancellationToken);
        db.GridSevkKayitlari.AddRange(yeniKayitlar);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Kayıt tablosunda yazma kilidi (ROW EXCLUSIVE; kendisiyle çakışmaz): irsaliye komutunun tablo kilidi
    /// (<see cref="GridIrsaliyeKayitService"/>, SHARE ROW EXCLUSIVE) varken bekler. Danışma kilidinden ÖNCE alınır; irsaliye
    /// komutu da aynı sırayı izlediği için ikisi birbirini kilitlenmeye (deadlock) sokmaz.
    /// </summary>
    internal static Task YazmaKilidiAlAsync(AppDbContext db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync("LOCK TABLE \"GridSevkKayitlari\" IN ROW EXCLUSIVE MODE", cancellationToken);

    /// <summary>Kimlik sırasıyla kilitlenir: aynı satırları uzlaştıran iki işlem birbirini kilitlenmeye (deadlock) sokmaz.</summary>
    internal static Task SatirKilidiAlAsync(AppDbContext db, IReadOnlyCollection<int> idler, CancellationToken cancellationToken)
    {
        var sirali = idler.Distinct().Order().ToArray();
        return db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({KilitAlani}, x) FROM (SELECT unnest({sirali}) AS x ORDER BY 1) AS sirali",
            cancellationToken);
    }

    /// <summary>Satırların güncel parti değerleri ve kayıt kopyaları (veritabanından; aynı transaction'ın yazdıkları dahil).</summary>
    internal static Task<List<GuncelSatir>> GuncelSatirlarAsync(AppDbContext db, IReadOnlyCollection<int> idler, CancellationToken cancellationToken) =>
        db.CekiSatirlari.AsNoTracking()
            .Where(s => idler.Contains(s.Id))
            .Select(s => new GuncelSatir(
                s.Id, new GridSevkPartiDegerleri(s.GridSevkMiktari, s.AktifGridSevkKarsilananMiktari,
                    s.AktifGridSevkPartisiErkenSonuclandirildiMi, s.UcKDurumuId, s.GelenMiktar),
                s.BarkodNo, s.Aciklama, s.FiiliSandikNo ?? s.CekideGecenSandikNo, s.BirimId,
                s.Ceki.ProjeId, s.Ceki.Proje.ProjeNo, s.Ceki.Proje.ProjeTipiId))
            .ToListAsync(cancellationToken);

    /// <summary>Satırların en büyük parti numaralı kayıtları (izlenen nesneler; kural yerinde değiştirir).</summary>
    internal static async Task<Dictionary<int, List<GridSevkKaydi>>> AktifPartiKayitlariAsync(
        AppDbContext db, IReadOnlyCollection<int> idler, CancellationToken cancellationToken)
    {
        var kayitlar = db.GridSevkKayitlari;
        return (await kayitlar
                .Where(k => k.CekiSatiriId.HasValue && idler.Contains(k.CekiSatiriId.Value) &&
                            k.PartiNo == kayitlar.Where(x => x.CekiSatiriId == k.CekiSatiriId).Max(x => x.PartiNo))
                .ToListAsync(cancellationToken))
            .GroupBy(k => k.CekiSatiriId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());
    }

    /// <summary>Kuralın ürettiği yeni kaydın satır/proje kopyaları, sevk anı ve kullanıcısı.</summary>
    internal static void YeniKaydiDoldur(GridSevkKaydi kayit, GuncelSatir satir, DateTime simdi, int? kullaniciId)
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
        kayit.SevkEdenKullaniciId = kullaniciId;
    }

    /// <summary>Geri alma anı: Geri Alındı'ya geçen kayda şimdiki an, çıkan kayda boş (irsaliyenin geri alınanlar bölümü okur).</summary>
    internal static void GeriAlmaTarihleriniYaz(AppDbContext db, DateTime simdi)
    {
        foreach (var giris in db.ChangeTracker.Entries<GridSevkKaydi>().Where(e => e.State != EntityState.Added))
            giris.Entity.GeriAlinmaTarihi = GridIrsaliyeKurali.GeriAlinmaTarihi(
                giris.Property(k => k.Durum).OriginalValue, giris.Entity.Durum, giris.Entity.GeriAlinmaTarihi, simdi);
    }

    /// <summary>
    /// Var olan kayıtlarda irsaliye içeriği değişimi (miktar azaldı, geri alındı ya da geri alınmışlıktan çıktı): yola
    /// çıkmış seferin revizyonu bu uzlaştırmada bir kez artar ve numarasız bilgi logu yazılır. Seferler <c>FOR UPDATE</c>
    /// okunur; revize olan seferin satırına dokunulur (güncelleme tarihi), aynı anda o seferi okumuş Serializable işlem
    /// eşzamanlılık hatasıyla (409) durur. <paramref name="haricSeferId"/> (irsaliye komutunun kendi seferi) kendi
    /// revizyonunu ayrıca yönetir. Teslim dağıtımı ve parti kapanışı içerik değildir.
    /// </summary>
    internal static async Task IcerikRevizyonlariniYazAsync(
        AppDbContext db, DateTime simdi, int? kullaniciId, HashSet<int> revizyonuArtanlar, ILogger logger,
        CancellationToken cancellationToken, int? haricSeferId = null)
    {
        var degisimler = db.ChangeTracker.Entries<GridSevkKaydi>()
            .Where(e => e.State != EntityState.Added && e.Entity.GridSeferiId.HasValue && e.Entity.GridSeferiId != haricSeferId &&
                        GridIrsaliyeKurali.IcerikDegisti(e.Property(k => k.Miktar).OriginalValue, e.Property(k => k.Durum).OriginalValue,
                            e.Entity.Miktar, e.Entity.Durum))
            .GroupBy(e => e.Entity.GridSeferiId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());
        var seferIdler = degisimler.Keys.Order().ToArray();
        if (seferIdler.Length == 0)
            return;

        var seferler = await db.GridSeferleri
            .FromSql($"SELECT *, xmin FROM \"GridSeferleri\" WHERE \"Id\" = ANY({seferIdler}) ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(cancellationToken);
        foreach (var sefer in seferler)
        {
            // Kesilmiş irsaliye (yola çıkmış sefer, ek süresinden bağımsız) her içerik değişikliğinde revizyon alır.
            if (sefer.Durum != GridSeferDurum.Yolda || !revizyonuArtanlar.Add(sefer.Id))
                continue;
            sefer.UpdatedDate = simdi;
            sefer.IrsaliyeRevizyonNo = GridIrsaliyeKurali.YeniRevizyonNo(sefer.IrsaliyeRevizyonNo, degisimler[sefer.Id]);
            IrsaliyeRevizyonLogu(logger, sefer.Id, degisimler[sefer.Id], sefer.IrsaliyeRevizyonNo, kullaniciId);
        }
    }

    /// <summary>İrsaliye revizyonunun numarasız izi: sefer, değişen kayıt sayısı, yeni revizyon ve kullanıcı.</summary>
    internal static void IrsaliyeRevizyonLogu(ILogger logger, int seferId, int kayitSayisi, int revizyonNo, int? kullaniciId) =>
        logger.LogInformation(
            "Grid sefer irsaliyesi revize edildi: sefer {SeferId}, {KayitSayisi} kayıt, yeni revizyon {RevizyonNo}, kullanıcı {KullaniciId}.",
            seferId, kayitSayisi, revizyonNo, kullaniciId);

    /// <summary>Satırın uzlaştırmada okunan güncel değerleri ve yeni kayıtlara yazılan kopyaları.</summary>
    internal sealed record GuncelSatir(
        int Id, GridSevkPartiDegerleri Degerler, string BarkodNo, string Aciklama, string? SandikNo, int BirimId, int ProjeId,
        string ProjeNo, int ProjeTipiId);
}
