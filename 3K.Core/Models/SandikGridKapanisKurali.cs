using System.Linq.Expressions;
using _3K.Core.Entities;
using _3K.Core.Enums;

namespace _3K.Core.Models
{
    /// <summary>
    /// Sandığı Grid mi kapattı (C-23): Grid'den kalite onayı yalnız bu sandıklarda verilir. Ölçüt sandığın şimdiki
    /// kapanışıdır: sandık Kapandı ya da Sevk edildi ve kapanma tarihi, sandığın Grid kaynaklı (<see cref="SandikDurumOlayKaynagi.Grid"/>)
    /// "Kapandı" olayının tarihiyle aynı. Grid'den kapatma olayı ve kapanma tarihi aynı kaydetmede aynı zamanla yazılır
    /// (<c>SandikDurumOlayInterceptor</c> kapanma tarihini olayın tarihinden alır); 3K sandığı açıp yeniden kapatınca yeni
    /// kapanma tarihi Grid olayıyla eşleşmez, sandık artık Grid'in kapattığı sayılmaz. Sevk ve sevk kilidinin açılması kapanma
    /// tarihini koruduğu için Grid'in kapattığı sandık sevkten sonra da öyle kalır.
    /// <para>
    /// Bellekteki karar <see cref="GridKapattiMi"/>, sorgu karşılığı <see cref="GridKapattiIfadesi"/>'dir; eşdeğerlikleri
    /// testle sabitlenir (<c>GridSandikKaliteTests</c>, PostgreSQL'de <c>GridSandikKalitePostgresTests</c>).
    /// </para>
    /// </summary>
    public static class SandikGridKapanisKurali
    {
        public const string GridKapatmadiMesaji = "Bu sandığı Grid kapatmadı; kalite onayı 3K sandık listesinden verilir.";

        /// <summary>
        /// Sandığı Grid mi kapattı: durum Kapandı ya da Sevk edildi, kapanma tarihi dolu ve olaylar arasında bu sandığın aynı
        /// tarihli Grid kaynaklı "Kapandı" olayı var. <paramref name="olaylar"/> başka sandıkların olaylarını da içerebilir.
        /// </summary>
        public static bool GridKapattiMi(int sandikId, int sandikDurumId, DateTime? sandikKapanmaTarihi,
            IEnumerable<SandikDurumOlayi> olaylar) =>
            sandikDurumId is (int)SandikDurum.Kapandi or (int)SandikDurum.Sevkedildi &&
            sandikKapanmaTarihi is { } kapanma &&
            olaylar.Any(o => o.SandikId == sandikId && o.Tur == SandikDurumOlayTuru.Kapandi &&
                             o.Kaynak == SandikDurumOlayKaynagi.Grid && o.Tarih == kapanma);

        /// <inheritdoc cref="GridKapattiMi(int, int, DateTime?, IEnumerable{SandikDurumOlayi})"/>
        public static bool GridKapattiMi(Sandik sandik, IEnumerable<SandikDurumOlayi> olaylar) =>
            GridKapattiMi(sandik.Id, sandik.DurumId, sandik.KapanmaTarihi, olaylar);

        /// <summary>
        /// <see cref="GridKapattiMi(int, int, DateTime?, IEnumerable{SandikDurumOlayi})"/> kuralının sorgu karşılığı (tek
        /// ifade; olay okuması sandık başına ayrı istek değil, bağıntılı alt sorgudur).
        /// </summary>
        public static Expression<Func<Sandik, bool>> GridKapattiIfadesi(IQueryable<SandikDurumOlayi> olaylar) =>
            s => (s.DurumId == (int)SandikDurum.Kapandi || s.DurumId == (int)SandikDurum.Sevkedildi) &&
                 s.KapanmaTarihi != null &&
                 olaylar.Any(o => o.SandikId == s.Id && o.Tur == SandikDurumOlayTuru.Kapandi &&
                                  o.Kaynak == SandikDurumOlayKaynagi.Grid && o.Tarih == s.KapanmaTarihi);
    }
}
