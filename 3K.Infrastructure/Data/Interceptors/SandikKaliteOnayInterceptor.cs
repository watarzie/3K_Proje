using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using _3K.Core.Entities;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Services;

namespace _3K.Infrastructure.Data.Interceptors
{
    /// <summary>
    /// Sandık açılmadan içeriği değiştiğinde kalite onayını ve kalite kontrol maddelerini (C-20) düşürmenin tek noktası.
    /// Kapalı sandığın ürün ve miktarını sandığı Kapandı bırakarak değiştiren çok sayıda yol vardır (kapalı sandığa manuel
    /// ürün, ürün güncelleme, 3K teslim ve toplu 3K işlemleri, çeki revizyonu, çeki satırı silme…); handler'lara onay kodu
    /// eklenmez. Kontrol maddeleri açık sandıkta da işaretlenebildiği için açık sandığın içerik değişikliği de yakalanır.
    /// <para>
    /// İş transaction'ı onay tablosunu ne okur ne yazar ve ikinci bağlantı almaz (<see cref="GridSevkKaydiInterceptor"/>
    /// kalıbı): Grid/3K handler'ları Serializable çalışır, kalite onayı komutları da; onay tablosuna iş transaction'ında dokunmak
    /// eşzamanlı onay ile 3K teslimini farklı sandıklarda bile serileştirme hatasına (409) düşürebilirdi. Kaydetme anında
    /// değişen <see cref="SandikIcerik"/> satırları <see cref="SandikKaliteOnayKurali.IcerikAlanlari"/> ile yakalanır:
    /// eklenen/silinen satır ve izlenen nesnede özgün değeri farklı alan değişikliktir. İzlenmeyen nesneyle Update'te özgün
    /// değer güncel değerin kopyasıdır; bu satırların kaydetmeden önceki içeriği İŞ bağlantısında okunur (satırlar zaten bu
    /// kaydetmede yazılır, <see cref="ProjectLockInterceptor"/> da aynı satırları okur; yeni SSI izi oluşmaz). Satırın eski ve
    /// yeni sandığı aday olur; yalnız silinmekte olan sandık aday değildir (silmede onayı silme işlemi kapatır, maddeler
    /// sandıkla silinir). Sandığın açık olması aday dışı bırakmaz: açık sandıkta işaretlenmiş kontrol maddesi içerik
    /// değişince düşmelidir.
    /// </para>
    /// <para>
    /// Değişen sandıklar bekletilir; iş commit'i tamamlanıp bağlantı havuza dönünce (transaction yoksa kaydetmeden sonra)
    /// <see cref="SandikKaliteOnayUzlastirici"/> tek adımda, ayrı bağlantıda kısa READ COMMITTED transaction'da, sandık
    /// kilidini (<see cref="SandikKaliteOnayKilidi"/>) alıp commit anından önce verilmiş ve sandığın commit sonrası durumuyla
    /// geçerli onayları ve kontrol maddelerini "içerik değişti" ile kapatır. Kilit, commit edilmemiş bir onayın taramadan kaçmasını önler; iş
    /// transaction'ı bu kilidi almaz. Commit'ten sonra verilen onaya dokunulmaz. Geri alınan ya da başarısız kaydetmede
    /// bekleyenler atılır. Kapatma hatası (onay tablosu yoksa ya da kilit beklemesi aşılırsa dahil) iş isteğini bozmaz; sandık
    /// ve onay kimlikleriyle Error loglanır, onay o değişiklik için düşmez.
    /// </para>
    /// Sandığın geri açılması burada ele alınmaz: kapanma tarihi değiştiği için onay kendiliğinden geçersizdir. Ürün bilgisi
    /// (seri no, SKT, lot), planlama miktarları ve sandığın kendi alanları (ölçü, kg, ad) içerik değildir. Uygulamada senkron
    /// kaydetme yoktur; senkron yolda onay düşürülmez.
    /// </summary>
    public sealed class SandikKaliteOnayInterceptor(
        ICurrentUserService currentUser,
        ILogger<SandikKaliteOnayInterceptor> logger) : SaveChangesInterceptor, IDbTransactionInterceptor, IDbConnectionInterceptor
    {
        /// <summary>Bu kaydetmede içeriği değişen aday sandıklar (kaydetme başarılı olursa kuyruğa geçer).</summary>
        private HashSet<int>? _kaydetmede;

        /// <summary>Açık transaction'da başarıyla kaydedilmiş, commit bekleyen sandıklar.</summary>
        private readonly HashSet<int> _transactionda = [];

        /// <summary>Commit edilmiş, onayı kapatılmayı bekleyen sandıklar → commit anı (kesim).</summary>
        private readonly Dictionary<int, DateTime> _commitSonrasi = [];

        /// <summary>
        /// Bağlantı cümlesi bağlam canlıyken alınır: kapatma bağlam bırakılırken (bağlantı dispose) de yapılabilir ve o anda
        /// <c>context.Database</c> artık kullanılamaz.
        /// </summary>
        private string? _baglanti;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            _kaydetmede = null;
            if (eventData.Context is { } context)
            {
                _kaydetmede = await YakalaAsync(context, cancellationToken);
                if (_kaydetmede != null)
                    _baglanti ??= context.Database.GetConnectionString();
            }
            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        public override async ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            var degisen = _kaydetmede;
            _kaydetmede = null;
            if (degisen is { Count: > 0 } && eventData.Context is { } context)
            {
                if (context.Database.CurrentTransaction is null)
                {
                    // Transaction yok: kaydetme kendi başına commit edildi. Bağlantı açık tutuluyorsa kapanınca kapatılır.
                    Bekle(degisen, TurkeyTime.Now);
                    if (context.Database.GetDbConnection().State != ConnectionState.Open)
                        await KapatAsync();
                }
                else
                    _transactionda.UnionWith(degisen);
            }
            return await base.SavedChangesAsync(eventData, result, cancellationToken);
        }

        public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            _kaydetmede = null;
            return base.SaveChangesFailedAsync(eventData, cancellationToken);
        }

        public ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
        {
            // Önceki transaction commit edilmeden kapandıysa (geri alma olayı gelmeden) onun bekleyenleri taşınmaz. Commit
            // edilmiş işin bekleyenleri (_commitSonrasi) atılmaz ve burada da kapatılmaz: yeni iş transaction'ı açıkken ikinci
            // bağlantı alınmasın; kapatma bağlantı kapanınca ya da bırakılınca yapılır.
            _transactionda.Clear();
            return ValueTask.FromResult(result);
        }

        public Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            // Bağlantı henüz havuza dönmedi; kapatma bağlantı kapanınca yapılır (iş sırasında ikinci bağlantı alınmaz).
            if (_transactionda.Count > 0)
            {
                Bekle(_transactionda, TurkeyTime.Now);
                _transactionda.Clear();
            }
            return Task.CompletedTask;
        }

        public Task TransactionRolledBackAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            _transactionda.Clear();
            return Task.CompletedTask;
        }

        public Task TransactionFailedAsync(
            DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            _transactionda.Clear();
            return Task.CompletedTask;
        }

        public Task ConnectionClosedAsync(DbConnection connection, ConnectionEndEventData eventData) => KapatAsync();

        public async ValueTask<InterceptionResult> ConnectionDisposingAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        {
            // Açık tutulan bağlantı kapanmadan bağlam bırakılıyorsa bekleyen kapatma kaybolmasın (bağlantı cümlesi saklıdır).
            await KapatAsync();
            return result;
        }

        private void Bekle(IEnumerable<int> sandikIdleri, DateTime kesim)
        {
            foreach (var id in sandikIdleri)
                _commitSonrasi[id] = _commitSonrasi.TryGetValue(id, out var onceki) && onceki > kesim ? onceki : kesim;
        }

        /// <summary>
        /// İçerik alanı yazılacak satırların aday sandıkları. Yalnız izlenmeyen Update'in eski içeriği için, iş bağlantısında,
        /// aday sandıktaki satırlar okunur.
        /// </summary>
        private static async Task<HashSet<int>?> YakalaAsync(DbContext context, CancellationToken cancellationToken)
        {
            var degisen = new HashSet<int>();
            var belirsizler = new Dictionary<int, SandikKaliteIcerikOzeti>();
            foreach (var entry in context.ChangeTracker.Entries<SandikIcerik>())
            {
                var icerik = entry.Entity;
                var eskiSandikId = entry.Property(i => i.SandikId).OriginalValue;
                switch (entry.State)
                {
                    case EntityState.Added:
                        degisen.Add(icerik.SandikId);
                        break;
                    case EntityState.Deleted:
                        degisen.Add(eskiSandikId);
                        break;
                    case EntityState.Modified when IcerikYazilacakMi(entry):
                        if (OzgunDegerFarkliMi(entry))
                        {
                            degisen.Add(eskiSandikId);
                            degisen.Add(icerik.SandikId);
                        }
                        else if (icerik.Id > 0)
                            belirsizler[icerik.Id] = SandikKaliteOnayKurali.IcerikOzeti(icerik);
                        break;
                }
            }

            // Açık sandık da adaydır: kontrol maddeleri (C-20) açık sandıkta işaretlenebilir ve içerik değişince düşer. Silinen
            // sandığın onayını silme işlemi aynı transaction'da kapatır (SandikKaliteOnayDusurucu), maddeleri sandıkla silinir;
            // burada aday değildir.
            var silinenSandiklar = context.ChangeTracker.Entries<Sandik>()
                .Where(e => e.State == EntityState.Deleted && e.Entity.Id > 0)
                .Select(e => e.Entity.Id)
                .ToHashSet();
            bool Aday(int sandikId) => sandikId > 0 && !silinenSandiklar.Contains(sandikId);

            // Bütün belirsiz satırlar okunur: satırın eski sandığı da aday olmalıdır (satır aynı kaydetmede başka bir sandığa
            // taşınmış olabilir; eski sandığın onayı ve maddeleri düşmeli).
            var okunacaklar = belirsizler.Keys.ToList();
            if (okunacaklar.Count > 0)
            {
                var kayitli = await context.Set<SandikIcerik>().AsNoTracking()
                    .Where(i => okunacaklar.Contains(i.Id))
                    .Select(i => new { i.Id, i.SandikId, i.CekiSatiriId, i.KonulanAdet, i.Miktar, i.BarkodNo, i.Isim, i.BirimId })
                    .ToDictionaryAsync(i => i.Id, cancellationToken);
                foreach (var id in okunacaklar)
                {
                    var guncel = belirsizler[id];
                    if (!kayitli.TryGetValue(id, out var eski))
                    {
                        // Kayıtlı satır yok (aynı anda silinmiş): değişmiş sayılır; kaydetme zaten çakışmayla durabilir.
                        degisen.Add(guncel.SandikId);
                        continue;
                    }
                    var eskiOzet = new SandikKaliteIcerikOzeti(eski.SandikId, eski.CekiSatiriId, eski.KonulanAdet, eski.Miktar,
                        eski.BarkodNo, eski.Isim, eski.BirimId);
                    if (eskiOzet == guncel)
                        continue;
                    degisen.Add(eskiOzet.SandikId);
                    degisen.Add(guncel.SandikId);
                }
            }

            degisen.RemoveWhere(id => !Aday(id));
            return degisen.Count == 0 ? null : degisen;
        }

        private static bool IcerikYazilacakMi(EntityEntry<SandikIcerik> entry) =>
            SandikKaliteOnayKurali.IcerikAlanlari.Any(alan => entry.Property(alan).IsModified);

        private static bool OzgunDegerFarkliMi(EntityEntry<SandikIcerik> entry) =>
            SandikKaliteOnayKurali.IcerikAlanlari.Any(alan =>
                entry.Property(alan).IsModified &&
                !Equals(entry.Property(alan).OriginalValue, entry.Property(alan).CurrentValue));

        /// <summary>
        /// Commit sonrası kapatma. Kilit aşımı bir kez yeniden denenir (Warning). Hata iş isteğini bozmaz (iş zaten commit
        /// edildi): sandık ve onay kimlikleriyle Error loglanır; sandık numarası ya da kişisel veri yazılmaz.
        /// </summary>
        private async Task KapatAsync()
        {
            if (_commitSonrasi.Count == 0)
                return;
            var bekleyen = new Dictionary<int, DateTime>(_commitSonrasi);
            _commitSonrasi.Clear();
            var kapatilanlar = new List<int>();
            var kapatilanMaddeler = new List<int>();
            try
            {
                var baglanti = _baglanti ?? throw new InvalidOperationException("Veritabanı bağlantı bilgisi yok.");
                await SandikKaliteOnayUzlastirici.DusurAsync(baglanti, bekleyen, currentUser, kapatilanlar, kapatilanMaddeler,
                    logger, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex,
                    "İçeriği değişen sandıkların kalite onayı ve kontrol maddeleri iş commit'inden sonra düşürülemedi. Sandıklar: {SandikIdleri}, onaylar: {OnayIdleri}, maddeler: {MaddeIdleri}. İşlem etkilenmedi; bu onaylar ve maddeler elle kaldırılmalı.",
                    bekleyen.Keys.Order().ToArray(), kapatilanlar.ToArray(), kapatilanMaddeler.ToArray());
            }
        }
    }
}
