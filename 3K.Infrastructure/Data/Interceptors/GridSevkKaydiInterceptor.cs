using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using _3K.Core.Entities;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Services.GridNakliye;

namespace _3K.Infrastructure.Data.Interceptors
{
    /// <summary>
    /// Grid sevk kayıtlarının tek yazım noktası. Çeki satırının parti alanlarını çok sayıda yol yazar (Grid tekil/toplu
    /// sevk ve sıfırlama, 3K teslim ve geri alma, ürün güncelleme, çeki revizyonu…); handler'lara kayıt kodu eklenmez.
    /// <para>
    /// İş transaction'ı kayıt tablosunu ne okur ne yazar: Grid/3K handler'ları Serializable çalışır ve ortak bir tabloya
    /// dokunmak, farklı satırlardaki eşzamanlı işlemleri birbirine 409 ile düşürebilirdi. Bu sınıf kaydetme anında yalnız
    /// değişen satırların kimliğini ve ipucunu (<see cref="GridSevkIpucu"/>; eski/yeni parti miktarı, sevk bağlamındaki
    /// sefer ve parti türü) bellekte yakalar; veritabanına gitmez. İş commit'i tamamlanınca (transaction yoksa kaydetmeden
    /// sonra) <see cref="GridSevkKaydiUzlastirici"/> ayrı bir bağlantıda satırların güncel değerleriyle kayıtları uzlaştırır.
    /// Uzlaştırma hatası (kayıt tablosu yoksa dahil) Grid/3K isteğini bozmaz; Error loglanır ve satırın sonraki
    /// Grid/3K kaydetmesi kayıtları güncel durumdan onarır.
    /// </para>
    /// Uygulamada senkron kaydetme ve senkron transaction yoktur; senkron yolda kayıt bakımı yapılmaz (iş akışı etkilenmez).
    /// </summary>
    public sealed class GridSevkKaydiInterceptor(
        GridSevkBaglamDurumu baglam,
        ICurrentUserService currentUser,
        ILogger<GridSevkKaydiInterceptor> logger) : SaveChangesInterceptor, IDbTransactionInterceptor
    {
        /// <summary>Bu kaydetmenin yakaladıkları (kaydetme başarılı olursa kuyruğa geçer).</summary>
        private Dictionary<int, GridSevkIpucu>? _kaydetmede;

        /// <summary>Açık transaction'da başarıyla kaydedilmiş, commit bekleyen satırlar.</summary>
        private readonly Dictionary<int, GridSevkIpucu> _transactionda = new();

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is { } context)
                _kaydetmede = Yakala(context);
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        public override async ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            var yakalanan = _kaydetmede;
            _kaydetmede = null;
            if (yakalanan is { Count: > 0 } && eventData.Context is { } context)
            {
                if (context.Database.CurrentTransaction is null)
                    // Transaction yok: kaydetme kendi başına commit edildi.
                    await UzlastirAsync(context, yakalanan);
                else
                    foreach (var (satirId, ipucu) in yakalanan)
                        _transactionda[satirId] = _transactionda.TryGetValue(satirId, out var onceki) ? onceki.Birlestir(ipucu) : ipucu;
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
            // Önceki transaction commit edilmeden kapandıysa (geri alma olayı gelmeden) bekleyenleri taşımaz.
            _transactionda.Clear();
            return ValueTask.FromResult(result);
        }

        public async Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (_transactionda.Count == 0 || eventData.Context is not { } context)
                return;
            var bekleyen = new Dictionary<int, GridSevkIpucu>(_transactionda);
            _transactionda.Clear();
            await UzlastirAsync(context, bekleyen);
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

        /// <summary>
        /// Parti alanı (ya da sayaçsız partide karşılananı belirleyen 3K durumu / gelen miktar) yazılacak satırlar. Eski
        /// değer <c>OriginalValues</c>'tan okunur: izlenen nesnede gerçek değerdir; izlenmeyen nesneyle <c>Update</c>'te
        /// güncel değerin kopyasıdır ve "miktar değişmedi" demektir. Miktarı izlenmeyen nesneyle değiştiren tek yol Grid
        /// sevk komutlarıdır; onlar sevkten önceki miktarı bağlama yazar. Temizleme (miktar boş/0) ve karşılama güncel
        /// durumdan uzlaştırılır, eski değer gerekmez. Yeni eklenen satırın partisi olmaz.
        /// </summary>
        private Dictionary<int, GridSevkIpucu>? Yakala(DbContext context)
        {
            Dictionary<int, GridSevkIpucu>? yakalanan = null;
            foreach (var entry in context.ChangeTracker.Entries<CekiSatiri>())
            {
                if (entry.State != EntityState.Modified || !PartiyiEtkiler(entry))
                    continue;
                var satir = entry.Entity;
                var sevk = baglam.Satir(satir.Id);
                var eski = new GridSevkPartiDegerleri(
                    sevk is null ? entry.Property(s => s.GridSevkMiktari).OriginalValue : sevk.OncekiGridSevkMiktari,
                    entry.Property(s => s.AktifGridSevkKarsilananMiktari).OriginalValue,
                    entry.Property(s => s.AktifGridSevkPartisiErkenSonuclandirildiMi).OriginalValue,
                    entry.Property(s => s.UcKDurumuId).OriginalValue,
                    entry.Property(s => s.GelenMiktar).OriginalValue);
                var ipucu = GridSevkIpucu.Yakala(eski, GridSevkPartiDegerleri.Satirdan(satir), sevk?.PartiTuru,
                    sevk is null ? null : baglam.SeciliSeferId);
                yakalanan ??= new Dictionary<int, GridSevkIpucu>();
                yakalanan[satir.Id] = yakalanan.TryGetValue(satir.Id, out var onceki) ? onceki.Birlestir(ipucu) : ipucu;
                if (sevk is not null)
                    baglam.SatirIslendi(satir.Id);
            }
            return yakalanan;
        }

        private static bool PartiyiEtkiler(EntityEntry<CekiSatiri> entry) =>
            entry.Property(s => s.GridSevkMiktari).IsModified ||
            entry.Property(s => s.AktifGridSevkKarsilananMiktari).IsModified ||
            entry.Property(s => s.AktifGridSevkPartisiErkenSonuclandirildiMi).IsModified ||
            entry.Property(s => s.UcKDurumuId).IsModified ||
            entry.Property(s => s.GelenMiktar).IsModified;

        /// <summary>
        /// Commit sonrası uzlaştırma. Hata iş isteğini bozmaz (iş zaten commit edildi): Error loglanır, satır numarası ya
        /// da kişisel veri yazılmaz.
        /// </summary>
        private async Task UzlastirAsync(DbContext context, Dictionary<int, GridSevkIpucu> satirlar)
        {
            try
            {
                var baglanti = context.Database.GetConnectionString()
                               ?? throw new InvalidOperationException("Veritabanı bağlantı bilgisi yok.");
                await GridSevkKaydiUzlastirici.UzlastirAsync(baglanti, satirlar, currentUser, logger, CancellationToken.None);
            }
            catch (Exception ex)
            {
                // Sonraki uzlaştırma güncel durumdan teslim durumunu ve parti toplamını onarır (sefersiz); bu commit'in sefer
                // bilgisi ve sayaçsız yeni parti kaydı kaybolabilir.
                logger.LogError(ex,
                    "Grid sevk kayıtları iş commit'inden sonra uzlaştırılamadı ({SatirSayisi} satır). Grid/3K işlemi etkilenmedi; kayıtların toplamı ve teslim durumu satırın sonraki Grid/3K kaydetmesinde güncel durumdan onarılır; bu işlemin sefer ve parti ayrımı kaybolabilir.",
                    satirlar.Count);
            }
        }
    }
}
