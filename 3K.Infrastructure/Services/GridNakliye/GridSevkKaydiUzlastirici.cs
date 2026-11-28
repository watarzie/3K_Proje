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
        // İrsaliyeye sonradan ek bu uzlaştırmada seferin revizyonunu bir kez artırır; parçalar ayrı transaction olduğu için
        // artan seferler parçalar boyunca izlenir.
        var revizyonuArtanlar = new HashSet<int>();
        foreach (var parca in satirlar.Keys.Order().Chunk(ParcaBoyutu))
        {
            await using var db = new AppDbContext(options);
            await ParcayiUzlastirAsync(db, parca, satirlar, currentUser, revizyonuArtanlar, logger, cancellationToken);
        }
    }

    private static async Task ParcayiUzlastirAsync(
        AppDbContext db, int[] idler, IReadOnlyDictionary<int, GridSevkIpucu> ipuclari, ICurrentUserService currentUser,
        HashSet<int> revizyonuArtanlar, ILogger logger, CancellationToken cancellationToken)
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

        // Geri alma anı: Geri Alındı'ya geçen kayda şimdiki an, çıkan kayda boş (irsaliyenin geri alınanlar bölümü okur).
        foreach (var giris in db.ChangeTracker.Entries<GridSevkKaydi>().Where(e => e.State != EntityState.Added))
            giris.Entity.GeriAlinmaTarihi = GridIrsaliyeKurali.GeriAlinmaTarihi(
                giris.Property(k => k.Durum).OriginalValue, giris.Entity.Durum, giris.Entity.GeriAlinmaTarihi, simdi);

        // Var olan kayıtlarda irsaliye içeriği değişimi (miktar azaldı, geri alındı): yola çıkmış seferin revizyonu artar.
        var icerikDegisimleri = db.ChangeTracker.Entries<GridSevkKaydi>()
            .Where(e => e.State != EntityState.Added && e.Entity.GridSeferiId.HasValue &&
                        GridIrsaliyeKurali.IcerikDegisti(e.Property(k => k.Miktar).OriginalValue, e.Property(k => k.Durum).OriginalValue,
                            e.Entity.Miktar, e.Entity.Durum))
            .GroupBy(e => e.Entity.GridSeferiId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());
        await SeferleriDenetleAsync(db, yeniKayitlar, icerikDegisimleri, simdi, currentUser.IslemKullaniciId, revizyonuArtanlar, logger,
            cancellationToken);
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
    /// Seferli yeni kayıtların ve içeriği değişen kayıtların seferleri <c>FOR UPDATE</c> ile okunur; yeni kayıt seferin GÜNCEL
    /// durumuna göre yazılır (<see cref="GridIrsaliyeKurali.EkDurumu"/>; sevk commit'i ile bu uzlaştırma arasında sefer
    /// iptal edilmiş, yola çıkmış ya da ek süresini aşmış olabilir):
    /// <list type="bullet">
    /// <item>Yükleniyor: kayıt seferle yazılır.</item>
    /// <item>Yola çıkmış, ek süresi içinde: kayıt seferle yazılır ve kesilmiş irsaliyeye sonradan eklenmiş işaretlenir
    /// (eklenme anı ve kullanıcı).</item>
    /// <item>İptal ya da ek süresi geçmiş: kayıt sefersiz yazılır ve uyarı loglanır.</item>
    /// </list>
    /// Yola çıkmış seferin irsaliyesi ek ya da içerik değişikliği (azalış, geri alma) aldıysa revizyonu bu uzlaştırmada bir
    /// kez artar ve numarasız bilgi logu yazılır. Kayıt alan ya da revize olan seferin satırına dokunulur (güncelleme
    /// tarihi): aynı anda o seferi okumuş Serializable işlem eşzamanlılık hatasıyla (409) durur.
    /// </summary>
    private static async Task SeferleriDenetleAsync(
        AppDbContext db, List<GridSevkKaydi> yeniKayitlar, IReadOnlyDictionary<int, int> icerikDegisimleri, DateTime simdi,
        int? kullaniciId, HashSet<int> revizyonuArtanlar, ILogger logger, CancellationToken cancellationToken)
    {
        var seferIdler = yeniKayitlar.Where(k => k.GridSeferiId.HasValue).Select(k => k.GridSeferiId!.Value)
            .Concat(icerikDegisimleri.Keys).Distinct().Order().ToArray();
        if (seferIdler.Length == 0)
            return;

        var seferler = await db.GridSeferleri
            .FromSql($"SELECT *, xmin FROM \"GridSeferleri\" WHERE \"Id\" = ANY({seferIdler}) ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(cancellationToken);
        var durumlar = seferler.ToDictionary(s => s.Id, s => GridIrsaliyeKurali.EkDurumu(s.Durum, s.CikisTarihi, simdi));
        var sefersizKalan = 0;
        var degisimler = icerikDegisimleri.ToDictionary(x => x.Key, x => x.Value);
        var kayitAlan = new HashSet<int>();
        foreach (var kayit in yeniKayitlar.Where(k => k.GridSeferiId.HasValue))
        {
            var seferId = kayit.GridSeferiId!.Value;
            switch (durumlar.GetValueOrDefault(seferId, GridSeferEkDurumu.Iptal))
            {
                case GridSeferEkDurumu.Yukleniyor:
                    kayitAlan.Add(seferId);
                    break;
                case GridSeferEkDurumu.IrsaliyeyeEk:
                    kayit.IrsaliyeSonrasiEklendi = true;
                    kayit.SefereEklenmeTarihi = simdi;
                    kayit.SefereEkleyenKullaniciId = kullaniciId;
                    kayitAlan.Add(seferId);
                    degisimler[seferId] = degisimler.GetValueOrDefault(seferId) + 1;
                    break;
                default:
                    kayit.GridSeferiId = null;
                    sefersizKalan++;
                    break;
            }
        }
        if (sefersizKalan > 0)
            logger.LogWarning(
                "Grid sevk kaydının seferi sevk ile kayıt arasında iptal edildi ya da irsaliye ek süresini aştı; {KayitSayisi} kayıt sefersiz yazıldı.",
                sefersizKalan);
        foreach (var sefer in seferler)
        {
            // Kesilmiş irsaliye (yola çıkmış sefer, ek süresinden bağımsız) her içerik değişikliğinde revizyon alır.
            var revize = sefer.Durum == GridSeferDurum.Yolda && degisimler.TryGetValue(sefer.Id, out var sayi) && sayi > 0 &&
                         revizyonuArtanlar.Add(sefer.Id);
            if (!revize && !kayitAlan.Contains(sefer.Id))
                continue;
            sefer.UpdatedDate = simdi;
            if (!revize)
                continue;
            sefer.IrsaliyeRevizyonNo = GridIrsaliyeKurali.YeniRevizyonNo(sefer.IrsaliyeRevizyonNo, degisimler[sefer.Id]);
            IrsaliyeRevizyonLogu(logger, sefer.Id, degisimler[sefer.Id], sefer.IrsaliyeRevizyonNo, kullaniciId);
        }
    }

    /// <summary>İrsaliye revizyonunun numarasız izi: sefer, değişen kayıt sayısı, yeni revizyon ve kullanıcı.</summary>
    internal static void IrsaliyeRevizyonLogu(ILogger logger, int seferId, int kayitSayisi, int revizyonNo, int? kullaniciId) =>
        logger.LogInformation(
            "Grid sefer irsaliyesi revize edildi: sefer {SeferId}, {KayitSayisi} kayıt, yeni revizyon {RevizyonNo}, kullanıcı {KullaniciId}.",
            seferId, kayitSayisi, revizyonNo, kullaniciId);

    private sealed record GuncelSatir(
        int Id, decimal? GridSevkMiktari, decimal? Karsilanan, bool? Erken, int UcKDurumuId, decimal GelenMiktar,
        string BarkodNo, string Aciklama, string? SandikNo, int BirimId, int ProjeId, string ProjeNo, int ProjeTipiId);
}
