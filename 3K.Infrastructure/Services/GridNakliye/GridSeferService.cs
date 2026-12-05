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
/// Grid seferleri (Grid → 3K taşıması). Faz 5'ten beri sefer yalnız Grid Sahası'nda irsaliye oluşturulunca açılır
/// (<see cref="GridIrsaliyeKayitService"/>); bu servis liste, detay, düzenleme, iptal ve seçenekleri yönetir. Sefer
/// komutları tek Serializable transaction'da ve ekranın okuduğu sürümle (xmin) yapılır. Sefer silinmez; plaka ve şoför ad
/// soyadı kopyalanır, düzenlemede yenilenir (yola çıkmış seferde irsaliye revizyonu artar).
/// </summary>
internal sealed class GridSeferService(
    AppDbContext context, IUnitOfWork unitOfWork, ICurrentUserService currentUser, ILogger<GridSeferService> logger) : IGridSeferService
{
    internal const string SeferNoIndeksi = "IX_GridSeferleri_SeferNo";
    internal const string IrsaliyeNoIndeksi = "IX_GridSeferleri_IrsaliyeNo";

    public async Task<SayfaliSonuc<GridSeferOzeti>> ListeleAsync(
        GridSeferFiltresi filtre, GridKalemGorunurlugu gorunurluk, CancellationToken cancellationToken)
    {
        var sorgu = Suz(context.GridSeferleri.AsNoTracking(), filtre, gorunurluk);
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
    /// Liste ve dönem raporunun ortak süzgeci (durum, oluşturma günü aralığı, arama). Proje no eşleşmesi yalnız görünür
    /// kalemlerde aranır (<see cref="GorunurKalem"/>). Kapsamı sınırlı kullanıcıya yalnız en az bir kalemi kapsamında olan
    /// seferler gelir (Y-21; Count ve sayfa bu kümeden). Doğrulayıcı atlanıp servis doğrudan çağrılsa da aynı Core
    /// kuralları geçersiz süzgeci durdurur (400).
    /// </summary>
    internal static IQueryable<GridSeferi> Suz(
        IQueryable<GridSeferi> sorgu, GridSeferFiltresi filtre, GridKalemGorunurlugu gorunurluk)
    {
        if (!GridSeferKurali.TarihAraligiGecerli(filtre.Baslangic, filtre.Bitis))
            throw new IsKuraliException(GridSeferKurali.TarihAraligiMesaji);
        if ((NakliyeTanimKurali.MetinNormalize(filtre.Arama)?.Length ?? 0) > NakliyeTanimKurali.AramaEnFazla)
            throw new IsKuraliException(NakliyeTanimKurali.AramaMesaji);

        sorgu = KapsamdakiSeferler(sorgu, gorunurluk.Kapsam);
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
            // Proje no eşleşmesi yalnız görünür kalemlerde (tip projeden, proje silinmişse kopyadan; Y-21 kapsamı).
            var gorunur = GorunurKalem(gorunurluk);
            sorgu = sorgu.Where(s =>
                EF.Functions.ILike(s.SeferNo, desen, "\\") ||
                (s.IrsaliyeNo != null && EF.Functions.ILike(s.IrsaliyeNo, desen, "\\")) ||
                (plakaDeseni != null && EF.Functions.ILike(s.AracPlaka, plakaDeseni, "\\")) ||
                EF.Functions.ILike(s.SoforAdSoyad, desen, "\\") ||
                s.Kayitlar.AsQueryable().Where(gorunur).Any(k => EF.Functions.ILike(k.ProjeNo, desen, "\\")));
        }
        return sorgu;
    }

    /// <summary>
    /// Kalemin görünür olma koşulu: tipi kullanıcının Grid R'si olan tiplerden (proje silinmişse kopyadan) ve projesi
    /// görünürlük kapsamında (Y-21; silinmiş projenin kalemi yalnız bütün projeleri gören kapsama görünür). Tek ifade:
    /// detay, raporlar ve gizli kalem sayısı aynı koşulu (ya da değilini) kullanır.
    /// </summary>
    internal static Expression<Func<GridSevkKaydi, bool>> GorunurKalem(GridKalemGorunurlugu gorunurluk)
    {
        var tipler = gorunurluk.ProjeTipleri.ToArray();
        return ProjeGorunurlukKurali.VeProjesiGorunur<GridSevkKaydi>(
            k => tipler.Contains(k.Proje != null ? k.Proje.ProjeTipiId : k.ProjeTipiId), gorunurluk.Kapsam, k => k.Proje);
    }

    /// <summary>
    /// Sefer projeler arası bir kaptır (Y-21): kapsamı sınırlı kullanıcıya yalnız en az bir kalemi (herhangi bir durumda)
    /// kapsamında olan seferler görünür. Bütün projeleri gören kapsamda sorgu değişmez.
    /// </summary>
    internal static IQueryable<GridSeferi> KapsamdakiSeferler(IQueryable<GridSeferi> sorgu, ProjeGorunurlukKapsami kapsam)
    {
        if (kapsam.TumProjeler)
            return sorgu;
        var kapsamda = ProjeGorunurlukKurali.KayitIfadesi<GridSevkKaydi>(kapsam, k => k.Proje);
        return sorgu.Where(s => s.Kayitlar.AsQueryable().Any(kapsamda));
    }

    /// <summary>
    /// Tekil sefer uçlarının kapsam denetimi (Y-21): kapsamı sınırlı kullanıcı için seferin hiçbir kalemi kapsamda değilse
    /// sefer yok sayılır (404, var olmayanla aynı ileti). <paramref name="hepsiKapsamdaOlmali"/> ise (düzenleme, iptal)
    /// etkin kalemlerden biri bile kapsam dışıysa 403: başka projelerin irsaliyesini etkileyen işlem yapılamaz.
    /// </summary>
    internal static async Task SeferKapsamdaMiAsync(
        AppDbContext context, int id, ProjeGorunurlukKapsami kapsam, bool hepsiKapsamdaOlmali, CancellationToken cancellationToken)
    {
        if (kapsam.TumProjeler)
            return;
        var kalemler = context.GridSevkKayitlari.AsNoTracking().Where(k => k.GridSeferiId == id);
        var kapsamda = ProjeGorunurlukKurali.KayitIfadesi<GridSevkKaydi>(kapsam, k => k.Proje);
        if (!await kalemler.AnyAsync(kapsamda, cancellationToken))
            throw new KayitBulunamadiException(GridSeferKurali.BulunamadiMesaji);
        if (hepsiKapsamdaOlmali && await kalemler
                .Where(k => k.Durum != GridSevkKaydiDurum.GeriAlindi)
                .AnyAsync(ProjeGorunurlukKurali.Degil(kapsamda), cancellationToken))
            throw new IsKuraliException(ProjeGorunurlukKurali.RetMesaji, 403);
    }

    public async Task<IReadOnlyList<GridSeferEklenebilir>> EklenebilirSeferlerAsync(
        ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken)
    {
        // Ek süresi içindeki yola çıkmış seferler (GridIrsaliyeKurali.EkDurumu ile aynı sınır), en yeni çıkış önce.
        // Y-21: sınırlı kullanıcıya yalnız kapsamında kalemi olan seferler.
        var sinir = GridIrsaliyeKurali.EkSuresiBaslangici(TurkeyTime.Now);
        var seferler = await KapsamdakiSeferler(context.GridSeferleri.AsNoTracking(), kapsam)
            .Where(s => s.Durum == GridSeferDurum.Yolda && s.IrsaliyeNo != null && s.CikisTarihi >= sinir)
            .OrderByDescending(s => s.CikisTarihi).ThenByDescending(s => s.Id)
            .Take(GridIrsaliyeKurali.EklenebilirSeferEnFazla)
            .Select(s => new { s.Id, s.SeferNo, s.IrsaliyeNo, s.IrsaliyeRevizyonNo, s.AracPlaka, s.SoforAdSoyad, s.CikisTarihi, s.Version })
            .ToListAsync(cancellationToken);
        return seferler.Select(s => new GridSeferEklenebilir
        {
            Id = s.Id,
            SeferNo = s.SeferNo,
            IrsaliyeNo = s.IrsaliyeNo!,
            IrsaliyeRevizyonNo = s.IrsaliyeRevizyonNo,
            AracPlaka = PlakaGosterim(s.AracPlaka),
            SoforAdSoyad = s.SoforAdSoyad,
            CikisTarihi = s.CikisTarihi!.Value,
            Version = s.Version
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

    public Task GorunurSeferiDenetleAsync(int id, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken) =>
        SeferKapsamdaMiAsync(context, id, kapsam, hepsiKapsamdaOlmali: false, cancellationToken);

    public async Task<GridSeferDetayi> DetayAsync(int id, GridKalemGorunurlugu gorunurluk, CancellationToken cancellationToken)
    {
        await SeferKapsamdaMiAsync(context, id, gorunurluk.Kapsam, hepsiKapsamdaOlmali: false, cancellationToken);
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
        // Kayıtlar yalnız görünür kalemlerdir (Grid R'si olan tip ve Y-21 kapsamı). Görünmeyen etkin kayıtların yalnız
        // sayısı verilir; özet sayılar araç yükünün tamamıdır.
        var gorunur = GorunurKalem(gorunurluk);
        var seferKayitlari = context.GridSevkKayitlari.AsNoTracking().Where(k => k.GridSeferiId == id);
        var kayitlar = await seferKayitlari
            .Where(gorunur)
            .Select(k => new
            {
                Kayit = k,
                SevkEden = context.Kullanicilar.Where(u => u.Id == k.SevkEdenKullaniciId).Select(u => u.AdSoyad).FirstOrDefault(),
                SefereEkleyen = context.Kullanicilar.Where(u => u.Id == k.SefereEkleyenKullaniciId).Select(u => u.AdSoyad).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);
        var gizli = await seferKayitlari
            .Where(k => k.Durum != GridSevkKaydiDurum.GeriAlindi)
            .CountAsync(ProjeGorunurlukKurali.Degil(gorunur), cancellationToken);
        // "Rev. N ekleri" Excel'i yalnız ek kalemi (etkin) olan revizyonlar için alınır (irsaliye Excel'iyle aynı süzgeç).
        var ekRevizyonlari = await seferKayitlari
            .Where(k => k.Durum != GridSevkKaydiDurum.GeriAlindi && k.EklendigiRevizyonNo > 0)
            .Select(k => k.EklendigiRevizyonNo!.Value)
            .Distinct()
            .OrderBy(r => r)
            .ToListAsync(cancellationToken);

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
            EkRevizyonlari = ekRevizyonlari,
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

    public Task<GridSeferDetayi> GuncelleAsync(
        int id, int aracId, int soforId, string? aciklama, uint version, GridKalemGorunurlugu gorunurluk,
        CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // Y-21: araç/şoför değişikliği irsaliyedeki bütün projeleri etkiler; sınırlı kullanıcı için bütün etkin kalemler kapsamda olmalı.
            await SeferKapsamdaMiAsync(context, id, gorunurluk.Kapsam, hepsiKapsamdaOlmali: true, ct);
            if (!GridSeferKurali.AciklamaGecerli(aciklama))
                throw new IsKuraliException(NakliyeTanimKurali.AciklamaMesaji);
            var sefer = await YukleAsync(id, version, ct);
            if (sefer.Durum == GridSeferDurum.Iptal)
                throw IsKuraliException.Cakisma(GridSeferKurali.DuzenlenemezMesaji);
            // Araç ve şoför değişmediyse aktiflik denetlenmez: yalnız açıklaması düzeltilen sefer, aracı sonradan pasife
            // alındı diye düzenlenemez hâle gelmesin. Değiştiyse yeni seçim irsaliye açmadaki kurallarla denetlenir.
            var aracSoforDegisti = sefer.AracId != aracId || sefer.SoforId != soforId;
            if (aracSoforDegisti)
            {
                var (arac, sofor) = await AracVeSoforAsync(context, aracId, soforId, ct);
                AracVeSoforuKopyala(sefer, arac, sofor);
            }
            // Aynı değer atanırsa EF alanı değişmiş saymaz: hiçbir şey değişmediyse kayıt yazılmaz, sürüm değişmez.
            sefer.Aciklama = NakliyeTanimKurali.MetinNormalize(aciklama);
            // Kesilmiş irsaliyede araç ya da şoför değişti (irsaliyede yazar): revizyon bir artar. Açıklama irsaliyede yoktur.
            var revize = aracSoforDegisti && sefer.Durum == GridSeferDurum.Yolda;
            if (revize)
            {
                sefer.IrsaliyeRevizyonNo = GridIrsaliyeKurali.YeniRevizyonNo(sefer.IrsaliyeRevizyonNo, 1);
                sefer.UpdatedDate = TurkeyTime.Now;
            }
            await KaydetAsync(unitOfWork, ct);
            if (revize)
                GridSevkKaydiUzlastirici.IrsaliyeRevizyonLogu(logger, sefer.Id, 0, sefer.IrsaliyeRevizyonNo, currentUser.UserId);
            return await DetayAsync(sefer.Id, gorunurluk, ct);
        }, cancellationToken);

    public Task<GridSeferDetayi> IptalAsync(
        int id, string gerekce, uint version, GridKalemGorunurlugu gorunurluk, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await SeferKapsamdaMiAsync(context, id, gorunurluk.Kapsam, hepsiKapsamdaOlmali: true, ct);
            if (!GridSeferKurali.GerekceGecerli(gerekce))
                throw new IsKuraliException(GridSeferKurali.GerekceMesaji);
            var sefer = await YukleAsync(id, version, ct);
            if (sefer.Durum == GridSeferDurum.Iptal)
                throw IsKuraliException.Cakisma(GridSeferKurali.IptalDurumMesaji);
            if (await context.GridSevkKayitlari.AnyAsync(k => k.GridSeferiId == id && k.Durum != GridSevkKaydiDurum.GeriAlindi, ct))
                throw IsKuraliException.Cakisma(GridSeferKurali.IptalKayitVarMesaji);
            // Verilmiş irsaliye numarası silinmez (Grid'e iletilmiş olabilir); sefer iptal görünür.
            sefer.Durum = GridSeferDurum.Iptal;
            sefer.IptalGerekcesi = NakliyeTanimKurali.MetinNormalize(gerekce);
            await KaydetAsync(unitOfWork, ct);
            return await DetayAsync(sefer.Id, gorunurluk, ct);
        }, cancellationToken);

    public async Task<SayfaliSonuc<GridSevkKaydiModeli>> IrsaliyesizSevklerAsync(
        string? arama, int? sayfa, int? boyut, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken)
    {
        if ((NakliyeTanimKurali.MetinNormalize(arama)?.Length ?? 0) > NakliyeTanimKurali.AramaEnFazla)
            throw new IsKuraliException(NakliyeTanimKurali.AramaMesaji);
        // Y-21: yalnız kapsamdaki projelerin kayıtları; toplam da bu kümeden.
        var sorgu = IrsaliyesizKayitlar(context.GridSevkKayitlari.AsNoTracking()).ProjesiGorunenler(kapsam, k => k.Proje);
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
                SevkEden = context.Kullanicilar.Where(u => u.Id == k.SevkEdenKullaniciId).Select(u => u.AdSoyad).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);
        return new SayfaliSonuc<GridSevkKaydiModeli>
        {
            Items = satirlar.Select(x => KayitModeli(x.Kayit, x.SevkEden, null)).ToList(),
            PageNumber = gecerliSayfa,
            PageSize = sayfaBoyutu,
            TotalCount = toplam
        };
    }

    /// <summary>İrsaliyesiz (irsaliyeye bağlanabilir) sevk kayıtları (<see cref="GridIrsaliyeKurali.IrsaliyesizKayitIfadesi"/>).</summary>
    internal static IQueryable<GridSevkKaydi> IrsaliyesizKayitlar(IQueryable<GridSevkKaydi> kayitlar) =>
        kayitlar.Where(GridIrsaliyeKurali.IrsaliyesizKayitIfadesi);

    /// <summary>Araç aktif; şoför aktif ve kimliği kayıtlı olmalıdır (değilse 400).</summary>
    internal static async Task<(Arac Arac, Sofor Sofor)> AracVeSoforAsync(
        AppDbContext context, int aracId, int soforId, CancellationToken cancellationToken)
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

    internal static void AracVeSoforuKopyala(GridSeferi sefer, Arac arac, Sofor sofor)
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

    /// <summary>
    /// Kaydeder; benzersizlik ve sürüm çakışmalarını anlaşılır 409'a çevirir (aynı anda verilen sefer ya da irsaliye
    /// numarası, eskimiş sürüm). İrsaliye komutu da kullanır.
    /// </summary>
    internal static async Task KaydetAsync(IUnitOfWork unitOfWork, CancellationToken cancellationToken)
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
        SefereEkleyen = sefereEkleyen,
        EklendigiRevizyonNo = k.EklendigiRevizyonNo
    };

    internal static string PlakaGosterim(string plaka) => AracPlakaKurali.Bicimle(plaka) ?? plaka;

    internal sealed record OzetSatiri(
        int Id, string SeferNo, GridSeferDurum Durum, int AracId, string AracPlaka, int SoforId, string SoforAdSoyad,
        string? Aciklama, DateTime OlusturmaTarihi, DateTime? CikisTarihi, string? IrsaliyeNo, DateTime? IrsaliyeTarihi,
        int IrsaliyeRevizyonNo, int ProjeSayisi, int KalemSayisi, decimal ToplamMiktar, decimal TeslimAlinanMiktar,
        int YoldaKalemSayisi, uint Version);
}
