using Microsoft.EntityFrameworkCore;
using _3K.Core.Interfaces;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services;

/// <summary>
/// <see cref="IGridSandikKapanisKilidi"/>: önce içerikteki çeki satırları, sonra sandık satırı <c>FOR UPDATE</c>.
/// Kapatma bir satırı beklerken sandık kilidini tutmaz. Grid durum güncellemesi aynı kaydetmede satırla birlikte sandığın
/// lokasyonunu da yazabildiği için iki işlem birbirini karşılıklı bekleyebilir; PostgreSQL bunu kilitlenme (40P01) olarak
/// birini durdurarak çözer ve UnitOfWork bunu da 409'a çevirir, yarım yazım kalmaz. Sandık satırındaki <c>FOR UPDATE</c>,
/// içerik eklerken yabancı anahtar denetiminin aldığı <c>FOR KEY SHARE</c> kilidiyle çakışır; kapatma sürerken sandığa yeni
/// içerik bağlanamaz.
/// </summary>
public sealed class GridSandikKapanisKilidi(AppDbContext db) : IGridSandikKapanisKilidi
{
    public async Task KilitleAsync(int sandikId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Grid sandık kapatma kilidi transaction gerektirir.");

        // Serializable'da kilitlenen satır kapatmanın anlık görüntüsünden sonra değişmişse PostgreSQL serileştirme hatası
        // (40001) verir; UnitOfWork bunu eşzamanlılık çakışmasına (409) çevirir.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            SELECT 1 FROM "CekiSatirlari"
            WHERE "Id" IN (SELECT "CekiSatiriId" FROM "SandikIcerikleri" WHERE "SandikId" = {sandikId} AND "CekiSatiriId" IS NOT NULL)
            ORDER BY "Id"
            FOR UPDATE
            """,
            cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""SELECT 1 FROM "Sandiklar" WHERE "Id" = {sandikId} FOR UPDATE""",
            cancellationToken);
    }
}
