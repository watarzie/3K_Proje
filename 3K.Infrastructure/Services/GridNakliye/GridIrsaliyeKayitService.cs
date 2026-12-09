using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// İrsaliye komutlarının kayıt tarafı (Grid Nakliye Faz 5; <see cref="IGridIrsaliyeKayitService"/>). Çağıranın Serializable
/// transaction'ında çalışır. Kilit sırası commit sonrası uzlaştırmayla aynıdır: önce kayıt tablosu (burada SHARE ROW
/// EXCLUSIVE: kendisiyle ve uzlaştırmanın ROW EXCLUSIVE kilidiyle çakışır), sonra satır danışma kilitleri, sonra sefer
/// satırı. Tablo kilidi transaction'ın ilk komutu olduğu için anlık görüntü kilitten sonra alınır: bekleme sırasında commit
/// edilen uzlaştırmanın yazdıkları görülür, eskimiş kayıtlar üzerine karar verilmez. İki irsaliye komutu bu yüzden sıraya
/// girer (SSI çakışması yalnız irsaliye komutları arasında beklenir ve anlaşılır 409'a çevrilir). Grid/3K iş
/// transaction'larının çoğu kayıt tablosuna dokunmaz ve bu kilidi beklemez; commit sonrası uzlaştırmaları kısa süre bekler.
/// Bekleyen istisnalar: kayıt tablosuna yazan silme yolları (çeki satırı silme kapatıcısı, proje silme) ve satır/proje
/// silindiğinde kayıt tablosundaki <c>ON DELETE SET NULL</c> güncellemesi; bunlar irsaliye bitene kadar bekler (en çok bir
/// irsaliye süresi, bkz. <see cref="GridIrsaliyeKurali.KalemEnFazla"/>). Tablo ve danışma kilitleri
/// <see cref="KilitBeklemeSiniri"/> ile sınırlıdır: aşılırsa irsaliye anlaşılır 409 alır.
/// </summary>
internal sealed class GridIrsaliyeKayitService(
    AppDbContext context,
    IUnitOfWork unitOfWork,
    GridSevkBaglamDurumu baglam,
    ICurrentUserService currentUser,
    ILogger<GridIrsaliyeKayitService> logger) : IGridIrsaliyeKayitService
{
    /// <summary>Tablo ve danışma kilitleri için en uzun bekleme (PostgreSQL <c>lock_timeout</c>); sonra varsayılana döner.</summary>
    internal const string KilitBeklemeSiniri = "5s";

    public async Task KilitleAsync(
        IReadOnlyCollection<int> cekiSatiriIdler, IReadOnlyCollection<int> kayitIdler, CancellationToken cancellationToken)
    {
        if (context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("İrsaliye kilitleri yalnız açık bir transaction içinde alınır.");
        try
        {
            // SET anlık görüntü almaz: LOCK TABLE yine transaction'ın ilk sorgusundan önce kalır.
            await context.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '" + KilitBeklemeSiniri + "'", cancellationToken);
            await context.Database.ExecuteSqlRawAsync("LOCK TABLE \"GridSevkKayitlari\" IN SHARE ROW EXCLUSIVE MODE", cancellationToken);
            var kayitIdDizisi = kayitIdler.Distinct().ToArray();
            var kayitSatirlari = kayitIdDizisi.Length == 0
                ? []
                : await context.GridSevkKayitlari.AsNoTracking()
                    .Where(k => kayitIdDizisi.Contains(k.Id) && k.CekiSatiriId.HasValue)
                    .Select(k => k.CekiSatiriId!.Value)
                    .ToListAsync(cancellationToken);
            // En çok KalemEnFazla + KayitEnFazla (200 + 200 = 400) danışma kilidi, satır başına bir; varsayılan PostgreSQL
            // kilit tablosu (max_locks_per_transaction 64 x bağlantı sayısı) bunu karşılar.
            var satirlar = cekiSatiriIdler.Concat(kayitSatirlari).Distinct().ToArray();
            if (satirlar.Length > 0)
                await GridSevkKaydiUzlastirici.SatirKilidiAlAsync(context, satirlar, cancellationToken);
            // Sevk adımı Grid/3K satır kilitlerini her zamanki gibi (sınırsız) bekler; bekleme sınırı yalnız bu kilitler içindir.
            await context.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout TO DEFAULT", cancellationToken);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            throw IsKuraliException.Cakisma(GridIrsaliyeKurali.KilitMesgulMesaji, ex);
        }
        baglam.IslemdeYazilacak(cekiSatiriIdler);
    }

    public async Task<GridIrsaliyeTekrari?> SeferTekrariAsync(Guid islemAnahtari, CancellationToken cancellationToken) =>
        await context.GridSeferleri.AsNoTracking()
            .Where(s => s.IslemAnahtari == islemAnahtari)
            .Select(s => new GridIrsaliyeTekrari(s.Id, s.IstekHash!, s.OlusturanKullaniciId))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<GridIrsaliyeTekrari?> EkTekrariAsync(Guid islemAnahtari, CancellationToken cancellationToken) =>
        await context.GridIrsaliyeEkleri.AsNoTracking()
            .Where(e => e.IslemAnahtari == islemAnahtari)
            .Select(e => new GridIrsaliyeTekrari(e.GridSeferiId, e.IstekHash, e.KullaniciId))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<GridIrsaliyeEngeli>> KayitEngelleriAsync(
        IReadOnlyCollection<int> kayitIdler, CancellationToken cancellationToken)
    {
        if (kayitIdler.Count == 0)
            return [];
        var idler = kayitIdler.Distinct().ToArray();
        var kayitlar = await context.GridSevkKayitlari.AsNoTracking()
            .Where(k => idler.Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, cancellationToken);
        var engeller = new List<GridIrsaliyeEngeli>();
        foreach (var id in idler.Order())
        {
            // İrsaliyesiz kayıt tanımı Grid Sahası listesiyle aynıdır (GridIrsaliyeKurali.IrsaliyesizKayitIfadesi).
            var mesaj = !kayitlar.TryGetValue(id, out var k) ? GridIrsaliyeKurali.KayitBulunamadiMesaji
                : !GridIrsaliyeKurali.IrsaliyesizMi(k) ? GridIrsaliyeKurali.KayitBaglanmisMesaji
                : null;
            if (mesaj is not null)
                engeller.Add(new GridIrsaliyeEngeli { KayitId = id, Mesaj = mesaj });
        }
        return engeller;
    }

    public async Task<int> SeferAcAsync(
        int aracId, int soforId, string? aciklama, Guid islemAnahtari, string istekHash, CancellationToken cancellationToken)
    {
        if (!GridSeferKurali.AciklamaGecerli(aciklama))
            throw new IsKuraliException(NakliyeTanimKurali.AciklamaMesaji);
        var (arac, sofor) = await GridSeferService.AracVeSoforAsync(context, aracId, soforId, cancellationToken);

        // Sefer = irsaliye: numaralar aynı işlemde verilir, sefer doğrudan yoldadır. Aynı anda verilen numarayı benzersiz
        // indeks durdurur (409); irsaliye komutları tablo kilidiyle sıraya girdiği için bu yalnız eski API ile yarışta olur.
        var simdi = TurkeyTime.Now;
        var seferOneki = GridSeferKurali.YilOneki(simdi.Year);
        var sonSefer = await context.GridSeferleri.AsNoTracking()
            .Where(s => s.SeferNo.StartsWith(seferOneki))
            .OrderByDescending(s => s.SeferNo)
            .Select(s => s.SeferNo)
            .FirstOrDefaultAsync(cancellationToken);
        var irsaliyeOneki = GridIrsaliyeKurali.YilOneki(simdi.Year);
        var sonIrsaliye = await context.GridSeferleri.AsNoTracking()
            .Where(s => s.IrsaliyeNo != null && s.IrsaliyeNo.StartsWith(irsaliyeOneki))
            .OrderByDescending(s => s.IrsaliyeNo)
            .Select(s => s.IrsaliyeNo)
            .FirstOrDefaultAsync(cancellationToken);
        var sefer = new GridSeferi
        {
            SeferNo = GridSeferKurali.SonrakiSeferNo(simdi.Year, sonSefer),
            Durum = GridSeferDurum.Yolda,
            Aciklama = NakliyeTanimKurali.MetinNormalize(aciklama),
            CikisTarihi = simdi,
            OlusturanKullaniciId = currentUser.UserId,
            CikaranKullaniciId = currentUser.UserId,
            IrsaliyeNo = GridIrsaliyeKurali.SonrakiIrsaliyeNo(simdi.Year, sonIrsaliye),
            IrsaliyeTarihi = simdi,
            IrsaliyeRevizyonNo = 0,
            IslemAnahtari = islemAnahtari,
            IstekHash = istekHash
        };
        GridSeferService.AracVeSoforuKopyala(sefer, arac, sofor);
        context.GridSeferleri.Add(sefer);
        await GridSeferService.KaydetAsync(unitOfWork, cancellationToken);
        return sefer.Id;
    }

    public async Task<int> EkAcAsync(int seferId, uint version, Guid islemAnahtari, string istekHash, CancellationToken cancellationToken)
    {
        // Uzlaştırmayla aynı sıra: tablo ve satır kilitlerinden sonra sefer satırı. xmin "*" içinde gelmediği için ayrıca seçilir.
        var sefer = (await context.GridSeferleri
                .FromSql($"SELECT *, xmin FROM \"GridSeferleri\" WHERE \"Id\" = {seferId} FOR UPDATE")
                .ToListAsync(cancellationToken))
            .SingleOrDefault() ?? throw new KayitBulunamadiException(GridSeferKurali.BulunamadiMesaji);
        if (sefer.Version != version)
            throw IsKuraliException.Cakisma(NakliyeTanimKurali.KayitDegistiMesaji);
        var simdi = TurkeyTime.Now;
        if (GridIrsaliyeKurali.EkRetMesaji(GridIrsaliyeKurali.EkDurumu(sefer.Durum, sefer.CikisTarihi, simdi)) is { } ret)
            throw IsKuraliException.Cakisma(ret);

        // Ek, kaç kalem eklenirse eklensin irsaliyenin bir revizyonudur.
        sefer.IrsaliyeRevizyonNo = GridIrsaliyeKurali.YeniRevizyonNo(sefer.IrsaliyeRevizyonNo, 1);
        sefer.UpdatedDate = simdi;
        context.GridIrsaliyeEkleri.Add(new GridIrsaliyeEki
        {
            GridSeferiId = sefer.Id,
            IslemAnahtari = islemAnahtari,
            IstekHash = istekHash,
            RevizyonNo = sefer.IrsaliyeRevizyonNo,
            KullaniciId = currentUser.UserId
        });
        return sefer.IrsaliyeRevizyonNo;
    }

    public async Task KayitlariYazAsync(
        int seferId, IReadOnlyCollection<GridIrsaliyeSatirYazimi> satirlar, IReadOnlyCollection<int> kayitIdler,
        IReadOnlyDictionary<int, decimal> kismiMiktarlar, int eklendigiRevizyonNo, CancellationToken cancellationToken)
    {
        var simdi = TurkeyTime.Now;
        var kullaniciId = currentUser.IslemKullaniciId;
        var sonradanEk = eklendigiRevizyonNo > 0;
        var satirIdler = satirlar.Select(s => s.CekiSatiriId).Distinct().ToArray();
        var acikPartiler = satirlar.ToDictionary(s => s.CekiSatiriId, s => s.AcikPartiMiktari);

        // Bağlanacak irsaliyesiz kayıtlar izlenerek baştan okunur: kısmi seçilen kaydın miktarı yeni sevklerin uzlaştırmasından
        // ÖNCE seçilen miktara iner (GN-43). Satırın sevki aynı miktarda geri alındığı için etkin kayıtların toplamı yine
        // parti miktarıdır; aynı satırın yeni kalemi varsa uzlaştırma onun farkını doğru hesaplar ve başka kaydı azaltmaz.
        var baglananlar = new List<GridSevkKaydi>();
        if (kayitIdler.Count > 0)
        {
            var idler = kayitIdler.Distinct().ToArray();
            baglananlar = await context.GridSevkKayitlari.Where(k => idler.Contains(k.Id)).ToListAsync(cancellationToken);
            if (baglananlar.Count != idler.Length || !baglananlar.All(GridIrsaliyeKurali.IrsaliyesizMi))
                throw IsKuraliException.Cakisma(GridIrsaliyeKurali.KayitBaglanmisMesaji);
            foreach (var kayit in baglananlar)
            {
                if (!kismiMiktarlar.TryGetValue(kayit.Id, out var yeniMiktar))
                    continue;
                // Ön denetimden sonra kayıt değiştiyse (aynı transaction'da beklenmez) eksik irsaliye kesilmez.
                if (yeniMiktar <= 0m || yeniMiktar >= kayit.Miktar)
                    throw IsKuraliException.Cakisma(GridIrsaliyeKurali.EsZamanliMesaji);
                kayit.Miktar = yeniMiktar;
            }
        }

        // Yeni sevkler: Grid sevki bu transaction'da kaydedildi; güncel değerler (kendi yazdıklarımız dahil) ve aktif parti
        // kayıtları okunur, uzlaştırmayla aynı kural uygulanır. İpucu interceptor'ın bu satırlar için sakladığı gerçek
        // ipucudur (yeni parti / aynı partiye ek); yeni kayıt bu irsaliyenin seferine yazılır.
        var guncel = await GridSevkKaydiUzlastirici.GuncelSatirlarAsync(context, satirIdler, cancellationToken);
        var aktifKayitlar = await GridSevkKaydiUzlastirici.AktifPartiKayitlariAsync(context, satirIdler, cancellationToken);
        var yeniKayitlar = new List<GridSevkKaydi>();
        foreach (var satir in guncel)
        {
            var ipucu = (baglam.IslemIpucu(satir.Id) ?? GridSevkIpucu.Degismedi(satir.Degerler)) with { SeferId = seferId };
            var kayitlar = aktifKayitlar.GetValueOrDefault(satir.Id) ?? [];
            if (EskiPartiKaydi(ipucu, kayitlar, acikPartiler[satir.Id]) is { } eskiParti)
            {
                // Kaydı olmayan eski (özellik öncesi) açık partiye ek: önceki yük sefersiz kayda alınır, irsaliyeye yalnız
                // eklenen miktar (fark) girer. Önceki yükün aracı bilinmez; irsaliyesiz kayıt olarak kalır.
                GridSevkKaydiUzlastirici.YeniKaydiDoldur(eskiParti, satir, simdi, kullaniciId);
                yeniKayitlar.Add(eskiParti);
                kayitlar = [eskiParti];
            }
            var karar = GridSevkKaydiKurali.Uzlastir(satir.Degerler, kayitlar, ipucu);
            var seferli = 0;
            foreach (var kayit in karar.Yeni)
            {
                GridSevkKaydiUzlastirici.YeniKaydiDoldur(kayit, satir, simdi, kullaniciId);
                if (kayit.GridSeferiId == seferId)
                {
                    IrsaliyeyeYaz(kayit, eklendigiRevizyonNo, sonradanEk, simdi, kullaniciId);
                    seferli++;
                }
                yeniKayitlar.Add(kayit);
            }
            // Grid sevki yapılan her satır irsaliyede en az bir kalem üretir; üretmediyse kayıtlar satırla tutarsızdır ve
            // irsaliye eksik kesilmez (işlem geri alınır).
            if (seferli == 0)
                throw new InvalidOperationException("İrsaliye satırının sevk kaydı üretilemedi; kayıtlar satırla tutarsız.");
        }

        // İrsaliyesiz kayıtlar: yalnız sefer bağı ve ek izi yazılır; durum, teslim ve parti değişmez (miktar yalnız kısmi
        // seçimde, yukarıda). Yeni sevklerin uzlaştırması bir kaydın partisini kapattıysa kayıt artık irsaliyesiz değildir.
        if (baglananlar.Count > 0)
        {
            if (!baglananlar.All(GridIrsaliyeKurali.IrsaliyesizMi))
                throw IsKuraliException.Cakisma(GridIrsaliyeKurali.KayitBaglanmisMesaji);
            foreach (var kayit in baglananlar)
            {
                kayit.GridSeferiId = seferId;
                IrsaliyeyeYaz(kayit, eklendigiRevizyonNo, sonradanEk, simdi, kullaniciId);
                // Kesimde bağlanan kayıt da sefere bu anda eklendi (kim ve ne zaman bağladığı izlenir).
                kayit.SefereEklenmeTarihi = simdi;
                kayit.SefereEkleyenKullaniciId = kullaniciId;
            }
        }

        GridSevkKaydiUzlastirici.GeriAlmaTarihleriniYaz(context, simdi);
        // Yeni parti eski partiyi kapatırken başka bir seferin kaydı değişebilir (yalnız teslim durumu; içerik değişirse o
        // seferin irsaliyesi revize olur). Bu irsaliyenin revizyonunu komut yönetir.
        await GridSevkKaydiUzlastirici.IcerikRevizyonlariniYazAsync(
            context, simdi, kullaniciId, [], logger, cancellationToken, haricSeferId: seferId);
        context.GridSevkKayitlari.AddRange(yeniKayitlar);
        await GridSeferService.KaydetAsync(unitOfWork, cancellationToken);
    }

    /// <summary>
    /// Aynı açık partiye ek (G-031) yapıldı ama partinin açık kaydı yok (Faz 2 öncesi açılmış parti): partinin ekten önceki
    /// miktarı için sefersiz kayıt (yeni parti numarası; türü ilk partide İlk Sevk, sonra Bilinmiyor). Yoksa <c>null</c>.
    /// </summary>
    private static GridSevkKaydi? EskiPartiKaydi(GridSevkIpucu ipucu, IReadOnlyList<GridSevkKaydi> aktifPartiKayitlari, decimal acikPartiMiktari)
    {
        if (ipucu.YeniParti || acikPartiMiktari <= 0m ||
            aktifPartiKayitlari.Any(k => GridSevkKaydiKurali.Etkin(k) && !k.PartiKapandi))
            return null;
        var partiNo = (aktifPartiKayitlari.Count == 0 ? 0 : aktifPartiKayitlari.Max(k => k.PartiNo)) + 1;
        return new GridSevkKaydi
        {
            PartiNo = partiNo,
            PartiTuru = GridSevkKaydiKurali.Tur(null, partiNo),
            Miktar = acikPartiMiktari,
            TeslimAlinanMiktar = 0m,
            Durum = GridSevkKaydiDurum.Yolda
        };
    }

    /// <summary>Kaydın irsaliyeye girdiği revizyon; ekte "sonradan eklendi" işareti, eklenme anı ve ekleyen.</summary>
    private static void IrsaliyeyeYaz(GridSevkKaydi kayit, int eklendigiRevizyonNo, bool sonradanEk, DateTime simdi, int? kullaniciId)
    {
        kayit.EklendigiRevizyonNo = eklendigiRevizyonNo;
        if (!sonradanEk)
            return;
        kayit.IrsaliyeSonrasiEklendi = true;
        kayit.SefereEklenmeTarihi = simdi;
        kayit.SefereEkleyenKullaniciId = kullaniciId;
    }
}
