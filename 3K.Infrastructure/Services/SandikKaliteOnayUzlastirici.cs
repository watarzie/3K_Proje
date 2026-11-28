using System.Data;
using Microsoft.EntityFrameworkCore;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services;

/// <summary>
/// İçeriği değişen sandıkların kalite onayını iş commit'inden SONRA, ayrı bağlantıda kapatır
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
/// (değişikliğin commit edildiği an) önce verilmiş onaylar "içerik değişti" ile kapatılır. Kesim anından sonra verilen onay
/// değişmiş içeriğe verilmiştir, dokunulmaz; karar anı ile commit arasında verilen onay ise düşer. Durum tabanlıdır: aynı
/// anda elle kaldırılmış ya da kapatılmış kayıt kilit beklendikten sonra koşulu sağlamaz; ikinci çalıştırma bir şey
/// değiştirmez. Kilit ve satır beklemesi <see cref="KilitBeklemeSiniri"/> ile sınırlıdır; aşılırsa hata çağırana döner ve
/// loglanır (iş isteği uzun süre takılmaz). Bağlam interceptor'ları eklenmez (yalnız denetim alanları): uzlaştırma kendini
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
    /// <param name="cancellationToken">İptal belirteci.</param>
    public static async Task DusurAsync(
        string baglanti, IReadOnlyDictionary<int, DateTime> sandikKesimleri, ICurrentUserService currentUser,
        List<int> kapatilanlar, CancellationToken cancellationToken)
    {
        if (sandikKesimleri.Count == 0)
            return;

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
        // Kimlik sırasıyla kilitlenir; aynı anda kapatılan kayıt kilit beklendikten sonra koşulu sağlamaz ve atlanır.
        var aciklar = await db.SandikKaliteOnaylari
            .FromSqlInterpolated($"""
                SELECT * FROM "SandikKaliteOnaylari"
                WHERE "SandikId" = ANY({sandikIdleri}) AND "KaldirmaTarihi" IS NULL AND "OnayTarihi" <= {enGecKesim}
                ORDER BY "Id" FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
        if (aciklar.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var onaySandiklari = aciklar.Select(o => o.SandikId!.Value).Distinct().ToList();
        var sandiklar = await db.Sandiklar.AsNoTracking()
            .Where(s => onaySandiklari.Contains(s.Id))
            .Select(s => new { s.Id, s.DurumId, s.KapanmaTarihi })
            .ToDictionaryAsync(s => s.Id, cancellationToken);

        var simdi = TurkeyTime.Now;
        foreach (var onay in aciklar)
        {
            if (onay.OnayTarihi > sandikKesimleri[onay.SandikId!.Value] ||
                !sandiklar.TryGetValue(onay.SandikId.Value, out var sandik) ||
                !SandikKaliteOnayKurali.GecerliMi(onay, sandik.DurumId, sandik.KapanmaTarihi))
                continue;
            SandikKaliteOnayKurali.Kapat(onay, SandikKaliteOnayKaldirmaTuru.IcerikDegisti, currentUser.IslemKullaniciId, simdi);
            kapatilanlar.Add(onay.Id);
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
