using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Services.GridNakliye;

namespace _3K.Infrastructure.Services;

/// <summary>
/// İçeriği değişen sandıkların kalite onayını ve kalite kontrol maddelerini (C-20) iş commit'inden SONRA, ayrı bağlantıda kapatır
/// (<c>SandikKaliteOnayInterceptor</c> çağırır). Grid/3K handler'ları Serializable çalışır, kalite onayı komutları da;
/// onay tablosunu iş transaction'ında okumak ya da yazmak, eşzamanlı onay ile 3K teslimini farklı sandıklarda bile sayfa
/// düzeyi kilitler yüzünden serileştirme hatasına (409) düşürebilirdi. Bu sınıf iş transaction'ının SSI izine girmez.
/// <para>
/// Kısa READ COMMITTED transaction'da önce aday sandıkların <see cref="SandikKaliteOnayKilidi"/> kilidi alınır: onay
/// komutları aynı kilidi onay anını almadan önce alır, böylece kilit tutan (henüz commit edilmemiş) onay beklenir ve
/// kilitten sonraki ifade onu görür; kilitten sonra verilen onayın anı kesimden sonradır. Ardından açık onaylar kısmi
/// benzersiz indeksle (<c>SandikId = ANY</c>,
/// <c>KaldirmaTarihi IS NULL</c>) <c>FOR UPDATE</c> okunur; sandığın commit edilmiş güncel durumuyla
/// <see cref="SandikKaliteOnayKurali.GecerliMi(SandikKaliteOnayi, int, DateTime?)"/> geçerli olan ve kesim anından
/// (değişikliğin commit edildiği an) önce verilmiş onaylar "içerik değişti" ile kapatılır. Kontrol maddeleri aynı adımda,
/// aynı kurala göre kapatılır: açık maddeler de kısmi benzersiz indeksle <c>FOR UPDATE</c> okunur, geçerlilik
/// <see cref="SandikKaliteMaddeKurali.GecerliMi(SandikKaliteKontrolMaddesi, int, DateTime?, DateTime?)"/> ile (sandığın
/// commit edilmiş durumu ve son "Açıldı" olayı) hesaplanır, işaret anı kesimden önceyse kapatılır. Kesim anından sonra verilen onay
/// değişmiş içeriğe verilmiştir, dokunulmaz; karar anı ile commit arasında verilen onay ise düşer. İstisna: bu çalıştırmada
/// bir sandığın en az bir maddesi kapanıyorsa sandığın geçerli açık onayı da onay anına bakılmadan kapanır. Aksi halde
/// içerik commit'inden sonra kilidi uzlaştırmadan önce alan son madde (ya da onay) komutunun yazdığı onay kalır, eski
/// maddeler kapanır ve sandık "onaylı ama 1/N" görünürdü (onay bütün aktif maddelerin işaretli olmasıdır). Maddeler
/// tanımın aktif ya da pasif olmasından bağımsız kapanır (madde tanımı tablosu okunmaz). Durum tabanlıdır: aynı
/// anda elle kaldırılmış ya da kapatılmış kayıt kilit beklendikten sonra koşulu sağlamaz; ikinci çalıştırma bir şey
/// değiştirmez. Kilit ve satır beklemesi <see cref="KilitBeklemeSiniri"/> ile sınırlıdır; aşılırsa transaction geri alınır
/// ve bir kez yeniden denenir (Warning), ikinci aşımda hata çağırana döner ve Error loglanır (iş isteği uzun süre takılmaz;
/// <c>GridSevkKaydiUzlastirici</c> ile aynı kalıp). Bağlam interceptor'ları eklenmez (yalnız denetim alanları): uzlaştırma kendini
/// yeniden tetiklemez.
/// </para>
/// </summary>
internal static class SandikKaliteOnayUzlastirici
{
    /// <summary>Danışma kilidi ve <c>FOR UPDATE</c> için en uzun bekleme (PostgreSQL <c>lock_timeout</c>).</summary>
    internal const string KilitBeklemeSiniri = "2s";

    private const string KilitBeklemeKomutu = "SET LOCAL lock_timeout = '" + KilitBeklemeSiniri + "'";

    /// <param name="baglanti">İş bağlamının bağlantı cümlesi.</param>
    /// <param name="sandikKesimleri">Aday sandık → içerik değişikliğinin commit edildiği an (<c>TurkeyTime</c>).</param>
    /// <param name="currentUser">Kaldıran kullanıcı (<c>IslemKullaniciId</c>) ve denetim alanları.</param>
    /// <param name="kapatilanlar">Kapatılan onay kimlikleri (hata olursa log için kaydetmeden önce doldurulur).</param>
    /// <param name="kapatilanMaddeler">Kapatılan kontrol maddesi kimlikleri (log için, kaydetmeden önce doldurulur).</param>
    /// <param name="logger">Kilit aşımında yeniden deneme uyarısı için.</param>
    /// <param name="cancellationToken">İptal belirteci.</param>
    public static async Task DusurAsync(
        string baglanti, IReadOnlyDictionary<int, DateTime> sandikKesimleri, ICurrentUserService currentUser,
        List<int> kapatilanlar, List<int> kapatilanMaddeler, ILogger logger, CancellationToken cancellationToken)
    {
        if (sandikKesimleri.Count == 0)
            return;

        for (var deneme = 1; ; deneme++)
        {
            try
            {
                await DeneAsync(baglanti, sandikKesimleri, currentUser, kapatilanlar, kapatilanMaddeler, cancellationToken);
                return;
            }
            catch (Exception ex) when (deneme == 1 && GridSevkKaydiUzlastirici.KilitBeklemesiAsildi(ex))
            {
                // Kilit bekleme sınırı aşıldı (ör. uzun süren bir onay komutu): transaction geri alındı, hiçbir şey
                // kapanmadı; bir kez daha denenir. Kesimler aynı kalır, durum tabanlı karar güncel veriden yeniden verilir.
                kapatilanlar.Clear();
                kapatilanMaddeler.Clear();
                logger.LogWarning(
                    "Kalite onayı ve kontrol maddesi uzlaştırması kilit beklemesini aştı. Sandıklar: {SandikIdleri}; bir kez yeniden deneniyor.",
                    sandikKesimleri.Keys.Order().ToArray());
            }
        }
    }

    private static async Task DeneAsync(
        string baglanti, IReadOnlyDictionary<int, DateTime> sandikKesimleri, ICurrentUserService currentUser,
        List<int> kapatilanlar, List<int> kapatilanMaddeler, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(baglanti)
            .AddInterceptors(new AuditInterceptor(currentUser))
            .Options;
        await using var db = new AppDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await db.Database.ExecuteSqlRawAsync(KilitBeklemeKomutu, cancellationToken);

        var sandikIdleri = sandikKesimleri.Keys.Order().ToArray();
        // Onay komutlarıyla aynı sandık kilidi; bundan sonraki ifade, bekletilen onay commit edildiyse onu görür.
        await SandikKaliteOnayKilidi.KilitleAsync(db, sandikIdleri, cancellationToken);
        var enGecKesim = sandikKesimleri.Values.Max();
        // Kimlik sırasıyla kilitlenir; aynı anda kapatılan kayıt kilit beklendikten sonra koşulu sağlamaz ve atlanır. Onaylar
        // onay anından bağımsız okunur: maddesi kapanan sandığın kesimden sonraki onayı da kapanır (sınıf açıklaması).
        var aciklar = await db.SandikKaliteOnaylari
            .FromSqlInterpolated($"""
                SELECT * FROM "SandikKaliteOnaylari"
                WHERE "SandikId" = ANY({sandikIdleri}) AND "KaldirmaTarihi" IS NULL
                ORDER BY "Id" FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
        var maddeler = await db.SandikKaliteKontrolMaddeleri
            .FromSqlInterpolated($"""
                SELECT *, xmin FROM "SandikKaliteKontrolMaddeleri"
                WHERE "SandikId" = ANY({sandikIdleri}) AND "KaldirmaTarihi" IS NULL AND "IsaretTarihi" <= {enGecKesim}
                ORDER BY "Id" FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
        if (aciklar.Count == 0 && maddeler.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var ilgiliSandiklar = aciklar.Select(o => o.SandikId!.Value).Concat(maddeler.Select(m => m.SandikId)).Distinct().ToList();
        var sandiklar = await db.Sandiklar.AsNoTracking()
            .Where(s => ilgiliSandiklar.Contains(s.Id))
            .Select(s => new { s.Id, s.DurumId, s.KapanmaTarihi })
            .ToDictionaryAsync(s => s.Id, cancellationToken);
        // Sandık açıkken işaretlenmiş maddenin geçerliliği işaretten sonraki "Açıldı" olayına bakar (commit edilmiş durum).
        var maddeSandiklari = maddeler.Select(m => m.SandikId).Distinct().ToList();
        var sonAcilmalar = maddeSandiklari.Count == 0
            ? new Dictionary<int, DateTime>()
            : await db.SandikDurumOlaylari.AsNoTracking()
                .Where(o => o.SandikId.HasValue && maddeSandiklari.Contains(o.SandikId.Value) && o.Tur == SandikDurumOlayTuru.Acildi)
                .GroupBy(o => o.SandikId!.Value)
                .Select(g => new { SandikId = g.Key, Son = g.Max(o => o.Tarih) })
                .ToDictionaryAsync(x => x.SandikId, x => x.Son, cancellationToken);

        var simdi = TurkeyTime.Now;
        var maddesiKapananSandiklar = new HashSet<int>();
        foreach (var madde in maddeler)
        {
            if (madde.IsaretTarihi > sandikKesimleri[madde.SandikId] ||
                !sandiklar.TryGetValue(madde.SandikId, out var sandik) ||
                !SandikKaliteMaddeKurali.GecerliMi(madde, sandik.DurumId, sandik.KapanmaTarihi,
                    sonAcilmalar.TryGetValue(madde.SandikId, out var sonAcilma) ? sonAcilma : null))
                continue;
            SandikKaliteMaddeKurali.Kapat(madde, SandikKaliteOnayKaldirmaTuru.IcerikDegisti, currentUser.IslemKullaniciId, simdi);
            kapatilanMaddeler.Add(madde.Id);
            maddesiKapananSandiklar.Add(madde.SandikId);
        }
        foreach (var onay in aciklar)
        {
            var sandikId = onay.SandikId!.Value;
            if ((onay.OnayTarihi > sandikKesimleri[sandikId] && !maddesiKapananSandiklar.Contains(sandikId)) ||
                !sandiklar.TryGetValue(sandikId, out var sandik) ||
                !SandikKaliteOnayKurali.GecerliMi(onay, sandik.DurumId, sandik.KapanmaTarihi))
                continue;
            SandikKaliteOnayKurali.Kapat(onay, SandikKaliteOnayKaldirmaTuru.IcerikDegisti, currentUser.IslemKullaniciId, simdi);
            kapatilanlar.Add(onay.Id);
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
