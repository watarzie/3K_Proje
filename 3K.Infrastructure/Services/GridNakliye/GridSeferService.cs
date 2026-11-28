using Microsoft.EntityFrameworkCore;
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
/// Grid seferleri (Grid → 3K taşıması). Sefer komutları tek Serializable transaction'da ve ekranın okuduğu sürümle (xmin)
/// yapılır; sevk kayıtlarını bu servis yazmaz (<see cref="Data.Interceptors.GridSevkKaydiInterceptor"/>). Sefer
/// silinmez; plaka ve şoför ad soyadı kopyalanır, yola çıktıktan sonra değişmez.
/// </summary>
internal sealed class GridSeferService(AppDbContext context, IUnitOfWork unitOfWork, ICurrentUserService currentUser) : IGridSeferService
{
    private const string SeferNoIndeksi = "IX_GridSeferleri_SeferNo";

    public async Task<SayfaliSonuc<GridSeferOzeti>> ListeleAsync(
        GridSeferFiltresi filtre, IReadOnlyCollection<int> gorunurProjeTipleri, CancellationToken cancellationToken)
    {
        // Doğrulayıcı atlanıp servis doğrudan çağrılsa da aynı Core kuralları geçersiz süzgeci durdurur.
        if (!GridSeferKurali.TarihAraligiGecerli(filtre.Baslangic, filtre.Bitis))
            throw new IsKuraliException(GridSeferKurali.TarihAraligiMesaji);
        if ((NakliyeTanimKurali.MetinNormalize(filtre.Arama)?.Length ?? 0) > NakliyeTanimKurali.AramaEnFazla)
            throw new IsKuraliException(NakliyeTanimKurali.AramaMesaji);

        var sorgu = context.GridSeferleri.AsNoTracking();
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

    public async Task<IReadOnlyList<GridSeferSecenegi>> AcikSeferlerAsync(CancellationToken cancellationToken)
    {
        var seferler = await context.GridSeferleri.AsNoTracking()
            .Where(s => s.Durum == GridSeferDurum.Yukleniyor)
            .OrderByDescending(s => s.Id)
            .Take(GridSeferKurali.AcikSeferEnFazla)
            .Select(s => new
            {
                s.Id,
                s.SeferNo,
                s.AracPlaka,
                s.SoforAdSoyad,
                KalemSayisi = s.Kayitlar.Where(k => k.Durum != GridSevkKaydiDurum.GeriAlindi)
                    .Select(k => k.CekiSatiriId ?? -k.Id).Distinct().Count()
            })
            .ToListAsync(cancellationToken);
        return seferler.Select(s => new GridSeferSecenegi
        {
            Id = s.Id,
            SeferNo = s.SeferNo,
            AracPlaka = PlakaGosterim(s.AracPlaka),
            SoforAdSoyad = s.SoforAdSoyad,
            KalemSayisi = s.KalemSayisi
        }).ToList();
    }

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
                SevkEden = context.Kullanicilar.Where(u => u.Id == k.SevkEdenKullaniciId).Select(u => u.AdSoyad).FirstOrDefault()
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
                .Select(x => KayitModeli(x.Kayit, x.SevkEden))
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
            sefer.Durum = GridSeferDurum.Yolda;
            sefer.CikisTarihi = TurkeyTime.Now;
            sefer.CikaranKullaniciId = currentUser.UserId;
            await KaydetAsync(ct);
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
        catch (ConcurrencyConflictException cakisma)
        {
            throw IsKuraliException.Cakisma(NakliyeTanimKurali.KayitDegistiMesaji, cakisma);
        }
    }

    /// <summary>Liste ve detayın ortak özeti; sayılar etkin (geri alınmamış) kayıtlardandır, veritabanında hesaplanır.</summary>
    private static IQueryable<OzetSatiri> OzetSorgusu(IQueryable<GridSeferi> seferler) =>
        seferler.Select(s => new OzetSatiri(
            s.Id, s.SeferNo, s.Durum, s.AracId, s.AracPlaka, s.SoforId, s.SoforAdSoyad, s.Aciklama, s.CreatedDate, s.CikisTarihi,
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
        ProjeSayisi = s.ProjeSayisi,
        KalemSayisi = s.KalemSayisi,
        ToplamMiktar = s.ToplamMiktar,
        TeslimAlinanMiktar = s.TeslimAlinanMiktar,
        YoldaKalemSayisi = s.YoldaKalemSayisi,
        Version = s.Version
    };

    private static GridSevkKaydiModeli KayitModeli(GridSevkKaydi k, string? sevkEden) => new()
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
        SevkEden = sevkEden
    };

    internal static string PlakaGosterim(string plaka) => AracPlakaKurali.Bicimle(plaka) ?? plaka;

    private sealed record OzetSatiri(
        int Id, string SeferNo, GridSeferDurum Durum, int AracId, string AracPlaka, int SoforId, string SoforAdSoyad,
        string? Aciklama, DateTime OlusturmaTarihi, DateTime? CikisTarihi, int ProjeSayisi, int KalemSayisi,
        decimal ToplamMiktar, decimal TeslimAlinanMiktar, int YoldaKalemSayisi, uint Version);
}
