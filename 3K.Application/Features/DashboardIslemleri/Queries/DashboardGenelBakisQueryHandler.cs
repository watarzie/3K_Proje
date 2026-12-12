using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.DashboardIslemleri.DTOs;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.DashboardIslemleri.Queries
{
    /// <summary>
    /// Dashboard genel bakışı. Bölüm izinleri istek içinde değerlendirilir (<see cref="MenuIzinDegerlendirici"/>): proje
    /// içeren bölümler (operasyon, sevk takvimi, son hareketler) yalnız proje okuma izni olan tiplerin
    /// (<see cref="GorunenProjeTipleri"/>) ve görünen projelerin (Y-21) kayıtlarını sayar; onay özeti onay merkezi
    /// iznine ve kullanıcının onay erişim kapsamına bağlıdır. Finans/Ambalaj onayları <see cref="DashboardOnayKurali"/> ile
    /// ayıklanır. Sayılar veritabanında sayılır/gruplanır; yalnız sabit üst-N listeler satır olarak okunur.
    /// Sorgular aynı DbContext üzerinde sırayla çalışır.
    /// <para>
    /// Karar: aktif/yaklaşan sayaçları ve sevk takvimi projenin kayıtlı (ham) <c>DurumId</c>'sini kullanır; özet
    /// ucundaki sandık sayısından türetilen "dashboard durumu" uygulanmaz. Canlı kopyada ham durum yalnız 1/5/6 değerlerini
    /// alıyor ve sevk edilmiş proje ham 5/6 ile tutarlı; "sevk edilmemiş" koşulu bu yüzden ham 5/6 dışıdır.
    /// </para>
    /// <para>
    /// Karar: onay özeti onay merkeziyle aynı kümeyi gösterir: proje tipi süzgeci uygulanmaz, yalnız Y-21 görünürlüğü ve
    /// kullanıcının onay erişim kapsamı (artı Finans/Ambalaj ayıklaması). Onay kaydının proje tipi izniyle ayrıca
    /// süzülmesi, onaylayabileceği bir kaydı dashboard'da onay merkezinden farklı sayardı.
    /// </para>
    /// </summary>
    public sealed class DashboardGenelBakisQueryHandler(
        IUnitOfWork unitOfWork,
        IReadQueryExecutor readQueries,
        IRolService rolService,
        ICurrentUserService currentUser,
        IProjeGorunurlukService gorunurluk,
        IOnayIslemRepository onayRepository,
        IOnayYetkiService onayYetkiService,
        ILookupCacheService lookupCache)
        : IRequestHandler<DashboardGenelBakisQuery, Result<DashboardGenelBakisDto>>
    {
        public async Task<Result<DashboardGenelBakisDto>> Handle(
            DashboardGenelBakisQuery request,
            CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId)
                return Result<DashboardGenelBakisDto>.Failure("Kullanıcı bilgisi alınamadı.", 401);

            var simdi = TurkeyTime.Now;
            var pencereler = DashboardGenelBakisKurali.Pencereler(simdi);
            var izin = new MenuIzinDegerlendirici(rolService, kullaniciId);
            var tipler = await GorunenProjeTipleri.HesaplaAsync(izin, cancellationToken);
            var onayIzni = await izin.SaglarMiAsync(Okuma(YetkiKodlari.Onay.Merkezi), cancellationToken);
            var hareketIzni = await izin.SaglarMiAsync(Okuma(YetkiKodlari.HareketGecmisi), cancellationToken);
            var kapsam = await gorunurluk.KapsamAsync(cancellationToken);

            DashboardOperasyonOzetiDto? operasyon = null;
            DashboardSevkTakvimiDto? sevkTakvimi = null;
            List<DashboardHareketDto>? sonHareketler = null;
            if (!tipler.Bos)
            {
                operasyon = await OperasyonAsync(kapsam, tipler, pencereler, cancellationToken);
                // Takvim kümesi = yaklaşan sayacıyla aynı koşul; toplam ayrıca sayılmaz. Gecikmiş sevk panoda gösterilmez.
                sevkTakvimi = await SevkTakvimiAsync(kapsam, tipler, pencereler, operasyon.YaklasanSevk, cancellationToken);
                if (hareketIzni)
                    sonHareketler = await SonHareketlerAsync(kapsam, tipler, cancellationToken);
            }

            var onaylar = onayIzni ? await OnaylarAsync(kullaniciId, kapsam, cancellationToken) : null;

            return Result<DashboardGenelBakisDto>.Success(new DashboardGenelBakisDto
            {
                OlusturmaZamani = simdi,
                GorunenProjeTipleri = tipler.Tipler.ToList(),
                Operasyon = operasyon,
                SevkTakvimi = sevkTakvimi,
                Onaylar = onaylar,
                SonHareketler = sonHareketler
            });
        }

        private static RequestMenuPermissions Okuma(string menuKod) =>
            new([new([MenuPermissionRequirement.Read(menuKod)])]);

        private IQueryable<Proje> Projeler(ProjeGorunurlukKapsami kapsam, ProjeTipiKapsami tipler) =>
            tipler.Suz(unitOfWork.GetRepository<Proje>().Queryable().Gorunenler(kapsam), p => p.ProjeTipiId);

        private IQueryable<Sandik> Sandiklar(ProjeGorunurlukKapsami kapsam, ProjeTipiKapsami tipler) =>
            tipler.Suz(unitOfWork.GetRepository<Sandik>().Queryable().Gorunenler(kapsam), s => s.Proje.ProjeTipiId);

        private async Task<DashboardOperasyonOzetiDto> OperasyonAsync(
            ProjeGorunurlukKapsami kapsam,
            ProjeTipiKapsami tipler,
            DashboardZamanPencereleri p,
            CancellationToken cancellationToken)
        {
            var projeler = Projeler(kapsam, tipler);
            var aktif = await readQueries.CountAsync(projeler.Where(x =>
                x.DurumId == (int)ProjeDurum.Hazirlaniyor ||
                x.DurumId == (int)ProjeDurum.Devam ||
                x.DurumId == (int)ProjeDurum.Beklemede), cancellationToken);
            var yaklasan = await readQueries.CountAsync(SevkEdilmemis(projeler)
                .Where(x => x.PlanlananSevkTarihi >= p.Bugun && x.PlanlananSevkTarihi < p.YaklasanSevkBitisi), cancellationToken);

            var sandiklar = Sandiklar(kapsam, tipler);
            var bugunKapanan = await readQueries.CountAsync(
                sandiklar.Where(s => s.KapanmaTarihi >= p.Bugun && s.KapanmaTarihi < p.Yarin), cancellationToken);
            // Hafta sırası DashboardGenelBakisKurali.HaftaSirasi ile aynı ifadedir (gün farkı / 7); gruplama veritabanında.
            var egilimBaslangici = p.EgilimBaslangici;
            var kapananHaftalar = await readQueries.ToListAsync(sandiklar
                .Where(s => s.KapanmaTarihi >= egilimBaslangici && s.KapanmaTarihi < p.SonrakiHaftaBasi)
                .GroupBy(s => (s.KapanmaTarihi!.Value - egilimBaslangici).Days / 7)
                .Select(g => new GrupSayisi { Anahtar = g.Key, Sayi = g.Count() }), cancellationToken);

            var sevkler = unitOfWork.GetRepository<SevkiyatSandik>().Queryable()
                .ProjesiGorunenler(kapsam, ss => ss.Sandik.Proje);
            sevkler = tipler.Suz(sevkler, ss => ss.Sandik.Proje.ProjeTipiId);
            Task<int> SevkEdilenSandikAsync(DateTime baslangic, DateTime bitis) =>
                readQueries.CountAsync(sevkler
                    .Where(ss => ss.Sevkiyat.SevkTarihi >= baslangic && ss.Sevkiyat.SevkTarihi < bitis)
                    .Select(ss => ss.SandikId)
                    .Distinct(), cancellationToken);
            var bugunSevk = await SevkEdilenSandikAsync(p.Bugun, p.Yarin);
            var son30Sevk = await SevkEdilenSandikAsync(p.Son30Baslangici, p.Yarin);
            var onceki30Sevk = await SevkEdilenSandikAsync(p.Onceki30Baslangici, p.Son30Baslangici);
            // Aynı sandık bir hafta içinde iki kez sevk edildiyse (sevk kilidi açılıp yeniden sevk) bir kez sayılır.
            var sevkHaftalari = await readQueries.ToListAsync(sevkler
                .Where(ss => ss.Sevkiyat.SevkTarihi >= egilimBaslangici && ss.Sevkiyat.SevkTarihi < p.SonrakiHaftaBasi)
                .GroupBy(ss => (ss.Sevkiyat.SevkTarihi - egilimBaslangici).Days / 7)
                .Select(g => new GrupSayisi { Anahtar = g.Key, Sayi = g.Select(x => x.SandikId).Distinct().Count() }),
                cancellationToken);

            var egilim = DashboardGenelBakisKurali.HaftalikEgilim(
                egilimBaslangici,
                kapananHaftalar.ToDictionary(h => h.Anahtar, h => h.Sayi),
                sevkHaftalari.ToDictionary(h => h.Anahtar, h => h.Sayi));

            var durumSayilari = (await readQueries.ToListAsync(sandiklar
                    .GroupBy(s => s.DurumId)
                    .Select(g => new GrupSayisi { Anahtar = g.Key, Sayi = g.Count() }), cancellationToken))
                .ToDictionary(d => d.Anahtar, d => d.Sayi);

            return new DashboardOperasyonOzetiDto
            {
                AktifProje = aktif,
                YaklasanSevk = yaklasan,
                BugunKapananSandik = bugunKapanan,
                // Eğilimin son iki haftası bu hafta ve geçen haftadır (pencere bu haftanın sonunda biter).
                BuHaftaKapananSandik = egilim[^1].KapananSandik,
                GecenHaftaKapananSandik = egilim[^2].KapananSandik,
                BugunSevkEdilenSandik = bugunSevk,
                Son30GunSevkEdilenSandik = son30Sevk,
                Onceki30GunSevkEdilenSandik = onceki30Sevk,
                HaftalikEgilim = egilim
                    .Select(h => new DashboardHaftalikEgilimDto
                    {
                        HaftaBaslangici = h.HaftaBaslangici,
                        KapananSandik = h.KapananSandik,
                        SevkEdilenSandik = h.SevkEdilenSandik
                    })
                    .ToList(),
                SandikDurumlari = Enum.GetValues<SandikDurum>()
                    .Select(durum => new DashboardSandikDurumDto
                    {
                        DurumId = (int)durum,
                        DurumMetni = lookupCache.GetDeger<LookupSandikDurum>((int)durum),
                        SandikSayisi = durumSayilari.GetValueOrDefault((int)durum)
                    })
                    .ToList()
            };
        }

        private async Task<DashboardSevkTakvimiDto> SevkTakvimiAsync(
            ProjeGorunurlukKapsami kapsam,
            ProjeTipiKapsami tipler,
            DashboardZamanPencereleri p,
            int toplamKayit,
            CancellationToken cancellationToken)
        {
            var satirlar = await readQueries.ToListAsync(SevkEdilmemis(Projeler(kapsam, tipler))
                .Where(x => x.PlanlananSevkTarihi >= p.Bugun && x.PlanlananSevkTarihi < p.YaklasanSevkBitisi)
                .OrderBy(x => x.PlanlananSevkTarihi)
                .ThenBy(x => x.ProjeNo)
                .ThenBy(x => x.Id)
                .Take(DashboardGenelBakisKurali.SevkTakvimiUstSiniri)
                .Select(x => new SevkTakvimiSatiri
                {
                    ProjeId = x.Id,
                    ProjeNo = x.ProjeNo,
                    Musteri = x.Musteri,
                    ProjeTipiId = x.ProjeTipiId,
                    DurumId = x.DurumId,
                    PlanlananSevkTarihi = x.PlanlananSevkTarihi!.Value,
                    ToplamSandik = x.Sandiklar.Count,
                    HazirSandik = x.Sandiklar.Count(s =>
                        s.DurumId == (int)SandikDurum.Kapandi || s.DurumId == (int)SandikDurum.Sevkedildi)
                }), cancellationToken);

            return new DashboardSevkTakvimiDto
            {
                ToplamKayit = toplamKayit,
                Kayitlar = satirlar
                    .Select(s => new DashboardYaklasanSevkDto
                    {
                        ProjeId = s.ProjeId,
                        ProjeNo = s.ProjeNo,
                        Musteri = s.Musteri,
                        ProjeTipiId = s.ProjeTipiId,
                        DurumId = s.DurumId,
                        DurumMetni = lookupCache.GetDeger<LookupProjeDurum>(s.DurumId),
                        PlanlananSevkTarihi = s.PlanlananSevkTarihi,
                        KalanGun = DashboardGenelBakisKurali.KalanGun(s.PlanlananSevkTarihi, p.Bugun),
                        ToplamSandik = s.ToplamSandik,
                        HazirSandik = s.HazirSandik
                    })
                    .ToList()
            };
        }

        private Task<List<DashboardHareketDto>> SonHareketlerAsync(
            ProjeGorunurlukKapsami kapsam,
            ProjeTipiKapsami tipler,
            CancellationToken cancellationToken)
        {
            // Hareket geçmişine Finans/Ambalaj kaynaklı kayıt yazılmaz (yalnız proje/çeki/sandık/saha işlemleri); ayrıca
            // ayıklanacak referans tipi yoktur.
            var hareketler = unitOfWork.GetRepository<HareketGecmisi>().Queryable()
                .ProjesiGorunenler(kapsam, h => h.Proje);
            return readQueries.ToListAsync(tipler.Suz(hareketler, h => h.Proje.ProjeTipiId)
                .OrderByDescending(h => h.Tarih)
                .ThenByDescending(h => h.Id)
                .Take(DashboardGenelBakisKurali.HareketUstSiniri)
                .Select(h => new DashboardHareketDto
                {
                    Id = h.Id,
                    ProjeId = h.ProjeId,
                    ProjeNo = h.Proje.ProjeNo,
                    ProjeTipiId = h.Proje.ProjeTipiId,
                    Islem = h.Islem,
                    ReferansMetni = h.ReferansMetni,
                    Aciklama = h.Aciklama,
                    KullaniciAdi = h.Kullanici.AdSoyad,
                    Tarih = h.Tarih
                }), cancellationToken);
        }

        private async Task<DashboardOnayOzetiDto> OnaylarAsync(
            int kullaniciId,
            ProjeGorunurlukKapsami kapsam,
            CancellationToken cancellationToken)
        {
            // Onay merkeziyle aynı küme (erişim kapsamı + Y-21); bekleyen kuyruk küçüktür, Finans/Ambalaj kayıtları bellekte
            // ayıklanır (onay merkezi listesi de bu kümeyi sayfasız döner).
            var erisim = await onayYetkiService.GetErisimKapsamiAsync(kullaniciId, cancellationToken);
            var bekleyenler = (await onayRepository.GetYetkiliBekleyenlerAsync(kullaniciId, erisim, kapsam, cancellationToken))
                .Where(o => DashboardOnayKurali.Gorunur(o.IslemKodu, o.ReferansTipi))
                .OrderBy(o => o.OlusturulmaTarihi)
                .ThenBy(o => o.Id)
                .ToList();

            var taleplerim = await readQueries.CountAsync(unitOfWork.GetRepository<OnayBekleyenIslem>().Queryable()
                .Where(o => o.TalepEdenKullaniciId == kullaniciId && o.Durum == OnayDurumu.Bekliyor)
                .Where(DashboardOnayKurali.GorunurIfadesi)
                .GorunenOnaylar(kapsam), cancellationToken);

            return new DashboardOnayOzetiDto
            {
                BekleyenSayisi = bekleyenler.Count,
                IlkKayitlar = bekleyenler
                    .Take(DashboardGenelBakisKurali.OnayUstSiniri)
                    .Select(o => new DashboardOnayOgesiDto
                    {
                        Id = o.Id,
                        IslemKodu = o.IslemKodu,
                        IslemAciklamasi = o.IslemAciklamasi,
                        TalepEdenKisi = o.TalepEdenKisi,
                        OlusturulmaTarihi = o.OlusturulmaTarihi
                    })
                    .ToList(),
                TaleplerimBekleyen = taleplerim
            };
        }

        private static IQueryable<Proje> SevkEdilmemis(IQueryable<Proje> projeler) =>
            projeler.Where(x => x.DurumId != (int)ProjeDurum.SevkEdildi && x.DurumId != (int)ProjeDurum.EksikSevkEdildi);

        private sealed class GrupSayisi
        {
            public int Anahtar { get; init; }
            public int Sayi { get; init; }
        }

        private sealed class SevkTakvimiSatiri
        {
            public int ProjeId { get; init; }
            public string ProjeNo { get; init; } = string.Empty;
            public string Musteri { get; init; } = string.Empty;
            public int ProjeTipiId { get; init; }
            public int DurumId { get; init; }
            public DateTime PlanlananSevkTarihi { get; init; }
            public int ToplamSandik { get; init; }
            public int HazirSandik { get; init; }
        }
    }
}
