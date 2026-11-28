using System.Data;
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
using _3K.Infrastructure.Repositories;

namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>
/// Grid seferleri (Grid → 3K taşıması). Sefer komutları tek Serializable transaction'da ve ekranın okuduğu sürümle (xmin)
/// yapılır; sevk kayıtlarını bu servis yazmaz (<see cref="Data.Interceptors.GridSevkKaydiInterceptor"/>). Sefer
/// silinmez; plaka ve şoför ad soyadı kopyalanır, yola çıktıktan sonra değişmez.
/// </summary>
internal sealed class GridSeferService(
    AppDbContext context, IUnitOfWork unitOfWork, ICurrentUserService currentUser, ILogger<GridSeferService> logger) : IGridSeferService
{
    private const string SeferNoIndeksi = "IX_GridSeferleri_SeferNo";
    private const string IrsaliyeNoIndeksi = "IX_GridSeferleri_IrsaliyeNo";

    public async Task<SayfaliSonuc<GridSeferOzeti>> ListeleAsync(
        GridSeferFiltresi filtre, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken)
    {
        var sorgu = Suz(context.GridSeferleri.AsNoTracking(), filtre, gorunurProjeTipleri);
        var toplam = await sorgu.CountAsync(cancellationToken);
        var sayfaBoyutu = SayfaKurali.Boyut(filtre.Boyut);
        var gecerliSayfa = SayfaKurali.Sayfa(filtre.Sayfa, sayfaBoyutu, toplam);
        var satirlar = await OzetSorgusu(sorgu.OrderByDescending(s => s.Id)
                .Skip(SayfaKurali.Atlanan(gecerliSayfa, sayfaBoyutu)).Take(sayfaBoyutu))
            .ToListAsync(cancellationToken);

        return new SayfaliSonuc<GridSeferOzeti>
        {
            Items = satirlar.Select(Ozet).ToList(),
            PageNumber = gecerliSayfa,
            PageSize = sayfaBoyutu,
            TotalCount = toplam
        };
    }

    /// <summary>
    /// Liste ve dönem raporunun ortak süzgeci (durum, oluşturma günü aralığı, arama). Proje no eşleşmesi yalnız kullanıcının
    /// Grid R'si olan proje tiplerinde aranır. Doğrulayıcı atlanıp servis doğrudan çağrılsa da aynı Core kuralları geçersiz
    /// süzgeci durdurur (400).
    /// </summary>
    internal static IQueryable<GridSeferi> Suz(
        IQueryable<GridSeferi> sorgu, GridSeferFiltresi filtre, IReadOnlyCollection<int> gorunurProjeTipleri)
    {
        if (!GridSeferKurali.TarihAraligiGecerli(filtre.Baslangic, filtre.Bitis))
            throw new IsKuraliException(GridSeferKurali.TarihAraligiMesaji);
        if ((NakliyeTanimKurali.MetinNormalize(filtre.Arama)?.Length ?? 0) > NakliyeTanimKurali.AramaEnFazla)
            throw new IsKuraliException(NakliyeTanimKurali.AramaMesaji);

        if (filtre.Durum is { } durum)
            sorgu = sorgu.Where(s => s.Durum == durum);
        if (filtre.Baslangic is { } baslangic)
        {
            var gun = baslangic.Date;
            sorgu = sorgu.Where(s => s.CreatedDate >= gun);
        }
        if (filtre.Bitis is { } bitis)
        {
            var sonrakiGun = bitis.Date.AddDays(1);
            sorgu = sorgu.Where(s => s.CreatedDate < sonrakiGun);
        }
        if (NakliyeTanimKurali.MetinNormalize(filtre.Arama) is { } metin)
        {
            var desen = NakliyeTanimSorgusu.IcerenDesen(metin);
            // Plaka normalize saklandığı için aranan metin de aynı kuralla normalize edilir ("34 abc" → "34ABC").
            var plakaDeseni = AracKurali.PlakaNormalize(metin) is { } plaka ? NakliyeTanimSorgusu.IcerenDesen(plaka) : null;
            var tipler = gorunurProjeTipleri.ToArray();
            // Proje no eşleşmesi yalnız kullanıcının Grid R'si olan proje tiplerinde (tip projeden; proje silinmişse kopyadan).
            sorgu = sorgu.Where(s =>
                EF.Functions.ILike(s.SeferNo, desen, "\\") ||
                (plakaDeseni != null && EF.Functions.ILike(s.AracPlaka, plakaDeseni, "\\")) ||
                EF.Functions.ILike(s.SoforAdSoyad, desen, "\\") ||
                s.Kayitlar.Any(k => EF.Functions.ILike(k.ProjeNo, desen, "\\") &&
                                    tipler.Contains(k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId)));
        }
        return sorgu;
    }

    public async Task<IReadOnlyList<GridSeferSecenegi>> AcikSeferlerAsync(CancellationToken cancellationToken)
    {
        // Önce yüklenmekte olanlar (en yeni önce), sonra çıkışı ek süresi içindeki yola çıkmış seferler (en yeni çıkış önce);
        // ikincisi seçilirse ürün kesilmiş irsaliyeye sonradan eklenir. İki grup ayrı sınırlıdır.
        var yukleniyor = await SecenekSorgusu(context.GridSeferleri.AsNoTracking()
                .Where(s => s.Durum == GridSeferDurum.Yukleniyor)
                .OrderByDescending(s => s.Id)
                .Take(GridSeferKurali.AcikSeferEnFazla))
            .ToListAsync(cancellationToken);
        var sinir = GridIrsaliyeKurali.EkSuresiBaslangici(TurkeyTime.Now);
        var yolda = await SecenekSorgusu(context.GridSeferleri.AsNoTracking()
                .Where(s => s.Durum == GridSeferDurum.Yolda && s.CikisTarihi >= sinir)
                .OrderByDescending(s => s.CikisTarihi).ThenByDescending(s => s.Id)
                .Take(GridIrsaliyeKurali.AcikYoldaSeferEnFazla))
            .ToListAsync(cancellationToken);
        return yukleniyor.Concat(yolda).Select(s => new GridSeferSecenegi
        {
            Id = s.Id,
            SeferNo = s.SeferNo,
            Durum = s.Durum,
            AracPlaka = PlakaGosterim(s.AracPlaka),
            SoforAdSoyad = s.SoforAdSoyad,
            KalemSayisi = s.KalemSayisi,
            IrsaliyeNo = s.IrsaliyeNo,
            IrsaliyeRevizyonNo = s.IrsaliyeRevizyonNo,
            CikisTarihi = s.CikisTarihi
        }).ToList();
    }

    private static IQueryable<SecenekSatiri> SecenekSorgusu(IQueryable<GridSeferi> seferler) =>
        seferler.Select(s => new SecenekSatiri(
            s.Id, s.SeferNo, s.Durum, s.AracPlaka, s.SoforAdSoyad,
            s.Kayitlar.Where(k => k.Durum != GridSevkKaydiDurum.GeriAlindi).Select(k => k.CekiSatiriId ?? -k.Id).Distinct().Count(),
            s.IrsaliyeNo, s.IrsaliyeRevizyonNo, s.CikisTarihi));

    public async Task<GridSeferSecenekleri> SeceneklerAsync(CancellationToken cancellationToken)
    {
        // Doğası gereği küçük iki küme (şirketin araç ve şoför kartları): sayfasız. Şoförün kimliği yalnız varlığıyla
        // süzülür; şifreli değer okunmaz.
        var araclar = await context.Araclar.AsNoTracking()
            .Where(a => a.Aktif)
            .OrderBy(a => a.Plaka).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.Plaka })
            .ToListAsync(cancellationToken);
        var soforler = await context.Soforler.AsNoTracking()
            .Where(s => s.Aktif && s.TcKimlikNoSonIki != null)
            .OrderBy(s => s.AdSoyad).ThenBy(s => s.Id)
            .Select(s => new GridSeferSoforSecenegi { Id = s.Id, AdSoyad = s.AdSoyad })
            .ToListAsync(cancellationToken);
        return new GridSeferSecenekleri
        {
            Araclar = araclar.Select(a => new GridSeferAracSecenegi { Id = a.Id, PlakaGosterim = PlakaGosterim(a.Plaka) }).ToList(),
            Soforler = soforler
        };
    }

    public async Task<GridSeferDetayi> DetayAsync(int id, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken)
    {
        var sefer = await OzetSorgusu(context.GridSeferleri.AsNoTracking().Where(s => s.Id == id))
                        .SingleOrDefaultAsync(cancellationToken)
                    ?? throw new KayitBulunamadiException(GridSeferKurali.BulunamadiMesaji);
        var ek = await context.GridSeferleri.AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new
            {
                s.IptalGerekcesi,
                Olusturan = context.Kullanicilar.Where(u => u.Id == s.OlusturanKullaniciId).Select(u => u.AdSoyad).FirstOrDefault(),
                Cikaran = context.Kullanicilar.Where(u => u.Id == s.CikaranKullaniciId).Select(u => u.AdSoyad).FirstOrDefault()
            })
            .SingleAsync(cancellationToken);
        // Kayıtlar yalnız kullanıcının Grid R'si olan proje tiplerinden döner (tip projeden; proje silinmişse kopyadan).
        // Görünmeyen etkin kayıtların yalnız sayısı verilir; özet sayılar araç yükünün tamamıdır.
        var tipler = gorunurProjeTipleri.ToArray();
        var seferKayitlari = context.GridSevkKayitlari.AsNoTracking().Where(k => k.GridSeferiId == id);
        var kayitlar = await seferKayitlari
            .Where(k => tipler.Contains(k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId))
            .Select(k => new
            {
                Kayit = k,
                SevkEden = context.Kullanicilar.Where(u => u.Id == k.SevkEdenKullaniciId).Select(u => u.AdSoyad).FirstOrDefault(),
                SefereEkleyen = context.Kullanicilar.Where(u => u.Id == k.SefereEkleyenKullaniciId).Select(u => u.AdSoyad).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);
        var gizli = await seferKayitlari.CountAsync(k => k.Durum != GridSevkKaydiDurum.GeriAlindi &&
                                                         !tipler.Contains(k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId),
            cancellationToken);

        var ozet = Ozet(sefer);
        return new GridSeferDetayi
        {
            Id = ozet.Id,
            SeferNo = ozet.SeferNo,
            Durum = ozet.Durum,
            AracId = ozet.AracId,
            AracPlaka = ozet.AracPlaka,
            SoforId = ozet.SoforId,
            SoforAdSoyad = ozet.SoforAdSoyad,
            Aciklama = ozet.Aciklama,
            OlusturmaTarihi = ozet.OlusturmaTarihi,
            CikisTarihi = ozet.CikisTarihi,
            IrsaliyeNo = ozet.IrsaliyeNo,
            IrsaliyeTarihi = ozet.IrsaliyeTarihi,
            IrsaliyeRevizyonNo = ozet.IrsaliyeRevizyonNo,
            ProjeSayisi = ozet.ProjeSayisi,
            KalemSayisi = ozet.KalemSayisi,
            ToplamMiktar = ozet.ToplamMiktar,
            TeslimAlinanMiktar = ozet.TeslimAlinanMiktar,
            YoldaKalemSayisi = ozet.YoldaKalemSayisi,
            Version = ozet.Version,
            GizliKalemSayisi = gizli,
            IptalGerekcesi = ek.IptalGerekcesi,
            Olusturan = ek.Olusturan,
            Cikaran = ek.Cikaran,
            // Seferin kalemleri tek kaydın alt satırlarıdır (sayfasız): proje no, doğal sandık no, sevk tarihi sırasıyla.
            Kayitlar = kayitlar
                .OrderBy(x => x.Kayit.ProjeNo, StringComparer.Ordinal)
                .ThenBy(x => x.Kayit.SandikNo, SandikNumarasiComparer.Instance)
                .ThenBy(x => x.Kayit.SevkTarihi)
                .ThenBy(x => x.Kayit.Id)
                .Select(x => KayitModeli(x.Kayit, x.SevkEden, x.SefereEkleyen))
                .ToList()
        };
    }

    public Task<GridSeferDetayi> OlusturAsync(
        int aracId, int soforId, string? aciklama, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (!GridSeferKurali.AciklamaGecerli(aciklama))
                throw new IsKuraliException(NakliyeTanimKurali.AciklamaMesaji);
            var (arac, sofor) = await AracVeSoforAsync(aracId, soforId, ct);

            var yil = TurkeyTime.Now.Year;
            var onek = GridSeferKurali.YilOneki(yil);
            var son = await context.GridSeferleri.AsNoTracking()
                .Where(s => s.SeferNo.StartsWith(onek))
                .OrderByDescending(s => s.SeferNo)
                .Select(s => s.SeferNo)
                .FirstOrDefaultAsync(ct);
            var sefer = new GridSeferi
            {
                SeferNo = GridSeferKurali.SonrakiSeferNo(yil, son),
                Durum = GridSeferDurum.Yukleniyor,
                Aciklama = NakliyeTanimKurali.MetinNormalize(aciklama),
                OlusturanKullaniciId = currentUser.UserId
            };
            AracVeSoforuKopyala(sefer, arac, sofor);
            context.GridSeferleri.Add(sefer);
            await KaydetAsync(ct);
            return await DetayAsync(sefer.Id, gorunurProjeTipleri, ct);
        }, cancellationToken);

    public Task<GridSeferDetayi> GuncelleAsync(
        int id, int aracId, int soforId, string? aciklama, uint version, IReadOnlyCollection<int> gorunurProjeTipleri,
        CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (!GridSeferKurali.AciklamaGecerli(aciklama))
                throw new IsKuraliException(NakliyeTanimKurali.AciklamaMesaji);
            var sefer = await YukleAsync(id, version, ct);
            if (sefer.Durum != GridSeferDurum.Yukleniyor)
                throw IsKuraliException.Cakisma(GridSeferKurali.DuzenlenemezMesaji);
            // Araç ve şoför değişmediyse aktiflik denetlenmez: yalnız açıklaması düzeltilen sefer, aracı sonradan pasife
            // alındı diye düzenlenemez hâle gelmesin. Değiştiyse yeni seçim açmadaki kurallarla denetlenir.
            if (sefer.AracId != aracId || sefer.SoforId != soforId)
            {
                var (arac, sofor) = await AracVeSoforAsync(aracId, soforId, ct);
                AracVeSoforuKopyala(sefer, arac, sofor);
            }
            sefer.Aciklama = NakliyeTanimKurali.MetinNormalize(aciklama);
            await KaydetAsync(ct);
            return await DetayAsync(sefer.Id, gorunurProjeTipleri, ct);
        }, cancellationToken);

    public Task<GridSeferDetayi> YolaCiktiAsync(
        int id, uint version, int kalemSayisi, decimal toplamMiktar, IReadOnlyCollection<int> gorunurProjeTipleri,
        CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var sefer = await YukleAsync(id, version, ct);
            if (sefer.Durum != GridSeferDurum.Yukleniyor)
                throw IsKuraliException.Cakisma(GridSeferKurali.YolaCikamazDurumMesaji);
            if (!await context.GridSevkKayitlari.AnyAsync(k => k.GridSeferiId == id && k.Durum == GridSevkKaydiDurum.Yolda, ct))
                throw IsKuraliException.Cakisma(GridSeferKurali.YolaCikamazBosMesaji);
            // Seferli sevkin uzlaştırması sefer satırına dokunup sürümü değiştirir; ama uzlaştırma commit sonrasıdır ve
            // kayıt çıkarma sürümü değiştirmez. Bu yüzden kullanıcının gördüğü yük seferin bugünkü yüküyle ayrıca
            // karşılaştırılır; arada kalem eklendiyse ya da çıkarıldıysa araç o yükle yola çıkmaz.
            var ozet = await OzetSorgusu(context.GridSeferleri.AsNoTracking().Where(s => s.Id == id)).SingleAsync(ct);
            if (ozet.KalemSayisi != kalemSayisi || ozet.ToplamMiktar != toplamMiktar)
                throw IsKuraliException.Cakisma(GridSeferKurali.YolaCikisUyusmazlikMesaji);
            // İrsaliye çıkış anında kesilir: numara çıkış yılının sırasıdır ve sonradan eklenen kalemle değişmez (revizyon
            // artar). Aynı anda yola çıkan iki sefer aynı numarayı okursa benzersiz indeks ikincisini durdurur; PostgreSQL
            // bunu Serializable'da benzersizlik ya da serileştirme hatası olarak bildirir, ikisi de aynı 409 mesajıdır.
            var simdi = TurkeyTime.Now;
            var onek = GridIrsaliyeKurali.YilOneki(simdi.Year);
            var sonIrsaliye = await context.GridSeferleri.AsNoTracking()
                .Where(s => s.IrsaliyeNo != null && s.IrsaliyeNo.StartsWith(onek))
                .OrderByDescending(s => s.IrsaliyeNo)
                .Select(s => s.IrsaliyeNo)
                .FirstOrDefaultAsync(ct);
            sefer.Durum = GridSeferDurum.Yolda;
            sefer.CikisTarihi = simdi;
            sefer.CikaranKullaniciId = currentUser.UserId;
            sefer.IrsaliyeNo = GridIrsaliyeKurali.SonrakiIrsaliyeNo(simdi.Year, sonIrsaliye);
            sefer.IrsaliyeTarihi = simdi;
            sefer.IrsaliyeRevizyonNo = 0;
            try
            {
                await KaydetAsync(ct);
            }
            catch (DbUpdateException hata) when (UnitOfWork.IsTransactionConcurrencyConflict(hata))
            {
                throw IsKuraliException.Cakisma(GridIrsaliyeKurali.IrsaliyeNoCakismasiMesaji, hata);
            }
            return await DetayAsync(sefer.Id, gorunurProjeTipleri, ct);
        }, cancellationToken);

    public Task<GridSeferDetayi> IptalAsync(
        int id, string gerekce, uint version, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (!GridSeferKurali.GerekceGecerli(gerekce))
                throw new IsKuraliException(GridSeferKurali.GerekceMesaji);
            var sefer = await YukleAsync(id, version, ct);
            if (sefer.Durum != GridSeferDurum.Yukleniyor)
                throw IsKuraliException.Cakisma(GridSeferKurali.IptalDurumMesaji);
            if (await context.GridSevkKayitlari.AnyAsync(k => k.GridSeferiId == id && k.Durum != GridSevkKaydiDurum.GeriAlindi, ct))
                throw IsKuraliException.Cakisma(GridSeferKurali.IptalKayitVarMesaji);
            sefer.Durum = GridSeferDurum.Iptal;
            sefer.IptalGerekcesi = NakliyeTanimKurali.MetinNormalize(gerekce);
            await KaydetAsync(ct);
            return await DetayAsync(sefer.Id, gorunurProjeTipleri, ct);
        }, cancellationToken);

    public async Task<SayfaliSonuc<GridSevkKaydiModeli>> BaglanabilirKayitlarAsync(
        int id, string? arama, int? sayfa, int? boyut, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken)
    {
        if ((NakliyeTanimKurali.MetinNormalize(arama)?.Length ?? 0) > NakliyeTanimKurali.AramaEnFazla)
            throw new IsKuraliException(NakliyeTanimKurali.AramaMesaji);
        var olusturma = await context.GridSeferleri.AsNoTracking().Where(s => s.Id == id).Select(s => (DateTime?)s.CreatedDate)
                            .SingleOrDefaultAsync(cancellationToken)
                        ?? throw new KayitBulunamadiException(GridSeferKurali.BulunamadiMesaji);

        // Sefersiz, geri alınmamış, seferin açılışından en çok bir gün önce sevk edilmiş kayıtlar; yalnız kullanıcının Grid
        // R'si olan proje tiplerinden (tip projeden; proje silinmişse kopyadan). Arama proje no, barkod ve ürün açıklamasında.
        var tipler = gorunurProjeTipleri.ToArray();
        var enErken = GridIrsaliyeKurali.BaglamaTarihSiniri(olusturma);
        var sorgu = context.GridSevkKayitlari.AsNoTracking()
            .Where(k => k.GridSeferiId == null && k.Durum != GridSevkKaydiDurum.GeriAlindi && k.SevkTarihi >= enErken &&
                        tipler.Contains(k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId));
        if (NakliyeTanimKurali.MetinNormalize(arama) is { } metin)
        {
            var desen = NakliyeTanimSorgusu.IcerenDesen(metin);
            sorgu = sorgu.Where(k => EF.Functions.ILike(k.ProjeNo, desen, "\\") || EF.Functions.ILike(k.BarkodNo, desen, "\\") ||
                                     EF.Functions.ILike(k.UrunAciklama, desen, "\\"));
        }

        var toplam = await sorgu.CountAsync(cancellationToken);
        var sayfaBoyutu = SayfaKurali.Boyut(boyut);
        var gecerliSayfa = SayfaKurali.Sayfa(sayfa, sayfaBoyutu, toplam);
        var satirlar = await sorgu
            .OrderByDescending(k => k.SevkTarihi).ThenByDescending(k => k.Id)
            .Skip(SayfaKurali.Atlanan(gecerliSayfa, sayfaBoyutu)).Take(sayfaBoyutu)
            .Select(k => new
            {
                Kayit = k,
                SevkEden = context.Kullanicilar.Where(u => u.Id == k.SevkEdenKullaniciId).Select(u => u.AdSoyad).FirstOrDefault(),
                SefereEkleyen = context.Kullanicilar.Where(u => u.Id == k.SefereEkleyenKullaniciId).Select(u => u.AdSoyad).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);
        return new SayfaliSonuc<GridSevkKaydiModeli>
        {
            Items = satirlar.Select(x => KayitModeli(x.Kayit, x.SevkEden, x.SefereEkleyen)).ToList(),
            PageNumber = gecerliSayfa,
            PageSize = sayfaBoyutu,
            TotalCount = toplam
        };
    }

    public async Task<GridSeferDetayi> KayitBaglaAsync(
        int id, IReadOnlyCollection<int> kayitIdler, uint version, IReadOnlyCollection<int> gorunurProjeTipleri,
        CancellationToken cancellationToken)
    {
        if (!GridIrsaliyeKurali.BaglamaSecimiGecerli(kayitIdler))
            throw new IsKuraliException(GridIrsaliyeKurali.BaglamaSayisiMesaji);
        var idler = kayitIdler.Distinct().Order().ToArray();

        // Commit sonrası uzlaştırmayla aynı model: kısa READ COMMITTED transaction; önce satır danışma kilitleri (satır
        // kimliği sırasıyla), sonra kayıt satırları, sonra sefer satırı FOR UPDATE. Kilit beklendikten sonraki her okuma
        // güncel değeri görür; aynı kaydı aynı anda başka sefere bağlayan ikinci istek bağlı kaydı görüp 409 alır.
        // Hepsi ya da hiçbiri: herhangi bir ret transaction'ı commit etmeden kapatır (geri alınır).
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var satirIdler = await context.GridSevkKayitlari.AsNoTracking()
            .Where(k => idler.Contains(k.Id) && k.CekiSatiriId.HasValue)
            .Select(k => k.CekiSatiriId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (satirIdler.Count > 0)
            await GridSevkKaydiUzlastirici.SatirKilidiAlAsync(context, satirIdler, cancellationToken);
        var kayitlar = await context.GridSevkKayitlari
            .FromSql($"SELECT * FROM \"GridSevkKayitlari\" WHERE \"Id\" = ANY({idler}) ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(cancellationToken);
        var sefer = (await context.GridSeferleri
                .FromSql($"SELECT *, xmin FROM \"GridSeferleri\" WHERE \"Id\" = {id} FOR UPDATE")
                .ToListAsync(cancellationToken))
            .SingleOrDefault() ?? throw new KayitBulunamadiException(GridSeferKurali.BulunamadiMesaji);
        if (sefer.Version != version)
            throw IsKuraliException.Cakisma(NakliyeTanimKurali.KayitDegistiMesaji);
        var simdi = TurkeyTime.Now;
        var ekDurumu = GridIrsaliyeKurali.EkDurumu(sefer.Durum, sefer.CikisTarihi, simdi);
        if (GridIrsaliyeKurali.EkRetMesaji(ekDurumu) is { } ret)
            throw IsKuraliException.Cakisma(ret);

        // Kayıtlardan biri yoksa ya da kullanıcının görmediği tipteyse 400 (hangisi olduğu söylenmez); başka sefere bağlanmış
        // ya da geri alınmışsa 409; seferin açılışından bir günden daha önce sevk edildiyse 409. Hiçbiri bağlanmaz.
        var tipler = gorunurProjeTipleri.ToArray();
        var kayitTipleri = await context.GridSevkKayitlari.AsNoTracking()
            .Where(k => idler.Contains(k.Id))
            .Select(k => k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId)
            .ToListAsync(cancellationToken);
        if (kayitlar.Count != idler.Length || kayitTipleri.Any(t => !tipler.Contains(t)))
            throw new IsKuraliException(GridIrsaliyeKurali.BaglanamazKayitMesaji);
        if (kayitlar.Any(k => k.GridSeferiId.HasValue || k.Durum == GridSevkKaydiDurum.GeriAlindi))
            throw IsKuraliException.Cakisma(GridIrsaliyeKurali.BaglanmisKayitMesaji);
        if (kayitlar.Any(k => !GridIrsaliyeKurali.BaglamaTarihiGecerli(k.SevkTarihi, sefer.CreatedDate)))
            throw IsKuraliException.Cakisma(GridIrsaliyeKurali.BaglamaTarihMesaji);

        // Bağlama yalnız sefer bağını ve ek izini yazar; miktar, durum, teslim ve satırın diğer kayıtları değişmez.
        var irsaliyeyeEk = ekDurumu == GridSeferEkDurumu.IrsaliyeyeEk;
        foreach (var kayit in kayitlar)
        {
            kayit.GridSeferiId = sefer.Id;
            kayit.IrsaliyeSonrasiEklendi = irsaliyeyeEk;
            kayit.SefereEklenmeTarihi = simdi;
            kayit.SefereEkleyenKullaniciId = currentUser.UserId;
        }
        // Seferin yükü değişti: sürüm değişsin (ekranda eski yükle yola çıkış / iptal 409 alır); yola çıkmışsa revizyon artar.
        sefer.UpdatedDate = simdi;
        if (irsaliyeyeEk)
            sefer.IrsaliyeRevizyonNo = GridIrsaliyeKurali.YeniRevizyonNo(sefer.IrsaliyeRevizyonNo, kayitlar.Count);
        await KaydetAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (irsaliyeyeEk)
            GridSevkKaydiUzlastirici.IrsaliyeRevizyonLogu(logger, sefer.Id, kayitlar.Count, sefer.IrsaliyeRevizyonNo, currentUser.UserId);
        return await DetayAsync(sefer.Id, gorunurProjeTipleri, cancellationToken);
    }

    /// <summary>Araç aktif; şoför aktif ve kimliği kayıtlı olmalıdır (değilse 400).</summary>
    private async Task<(Arac Arac, Sofor Sofor)> AracVeSoforAsync(int aracId, int soforId, CancellationToken cancellationToken)
    {
        var arac = await context.Araclar.AsNoTracking().SingleOrDefaultAsync(a => a.Id == aracId, cancellationToken);
        if (arac is not { Aktif: true })
            throw new IsKuraliException(GridSeferKurali.AracGecersizMesaji);
        var sofor = await context.Soforler.AsNoTracking()
            .Where(s => s.Id == soforId)
            .Select(s => new Sofor { Id = s.Id, AdSoyad = s.AdSoyad, Aktif = s.Aktif, TcKimlikNoSonIki = s.TcKimlikNoSonIki })
            .SingleOrDefaultAsync(cancellationToken);
        if (sofor is not { Aktif: true })
            throw new IsKuraliException(GridSeferKurali.SoforGecersizMesaji);
        // Şifreli kimlik okunmaz; kimliğin kayıtlı olduğu son iki haneden anlaşılır (ikisi birlikte dolar, veritabanı kısıtı).
        if (sofor.TcKimlikNoSonIki is null)
            throw new IsKuraliException(GridSeferKurali.SoforKimliksizMesaji);
        return (arac, sofor);
    }

    private static void AracVeSoforuKopyala(GridSeferi sefer, Arac arac, Sofor sofor)
    {
        sefer.AracId = arac.Id;
        sefer.AracPlaka = arac.Plaka;
        sefer.SoforId = sofor.Id;
        sefer.SoforAdSoyad = sofor.AdSoyad;
    }

    private async Task<GridSeferi> YukleAsync(int id, uint version, CancellationToken cancellationToken)
    {
        var sefer = await context.GridSeferleri.SingleOrDefaultAsync(s => s.Id == id, cancellationToken)
                    ?? throw new KayitBulunamadiException(GridSeferKurali.BulunamadiMesaji);
        // Ekranın okuduğu sürüm güncel değilse yazılmaz; okuma ile yazma arasındaki değişikliği xmin yakalar (KaydetAsync).
        if (sefer.Version != version)
            throw IsKuraliException.Cakisma(NakliyeTanimKurali.KayitDegistiMesaji);
        return sefer;
    }

    private async Task KaydetAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException ihlal) when (ihlal.ConstraintName == SeferNoIndeksi)
        {
            // Aynı anda açılan iki sefer aynı numarayı okuyabilir; benzersiz indeks ikincisini durdurur, işlem geri alınır.
            throw IsKuraliException.Cakisma(GridSeferKurali.SeferNoCakismasiMesaji, ihlal);
        }
        catch (UniqueConstraintViolationException ihlal) when (ihlal.ConstraintName == IrsaliyeNoIndeksi)
        {
            throw IsKuraliException.Cakisma(GridIrsaliyeKurali.IrsaliyeNoCakismasiMesaji, ihlal);
        }
        catch (ConcurrencyConflictException cakisma)
        {
            throw IsKuraliException.Cakisma(NakliyeTanimKurali.KayitDegistiMesaji, cakisma);
        }
    }

    /// <summary>Liste ve detayın ortak özeti; sayılar etkin (geri alınmamış) kayıtlardandır, veritabanında hesaplanır.</summary>
    internal static IQueryable<OzetSatiri> OzetSorgusu(IQueryable<GridSeferi> seferler) =>
        seferler.Select(s => new OzetSatiri(
            s.Id, s.SeferNo, s.Durum, s.AracId, s.AracPlaka, s.SoforId, s.SoforAdSoyad, s.Aciklama, s.CreatedDate, s.CikisTarihi,
            s.IrsaliyeNo, s.IrsaliyeTarihi, s.IrsaliyeRevizyonNo,
            s.Kayitlar.Where(k => k.Durum != GridSevkKaydiDurum.GeriAlindi).Select(k => k.ProjeNo).Distinct().Count(),
            s.Kayitlar.Where(k => k.Durum != GridSevkKaydiDurum.GeriAlindi).Select(k => k.CekiSatiriId ?? -k.Id).Distinct().Count(),
            s.Kayitlar.Where(k => k.Durum != GridSevkKaydiDurum.GeriAlindi).Sum(k => (decimal?)k.Miktar) ?? 0m,
            s.Kayitlar.Where(k => k.Durum != GridSevkKaydiDurum.GeriAlindi).Sum(k => (decimal?)k.TeslimAlinanMiktar) ?? 0m,
            s.Kayitlar.Where(k => k.Durum == GridSevkKaydiDurum.Yolda).Select(k => k.CekiSatiriId ?? -k.Id).Distinct().Count(),
            s.Version));

    private static GridSeferOzeti Ozet(OzetSatiri s) => new()
    {
        Id = s.Id,
        SeferNo = s.SeferNo,
        Durum = s.Durum,
        AracId = s.AracId,
        AracPlaka = PlakaGosterim(s.AracPlaka),
        SoforId = s.SoforId,
        SoforAdSoyad = s.SoforAdSoyad,
        Aciklama = s.Aciklama,
        OlusturmaTarihi = s.OlusturmaTarihi,
        CikisTarihi = s.CikisTarihi,
        IrsaliyeNo = s.IrsaliyeNo,
        IrsaliyeTarihi = s.IrsaliyeTarihi,
        IrsaliyeRevizyonNo = s.IrsaliyeRevizyonNo,
        ProjeSayisi = s.ProjeSayisi,
        KalemSayisi = s.KalemSayisi,
        ToplamMiktar = s.ToplamMiktar,
        TeslimAlinanMiktar = s.TeslimAlinanMiktar,
        YoldaKalemSayisi = s.YoldaKalemSayisi,
        Version = s.Version
    };

    private static GridSevkKaydiModeli KayitModeli(GridSevkKaydi k, string? sevkEden, string? sefereEkleyen) => new()
    {
        Id = k.Id,
        ProjeId = k.ProjeId,
        ProjeNo = k.ProjeNo,
        ProjeTipiId = k.ProjeTipiId,
        CekiSatiriId = k.CekiSatiriId,
        BarkodNo = k.BarkodNo,
        UrunAciklama = k.UrunAciklama,
        SandikNo = k.SandikNo,
        // Ürün listeleriyle (GridUrunDto.Birim) aynı gösterim.
        Birim = ((Birim)k.BirimId).ToString(),
        PartiNo = k.PartiNo,
        PartiTuru = k.PartiTuru,
        Miktar = k.Miktar,
        TeslimAlinanMiktar = k.TeslimAlinanMiktar,
        Durum = k.Durum,
        SevkTarihi = k.SevkTarihi,
        SevkEden = sevkEden,
        IrsaliyeSonrasiEklendi = k.IrsaliyeSonrasiEklendi,
        SefereEklenmeTarihi = k.SefereEklenmeTarihi,
        SefereEkleyen = sefereEkleyen
    };

    internal static string PlakaGosterim(string plaka) => AracPlakaKurali.Bicimle(plaka) ?? plaka;

    internal sealed record OzetSatiri(
        int Id, string SeferNo, GridSeferDurum Durum, int AracId, string AracPlaka, int SoforId, string SoforAdSoyad,
        string? Aciklama, DateTime OlusturmaTarihi, DateTime? CikisTarihi, string? IrsaliyeNo, DateTime? IrsaliyeTarihi,
        int IrsaliyeRevizyonNo, int ProjeSayisi, int KalemSayisi, decimal ToplamMiktar, decimal TeslimAlinanMiktar,
        int YoldaKalemSayisi, uint Version);

    private sealed record SecenekSatiri(
        int Id, string SeferNo, GridSeferDurum Durum, string AracPlaka, string SoforAdSoyad, int KalemSayisi, string? IrsaliyeNo,
        int IrsaliyeRevizyonNo, DateTime? CikisTarihi);
}
