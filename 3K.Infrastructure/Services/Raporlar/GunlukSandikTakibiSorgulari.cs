using System.Linq.Expressions;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Infrastructure.Services.Raporlar;

/// <summary>
/// Günlük Sandık Takibi kurallarının SQL karşılıkları (tek ifade; <c>kod-stili.md</c>). Eşdeğerlik PostgreSQL testiyle
/// sabitlenir (<c>GunlukSandikTakibiPostgresTests</c>).
/// </summary>
internal static class GunlukSandikTakibiSorgulari
{
    /// <summary>
    /// Sandık şu an kalite onayı bekliyor mu (<see cref="SandikKaliteDurumuKurali.BekliyorMu"/>): durum Kapandı ve geçerli
    /// onayı yok. Geçerli onay <see cref="SandikKaliteOnayKurali.GecerliMi(bool, DateTime?, int, DateTime?)"/>'nin
    /// karşılığıdır: açık kayıt ve onayın kapanma tarihi sandığınkine eşit (ikisi de boşsa eşit; EF C# null anlamıyla
    /// <c>IS NULL</c> karşılaştırması üretir). Kapandı dışındaki durumlar zaten bekleyen sayılmadığı için durum koşulu
    /// burada yalnız Kapandı'dır.
    /// </summary>
    public static Expression<Func<Sandik, bool>> BekliyorIfadesi(IQueryable<SandikKaliteOnayi> onaylar) =>
        s => s.DurumId == (int)SandikDurum.Kapandi &&
             !onaylar.Any(o => o.SandikId == s.Id && o.KaldirmaTarihi == null && o.KapanmaTarihi == s.KapanmaTarihi);
}
