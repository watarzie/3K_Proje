using Microsoft.EntityFrameworkCore;
using _3K.Core.Interfaces;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services;

/// <summary>
/// <see cref="ISandikKaliteOnayKilidi"/>: iki anahtarlı <c>pg_advisory_xact_lock(KilitAlani, sandikId)</c>. Danışma kilidi
/// tablo okuması değildir, Serializable denetimine (SSI) iz bırakmaz. Onay komutları iş bağlamında, commit sonrası
/// uzlaştırma (<see cref="SandikKaliteOnayUzlastirici"/>) kendi kısa transaction'ında alır; Grid/3K iş transaction'ı almaz.
/// </summary>
public sealed class SandikKaliteOnayKilidi(AppDbContext db) : ISandikKaliteOnayKilidi
{
    /// <summary>
    /// Danışma kilidi alanı (ASCII "3KKO"). Diğer iki anahtarlı alanlardan ayrıdır: Grid sevk kaydı "3KGS" (860571475), şoför
    /// kimliği 860574534, 2FA talebi "3K2F" (860566086); tek anahtarlı (bigint) kilitler ayrı anahtar uzayındadır.
    /// </summary>
    internal const int KilitAlani = 860572495;

    public Task KilitleAsync(IEnumerable<int> sandikIdleri, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Sandık kalite onayı kilidi transaction gerektirir.");
        return KilitleAsync(db, sandikIdleri, cancellationToken);
    }

    /// <summary>Kimlik sırasıyla kilitler: aynı sandıkları kilitleyen iki işlem birbirini kilitlenmeye (deadlock) sokmaz.</summary>
    internal static async Task KilitleAsync(DbContext db, IEnumerable<int> sandikIdleri, CancellationToken cancellationToken)
    {
        var sirali = sandikIdleri.Where(id => id > 0).Distinct().Order().ToArray();
        if (sirali.Length == 0)
            return;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({KilitAlani}, x) FROM (SELECT unnest({sirali}) AS x ORDER BY 1) AS sirali",
            cancellationToken);
    }
}
