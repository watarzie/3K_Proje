using _3K.Application.Behaviors;
using _3K.Application.Features.CekiIslemleri.Commands;
using _3K.Application.Features.DashboardIslemleri.Queries;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.HareketGecmisiIslemleri.Queries;
using _3K.Application.Features.LookupIslemleri.Commands;
using _3K.Application.Features.PdfIslemleri.Queries;
using _3K.Application.Features.ProjeIslemleri.Commands;
using _3K.Application.Features.ProjeIslemleri.Queries;
using _3K.Application.Features.ProjeMuduruIslemleri.Commands;
using _3K.Application.Features.ProjeMuduruIslemleri.Queries;
using _3K.Application.Features.RolIslemleri.Commands;
using _3K.Application.Features.RolIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.SevkiyatIslemleri.Commands;
using _3K.Application.Features.SevkiyatIslemleri.Queries;
using _3K.Application.Features.StokIslemleri.Commands;
using _3K.Application.Features.StokIslemleri.Queries;
using _3K.Application.Features.UcKIslemleri.Commands;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using SandikKapat = _3K.Application.Features.SandikIslemleri.Commands.SandikKapatCommand;
using EskiSandikKapat = _3K.Application.Features.ProjeIslemleri.Commands.SandikKapatCommand;
using K = _3K.Core.Constants.YetkiKodlari;

namespace _3K.Application.Common;

/// <summary>
/// İşlem/izin kataloğu. Yeni korumalı bir kullanım senaryosu burada veya açık
/// permission sözleşmesinde tanımlanmadan çalışmaz. İstemci menü başlığı okunmaz.
/// </summary>
public sealed class RequestMenuPermissionResolver(IUnitOfWork unitOfWork, IReadQueryExecutor queryExecutor,
    ICurrentUserService? currentUserService = null, ProjeBaglamCozucu? baglamCozucu = null)
    : IRequestMenuPermissionResolver
{
    // DI'da istek kapsamındaki ortak örnek gelir (kapı aynı çözümü önbellekten okur); testte yerel örnek kurulur.
    private readonly ProjeBaglamCozucu _baglamCozucu = baglamCozucu ?? new(unitOfWork, queryExecutor);

    public async Task<RequestMenuPermissions> ResolveAsync(object request, CancellationToken cancellationToken)
    {
        if (request is SandikUrunTasiCommand transfer && transfer.IslemAnahtari != Guid.Empty &&
            currentUserService?.UserId is int userId)
        {
            // Tam tahsis taşındığında kaynak içerik silinebilir. Ağ tekrarını ancak
            // aynı kullanıcı + aynı değişmez hareket snapshot'ı kanıtlarsa yetkilendir.
            var replay = await queryExecutor.ToListAsync(unitOfWork.GetRepository<SandikUrunTransferi>().Queryable()
                .Where(x => x.IslemAnahtari == transfer.IslemAnahtari && x.KullaniciId == userId &&
                    x.ProjeId == transfer.ProjeId && x.KaynakSandikIcerikId == transfer.KaynakSandikIcerikId &&
                    x.HedefSandikId == transfer.HedefSandikId && x.Miktar == transfer.TasinanAdet)
                .Select(x => x.ProjeId), cancellationToken);
            if (replay.Count == 1)
                return await ResolveProjectAccessAsync(
                    new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, replay[0]), cancellationToken);
        }
        var fixedPolicy = GetFixedPolicy(request);
        if (fixedPolicy != null)
            return fixedPolicy;

        var spec = GetProjectAccess(request);
        if (spec != null)
            return await ResolveProjectAccessAsync(spec, cancellationToken);

        return AuthorizationBehavior<object, Result>.DeclaredPermissions(request);
    }

    /// <summary>
    /// İsteğin yetki için çözülen proje bağlamı kimlikleri (proje tipine bağlı izni olan istekler); görünürlük kapısı
    /// (<see cref="ProjeBaglamCozucu.Kimlikler"/>) aynı kimlikleri kullanır. Proje bağlamı yoksa ya da yetki adımı sabit
    /// politikayı seçtiyse (geçersiz seçim: boş, sınır dışı, tekrarlı ya da <c>null</c> öğeli liste) <c>null</c>; böylece
    /// kapı bozuk gövdeyi okumaya çalışmaz ve doğrulayıcının 400'ü korunur.
    /// </summary>
    internal static ProjeKimlikleri? ProjeKimlikleriniAl(object request) =>
        GetFixedPolicy(request) is null ? GetProjectAccess(request)?.Kimlikler() : null;

    /// <summary>
    /// Yetki politikası isteğin proje bağlamından (gerçek proje tipinden) mı çözülüyor? Öyleyse yetersiz izin reddi
    /// görünürlük kapısının reddiyle aynı mesajı taşır (<see cref="ProjeGorunurlukKurali.RetMesaji"/>); aksi halde farklı
    /// mesaj görünmeyen projenin varlığını ya da tipini ele verirdi.
    /// </summary>
    public static bool ProjeBaglamli(object request) =>
        GetFixedPolicy(request) is null && GetProjectAccess(request) is not null;

    public static bool HasServerDefinition(object request) =>
        request is IRequiresMenuPermission or IRequiresMenuPermissions or
            IRequiresProjectMenuPermission or IRequiresSandikMenuPermission ||
        GetFixedPolicy(request) != null || GetProjectAccess(request) != null;

    private static RequestMenuPermissions? GetFixedPolicy(object request) => request switch
        {
            RolOlusturCommand or RolGuncelleCommand or RolSilCommand => One(K.RolYonetimi, YetkiTipi.W),
            GetRolDetayQuery => One(K.RolYonetimi, YetkiTipi.R),
            GetRollerQuery => Any(YetkiTipi.R, K.RolYonetimi, K.Kullanicilar, K.Onay.KurallariYonet),
            // Depo Durumu ekranı özet kartlarını bu uçtan okur; ekran izni de yeter. depo-durumu R zaten bütün tiplerin
            // proje okumasını (ProjectRead) açtığından yeni veri açılmaz; sayılar yine görünen tiplerle süzülür.
            DashboardOzetQuery => Any(YetkiTipi.R, K.Dashboard, K.DepoDurumu),
            DashboardProjelerQuery or DashboardKritikEksiklerQuery or
                DashboardEksikSiralamaQuery or DashboardSahayaAktarilanSandiklarQuery or
                DashboardProjeFilterOptionsQuery or DashboardProjeSandikDurumQuery or
                DashboardGenelBakisQuery => One(K.Dashboard, YetkiTipi.R),
            GetUcKIsListesiQuery => One(K.Sandik.UcKIsListesi, YetkiTipi.R),
            GetProjeHareketleriQuery => One(K.HareketGecmisi, YetkiTipi.R),
            GetEksikUrunlerByProjeQuery => Any(YetkiTipi.R, K.Saha.SahayaAktar, K.Saha.Sandiklar, K.Yedek.Sandiklar,
                K.Sandik.Yonetimi),
            StokListeleQuery or StokDurumSayilariQuery or GetStokPdfQuery => One(K.Stok.Kok, YetkiTipi.R),
            // Sevkiyatlar sayfası: tır seferleri ve istatistikler bütün proje tiplerini okur; ayrı görüntüleme izni.
            SevkSeferleriQuery or SevkSeferiDetayQuery or SevkiyatIstatistikQuery or SevkiyatDonemRaporuQuery or SevkSeferiRaporuQuery
                => One(K.Proje.Sevkiyatlar, YetkiTipi.R),
            StokKaydiGuncelleCommand or StokKaydiOlusturCommand => One(K.Stok.Kok, YetkiTipi.W),
            DepoLokasyonOlusturCommand or DepoLokasyonSilCommand => One(K.DepoDurumu, YetkiTipi.W),
            KaliteDurumGuncelleCommand => One(K.Sandik.KaliteModulu, YetkiTipi.W),
            SurecDurumGuncelleCommand => One(K.Sandik.SurecModulu, YetkiTipi.W),
            CekiSatiriAnaVeriGuncelleCommand => One(K.Sandik.CekiVerisiDuzenle, YetkiTipi.W),
            CekiSatirlariSilCommand => One(K.Sandik.CekiVerisiSil, YetkiTipi.W),
            GetDepoSandikPdfQuery or GetProjeDepoSandikPdfQuery => One(K.DepoDurumu, YetkiTipi.R),
            // Geçersiz seçimde istek kapsamının izniyle validator'a ulaşılır; 400 mesajı korunur.
            GetTopluEksikUrunlerRaporuQuery x when !GecerliProjeSecimi(x.ProjeIds) =>
                ProjectPolicy((int)x.ProjeTipi, ProjectMenuOperation.MissingItemsReport, YetkiTipi.R),
            GetTopluTalepFormuQuery x when !GecerliProjeSecimi(x.ProjeIds) =>
                ProjectPolicy((int)x.ProjeTipi, ProjectMenuOperation.Grid, YetkiTipi.R),
            // İrsaliye: geçersiz seçimde (boş, sınır dışı, tekrarlı) sefer ekranı yazma izniyle validator'a ulaşılır; 400 korunur.
            GridIrsaliyeOlusturCommand x when !GecerliIrsaliyeSecimi(x.Kalemler, x.KayitIdler, x.Kayitlar) => One(K.GridNakliye.GridSeferleri, YetkiTipi.W),
            GridIrsaliyeyeEkleCommand x when !GecerliIrsaliyeSecimi(x.Kalemler, x.KayitIdler, x.Kayitlar) => One(K.GridNakliye.GridSeferleri, YetkiTipi.W),
            ProjeOlusturCommand x => ProjectPolicy(x.ProjeTipiId, ProjectMenuOperation.ProjectCreate, YetkiTipi.W),
            ProjeListeleQuery x => ProjectListPolicy(x.ProjeTipiId, x.IsSevkEdilen),
            // Proje listesinin müdür süzgeci (Madde 2): süzgecin bulunduğu listenin izniyle aynı politika.
            ProjeMuduruSecenekleriQuery x => ProjectListPolicy(x.ProjeTipiId, x.IsSevkEdilen),
            // Sadece seçim için asgari proje bilgisi dönen ortak lookup; operasyon izni vermez. Günlük Sandık Takibi'nin
            // proje süzgeci bu listeyi kullanır; üst düğüm izni tavan olsa da ekran izni burada açıkça yazılır.
            ProjeDropdownQuery => Any(YetkiTipi.R, K.Proje.AktifProjeler, K.Proje.SevkEdilen, K.Sandik.Yonetimi,
                K.Saha.Yonetimi, K.Yedek.Yonetimi, K.Sandik.GridModulu, K.Sandik.UcKModulu, K.Saha.GridModulu,
                K.Saha.UcKModulu, K.Yedek.GridModulu, K.Yedek.UcKModulu, K.Saha.SahayaAktar,
                K.DepoDurumu, K.Stok.Kok, K.HareketGecmisi, K.Sandik.GridIsListesi, K.Sandik.UcKIsListesi,
                K.Sandik.GunlukSandikTakibi),
            _ => null
        };

    private static ProjectAccess? GetProjectAccess(object request) => request switch
    {
        IRequiresProjectMenuPermission x => new(x.PermissionOperation, x.RequiredYetkiTipi, x.PermissionProjectId),
        TopluSevkEtCommand x => TopluSevkAccess(x),
        IRequiresSandikMenuPermission x => new(x.PermissionOperation, x.RequiredYetkiTipi, SandikIds: x.PermissionSandikIds),
        GetGridUrunlerQuery x => new(ProjectMenuOperation.Grid, YetkiTipi.R, x.ProjeId, Optional(x.SandikId)),
        GetUcKUrunlerQuery x => new(ProjectMenuOperation.UcK, YetkiTipi.R, x.ProjeId, Optional(x.SandikId)),
        GetProjeSandiklariQuery x => new(ProjectMenuOperation.CrateRead, YetkiTipi.R, x.ProjeId),
        GetSandikIcerikQuery x => new(ProjectMenuOperation.CrateRead, YetkiTipi.R, SandikIds: [x.SandikId]),
        GetSandikDuzeltmeDurumuQuery x => new(ProjectMenuOperation.CrateRead, YetkiTipi.R, SandikIds: [x.SandikId]),
        GetSandikDurumGecmisiQuery x => new(ProjectMenuOperation.CrateRead, YetkiTipi.R, SandikIds: [x.SandikId]),
        GetProjeSevkiyatlariQuery x => new(ProjectMenuOperation.ProjectRead, YetkiTipi.R, x.ProjeId),
        GetSahaProjePdfQuery x => new(ProjectMenuOperation.CrateReport, YetkiTipi.R, x.ProjeId),
        GetSevkeHazirSandikRaporuQuery x => new(ProjectMenuOperation.CrateReport, YetkiTipi.R, x.ProjeId),
        GetGerceklesenCekiListesiPdfQuery x => new(ProjectMenuOperation.ActualPackingReport, YetkiTipi.R, x.ProjeId),
        GetGerceklesenCekiListesiExcelQuery x => new(ProjectMenuOperation.ActualPackingReport, YetkiTipi.R, x.ProjeId),
        GetSahaGerceklesenCekiListesiPdfQuery x => new(ProjectMenuOperation.ActualPackingReport, YetkiTipi.R, x.ProjeId),
        GetSahaGerceklesenCekiListesiExcelQuery x => new(ProjectMenuOperation.ActualPackingReport, YetkiTipi.R, x.ProjeId),
        GetMusteriCekiListesiQuery x => new(ProjectMenuOperation.ActualPackingReport, YetkiTipi.R, x.ProjeId),
        GetUcKSandikDurumPdfQuery x => new(ProjectMenuOperation.UcKCrateReport, YetkiTipi.R, x.ProjeId),
        GetTopluEksikUrunlerRaporuQuery x => new(ProjectMenuOperation.MissingItemsReport, YetkiTipi.R,
            ProjectIds: x.ProjeIds),
        // G4: talep formu Grid verisidir; her proje kendi gerçek tipinin Grid okuma izniyle açılır.
        GetTopluTalepFormuQuery x => new(ProjectMenuOperation.Grid, YetkiTipi.R, ProjectIds: x.ProjeIds),
        ProjeSevkEtCommand x => new(ProjectMenuOperation.Shipment, YetkiTipi.W, x.ProjeId),
        ProjeKilidiAcCommand x => new(ProjectMenuOperation.ProjectUnlock, YetkiTipi.W, x.ProjeId,
            SevkSonrasiDuzeltme: x.KilitAcmaTipiId == (int)SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc),
        ProjeSevkTarihiGuncelleCommand x => new(ProjectMenuOperation.PlannedShipmentDate, YetkiTipi.W, x.ProjeId),
        ProjeSilCommand x => new(ProjectMenuOperation.ProjectDelete, YetkiTipi.W, x.ProjeId),
        // Elle proje müdürü ataması (Madde 2, Y-19): projeyi gören (gerçek tipin proje okuma izni) kullanıcıda ayrıca
        // proje-mudurleri W (AND); proje tipi DB'den, olmayan proje 403.
        ProjeMuduruAtaCommand x => new(ProjectMenuOperation.ProjectRead, YetkiTipi.R, x.ProjeId, ProjeMudurleriYazma: true),
        GridManuelUrunEkleCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.W, x.ProjeId),
        GridDurumGuncelleCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.W, x.ProjeId, CekiSatiriIds: [x.CekiSatiriId]),
        GridDurumSifirlaCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.W, x.ProjeId, CekiSatiriIds: [x.CekiSatiriId]),
        GridTopluDurumGuncelleCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.W, x.ProjeId, CekiSatiriIds: x.CekiSatiriIdler),
        GridTopluSevkCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.W, x.ProjeId, CekiSatiriIds: x.CekiSatiriIdler),
        GridTopluSifirlaCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.W, x.ProjeId, CekiSatiriIds: x.CekiSatiriIdler),
        // Grid'den sandık kapatma (C-18): sandığın gerçek proje tipinin Grid okuma izni ve ayrı grid-sandik-kapat W (AND);
        // gövdedeki proje sandığın projesi olmalı. Uygunluk sorguları (tekil ve sandık görünümünün toplu ucu) yalnız tipin Grid
        // okuma iznini ister; toplu uç yalnız gövdedeki projenin sandıklarını okur.
        GridSandikKapatCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.R, x.ProjeId, [x.SandikId], GridSandikKapat: true),
        GetGridSandikKapanisDurumuQuery x => new(ProjectMenuOperation.Grid, YetkiTipi.R, x.ProjeId, [x.SandikId]),
        GetGridSandikKapanisDurumlariQuery x => new(ProjectMenuOperation.Grid, YetkiTipi.R, x.ProjeId),
        // Grid'den kalite onayı (C-23): pencere verisi ve geçmiş yalnız tipin Grid okuma iznini ister; madde sonucu, onay ve
        // onay kaldırma ayrıca grid-sandik-kalite-onayi W ister (AND). Sandık gövdedeki projeye ait olmalı. 3K kalite uçlarının
        // izni (tipin 3K/sandık R ∧ sandik-kalite-onayi W) değişmez; Grid izni onları açmaz.
        GetGridSandikKaliteKontrolQuery x => new(ProjectMenuOperation.Grid, YetkiTipi.R, x.ProjeId, [x.SandikId]),
        GetGridSandikKaliteOnayGecmisiQuery x => new(ProjectMenuOperation.Grid, YetkiTipi.R, x.ProjeId, [x.SandikId]),
        GridSandikKaliteMaddesiIsaretleCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.R, x.ProjeId, [x.SandikId],
            GridSandikKaliteOnayi: true),
        GridSandikKaliteOnaylaCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.R, x.ProjeId, [x.SandikId],
            GridSandikKaliteOnayi: true),
        GridSandikKaliteOnayiKaldirCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.R, x.ProjeId, [x.SandikId],
            GridSandikKaliteOnayi: true),
        UcKDurumGuncelleCommand x => new(ProjectMenuOperation.UcK, YetkiTipi.W, x.ProjeId,
            CekiSatiriIds: Optional(x.CekiSatiriId), IcerikIds: Optional(x.SandikIcerikId)),
        UcKDurumSifirlaCommand x => new(ProjectMenuOperation.UcK, YetkiTipi.W, x.ProjeId,
            CekiSatiriIds: Optional(x.CekiSatiriId), IcerikIds: Optional(x.SandikIcerikId)),
        UcKTopluTamGeldiCommand x => UcKTopluAccess(x.ProjeId, x.CekiSatiriIdler, x.Secimler),
        UcKTopluTedarikciCommand x => UcKTopluAccess(x.ProjeId, x.CekiSatiriIdler, x.Secimler),
        UcKTopluSifirlaCommand x => UcKTopluAccess(x.ProjeId, x.CekiSatiriIdler, x.Secimler),
        TopluDurumGuncelleCommand x => UcKTopluAccess(x.ProjeId, x.CekiSatiriIdler, x.Secimler),
        SandikEkleCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId),
        SandikOzellikGuncelleCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, SandikIds: [x.SandikId]),
        // Açıklama da düzenleniyorsa ekranın kendi yazma izni gerekir: Grid açıklaması Grid, 3K açıklaması 3K W.
        // İkisi de ProductInfoWrite kümesindedir; yalnız ürün bilgisi için Sandıklar/3K/Grid W'den biri yeter.
        SandikIcerikBilgisiGuncelleCommand x => new(x.AciklamaAlani switch
            {
                UrunAciklamaAlani.Grid => ProjectMenuOperation.Grid,
                UrunAciklamaAlani.UcK => ProjectMenuOperation.UcK,
                _ => ProjectMenuOperation.ProductInfoWrite
            }, YetkiTipi.W, x.ProjeId, [x.SandikId], IcerikIds: [x.SandikIcerikId]),
        SandikKapat x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, SandikIds: [x.SandikId]),
        EskiSandikKapat x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, SandikIds: [x.SandikId]),
        TopluSandikKapatCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, SandikIds: x.SandikIds),
        SandikSilCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId, [x.SandikId]),
        SandikKilidiAcCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId, [x.SandikId],
            SevkSonrasiDuzeltme: x.KilitAcmaTipiId == (int)SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc),
        SandikSevkiyatDuzeltmeTamamlaCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId, [x.SandikId]),
        // Kalite onayı: sandığı gören (tipin 3K/sandık R) kullanıcıda ayrıca sandik-kalite-onayi W; proje tipi DB'den.
        SandikKaliteOnaylaCommand x => new(ProjectMenuOperation.CrateQualityApproval, YetkiTipi.R, SandikIds: [x.SandikId],
            KaliteOnayi: true),
        TopluSandikKaliteOnaylaCommand x => new(ProjectMenuOperation.CrateQualityApproval, YetkiTipi.R, x.ProjeId, x.SandikIds,
            KaliteOnayi: true),
        SandikKaliteOnayiKaldirCommand x => new(ProjectMenuOperation.CrateQualityApproval, YetkiTipi.R, SandikIds: [x.SandikId],
            KaliteOnayi: true),
        // Kontrol maddesi işaretleme (C-20) onay verir ya da kaldırır: kalite onayı komutlarıyla aynı iki izin.
        SandikKaliteMaddesiIsaretleCommand x => new(ProjectMenuOperation.CrateQualityApproval, YetkiTipi.R, SandikIds: [x.SandikId],
            KaliteOnayi: true),
        // Kalite onayı geçmişi yalnız okumadır: tipin 3K/sandık R'si yeter, sandik-kalite-onayi W istenmez.
        GetSandikKaliteOnayGecmisiQuery x => new(ProjectMenuOperation.CrateQualityApproval, YetkiTipi.R, SandikIds: [x.SandikId]),
        // Kontrol maddeleri listesi (C-20) de yalnız okumadır: geçmişle aynı izin.
        GetSandikKaliteKontrolQuery x => new(ProjectMenuOperation.CrateQualityApproval, YetkiTipi.R, SandikIds: [x.SandikId]),
        // Sandık malzeme kullanımı (C-19): kalite onayı kalıbı — tipin 3K/sandık R'si ve ayrı sandik-malzeme-kullanimi
        // (görme ve rapor R, kaydetme W) AND; proje tipi DB'den. Rapor da malzeme verisi olduğu için aynı R'yi ister.
        GetSandikMalzemeleriQuery x => new(ProjectMenuOperation.CrateMaterialUsage, YetkiTipi.R, SandikIds: [x.SandikId],
            MalzemeKullanimi: YetkiTipi.R),
        SandikMalzemeleriKaydetCommand x => new(ProjectMenuOperation.CrateMaterialUsage, YetkiTipi.R, SandikIds: [x.SandikId],
            MalzemeKullanimi: YetkiTipi.W),
        GetSandikMalzemeRaporuQuery x => new(ProjectMenuOperation.CrateMaterialUsage, YetkiTipi.R, x.ProjeId,
            MalzemeKullanimi: YetkiTipi.R),
        SandikSevkiyatDuzeltmeTopluTamamlaCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId),
        SandikUrunTasiCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId,
            [x.HedefSandikId], IcerikIds: [x.KaynakSandikIcerikId]),
        ManuelUrunEkleCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId, [x.SandikId]),
        // CekiSatiriId burada başka normal projeden alınan eksik kaynağıdır;
        // hedefle aynı projeye zorlamak mevcut saha tamamlama akışını bozar.
        // Kaynak uygunluğu/kapasitesi handler'ın aktarım politikasıyla doğrulanır.
        SahaYedekMalzemeEkleCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId, [x.SandikId]),
        ManuelUrunSilCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId,
            CekiSatiriIds: Optional(x.CekiSatiriId), IcerikIds: Optional(x.SandikIcerikId)),
        UrunGuncelleCommand x => new(ProjectMenuOperation.CrateWrite, YetkiTipi.W, x.ProjeId,
            [x.SandikId], Optional(x.CekiSatiriId), Optional(x.SandikIcerikId)),
        // Grid Sahası irsaliyesi (Faz 5): sefer ekranı yazma izni VE her satırın (ve bağlanan kaydın) gerçek proje tipinin
        // Grid W'si; projeler farklı tiplerden olabilir (gövde proje kimliği yoktur). Bağlanan kayıtlar miktarsız ve miktarlı
        // (GN-43) seçimin birleşimidir.
        GridIrsaliyeOlusturCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.W,
            CekiSatiriIds: x.Kalemler.Select(k => k.CekiSatiriId).ToArray(),
            GridSevkKaydiIds: Core.Models.GridIrsaliyeKurali.KayitIdleri(x.KayitIdler, x.Kayitlar), GridSeferleriYazma: true),
        GridIrsaliyeyeEkleCommand x => new(ProjectMenuOperation.Grid, YetkiTipi.W,
            CekiSatiriIds: x.Kalemler.Select(k => k.CekiSatiriId).ToArray(),
            GridSevkKaydiIds: Core.Models.GridIrsaliyeKurali.KayitIdleri(x.KayitIdler, x.Kayitlar), GridSeferleriYazma: true),
        _ => null
    };

    private static ProjectAccess UcKTopluAccess(int projectId, IReadOnlyCollection<int>? ids,
        IReadOnlyCollection<UcKSandikSecimDto>? selections)
    {
        // Authorization, validation'dan önce çalışır. Bozuk JSON koleksiyonu 500
        // üretmemeli ve eksik ilişkiyi atlayarak yetki kazanamamalıdır.
        if (ids == null || selections == null || selections.Any(x => x == null))
            return new(ProjectMenuOperation.UcK, YetkiTipi.W, -1);
        return new(ProjectMenuOperation.UcK, YetkiTipi.W, projectId,
            CekiSatiriIds: ids.Concat(selections.Select(x => x.CekiSatiriId)).Where(x => x > 0).ToArray(),
            IcerikIds: selections.Where(x => x.SandikIcerikId.HasValue).Select(x => x.SandikIcerikId!.Value).ToArray());
    }

    /// <summary>
    /// Toplu sevk: sandıkların projeleri ve gövdedeki proje kimlikleri birlikte (yanıt engel satırında proje numarasını
    /// döner; gövde projesi de sevk izni ve görünürlük ister). <c>null</c> öğeli bozuk gövde kapalı başarısızdır.
    /// </summary>
    private static ProjectAccess TopluSevkAccess(TopluSevkEtCommand x)
    {
        if (x.Projeler == null || x.Projeler.Any(p => p?.SandikIds == null))
            return new(ProjectMenuOperation.Shipment, YetkiTipi.W, -1);
        // Sıfır/negatif proje kimliği doğrulayıcının 400'üne bırakılır (handler'a ulaşmaz).
        return new(ProjectMenuOperation.Shipment, YetkiTipi.W,
            SandikIds: x.Projeler.SelectMany(p => p.SandikIds).ToArray(),
            ProjectIds: x.Projeler.Select(p => p.ProjeId).Where(id => id > 0).Distinct().ToArray());
    }

    private async Task<RequestMenuPermissions> ResolveProjectAccessAsync(ProjectAccess spec, CancellationToken cancellationToken)
    {
        // Kimlik → proje çözümü görünürlük kapısıyla ortaktır (ProjeBaglamCozucu): olmayan/silinmiş kimlik ya da gövde
        // projesiyle uyuşmayan kayıt çözülemez; proje tipi veritabanından okunur.
        var types = await _baglamCozucu.CozAsync(spec.Kimlikler(), cancellationToken);
        if (types is null || types.Count == 0) return RequestMenuPermissions.Denied;
        var groups = new List<MenuPermissionGroup>();
        foreach (var project in types)
        {
            var policy = ProjectPolicy(project.ProjeTipiId, spec.Operation, spec.Yetki);
            if (policy.Groups.Count == 0) return RequestMenuPermissions.Denied;
            groups.AddRange(policy.Groups);
        }
        // Sevk sonrası düzeltme (sevkiyat kaydı korunarak açma) proje tipinin izniyle birlikte ayrı, dar düzeltme
        // iznini de ister.
        if (spec.SevkSonrasiDuzeltme)
            groups.AddRange(One(K.Sandik.SevkSonrasiDuzeltme, YetkiTipi.W).Groups);
        // Sandık kalite onayı proje tipinden bağımsız tek koddur; tipin okuma iznine AND grubu olarak eklenir.
        if (spec.KaliteOnayi)
            groups.AddRange(One(K.Sandik.KaliteOnayi, YetkiTipi.W).Groups);
        // Grid'den sandık kapatma proje tipinden bağımsız tek koddur; tipin Grid okuma iznine AND grubu olarak eklenir.
        if (spec.GridSandikKapat)
            groups.AddRange(One(K.Sandik.GridSandikKapat, YetkiTipi.W).Groups);
        // Grid'den kalite onayı da proje tipinden bağımsız tek koddur; tipin Grid okuma iznine AND grubu olarak eklenir.
        if (spec.GridSandikKaliteOnayi)
            groups.AddRange(One(K.Sandik.GridSandikKaliteOnayi, YetkiTipi.W).Groups);
        // Sandık malzeme kullanımı proje tipinden bağımsız tek koddur; tipin okuma iznine istenen seviyede AND'lenir.
        if (spec.MalzemeKullanimi is { } malzemeYetkisi)
            groups.AddRange(One(K.Sandik.MalzemeKullanimi, malzemeYetkisi).Groups);
        // Grid Sahası irsaliyesi sefer ekranının yazma iznini de ister (AND).
        if (spec.GridSeferleriYazma)
            groups.AddRange(One(K.GridNakliye.GridSeferleri, YetkiTipi.W).Groups);
        // Proje müdürü ataması proje tipinden bağımsız tek kodun yazma iznini de ister (AND). Müdür bağı proje görünürlüğünü
        // yönlendirdiği için (Y-18) bütün projeleri görmeyen kullanıcı görünürlük dağıtamaz (proje-tum-projeler R).
        if (spec.ProjeMudurleriYazma)
        {
            groups.AddRange(One(K.Proje.ProjeMudurleri, YetkiTipi.W).Groups);
            groups.AddRange(One(K.Proje.TumProjeler, YetkiTipi.R).Groups);
        }
        return new(groups);
    }

    private static RequestMenuPermissions ProjectListPolicy(int? type, bool? shipped)
    {
        if (shipped == true) return One(K.Proje.SevkEdilen, YetkiTipi.R);
        if (type.HasValue) return ProjectPolicy(type.Value, ProjectMenuOperation.ProjectRead, YetkiTipi.R);
        return Any(YetkiTipi.R, K.Proje.AktifProjeler, K.Sandik.Yonetimi, K.Proje.SevkEdilen, K.DepoDurumu);
    }

    /// <summary>Gerçek proje tipinin ilgili işlem için gerektirdiği menü kodları.</summary>
    public static RequestMenuPermissions ProjectPolicy(int type, ProjectMenuOperation operation, YetkiTipi yetki)
    {
        if (ProjeTipiYetkiKodlari.Getir(type) is not { } p) return RequestMenuPermissions.Denied;
        var normal = p.Tip == ProjeTipi.Normal;
        return operation switch
        {
            ProjectMenuOperation.Grid => One(p.GridModulu, yetki),
            ProjectMenuOperation.UcK => One(p.UcKModulu, yetki),
            ProjectMenuOperation.CrateWrite => Any(yetki, p.Sandiklar, p.UcKModulu),
            // Ürün bilgisi (seri no, SKT, lot) Grid ve 3K ekranlarında aynı alandır. Grid yazma izni yalnız bu
            // işlemi açar; sandık yazmanın geri kalanı (CrateWrite) Grid iznine bağlanmaz.
            ProjectMenuOperation.ProductInfoWrite => Any(yetki, p.Sandiklar, p.UcKModulu, p.GridModulu),
            ProjectMenuOperation.CrateRead => Any(yetki, p.Sandiklar, p.ProjeYonetimi, p.UcKModulu, p.GridModulu,
                K.DepoDurumu, K.Saha.SahayaAktar),
            ProjectMenuOperation.ProjectRead => normal
                ? Any(yetki, K.Proje.AktifProjeler, K.Sandik.Yonetimi, K.Proje.SevkEdilen, K.DepoDurumu,
                    p.GridModulu, p.UcKModulu, K.Saha.SahayaAktar)
                : Any(yetki, p.ProjeYonetimi, p.Sandiklar, p.GridModulu, p.UcKModulu, K.Proje.SevkEdilen,
                    K.DepoDurumu, K.Saha.SahayaAktar),
            ProjectMenuOperation.ProjectCreate => normal
                ? Any(yetki, K.Proje.AktifProjeler, K.Sandik.Yonetimi)
                : One(p.ProjeYonetimi, yetki),
            ProjectMenuOperation.RevisionHistory => Any(yetki, p.ProjeYonetimi, K.Sandik.CekiRevizyonYukle, K.Proje.SevkEdilen),
            ProjectMenuOperation.ProjectUnlock => Any(yetki, p.ProjeYonetimi, K.Proje.SevkEdilen),
            ProjectMenuOperation.Shipment => One(p.SevkEt, yetki),
            ProjectMenuOperation.ProjectDelete => One(p.ProjeSil, yetki),
            ProjectMenuOperation.PlannedShipmentDate => One(p.PlanlananSevkTarihi, yetki),
            ProjectMenuOperation.ActualPackingReport => One(p.GerceklesenCekiRaporu, yetki),
            ProjectMenuOperation.UcKCrateReport => One(p.UcKSandikDurumRaporu, yetki),
            ProjectMenuOperation.CrateReport => p.SandikRaporu is { } rapor
                ? One(rapor, yetki)
                : Any(yetki, K.Sandik.Yonetimi, K.Proje.AktifProjeler),
            ProjectMenuOperation.MissingItemsReport => One(p.EksikRaporu, yetki),
            ProjectMenuOperation.CrateQualityApproval => Any(yetki, p.UcKModulu, p.Sandiklar),
            // Kalite onaylayıcının sandığı gördüğü izinlerle aynı küme: malzemeyi kalite onayı ekranında görür.
            ProjectMenuOperation.CrateMaterialUsage => Any(yetki, p.UcKModulu, p.Sandiklar),
            _ => RequestMenuPermissions.Denied
        };
    }

    private static bool GecerliIrsaliyeSecimi(
        IReadOnlyCollection<Core.Models.GridIrsaliyeKalemi>? kalemler, IReadOnlyCollection<int>? kayitIdler,
        IReadOnlyCollection<Core.Models.GridIrsaliyeKayitSecimi>? kayitlar) =>
        kalemler is not null && kayitIdler is not null && kayitlar is not null && kalemler.All(k => k is not null) &&
        kayitlar.All(k => k is not null) &&
        Core.Models.GridIrsaliyeKurali.SecimGecerli(
            kalemler.Select(k => k.CekiSatiriId).ToList(), Core.Models.GridIrsaliyeKurali.KayitIdleri(kayitIdler, kayitlar));

    private static bool GecerliProjeSecimi(IReadOnlyCollection<int>? ids) =>
        ids is { Count: > 0 and <= 25 } && ids.All(x => x > 0) && ids.Distinct().Count() == ids.Count;

    private static RequestMenuPermissions One(string menu, YetkiTipi yetki) => new([new([new(menu, yetki)])]);
    private static RequestMenuPermissions Any(YetkiTipi yetki, params string[] menus) =>
        new([new(menus.Distinct().Select(x => new MenuPermissionRequirement(x, yetki)).ToArray(), MenuPermissionMatch.Any)]);
    private static int[] Optional(int? id) => id is > 0 ? [id.Value] : [];
    private sealed record ProjectAccess(ProjectMenuOperation Operation, YetkiTipi Yetki, int? ProjectId = null,
        IReadOnlyCollection<int>? SandikIds = null, IReadOnlyCollection<int>? CekiSatiriIds = null,
        IReadOnlyCollection<int>? IcerikIds = null, IReadOnlyCollection<int>? ProjectIds = null,
        bool SevkSonrasiDuzeltme = false, bool KaliteOnayi = false, IReadOnlyCollection<int>? GridSevkKaydiIds = null,
        bool GridSeferleriYazma = false, bool GridSandikKapat = false, YetkiTipi? MalzemeKullanimi = null,
        bool ProjeMudurleriYazma = false, bool GridSandikKaliteOnayi = false)
    {
        /// <summary>Bu erişimin kimlikleri; gövde projesi verildiyse hepsi ona ait olmalıdır (bağlı küme).</summary>
        public ProjeKimlikleri Kimlikler() => new(ProjectId, ProjectIds, SandikIds, CekiSatiriIds, IcerikIds, GridSevkKaydiIds);
    }
}
