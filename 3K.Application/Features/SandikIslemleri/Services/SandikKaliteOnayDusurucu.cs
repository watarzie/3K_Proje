using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Services
{
    /// <summary>
    /// Sandık açılmadan onayı düşüren açık olaylar için: sevk sonrası düzeltmeye açma ve sandık silme. İçerik
    /// değişikliğindeki düşürme <c>SandikKaliteOnayInterceptor</c>'dadır ve Grid/3K iş transaction'ının dışında, commit
    /// sonrası yapılır; geri açmada onay kendiliğinden geçersizdir.
    /// <para>
    /// Burada onay tablosu çağıranın transaction'ında okunur ve yazılır; bu bilinçli: düzeltmeye açma (sandık/proje kilidi
    /// açma) onay hattından gelen, sandık silme ise elle yapılan nadir işlemlerdir, Grid/3K iş akışı değildir. Düşürme
    /// işlemle hepsi-ya-hiçbiri kalmalıdır: işlem geri alınırsa onay da yerinde kalır. Silinen sandığın onayı commit sonrası
    /// bulunamaz (sandık bağı SET NULL ile boşalır), bu yüzden aynı transaction'da kapatılmalıdır. Eşzamanlı bir kalite
    /// onayıyla çakışma en kötü 409'dur ve kullanıcı tekrar dener. Kayıt çağıranın kaydetmesinde yazılır.
    /// </para>
    /// <para>
    /// Açık transaction varsa (sandık silme, transaction'lı düzeltmeye açma) onay komutlarıyla aynı sandık kilidi alınır.
    /// Kilit açma onay hattından transaction'sız da yürüyebilir; orada danışma kilidi işe yaramaz. Sevkli sandık yeni onay ve
    /// yeni madde işareti alamaz; yarışabilecek tek komut onayı ya da madde işaretini kaldırmadır (sevkli sandıkta
    /// çalışır). Kontrol maddelerinde iz ezilmez: kayıt <c>xmin</c> taşır, arada elle kaldırılmış maddeyi eski okumayla
    /// kapatmak eşzamanlılık hatasıyla (409) reddedilir ve işlem geri alınır; kullanıcı tekrar dener, ikinci denemede kayıt
    /// zaten kapalıdır ve okunmaz. Onay kaydında bu belirteç yoktur (C-17'den kalan sınır).
    /// </para>
    /// </summary>
    internal static class SandikKaliteOnayDusurucu
    {
        /// <summary>
        /// Sandıkların geçerli onaylarını ve geçerli kontrol maddelerini (C-20) sandık sayısından bağımsız sorgularla bulup
        /// verilen türle kapatır (bayat açık kayıtlara dokunmaz).
        /// </summary>
        public static async Task DusurAsync(
            IUnitOfWork unitOfWork, IReadOnlyCollection<Sandik> sandiklar, SandikKaliteOnayKaldirmaTuru tur, int? kullaniciId,
            ISandikKaliteOnayKilidi? kilit, CancellationToken cancellationToken)
        {
            if (sandiklar.Count == 0)
                return;
            var sandikMap = sandiklar.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
            var idler = sandikMap.Keys.ToList();
            await KilitleAsync(unitOfWork, kilit, idler, cancellationToken);
            var repo = unitOfWork.GetRepository<SandikKaliteOnayi>();
            var simdi = TurkeyTime.Now;
            var gecerliler = (await repo.FindAsync(o =>
                    o.SandikId.HasValue && idler.Contains(o.SandikId.Value) && o.KaldirmaTarihi == null))
                .Where(o => SandikKaliteOnayKurali.GecerliMi(o, sandikMap[o.SandikId!.Value]))
                .ToList();
            foreach (var onay in gecerliler)
            {
                SandikKaliteOnayKurali.Kapat(onay, tur, kullaniciId, simdi);
                repo.Update(onay);
            }
            // Kontrol maddeleri (C-20) onayla aynı olayda düşer; geçerli olanlar aynı türle kapanır.
            await new SandikKaliteMaddeIslemi(unitOfWork).GecerlileriKapatAsync(sandikMap.Values, tur, kullaniciId, simdi);
        }

        /// <summary>
        /// Silinen sandığın bütün açık onay kayıtlarını (geçerli ya da bayat) "içerik değişti" ile kapatır: sandık yok
        /// olduğu için kayıt açık ve sandıksız kalmamalıdır; iz sandık numarası kopyasıyla kalır. Kontrol maddeleri (C-20)
        /// sandığın alt kayıtlarıdır ve sandıkla birlikte silinir (CASCADE).
        /// </summary>
        public static async Task SandikSilinirkenKapatAsync(
            IUnitOfWork unitOfWork, int sandikId, int? kullaniciId, ISandikKaliteOnayKilidi? kilit, CancellationToken cancellationToken)
        {
            await KilitleAsync(unitOfWork, kilit, [sandikId], cancellationToken);
            var repo = unitOfWork.GetRepository<SandikKaliteOnayi>();
            var simdi = TurkeyTime.Now;
            foreach (var onay in await repo.FindAsync(o => o.SandikId == sandikId && o.KaldirmaTarihi == null))
            {
                SandikKaliteOnayKurali.Kapat(onay, SandikKaliteOnayKaldirmaTuru.IcerikDegisti, kullaniciId, simdi);
                repo.Update(onay);
            }
        }

        private static Task KilitleAsync(
            IUnitOfWork unitOfWork, ISandikKaliteOnayKilidi? kilit, IEnumerable<int> sandikIdleri, CancellationToken cancellationToken) =>
            kilit != null && unitOfWork.HasActiveTransaction
                ? kilit.KilitleAsync(sandikIdleri, cancellationToken)
                : Task.CompletedTask;
    }
}
