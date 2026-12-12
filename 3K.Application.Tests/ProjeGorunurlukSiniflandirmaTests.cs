using _3K.Application.Common;
using _3K.Application.Features.AramaIslemleri;
using _3K.Application.Features.CekiIslemleri.Commands;
using _3K.Application.Features.CekiIslemleri.Queries;
using _3K.Application.Features.DashboardIslemleri.Queries;
using _3K.Application.Features.GridIslemleri.Queries;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K.Application.Features.LookupIslemleri.Commands;
using _3K.Application.Features.OnayIslemleri.Commands;
using _3K.Application.Features.OnayIslemleri.Queries;
using _3K.Application.Features.PdfIslemleri.Queries;
using _3K.Application.Features.ProjeIslemleri.Commands;
using _3K.Application.Features.ProjeIslemleri.Queries;
using _3K.Application.Features.ProjeMuduruIslemleri.Commands;
using _3K.Application.Features.ProjeMuduruIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.SevkiyatIslemleri.Queries;
using _3K.Application.Features.UcKIslemleri.Queries;
using SandikKomutlari = _3K.Application.Features.SandikIslemleri.Commands;

namespace _3K.Application.Tests;

/// <summary>
/// Proje görünürlüğü sınıflandırması (Madde 2, Y-21): her korumalı istek açıkça üç sınıftan birindedir.
/// <list type="bullet">
/// <item><b>Kapı</b>: proje bağlamı kimliği taşır, görünürlük kapısı (<see cref="ProjeBaglamCozucu.Kimlikler"/>) projeyi
/// çözer. Projesi dosyadan okunan yüklemeler kapıyı servis/handler içinde uygular (<see cref="DosyaKapisi"/>).</item>
/// <item><b>Liste</b>: projeler arası veri döner; kapıya girmez, sorgusunda <see cref="_3K.Core.Models.ProjeGorunurlukKurali"/>
/// süzgeçleriyle süzülür (<see cref="ListeSuzulen"/>; Faz 5'te 1, Faz 6'da 41 istek).</item>
/// <item><b>Bağımsız</b>: proje görünürlüğüne bağlı değildir — kapsam dışı modüller (Ambalaj, Finans, Yükleme, Stok;
/// kullanıcı/rol/bildirim yönetimi, Grid nakliye tanımları) ve proje kaydı taşımayan uçlar (<see cref="Bagimsiz"/>).</item>
/// </list>
/// Yeni istek sınıfsız eklenirse ya da sınıfıyla kapı davranışı uyuşmazsa test kırılır. Yansıma yalnız bu testtedir.
/// </summary>
public sealed class ProjeGorunurlukSiniflandirmaTests
{
    /// <summary>Bütünüyle kapsam dışı modüller (kullanıcı kararı 05.12.2026 ve proje kaydı taşımayan yönetim modülleri).</summary>
    private static readonly string[] BagimsizModuller =
    [
        "AmbalajIslemleri", "FinansIslemleri", "YuklemePlanlamaIslemleri", "StokIslemleri",
        "GridNakliyeIslemleri", "KullaniciIslemleri", "RolIslemleri", "BildirimIslemleri", "AuthIslemleri"
    ];

    /// <summary>Projesi dosyadaki FB NO'dan çözülen yüklemeler: kapı servis/handler içindedir (Y-21).</summary>
    private static readonly Type[] DosyaKapisi =
    [
        typeof(CekiYukleCommand), typeof(YedekCekiYukleCommand),
        typeof(CekiRevizyonOnizleCommand), typeof(CekiRevizyonYukleCommand)
    ];

    /// <summary>
    /// Kapsamla süzülen projeler arası listeler: handler kapsamı <see cref="_3K.Core.Interfaces.IProjeGorunurlukService"/>
    /// ile alır ve sorguya açık parametre olarak verir (bütün projeleri gören kapsamda ek koşul yok).
    /// </summary>
    internal static readonly Type[] ListeSuzulen =
    [
        // Faz 5
        typeof(ProjeMuduruSecenekleriQuery), // yalnız kapsamdaki projelerin müdürleri
        // Faz 6
        typeof(ProjeListeleQuery), typeof(ProjeDropdownQuery),
        typeof(DashboardOzetQuery), typeof(DashboardProjelerQuery), typeof(DashboardKritikEksiklerQuery),
        typeof(DashboardEksikSiralamaQuery), typeof(DashboardSahayaAktarilanSandiklarQuery),
        typeof(DashboardProjeFilterOptionsQuery),
        // Dashboard genel bakışı: sayaçlar, sevk takvimi ve son hareketler Gorunenler/ProjesiGorunenler ile, onay özeti
        // onay kuyruğunun süzgeciyle (GorunenOnaylar) süzülür.
        typeof(DashboardGenelBakisQuery),
        typeof(GenelAramaQuery), typeof(BarkodUrunAraQuery), typeof(BarkodUrunAramaRaporuQuery),
        typeof(BarkodEtiketProjeleriQuery),
        typeof(GetGridIsListesiQuery), typeof(GetGridMalKabulGecmisiQuery), typeof(GetGridSahaUrunleriQuery),
        typeof(GetGridSahaIrsaliyesizSevklerQuery),
        typeof(GetUcKIsListesiQuery), typeof(GetUcKKarsilamaGecmisiQuery), typeof(GetUcKSahaUrunleriQuery),
        // Sefer projeler arası bir kaptır: liste en az bir kalemi kapsamda olan seferleri gösterir; detay ve dosyalar yalnız
        // görünür kalemleri taşır (kapsamda kalemi olmayan sefer 404); düzenleme/iptal bütün etkin kalemler kapsamdaysa
        // yapılır (aksi 403). Sefer kimliğiyle kapı bilinçli olarak kurulmadı: karar serviste kalem düzeyindedir.
        typeof(GridSeferleriQuery), typeof(GridSeferDetayQuery), typeof(EklenebilirGridSeferleriQuery),
        typeof(GridSeferGuncelleCommand), typeof(GridSeferIptalCommand), typeof(GridIrsaliyeExcelQuery),
        typeof(GridSeferRaporuQuery), typeof(GridSeferDonemRaporuQuery),
        // İrsaliye PDF'i: kapsamında kalemi olmayan sefer detayla aynı 404; kapsamında kalemi olan seferde belge aracın
        // tamamıdır (tip ve kapsam sınırı kalemlere uygulanmaz; uç ayrıca TC izni ister).
        typeof(GridSeferIrsaliyeQuery),
        typeof(SevkSeferleriQuery), typeof(SevkSeferiDetayQuery), typeof(SevkiyatIstatistikQuery),
        typeof(SevkiyatDonemRaporuQuery), typeof(SevkSeferiRaporuQuery),
        typeof(SandikDurumIstatistigiQuery), typeof(SandikDurumIstatistigiExcelQuery), typeof(SandikDurumProjeleriQuery),
        typeof(SandikDurumMusterileriQuery), typeof(SandikDurumKisileriQuery), typeof(SandikDurumOlaylariQuery),
        typeof(GetDepoSandikPdfQuery),
        // Günlük Sandık Takibi (C-22): sayaç, liste ve rapor sandığın projesiyle süzülür; seçili proje ayrıca kapıdadır.
        typeof(GunlukSandikTakibiOzetQuery), typeof(GunlukSandikTakibiListeQuery), typeof(GunlukSandikTakibiRaporQuery),
        // Onay kuyruğu OnayBekleyenIslem.ProjeId ile süzülür; projesiz kayıt görünür kalır. Bildirimler süzülmez.
        typeof(GetBekleyenOnaylarQuery), typeof(GetBekleyenSayisiQuery)
    ];

    /// <summary>Kapsam içi modüllerde proje görünürlüğüne bağlı olmayan uçlar (gerekçe satırda).</summary>
    private static readonly Type[] Bagimsiz =
    [
        typeof(ProjeOlusturCommand),                    // var olan proje kimliği yok (yeni proje)
        typeof(DepoLokasyonOlusturCommand), typeof(DepoLokasyonSilCommand), // depo lokasyonu sözlüğü
        typeof(GetOnayKurallariQuery), typeof(UpdateOnayKuraliCommand),     // onay kuralı yönetimi
        typeof(GetSandikMalzemeAdlariQuery),            // malzeme adı sözlüğü
        // Kalite kontrol maddesi tanımları (C-20): bütün proje tipleri için ortak liste, proje/sandık kaydı taşımaz.
        typeof(GetKaliteMaddeTanimlariQuery), typeof(SandikKomutlari.KaliteMaddeTanimiEkleCommand), typeof(SandikKomutlari.KaliteMaddeTanimiGuncelleCommand),
        typeof(SandikKomutlari.KaliteMaddeTanimiKaldirCommand), typeof(SandikKomutlari.KaliteMaddeTanimlariSiralaCommand),
        typeof(GetStokPdfQuery),                        // Stok kapsam dışı
        typeof(GridSeferSecenekleriQuery),              // araç/şoför seçenekleri
        // Bütün projeleri görme izni (proje-tum-projeler R) zaten istenir; kapsamı sınırlı kullanıcı ulaşamaz.
        typeof(ProjeMuduruAdaylariQuery),
        typeof(ProjeMuduruGecmisDoldurCommand), typeof(ProjeMuduruGecmisDoldurmaOnizleQuery)
    ];

    /// <summary>
    /// Projeler arası liste olup proje seçilebilen uçlar: <c>ProjeId</c> doluysa o proje de kapıdan geçer (görünmeyen
    /// projenin boş listesi ile olmayan projenin boş listesi aynı 403'tür).
    /// </summary>
    private static readonly Type[] SeciliProjeKapisi =
    [
        typeof(GetGridIsListesiQuery), typeof(GetGridMalKabulGecmisiQuery), typeof(GetGridSahaUrunleriQuery),
        typeof(GetUcKIsListesiQuery), typeof(GetUcKKarsilamaGecmisiQuery), typeof(GetUcKSahaUrunleriQuery),
        typeof(DashboardSahayaAktarilanSandiklarQuery),
        typeof(GunlukSandikTakibiOzetQuery), typeof(GunlukSandikTakibiListeQuery), typeof(GunlukSandikTakibiRaporQuery)
    ];

    /// <summary>Proje kaydına işaret etmeyen sözlük/kişi/araç alanları: kapıda eşlenmeleri gerekmez.</summary>
    private static readonly HashSet<string> SozlukAlanlari = new(StringComparer.Ordinal)
    {
        "BirimId", "DurumId", "YeniDurumId", "HedefDurumId", "GridSevkDurumuId", "KaliteDurumId", "SurecDurumId",
        "GridDurumuId", "UcKDurumuId", "IslemTipiId", "KilitAcmaTipiId", "AcilmaSebebiId", "TipId", "YukTuruId",
        "DepoLokasyonId", "KarsilamaTipiId", "GeriGonderilmeSebebiId", "KullaniciId", "PaketleyenId", "KontrolEdenId",
        "AracId", "SoforId",
        // Kalite kontrol maddesi tanımı (C-20): proje tiplerinden bağımsız ortak liste.
        "MaddeTanimId"
    };

    /// <summary>Kapıdaki istekte bilerek eşlenmeyen kayıt kimlikleri (gerekçe: kaydı handler/servis gövde projesine bağlar).</summary>
    private static readonly Dictionary<(Type, string), string> GerekceliIstisnalar = new()
    {
        [(typeof(GetCekiRevizyonDosyaQuery), "KayitId")] = "servis kaydı ProjeId + KayitId ile arar",
        [(typeof(GetCekiRevizyonGecmisiDetayQuery), "KayitId")] = "servis kaydı ProjeId + KayitId ile arar",
        [(typeof(ProjeFotografBaglantisiKaydetCommand), "BaglantiId")] = "handler bağlantının projesini gövde projesiyle karşılaştırır",
        [(typeof(ProjeFotografBaglantisiSilCommand), "BaglantiId")] = "handler bağlantının projesini gövde projesiyle karşılaştırır",
        [(typeof(ProjeSevkEtCommand), "SandikIds[]")] = "sevk motoru sandıkları yalnız gövde projesinin sandıkları içinde arar",
        [(typeof(SandikKomutlari.SandikMalzemeleriKaydetCommand), "Satirlar[].Id")] = "satır kimliği yalnız o sandığın satırlarında aranır",
        [(typeof(SandikKomutlari.SandikUrunTasiCommand), "KaynakSandikIcerikId")] = "tam taşımada içerik silinebilir; taşıma içeriği gövde projesine bağlar",
        [(typeof(SandikKomutlari.SandikUrunleriTopluTasiCommand), "Satirlar[].KaynakSandikIcerikId")] = "handler içeriği kapıdaki kaynak sandığa bağlar",
        [(typeof(_3K.Application.Features.UcKIslemleri.Commands.UcKDurumGuncelleCommand), "StokKaydiId")] = "Stok kapsam dışı modül",
        [(typeof(GridIrsaliyeyeEkleCommand), "Id")] =
            "sefer projeler arası kaptır: handler sürüm denetiminden önce seferin kapsamda kalemi olduğunu denetler (yoksa 404)"
    };

    /// <summary>
    /// Kapsam dışı modüllerin proje kaydı kimliği taşıyan istekleri (kullanıcı kararı 05.12.2026): Ambalaj sekme izni ve
    /// kayda bağlı kapılarıyla (kritik işlem izni, sekmeye göre satır süzgeci), Finans sekme izniyle, Yükleme planlaması
    /// kendi modül izniyle yönetilir.
    /// </summary>
    private static readonly string[] KapsamDisiKimlikli =
    [
        // Ambalaj
        "AmbalajBagimsizSandikKaydetCommand", "AmbalajBagimsizSandikSilCommand", "AmbalajFormOlusturCommand",
        "AmbalajKarariKaydetCommand", "AmbalajOzelSandikFinansCommand", "AmbalajPlanKalemKaydetCommand",
        "AmbalajPlanKaydetCommand", "AmbalajProjeUretimDurumuCommand", "AmbalajProjeUretimiGeriAlCommand",
        "AmbalajTamamlananOlculeriGuncelleCommand", "GetAmbalajFormSurumleriQuery",
        "GetAmbalajGerceklesenRaporDosyasiQuery", "GetAmbalajGerceklesenRaporQuery", "GetAmbalajIlaveSandikAdaylariQuery",
        "GetAmbalajPlanlamaPlanQuery", "GetAmbalajProjeSandikSecenekleriQuery", "GetAmbalajUretimFormuDosyasiQuery",
        // Finans (proje süzgeçli raporlar/listeler ve proje bağlı kayıt formları)
        "FinansAlacakRaporuDosyaQuery", "FinansAylikIslerQuery", "FinansDuzenliIsGuncelleCommand",
        "FinansDuzenliIsOlusturCommand", "FinansFaturalarQuery", "FinansFinansalDurumRaporuDosyaQuery",
        "FinansGenelAramaQuery", "FinansGiderGuncelleCommand", "FinansGiderOlusturCommand", "FinansGiderRaporuDosyaQuery",
        "FinansGiderlerQuery", "FinansHareketlerQuery", "FinansIsKaydiOlusturCommand", "FinansIsRaporuDosyaQuery",
        "FinansMunferitIsOlusturCommand", "FinansMunferitIslerQuery", "FinansOzetRaporuDosyaQuery",
        "FinansProjeSandikKirilimiQuery", "FinansRaporOnizlemeQuery", "FinansSiparisDurumRaporuDosyaQuery",
        "FinansSiparisGruplariQuery", "FinansSiparislerQuery", "FinansYaslandirmaQuery",
        // Yükleme planlaması
        "PlanYukOnizlemeQuery", "YuklemePlaniKaydetCommand", "YuklemePlaniOlusturCommand", "YuklemePlaniPlanHesaplaCommand"
    ];

    /// <summary>
    /// Menü izni istemeyen (kişisel ya da sunucu içi) istekler (<see cref="MenuAuthorizationExceptions"/>): kapıya ve
    /// sınıflandırmaya girmezler; her biri burada gerekçesiyle durur. Yeni böyle bir istek eklenince test kırılır.
    /// </summary>
    private static readonly Dictionary<string, string> IzinsizIstekler = new(StringComparer.Ordinal)
    {
        ["GetKullaniciMenuQuery"] = "kişisel: oturumun kendi menüsü; proje verisi yok",
        ["GetBildirimlerQuery"] = "bildirim: kullanıcının kendi bildirimleri; proje kapsamıyla süzülmez kararı (B-2, kullanıcıda)",
        ["GetBildirimDetayiQuery"] = "bildirim: kullanıcının kendi bildirimi; proje kapsamıyla süzülmez kararı (B-2, kullanıcıda)",
        ["GetOkunmamisBildirimlerQuery"] = "bildirim: kullanıcının kendi bildirimleri; proje kapsamıyla süzülmez kararı (B-2, kullanıcıda)",
        ["BildirimiOkunduIsaretleCommand"] = "bildirim: yalnız kendi bildirim satırını işaretler; proje verisi döndürmez",
        ["TumBildirimleriOkunduIsaretleCommand"] = "bildirim: yalnız kendi bildirim satırlarını işaretler; proje verisi döndürmez",
        ["GetOnayGecmisiQuery"] = "kişisel + Y-21 süzgeci: görünmeyen projenin bekleyeni gizli, kendi talebi/kararı görünür",
        ["GetOnayGecmisiDetayiQuery"] = "kişisel + Y-21 süzgeci: görünmeyen kayıt olmayanla aynı 404",
        ["CekiRevizyonOnayliUygulaCommand"] = "sunucu içi: HTTP ucu yok; onay kararında kapı saklanan komutun kimliklerini çözer",
        ["SandikLokasyonOnayliUygulaCommand"] = "sunucu içi: HTTP ucu yok; onay kararında kapı saklanan komutun kimliklerini çözer",
        ["FinansPoOnayUygulaCommand"] = "sunucu içi: HTTP ucu yok; Finans kapsam dışı modül"
    };

    /// <summary>
    /// Kapıdaki istekte proje numarası, FB NO ya da barkod taşıyan metin alanları: kapı yalnız kimlikleri çözer, metinle
    /// gelen proje başka bir projeyi adresleyebilir. Her biri bilinçli olarak burada gerekçesiyle durur.
    /// </summary>
    private static readonly Dictionary<(Type, string), string> GerekceliMetinAlanlari = new()
    {
        [(typeof(EksiklerdenSahaProjesiOlusturCommand), "ProjeNo")] = "yeni saha projesinin numarası; var olan projeyi adreslemez",
        [(typeof(SandiklardanSahaProjesiOlusturCommand), "ProjeNo")] = "yeni saha projesinin numarası; var olan projeyi adreslemez",
        [(typeof(OtomatikSahayaAktarCommand), "YeniProjeNo")] = "yeni saha projesinin numarası; var olan projeyi adreslemez",
        [(typeof(ProjeKilidiAcCommand), "ProjeNo")] = "yalnız onay açıklamasındaki etiket; kayıt ProjeId ile kapıdadır",
        [(typeof(SandikKomutlari.SandikKilidiAcCommand), "ProjeNo")] = "yalnız onay açıklamasındaki etiket; kayıt SandikId ile kapıdadır",
        [(typeof(SandikKomutlari.SahaYedekMalzemeEkleCommand), "KaynakProjeNo")] = "içerikte serbest etiket olarak saklanır; proje adreslemez",
        [(typeof(_3K.Application.Features.UcKIslemleri.Commands.UcKDurumGuncelleCommand), "KaynakHedefProjeNo")] =
            "kaynak satır KaynakCekiSatiriId ile kapıdadır; metin iz/açıklama etiketi",
        [(typeof(_3K.Application.Features.UcKIslemleri.Commands.UcKDurumGuncelleCommand), "MevcutProjeNo")] =
            "iz/açıklama etiketi; proje ProjeId ile kapıdadır"
    };

    private static readonly System.Text.RegularExpressions.Regex ProjeMetniAdi = new("(ProjeNo|FbNo|FBNo|Barkod)$");

    /// <summary>Metin listeleri çoğul adla da gelir (ProjeNolari, Barkodlar).</summary>
    private static readonly System.Text.RegularExpressions.Regex ProjeMetniListeAdi =
        new("(ProjeNo|FbNo|FBNo|Barkod)(s|lar|ler|lari|leri)?$");

    private enum Sinif { Kapi, DosyaKapisi, ListeSuzulen, Bagimsiz, BagimsizModul }

    [Fact]
    public void HerKorumaliIstek_TekSinifta_KapiDavranisiSinifiylaUyusur()
    {
        var tipler = KorumaliIstekler();
        Assert.NotEmpty(tipler);

        var acik = DosyaKapisi.Concat(ListeSuzulen).Concat(Bagimsiz).ToList();
        Assert.Equal(acik.Count, acik.Distinct().Count());
        // Listelerdeki her tip gerçek bir korumalı istektir (silinen istek listede kalmaz).
        Assert.Empty(acik.Except(tipler).Select(t => t.FullName));

        Assert.Empty(SeciliProjeKapisi.Except(ListeSuzulen).Select(t => t.FullName));

        var hatalar = new List<string>();
        foreach (var tip in tipler)
        {
            var sinif = Siniflandir(tip);
            // Bütün kimlik alanları nöbetçi değerle dolu istek: geçerli seçim (sınır içi, tekrarsız) kapı yolunu açar.
            var kimlikVar = ProjeBaglamCozucu.Kimlikler(NobetciDoldurucu.Doldur(tip).Istek) is not null;
            var bosKimlikVar = ProjeBaglamCozucu.Kimlikler(Activator.CreateInstance(tip)!) is not null;
            switch (sinif)
            {
                case Sinif.Kapi when !kimlikVar:
                    hatalar.Add($"{tip.FullName}: sınıfsız (kapı kimliği yok; kapı, liste ya da bağımsız olarak işaretle)");
                    break;
                // Seçili proje süzgeci olan liste: proje seçilmemişse kapı dışı, seçilmişse kapıda.
                case Sinif.ListeSuzulen when SeciliProjeKapisi.Contains(tip):
                    if (bosKimlikVar || !kimlikVar)
                        hatalar.Add($"{tip.FullName}: seçili proje kapısı yalnız ProjeId doluyken çalışmalı");
                    break;
                case not Sinif.Kapi when kimlikVar:
                    hatalar.Add($"{tip.FullName}: {sinif} olarak işaretli ama kapı kimliği çözülüyor");
                    break;
            }
        }
        Assert.Empty(hatalar);
    }

    [Fact]
    public void Siniflandirma_Sayilari()
    {
        // Sayılar değişirse sınıflandırma bilinçli güncellenir (Faz 6: 41 liste süzülen sınıfa taşındı; yeniden tasarım:
        // tanım listesi, ad düzenleme ve kullanıcı eşleme kalktı, atama adayları eklendi; irsaliye PDF'i kapsamla 404 verir;
        // G-116: Grid sandık görünümünün toplu kapanış uygunluğu ProjeId taşır, kapıdadır; C-20: kontrol maddesi işaretleme
        // ve listesi SandikId taşır, kapıdadır; madde tanımı uçları ortak listedir, bağımsızdır; dashboard genel bakışı
        // projeler arası listedir; C-22: Günlük Sandık Takibi'nin
        // üç isteği seçili proje kapılı listedir, salt okunur kalite detayı SandikId taşır, kapıdadır; A7/A8: Ambalaj
        // üretimi geri alma ve tamamlanan ölçü güncellemesi bağımsız modül isteğidir; C-23: Grid'den kalite onayının iki sorgusu
        // ve üç komutu ProjeId + SandikId taşır, kapıdadır).
        var sayilar = KorumaliIstekler().GroupBy(Siniflandir).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(106, sayilar[Sinif.Kapi]);
        Assert.Equal(4, sayilar[Sinif.DosyaKapisi]);
        Assert.Equal(47, sayilar[Sinif.ListeSuzulen]);
        Assert.Equal(16, sayilar[Sinif.Bagimsiz]);
        Assert.Equal(170, sayilar[Sinif.BagimsizModul]);
    }

    [Fact]
    public void SuzulenHerListeninHandleri_GorunurlukKapsaminiAlir()
    {
        // Yapısal bekçi: süzülen sınıftaki her isteğin handler'ı kapsamı servisten alır (davranış testleri ayrı sınıflarda).
        var handlerlar = typeof(ISecuredRequest).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false })
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(MediatR.IRequestHandler<,>))
                .Select(i => (Istek: i.GetGenericArguments()[0], Handler: t)))
            .ToLookup(x => x.Istek, x => x.Handler);
        var eksik = ListeSuzulen
            .Where(istek => !handlerlar[istek].Any(h => h.GetConstructors().Any(c => c.GetParameters()
                .Any(p => p.ParameterType == typeof(_3K.Core.Interfaces.IProjeGorunurlukService)))))
            .Select(istek => istek.FullName)
            .ToList();
        Assert.Empty(eksik);
    }

    [Fact]
    public void ProjeBagiOlmayanAltiUc_KapiyaBaglidir()
    {
        // Plan: yetki çözümleyicisinde proje bağı hiç olmayan uçlar (lokasyon, saha geri alma, çeki satırı düzenleme/silme).
        Assert.Equal([5], Kimlik(new _3K.Application.Features.SandikIslemleri.Commands.SandikLokasyonGuncelleCommand { SandikIds = [5] }).SandikIdleri);
        Assert.Equal([6], Kimlik(new SahaAktarimGeriAlCommand { SahaCekiSatiriId = 6 }).CekiSatiriIdleri);
        Assert.Equal([7], Kimlik(new SahaAktarimiGeriAlCommand { SahaAktarimId = 7 }).SahaAktarimIdleri);
        Assert.Equal([8], Kimlik(new SahaSandikAktarimlariGeriAlCommand { SahaSandikId = 8 }).SandikIdleri);
        Assert.Equal([9], Kimlik(new CekiSatiriAnaVeriGuncelleCommand { CekiSatiriId = 9 }).CekiSatiriIdleri);
        Assert.Equal([10, 11], Kimlik(new CekiSatirlariSilCommand { CekiSatiriIds = [10, 11] }).CekiSatiriIdleri);
    }

    [Fact]
    public void KaynakVeHedefProjeler_EkKimlikOlarakKapidadir()
    {
        // Sahadan sahaya taşıma: kaynak saha bağlı küme, hedef saha ve sandık ek küme (ikisi de kapsamda olmalı).
        var tasima = Kimlik(new SahadanSahayaTasiCommand
        {
            KaynakSahaProjeId = 1, SahaCekiSatiriIds = [2], KaynakSandikId = 3, HedefSahaProjeId = 4, HedefSandikId = 5
        });
        Assert.Equal(1, tasima.ProjeId);
        Assert.Equal([2], tasima.CekiSatiriIdleri);
        Assert.Equal([3], tasima.SandikIdleri);
        Assert.Equal([4], tasima.EkProjeIdleri);
        Assert.Equal([5], tasima.EkSandikIdleri);
        // Mevcut sahaya ekleme ve otomatik aktarım: hedef saha ek kümede.
        Assert.Equal([9], Kimlik(new OtomatikSahayaAktarCommand { ProjeId = 1, HedefSahaProjeId = 9 }).EkProjeIdleri);
        Assert.Equal([9], Kimlik(new SandiklardanSahaProjesiOlusturCommand { KaynakProjeId = 1, SandikIds = [2], HedefSahaProjeId = 9 }).EkProjeIdleri);
        var eksik = Kimlik(new EksiklerdenSahaProjesiOlusturCommand
        {
            KaynakProjeId = 1, HedefSahaProjeId = 9,
            Sandiklar = [new() { HedefSandikId = 7, Urunler = [new() { CekiSatiriId = 30, KaynakProjeId = 2, KaynakSandikId = 40 }] }]
        });
        Assert.Equal([1, 9, 2], eksik.EkProjeIdleri);
        Assert.Equal([7, 40], eksik.EkSandikIdleri);
        Assert.Equal([30], eksik.EkCekiSatiriIdleri);
        // Projeden karşılama: kaynak proje / kaynak satır ek kümede.
        Assert.Equal([4], Kimlik(new GetProjedenKarsilamaKaynaklariQuery { HedefProjeId = 3, KaynakProjeId = 4 }).EkProjeIdleri);
        Assert.Equal([31], Kimlik(new _3K.Application.Features.UcKIslemleri.Commands.UcKDurumGuncelleCommand
            { ProjeId = 3, CekiSatiriId = 30, KaynakCekiSatiriId = 31 }).EkCekiSatiriIdleri);
        // Onay kararı onay kaydına bağlıdır; onaylama saklanan komutun kimliklerini de çözer (OnayKomutIdleri).
        Assert.Equal([70], Kimlik(new IslemOnaylaCommand { OnayBekleyenIslemId = 70 }).OnayKomutIdleri);
        Assert.Equal([70], Kimlik(new IslemReddetCommand { OnayBekleyenIslemId = 70 }).OnayIdleri);
        // Saha geri alma ve sahadan sahaya taşıma kök kaynak satırı/sandığı da kapıya koyar.
        Assert.Equal([2], tasima.KokCekiSatiriIdleri);
        Assert.Equal([3], tasima.KokSandikIdleri);
        Assert.Equal([6], Kimlik(new SahaAktarimGeriAlCommand { SahaCekiSatiriId = 6 }).KokCekiSatiriIdleri);
        Assert.Equal([8], Kimlik(new SahaSandikAktarimlariGeriAlCommand { SahaSandikId = 8 }).KokSandikIdleri);
    }

    [Fact]
    public void KapiIstekleri_HerKimlikAlaniEslenir_IstisnalarGerekceli()
    {
        // Nöbetçi değer: kapıdaki isteğin her kimlik alanı (iç içe gövde modelleri dahil) kapının kimliklerinde görünmeli;
        // görünmüyorsa o alan başka projenin kaydını adresleyebilir. Sözlük/kişi alanları ve gerekçeli istisnalar hariç.
        var hatalar = new List<string>();
        var kullanilanIstisnalar = new HashSet<(Type, string)>();
        foreach (var tip in KorumaliIstekler().Where(t => Siniflandir(t) == Sinif.Kapi))
        {
            var dolu = NobetciDoldurucu.Doldur(tip);
            var eslenen = NobetciDoldurucu.Degerler(ProjeBaglamCozucu.Kimlikler(dolu.Istek)!);
            foreach (var (yol, deger) in dolu.Alanlar)
            {
                if (eslenen.Contains(deger) || SozlukAlanlari.Contains(yol.Split('.')[^1].TrimEnd('[', ']')))
                    continue;
                if (GerekceliIstisnalar.ContainsKey((tip, yol)))
                {
                    kullanilanIstisnalar.Add((tip, yol));
                    continue;
                }
                hatalar.Add($"{tip.FullName}.{yol}: kapıda eşlenmiyor (eşle ya da gerekçeli istisnaya ekle)");
            }
        }
        Assert.Empty(hatalar);
        // Artık gerekmeyen istisna listede kalmaz.
        Assert.Empty(GerekceliIstisnalar.Keys.Except(kullanilanIstisnalar).Select(k => $"{k.Item1.Name}.{k.Item2}"));
    }

    [Fact]
    public void KapsamDisiModuller_ProjeKaydiKimligiTasiyanIstekler_AcikListede()
    {
        // Kapsam dışı modülün (Ambalaj, Finans, Yükleme…) proje/sandık/çeki kimliği taşıyan istekleri kapıya bilerek
        // girmez; yeni böyle bir istek eklenince bu liste bilinçli güncellenir (yoksa test kırılır).
        var bulunan = KorumaliIstekler()
            .Where(t => Siniflandir(t) == Sinif.BagimsizModul && NobetciDoldurucu.ProjeKaydiKimligiVar(t))
            .Select(t => t.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(KapsamDisiKimlikli.Order(StringComparer.Ordinal).ToArray(), bulunan);
    }

    [Fact]
    public void IzinsizIstekler_HerBiriGerekceli()
    {
        // MenuAuthorizationExceptions desen eşlemesidir; hangi tiplerin içinde olduğu örnekle sorulur (kurucu çalıştırmadan).
        var bulunan = typeof(ISecuredRequest).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false } &&
                        typeof(MediatR.IBaseRequest).IsAssignableFrom(t))
            .Where(t =>
            {
                var ornek = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
                return MenuAuthorizationExceptions.IsOwnAuthenticatedData(ornek) || MenuAuthorizationExceptions.IsServerInternal(ornek);
            })
            .Select(t => t.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(IzinsizIstekler.Keys.Order(StringComparer.Ordinal).ToArray(), bulunan);
        Assert.All(IzinsizIstekler.Values, g => Assert.False(string.IsNullOrWhiteSpace(g)));
    }

    [Fact]
    public void KapiIstekleri_ProjeMetniAlanlari_Gerekceli()
    {
        // Kapı kimlik alanlarını eşler; ProjeNo/FbNo/FBNo/Barkod ile biten metin alanı (iç içe gövde modelleri dahil) kapının
        // dışında kalan bir proje adresi olabilir. Yeni böyle alan eklenince gerekçesiyle listeye alınır, yoksa test kırılır.
        var bulunan = KorumaliIstekler()
            .Where(t => Siniflandir(t) == Sinif.Kapi)
            .SelectMany(t => MetinAlanlari(t, "", 0).Select(yol => (t, yol)))
            .ToHashSet();
        var gerekcesiz = bulunan.Except(GerekceliMetinAlanlari.Keys).Select(k => $"{k.Item1.FullName}.{k.Item2}").Order().ToList();
        Assert.True(gerekcesiz.Count == 0, "Gerekçesiz proje metni alanı: " + string.Join(", ", gerekcesiz));
        Assert.Empty(GerekceliMetinAlanlari.Keys.Except(bulunan).Select(k => $"{k.Item1.Name}.{k.Item2}"));
    }

    private static IEnumerable<string> MetinAlanlari(Type tip, string onEk, int derinlik)
    {
        foreach (var p in tip.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0) continue;
            var t = p.PropertyType;
            if (t == typeof(string))
            {
                if (ProjeMetniAdi.IsMatch(p.Name)) yield return onEk + p.Name;
                continue;
            }
            if (ElemanTipiAl(t) is { } eleman)
            {
                if (eleman == typeof(string) && ProjeMetniListeAdi.IsMatch(p.Name))
                    yield return onEk + p.Name + "[]";
                else if (derinlik < 3 && UygulamaTipi(eleman))
                    foreach (var alt in MetinAlanlari(eleman, onEk + p.Name + "[].", derinlik + 1)) yield return alt;
            }
            else if (derinlik < 3 && UygulamaTipi(t))
                foreach (var alt in MetinAlanlari(t, onEk + p.Name + ".", derinlik + 1)) yield return alt;
        }
    }

    private static Type? ElemanTipiAl(Type t) =>
        t.IsArray ? t.GetElementType()
        : t.IsGenericType && t != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(t) &&
          t.GetGenericArguments() is [var a] ? a : null;

    private static bool UygulamaTipi(Type t) =>
        t.IsClass && t != typeof(string) && t.Namespace?.StartsWith("_3K.", StringComparison.Ordinal) == true;

    [Fact]
    public void SeciliProjeKapisi_ProjeIdDoluysaKapidadir()
    {
        foreach (var tip in SeciliProjeKapisi)
        {
            var istek = Activator.CreateInstance(tip)!;
            Assert.Null(ProjeBaglamCozucu.Kimlikler(istek));
            tip.GetProperty("ProjeId")!.SetValue(istek, 42);
            Assert.Equal(42, ProjeBaglamCozucu.Kimlikler(istek)!.ProjeId);
        }
    }

    private static ProjeKimlikleri Kimlik(object istek) => Assert.IsType<ProjeKimlikleri>(ProjeBaglamCozucu.Kimlikler(istek));

    private static Type[] KorumaliIstekler() =>
        typeof(ISecuredRequest).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface && typeof(ISecuredRequest).IsAssignableFrom(t))
            .OrderBy(t => t.FullName)
            .ToArray();

    private static Sinif Siniflandir(Type tip)
    {
        if (DosyaKapisi.Contains(tip)) return Sinif.DosyaKapisi;
        if (ListeSuzulen.Contains(tip)) return Sinif.ListeSuzulen;
        if (Bagimsiz.Contains(tip)) return Sinif.Bagimsiz;
        if (BagimsizModuller.Any(m => tip.Namespace?.Contains($".Features.{m}", StringComparison.Ordinal) == true))
            return Sinif.BagimsizModul;
        return Sinif.Kapi;
    }
}

/// <summary>
/// Sınıflandırma testinin nöbetçi değer doldurucusu: isteğin (ve iç içe gövde modellerinin) her kimlik alanına
/// (<c>Id</c>/<c>Ids</c>/<c>Idler</c>/<c>Idleri</c> ile biten int alanları) benzersiz bir değer yazar ve hangi yola hangi değerin
/// yazıldığını döner; böylece kapının o alanı eşleyip eşlemediği değerle sınanır.
/// </summary>
internal static class NobetciDoldurucu
{
    internal sealed record Sonuc(object Istek, IReadOnlyList<(string Yol, int Deger)> Alanlar);

    internal static Sonuc Doldur(Type tip)
    {
        var alanlar = new List<(string, int)>();
        var sayac = 100_000;
        var istek = Olustur(tip, "", alanlar, ref sayac, 0)!;
        return new Sonuc(istek, alanlar);
    }

    internal static HashSet<int> Degerler(ProjeKimlikleri k)
    {
        var sonuc = new HashSet<int>();
        foreach (var p in typeof(ProjeKimlikleri).GetProperties())
        {
            switch (p.GetValue(k))
            {
                case int tek: sonuc.Add(tek); break;
                case IEnumerable<int> liste: sonuc.UnionWith(liste); break;
            }
        }
        return sonuc;
    }

    private static readonly System.Text.RegularExpressions.Regex ProjeKaydiAdi =
        new("(Proje|Sandik|CekiSatiri|Ceki|SandikIcerik|Icerik)(Id|Ids|Idler|Idleri)$");

    /// <summary>
    /// Tipte (iç içe gövde modelleri ve koleksiyon öğeleri dahil, örnek kurmadan) proje/sandık/çeki kaydı kimliği alanı var
    /// mı? Konumsal record'ları da yakalar.
    /// </summary>
    internal static bool ProjeKaydiKimligiVar(Type tip, int derinlik = 0)
    {
        foreach (var p in tip.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0) continue;
            var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
            var eleman = ElemanTipi(t) ?? t;
            if ((eleman == typeof(int) || eleman == typeof(int?)) && ProjeKaydiAdi.IsMatch(p.Name) && p.Name != "ProjeTipiId")
                return true;
            if (derinlik < 3 && ProjeTipi(eleman) && eleman.IsClass && ProjeKaydiKimligiVar(eleman, derinlik + 1))
                return true;
        }
        return false;
    }

    private static bool KimlikAdi(string ad) =>
        ad.EndsWith("Id", StringComparison.Ordinal) || ad.EndsWith("Ids", StringComparison.Ordinal) ||
        ad.EndsWith("Idler", StringComparison.Ordinal) || ad.EndsWith("Idleri", StringComparison.Ordinal);

    private static object? Olustur(Type tip, string onEk, List<(string, int)> alanlar, ref int sayac, int derinlik)
    {
        if (tip.GetConstructor(Type.EmptyTypes) is null) return null;
        var nesne = Activator.CreateInstance(tip)!;
        foreach (var p in tip.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (!p.CanWrite || p.GetIndexParameters().Length > 0) continue;
            var yol = onEk + p.Name;
            var t = p.PropertyType;
            var kimlik = KimlikAdi(p.Name);
            if (kimlik && (t == typeof(int) || t == typeof(int?)))
            {
                var v = ++sayac; alanlar.Add((yol, v)); p.SetValue(nesne, v);
            }
            else if (kimlik && IntListesi(t))
            {
                var v = ++sayac; alanlar.Add((yol + "[]", v));
                p.SetValue(nesne, t.IsArray ? new[] { v } : new List<int> { v });
            }
            else if (derinlik < 3 && ElemanTipi(t) is { } eleman && ProjeTipi(eleman))
            {
                var oge = Olustur(eleman, yol + "[].", alanlar, ref sayac, derinlik + 1);
                if (oge is null) continue;
                var liste = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(eleman))!;
                liste.Add(oge);
                if (t.IsArray)
                {
                    var dizi = Array.CreateInstance(eleman, 1); dizi.SetValue(oge, 0); p.SetValue(nesne, dizi);
                }
                else if (t.IsAssignableFrom(liste.GetType())) p.SetValue(nesne, liste);
            }
            else if (derinlik < 3 && ProjeTipi(t) && t.IsClass)
            {
                var oge = Olustur(t, yol + ".", alanlar, ref sayac, derinlik + 1);
                if (oge is not null) p.SetValue(nesne, oge);
            }
        }
        return nesne;
    }

    private static bool IntListesi(Type t) =>
        t == typeof(int[]) || (t.IsGenericType && t.GetGenericArguments() is [var a] && a == typeof(int) &&
            t.IsAssignableFrom(typeof(List<int>)));

    private static Type? ElemanTipi(Type t)
    {
        if (t.IsArray) return t.GetElementType();
        if (t.IsGenericType && t.GetGenericArguments() is [var a] && t != typeof(string) &&
            typeof(System.Collections.IEnumerable).IsAssignableFrom(t) && t.IsAssignableFrom(typeof(List<>).MakeGenericType(a)))
            return a;
        return null;
    }

    private static bool ProjeTipi(Type t) => t.Namespace?.StartsWith("_3K.", StringComparison.Ordinal) == true &&
        !t.IsEnum && t != typeof(string);
}
