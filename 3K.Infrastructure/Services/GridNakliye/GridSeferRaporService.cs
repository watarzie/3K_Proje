using System.Data;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using _3K.Core.Common;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// Grid sefer belgelerinin verisi (irsaliye, sefer raporu, dönem raporu). Yalnız okur; durum değiştirmez. Şoförün TC
/// kimlik numarası yalnız <see cref="IrsaliyeAsync"/> içinde çözülür ve hiçbir log, hata ya da hareket kaydına yazılmaz;
/// her irsaliye için numarasız bir uyarı logu (sefer, kullanıcı) bırakılır.
/// </summary>
internal sealed class GridSeferRaporService(
    AppDbContext context,
    ISoforKimlikKoruyucu kimlikKoruyucu,
    ICurrentUserService currentUser,
    ILogger<GridSeferRaporService> logger) : IGridSeferRaporService
{
    public async Task<GridSeferBelgesi> IrsaliyeAsync(int id, CancellationToken cancellationToken)
    {
        // Sefer başlığı, kalemler ve geri alınanlar tek anlık görüntüden okunur (salt okunur REPEATABLE READ): aynı anda
        // uzlaştırılan bir ek ya da azalış belgeyi yarı yarıya değiştirmez (revizyon no ile kalemler tutarlı kalır).
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var sefer = await SeferAsync(id, cancellationToken);
        if (sefer.Durum != GridSeferDurum.Yolda)
            throw IsKuraliException.Cakisma(GridIrsaliyeKurali.IrsaliyeYokMesaji);

        // İrsaliye aracın tamamıdır: proje tipi sınırı uygulanmaz (uç ayrı izin ister). Etkin kalemler irsaliyenin gövdesidir;
        // kesimden sonra geri alınan (kesimde vardı ya da sonradan eklenmişti) kalemler ayrı bölümde, son miktarlarıyla.
        var kalemler = await KalemlerAsync(k => k.GridSeferiId == id && k.Durum != GridSevkKaydiDurum.GeriAlindi, cancellationToken);
        var kesim = sefer.IrsaliyeTarihi ?? sefer.CikisTarihi ?? sefer.OlusturmaTarihi;
        var geriAlinanlar = await KalemlerAsync(
            k => k.GridSeferiId == id && k.Durum == GridSevkKaydiDurum.GeriAlindi &&
                 (k.CreatedDate <= kesim || k.IrsaliyeSonrasiEklendi || k.EklendigiRevizyonNo != null) && k.GeriAlinmaTarihi > kesim,
            cancellationToken);
        var sifreli = await context.Soforler.AsNoTracking()
            .Where(s => s.Id == sefer.SoforId)
            .Select(s => s.TcKimlikNoSifreli)
            .SingleOrDefaultAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var tcKimlikNo = sifreli is null
            ? GridIrsaliyeKurali.KimlikKayitliDegil
            : kimlikKoruyucu.Coz(sifreli) ?? GridIrsaliyeKurali.KimlikOkunamadi;
        // Kişisel veri içeren belgenin izi: numara, şoför adı ya da şifreli değer yazılmaz.
        logger.LogWarning(
            "Grid sefer irsaliyesi (şoförün TC kimlik numarasını içerir) hazırlandı: sefer {SeferId}, kullanıcı {KullaniciId}.",
            id, currentUser.UserId);
        return Belge(sefer, kalemler, Sirala(geriAlinanlar.Select(x => x.Kalem)), 0, tcKimlikNo);
    }

    public async Task<GridIrsaliyeExcelVerisi> IrsaliyeKalemleriAsync(
        int id, int? revizyon, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken)
    {
        if (revizyon is < 1)
            throw new IsKuraliException(GridIrsaliyeKurali.RevizyonMesaji);
        // Sefer ve kalemler tek anlık görüntüden: aynı anda uzlaştırılan bir ek ya da azalış dosyayı yarım değiştirmez.
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var sefer = await context.GridSeferleri.AsNoTracking()
                        .Where(s => s.Id == id)
                        .Select(s => new { s.Durum, s.IrsaliyeNo })
                        .SingleOrDefaultAsync(cancellationToken)
                    ?? throw new KayitBulunamadiException(GridSeferKurali.BulunamadiMesaji);
        if (sefer.Durum != GridSeferDurum.Yolda || sefer.IrsaliyeNo is null)
            throw IsKuraliException.Cakisma(GridIrsaliyeKurali.IrsaliyeYokMesaji);

        // İrsaliye aracın tamamıdır; kullanıcının göremediği tipte kalem varsa eksik dosya üretilmez (veri sızdırılmaz da).
        var tipler = gorunurProjeTipleri.ToArray();
        var etkinler = context.GridSevkKayitlari.AsNoTracking()
            .Where(k => k.GridSeferiId == id && k.Durum != GridSevkKaydiDurum.GeriAlindi &&
                        (revizyon == null || k.EklendigiRevizyonNo == revizyon));
        if (await etkinler.AnyAsync(k => !tipler.Contains(k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId), cancellationToken))
            throw IsKuraliException.Cakisma(GridIrsaliyeKurali.GizliKalemExcelMesaji);
        var kayitlar = await etkinler
            .Select(k => new GridIrsaliyeExcelKaydi(
                k.Id, k.CekiSatiriId, k.ProjeNo, k.SandikNo, k.CekiSatiri != null ? k.CekiSatiri.SiraNo : null, k.UrunAciklama,
                k.BirimId, k.Miktar))
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (revizyon is not null && kayitlar.Count == 0)
            throw new KayitBulunamadiException(GridIrsaliyeKurali.RevizyonEkiYokMesaji);

        var satirlar = GridIrsaliyeExcelKurali.Satirlar(kayitlar);
        // Bilinmeyen birim isteği bozmaz (kod C62 yazılır); şablonun birim listesi güncellenmeli: numarasız uyarı.
        var bilinmeyen = satirlar.Count(s => !s.BirimBilinen);
        if (bilinmeyen > 0)
            logger.LogWarning(
                "Grid irsaliye Excel'inde birim kodu bilinmeyen {SatirSayisi} kalem {BirimKodu} olarak yazıldı: sefer {SeferId}.",
                bilinmeyen, GridIrsaliyeExcelKurali.VarsayilanBirimKodu, id);
        return new GridIrsaliyeExcelVerisi(sefer.IrsaliyeNo, revizyon, satirlar);
    }

    public async Task<GridSeferBelgesi> SeferRaporuAsync(
        int id, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken)
    {
        var sefer = await SeferAsync(id, cancellationToken);
        var tipler = gorunurProjeTipleri.ToHashSet();
        var kalemler = await KalemlerAsync(k => k.GridSeferiId == id, cancellationToken);
        var gorunur = kalemler.Where(x => tipler.Contains(x.ProjeTipiId)).ToList();
        var gizli = kalemler.Count(x => !tipler.Contains(x.ProjeTipiId) && x.Kalem.Durum != GridSevkKaydiDurum.GeriAlindi);
        return Belge(
            sefer,
            gorunur.Where(x => x.Kalem.Durum != GridSevkKaydiDurum.GeriAlindi),
            Sirala(gorunur.Where(x => x.Kalem.Durum == GridSevkKaydiDurum.GeriAlindi).Select(x => x.Kalem)),
            gizli,
            tcKimlikNo: null);
    }

    public async Task<GridSeferDonemRaporu> DonemRaporuAsync(
        GridSeferFiltresi filtre, IReadOnlyCollection<int> gorunurProjeTipleri, bool kalemleriOku, CancellationToken cancellationToken)
    {
        var sorgu = GridSeferService.Suz(context.GridSeferleri.AsNoTracking(), filtre, gorunurProjeTipleri);
        var sayi = await sorgu.CountAsync(cancellationToken);
        if (sayi == 0)
            throw new KayitBulunamadiException(GridIrsaliyeKurali.RaporBosMesaji);
        if (sayi > GridIrsaliyeKurali.RaporEnFazlaSefer)
            throw new IsKuraliException(GridIrsaliyeKurali.RaporSiniriMesaji(sayi));

        var ozetler = await GridSeferService.OzetSorgusu(sorgu.OrderByDescending(s => s.Id)).ToListAsync(cancellationToken);
        var seferIdler = ozetler.Select(s => s.Id).ToArray();
        var tipler = gorunurProjeTipleri.ToArray();
        // Görünmeyen etkin kayıtlar yalnız sayılır (veritabanında).
        var gizliler = await context.GridSevkKayitlari.AsNoTracking()
            .Where(k => k.GridSeferiId.HasValue && seferIdler.Contains(k.GridSeferiId.Value) && k.Durum != GridSevkKaydiDurum.GeriAlindi &&
                        !tipler.Contains(k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId))
            .GroupBy(k => k.GridSeferiId!.Value)
            .Select(g => new { SeferId = g.Key, Sayi = g.Count() })
            .ToDictionaryAsync(x => x.SeferId, x => x.Sayi, cancellationToken);
        // Kalem dökümü yalnız Excel içindir (PDF kalem okumaz): görünür tiplerden, en çok RaporEnFazlaKalem satır
        // (seferler rapor sırasıyla); fazlası varsa rapor kısaltıldığını söyler.
        var kalemler = kalemleriOku
            ? await KalemlerAsync(
                k => k.GridSeferiId.HasValue && seferIdler.Contains(k.GridSeferiId.Value) &&
                     tipler.Contains(k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId),
                cancellationToken, GridIrsaliyeKurali.RaporEnFazlaKalem + 1)
            : [];
        var kisaltildi = kalemler.Count > GridIrsaliyeKurali.RaporEnFazlaKalem;
        var seferKalemleri = kalemler.Take(GridIrsaliyeKurali.RaporEnFazlaKalem).ToLookup(x => x.SeferId);
        var seferler = ozetler.Select(s => new GridSeferDonemSeferi(
            s.Id, s.SeferNo, s.IrsaliyeNo, s.IrsaliyeRevizyonNo, s.Durum, GridSeferService.PlakaGosterim(s.AracPlaka),
            s.SoforAdSoyad, s.OlusturmaTarihi, s.CikisTarihi, s.ProjeSayisi, s.KalemSayisi, s.ToplamMiktar,
            s.TeslimAlinanMiktar, s.YoldaKalemSayisi, gizliler.GetValueOrDefault(s.Id),
            Sirala(seferKalemleri[s.Id].Select(x => x.Kalem)))).ToList();
        return new GridSeferDonemRaporu(GridSeferBelgeKurali.SuzgecAciklamasi(filtre), TurkeyTime.Now, seferler)
        {
            KalemlerKisaltildi = kisaltildi,
            Projeler = GridSeferDonemProjesi.Hesapla(
                kalemler.Take(GridIrsaliyeKurali.RaporEnFazlaKalem).Select(x => (x.SeferId, x.Musteri ?? string.Empty, x.Kalem)))
        };
    }

    private async Task<SeferBilgisi> SeferAsync(int id, CancellationToken cancellationToken) =>
        await context.GridSeferleri.AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new SeferBilgisi(
                s.Id, s.SeferNo, s.Durum, s.IrsaliyeNo, s.IrsaliyeTarihi, s.IrsaliyeRevizyonNo, s.AracPlaka, s.SoforId,
                s.SoforAdSoyad, s.CreatedDate, s.CikisTarihi, s.Aciklama,
                context.Kullanicilar.Where(u => u.Id == s.OlusturanKullaniciId).Select(u => u.AdSoyad).FirstOrDefault(),
                context.Kullanicilar.Where(u => u.Id == s.CikaranKullaniciId).Select(u => u.AdSoyad).FirstOrDefault()))
            .SingleOrDefaultAsync(cancellationToken)
        ?? throw new KayitBulunamadiException(GridSeferKurali.BulunamadiMesaji);

    /// <summary>
    /// Kayıtlar belge kalemi olarak; proje tipi projeden (silinmişse kopyadan), birim adı birim tablosundan, müşteri
    /// projeden okunur. Tek sorgu.
    /// </summary>
    private async Task<List<KalemSatiri>> KalemlerAsync(
        Expression<Func<GridSevkKaydi, bool>> kosul, CancellationToken cancellationToken, int? enFazla = null)
    {
        var sorgu = context.GridSevkKayitlari.AsNoTracking().Where(kosul);
        if (enFazla is { } sinir)
            sorgu = sorgu.OrderByDescending(k => k.GridSeferiId).ThenBy(k => k.Id).Take(sinir);
        var satirlar = await sorgu
            .Select(k => new
            {
                SeferId = k.GridSeferiId ?? 0,
                ProjeTipiId = k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId,
                Musteri = k.Proje != null ? k.Proje.Musteri : null,
                k.Id, k.CekiSatiriId, k.ProjeNo, k.BarkodNo, k.UrunAciklama, k.SandikNo, k.PartiNo, k.Miktar,
                Birim = context.LookupBirimler.Where(b => b.Id == k.BirimId).Select(b => b.Deger).FirstOrDefault(),
                k.TeslimAlinanMiktar, k.Durum, k.IrsaliyeSonrasiEklendi, k.SefereEklenmeTarihi, k.SevkTarihi, k.EklendigiRevizyonNo,
                SevkEden = context.Kullanicilar.Where(u => u.Id == k.SevkEdenKullaniciId).Select(u => u.AdSoyad).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);
        return satirlar.Select(k => new KalemSatiri(
            k.SeferId, k.ProjeTipiId, k.Musteri,
            new GridSeferBelgeKalemi(
                k.Id, k.CekiSatiriId, k.ProjeNo, k.BarkodNo, k.UrunAciklama, k.SandikNo, k.PartiNo, k.Miktar, k.Birim ?? "-",
                k.TeslimAlinanMiktar, k.Durum, k.IrsaliyeSonrasiEklendi, k.SefereEklenmeTarihi, k.SevkTarihi, k.SevkEden,
                k.EklendigiRevizyonNo)))
            .ToList();
    }

    private static GridSeferBelgesi Belge(
        SeferBilgisi sefer, IEnumerable<KalemSatiri> etkinler, IReadOnlyList<GridSeferBelgeKalemi> geriAlinanlar,
        int gizli, string? tcKimlikNo)
    {
        var liste = etkinler.ToList();
        return new GridSeferBelgesi
        {
            SeferId = sefer.Id,
            SeferNo = sefer.SeferNo,
            Durum = sefer.Durum,
            IrsaliyeNo = sefer.IrsaliyeNo,
            IrsaliyeTarihi = sefer.IrsaliyeTarihi,
            IrsaliyeRevizyonNo = sefer.IrsaliyeRevizyonNo,
            AracPlaka = GridSeferService.PlakaGosterim(sefer.AracPlaka),
            SoforAdSoyad = sefer.SoforAdSoyad,
            SoforTcKimlikNo = tcKimlikNo,
            OlusturmaTarihi = sefer.OlusturmaTarihi,
            CikisTarihi = sefer.CikisTarihi,
            Aciklama = sefer.Aciklama,
            Olusturan = sefer.Olusturan,
            Cikaran = sefer.Cikaran,
            // Proje proje (proje no sırasıyla), proje içinde doğal sandık no, sevk tarihi sırasıyla (R-04).
            Projeler = liste
                .GroupBy(x => x.Kalem.ProjeNo, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new GridSeferBelgeProjesi(
                    g.Key, GridSeferBelgeKurali.Metin(g.Select(x => x.Musteri).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m))),
                    Sirala(g.Select(x => x.Kalem))))
                .ToList(),
            GeriAlinanlar = geriAlinanlar,
            GizliKalemSayisi = gizli
        };
    }

    private static List<GridSeferBelgeKalemi> Sirala(IEnumerable<GridSeferBelgeKalemi> kalemler) => kalemler
        .OrderBy(k => k.ProjeNo, StringComparer.Ordinal)
        .ThenBy(k => k.SandikNo, SandikNumarasiComparer.Instance)
        .ThenBy(k => k.SevkTarihi)
        .ThenBy(k => k.KayitId)
        .ToList();

    private sealed record SeferBilgisi(
        int Id, string SeferNo, GridSeferDurum Durum, string? IrsaliyeNo, DateTime? IrsaliyeTarihi, int IrsaliyeRevizyonNo,
        string AracPlaka, int SoforId, string SoforAdSoyad, DateTime OlusturmaTarihi, DateTime? CikisTarihi, string? Aciklama,
        string? Olusturan, string? Cikaran);

    private sealed record KalemSatiri(int SeferId, int ProjeTipiId, string? Musteri, GridSeferBelgeKalemi Kalem);
}
