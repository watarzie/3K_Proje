using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using _3K.Core.Common;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;

namespace _3K.Infrastructure.Services.Raporlar;

/// <summary>
/// Günlük Sandık Takibi (C-22) ve raporu (R-10). Üç küme:
/// <list type="bullet">
/// <item>Kapanan: seçilen gün "Kapandı" olayı (<see cref="SandikDurumOlayi"/>, bütün kaynaklar) alan, hâlâ var olan sandıklar;
/// sandık başına tek satır (günün son kapanışı ve kapanış sayısı).</item>
/// <item>Onay Alan: seçilen gün kalite onayı kaydı (<see cref="SandikKaliteOnayi"/>) yazılan sandıklar; sonradan kaldırılan
/// ya da düşen kayıt da kalır, kaydın bugünkü durumu gösterilir.</item>
/// <item>Bekleyen: tarihten bağımsız, şu an Kapandı ve geçerli onayı olmayan sandıklar
/// (<see cref="GunlukSandikTakibiSorgulari.BekliyorIfadesi"/>).</item>
/// </list>
/// Hepsi Y-21 kapsamı ve isteğe bağlı proje ile veritabanında süzülür, sıralanır ve sayfalanır; sayfa satırlarının kalite
/// durumu ve sayıları sabit sayıda sorguyla okunup Core kurallarıyla hesaplanır. PDF ve Excel aynı modelden
/// (<see cref="ModelAsync"/>) yazılır. Yalnız okur.
/// </summary>
internal sealed class GunlukSandikTakibiService(AppDbContext context) : IGunlukSandikTakibiService
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    internal const string Baslik = "Günlük Sandık Takibi";
    internal const string KapananBolumu = "Kapanan Sandıklar";
    internal const string OnayAlanBolumu = "Kalite Onayı Alan Sandıklar";
    internal const string BekleyenBolumu = "Kalite Onayı Bekleyen Sandıklar (şu an)";
    internal const string UygunsuzBolumu = "Uygunsuz Maddeler";

    internal static readonly string[] KapananBasliklari =
        ["#", "Proje No", "Müşteri", "Sandık No", "Son Kapanış", "Kapatan", "Kaynak", "Kapanış Sayısı", "Sonradan Açıldı",
            "Kalite Durumu", "Maddeler", "Onaylayan", "Onay Tarihi"];
    internal static readonly string[] OnayAlanBasliklari =
        ["#", "Proje No", "Müşteri", "Sandık No", "Onay Tarihi", "Onaylayan", "Onay Kaydı", "Kalite Durumu", "Maddeler",
            "Son Kapanış"];
    internal static readonly string[] BekleyenBasliklari =
        ["#", "Proje No", "Müşteri", "Sandık No", "Kapanma Tarihi", "Kapatan", "Kalite Durumu", "Maddeler", "Bekleme"];
    internal static readonly string[] UygunsuzBasliklari =
        ["#", "Proje No", "Sandık No", "Kontrol Maddesi", "Uygunsuzluk Açıklaması", "İşaretleyen", "İşaret Tarihi"];

    private static readonly string HeaderBg = Colors.Blue.Darken3;
    private static readonly string HeaderText = Colors.White;
    private static readonly string TableBorderColor = Colors.Grey.Lighten2;
    private const string AltRowBg = "#F8FAFE";

    /// <summary>Rapor bölümü: başlık, sütunlar, satırlar (metin, sayı ya da tarih), toplam küme büyüklüğü ve not.</summary>
    internal sealed record RaporBolumu(string Baslik, string[] Basliklar, IReadOnlyList<object?[]> Satirlar, int Toplam,
        string? Not);

    /// <summary>Raporun iki biçiminin ortak içeriği.</summary>
    internal sealed record RaporModeli(
        DateTime Gun,
        string Kapsam,
        DateTime OlusturmaTarihi,
        GunlukSandikOzeti Ozet,
        IReadOnlyList<RaporBolumu> Bolumler);

    // ── Ekran ────────────────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<GunlukSandikOzeti> OzetAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam,
        CancellationToken cancellationToken)
    {
        var (baslangic, bitis) = GunlukSandikTakibiKurali.GunAraligi(kriter.Gun, kriter.Gun);
        var sandiklar = Sandiklar(kriter, kapsam);
        return new GunlukSandikOzeti
        {
            Tarih = baslangic,
            KapananSayisi = await KapananGruplari(sandiklar, baslangic, bitis).CountAsync(cancellationToken),
            OnayAlanSayisi = await OnayAlanGruplari(sandiklar, baslangic, bitis).CountAsync(cancellationToken),
            BekleyenSayisi = await Bekleyenler(sandiklar).CountAsync(cancellationToken),
            OlusturmaTarihi = TurkeyTime.Now
        };
    }

    public async Task<SayfaliSonuc<GunlukSandikSatiri>> SandiklarAsync(GunlukSandikKriteri kriter, GunlukSandikListesi liste,
        ProjeGorunurlukKapsami kapsam, int? sayfa, int? boyut, CancellationToken cancellationToken)
    {
        var sayfaBoyutu = SayfaKurali.Boyut(boyut);
        return (await SayfaAsync(kriter, liste, kapsam, toplam => (SayfaKurali.Sayfa(sayfa, sayfaBoyutu, toplam), sayfaBoyutu),
            cancellationToken)).Sonuc;
    }

    /// <summary>
    /// Sayfanın satırları ve aynı okumadan hesaplanan, sandık başına geçerli Uygun değil aktif maddeler (tanım sırasıyla).
    /// Rapor uygunsuz maddeler bölümünü bundan kurar; sandık verisini ikinci kez okumaz.
    /// </summary>
    private sealed record SayfaVerisi(SayfaliSonuc<GunlukSandikSatiri> Sonuc,
        IReadOnlyDictionary<int, IReadOnlyList<UygunsuzMadde>> Uygunsuzlar);

    /// <summary>Geçerli Uygun değil aktif madde; işaretleyen adı bulunamazsa boş.</summary>
    private sealed record UygunsuzMadde(string Baslik, string? Aciklama, string? IsaretleyenAdi, DateTime IsaretTarihi);

    /// <summary>
    /// Bir listenin istenen sayfası: önce toplam, sonra sıralı kimlikler (Skip/Take) ve sayfa zenginleştirmesi.
    /// <paramref name="sayfaCoz"/> toplamdan geçerli sayfa ve boyutu üretir (ekranda <see cref="SayfaKurali"/>, raporda
    /// ilk <see cref="GunlukSandikTakibiKurali.RaporBolumSiniri"/> satır).
    /// </summary>
    private async Task<SayfaVerisi> SayfaAsync(GunlukSandikKriteri kriter, GunlukSandikListesi liste,
        ProjeGorunurlukKapsami kapsam, Func<int, (int Sayfa, int Boyut)> sayfaCoz, CancellationToken cancellationToken)
    {
        var (baslangic, bitis) = GunlukSandikTakibiKurali.GunAraligi(kriter.Gun, kriter.Gun);
        var sandiklar = Sandiklar(kriter, kapsam);
        int toplam;
        int gecerliSayfa;
        int sayfaBoyutu;
        List<GunlukSandikSatiri> satirlar;
        Dictionary<int, IReadOnlyList<UygunsuzMadde>> uygunsuzlar;

        switch (liste)
        {
            case GunlukSandikListesi.Kapanan:
            {
                var gruplar = KapananGruplari(sandiklar, baslangic, bitis);
                toplam = await gruplar.CountAsync(cancellationToken);
                (gecerliSayfa, sayfaBoyutu) = sayfaCoz(toplam);
                var sayfa = await gruplar
                    .OrderByDescending(g => g.SonKapanis)
                    .ThenBy(g => g.ProjeNo)
                    .ThenBy(g => g.SandikId)
                    .Skip(SayfaKurali.Atlanan(gecerliSayfa, sayfaBoyutu))
                    .Take(sayfaBoyutu)
                    .ToListAsync(cancellationToken);
                (satirlar, uygunsuzlar) = await ZenginlestirAsync(liste, sayfa.Select(g => g.SandikId).ToList(), baslangic, bitis,
                    sayfa.ToDictionary(g => g.SandikId, g => g.Sayi), cancellationToken);
                break;
            }
            case GunlukSandikListesi.OnayAlan:
            {
                var gruplar = OnayAlanGruplari(sandiklar, baslangic, bitis);
                toplam = await gruplar.CountAsync(cancellationToken);
                (gecerliSayfa, sayfaBoyutu) = sayfaCoz(toplam);
                var sayfa = await gruplar
                    .OrderByDescending(g => g.SonOnay)
                    .ThenBy(g => g.ProjeNo)
                    .ThenBy(g => g.SandikId)
                    .Skip(SayfaKurali.Atlanan(gecerliSayfa, sayfaBoyutu))
                    .Take(sayfaBoyutu)
                    .ToListAsync(cancellationToken);
                (satirlar, uygunsuzlar) = await ZenginlestirAsync(liste, sayfa.Select(g => g.SandikId).ToList(), baslangic,
                    bitis, null, cancellationToken);
                break;
            }
            default:
            {
                var bekleyenler = Bekleyenler(sandiklar);
                toplam = await bekleyenler.CountAsync(cancellationToken);
                (gecerliSayfa, sayfaBoyutu) = sayfaCoz(toplam);
                // En uzun bekleyen önce; kapanma tarihi bilinmeyen (eski kapanış) sandıklar sonda.
                var idler = await bekleyenler
                    .OrderBy(s => s.KapanmaTarihi == null)
                    .ThenBy(s => s.KapanmaTarihi)
                    .ThenBy(s => s.Proje.ProjeNo)
                    .ThenBy(s => s.Id)
                    .Skip(SayfaKurali.Atlanan(gecerliSayfa, sayfaBoyutu))
                    .Take(sayfaBoyutu)
                    .Select(s => s.Id)
                    .ToListAsync(cancellationToken);
                (satirlar, uygunsuzlar) = await ZenginlestirAsync(liste, idler, baslangic, bitis, null, cancellationToken);
                break;
            }
        }

        return new SayfaVerisi(new SayfaliSonuc<GunlukSandikSatiri>
        {
            Items = satirlar,
            PageNumber = gecerliSayfa,
            PageSize = sayfaBoyutu,
            TotalCount = toplam
        }, uygunsuzlar);
    }

    /// <summary>Ortak süzgeç: Y-21 kapsamındaki projelerin sandıkları ve isteğe bağlı seçili proje.</summary>
    private IQueryable<Sandik> Sandiklar(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam)
    {
        var sorgu = context.Sandiklar.AsNoTracking().Gorunenler(kapsam);
        if (kriter.ProjeId is { } projeId)
            sorgu = sorgu.Where(s => s.ProjeId == projeId);
        return sorgu;
    }

    // Gruplar sıralanıp sayfalandığı için nesne başlatıcıyla kurulur (EF yapıcı parametresini kolona eşleyemez).
    private sealed class KapananGrubu
    {
        public int SandikId { get; init; }
        public string ProjeNo { get; init; } = string.Empty;
        public DateTime SonKapanis { get; init; }
        public int Sayi { get; init; }
    }

    private sealed class OnayAlanGrubu
    {
        public int SandikId { get; init; }
        public string ProjeNo { get; init; } = string.Empty;
        public DateTime SonOnay { get; init; }
    }

    /// <summary>
    /// Gün içinde "Kapandı" olayı alan sandıklar, sandık başına tek grup. Silinmiş sandığın olayı (sandık kimliği boşalmış)
    /// sandık tablosuyla birleşmediği için sayılmaz.
    /// </summary>
    private IQueryable<KapananGrubu> KapananGruplari(IQueryable<Sandik> sandiklar, DateTime baslangic, DateTime bitis) =>
        from o in context.SandikDurumOlaylari.AsNoTracking()
        where o.Tur == SandikDurumOlayTuru.Kapandi && o.Tarih >= baslangic && o.Tarih < bitis
        join s in sandiklar on o.SandikId equals (int?)s.Id
        group o by new { SandikId = s.Id, s.Proje.ProjeNo } into g
        select new KapananGrubu { SandikId = g.Key.SandikId, ProjeNo = g.Key.ProjeNo, SonKapanis = g.Max(x => x.Tarih), Sayi = g.Count() };

    /// <summary>Gün içinde kalite onayı kaydı yazılan sandıklar (kaldırılan ve düşen kayıt dahil), sandık başına tek grup.</summary>
    private IQueryable<OnayAlanGrubu> OnayAlanGruplari(IQueryable<Sandik> sandiklar, DateTime baslangic, DateTime bitis) =>
        from o in context.SandikKaliteOnaylari.AsNoTracking()
        where o.OnayTarihi >= baslangic && o.OnayTarihi < bitis
        join s in sandiklar on o.SandikId equals (int?)s.Id
        group o by new { SandikId = s.Id, s.Proje.ProjeNo } into g
        select new OnayAlanGrubu { SandikId = g.Key.SandikId, ProjeNo = g.Key.ProjeNo, SonOnay = g.Max(x => x.OnayTarihi) };

    private IQueryable<Sandik> Bekleyenler(IQueryable<Sandik> sandiklar) =>
        sandiklar.Where(GunlukSandikTakibiSorgulari.BekliyorIfadesi(context.SandikKaliteOnaylari.AsNoTracking()));

    /// <summary>
    /// Sayfadaki sandıkların satırları (verilen sırayla): sandık ve proje, kapanış olayı, kalite maddeleri, onaylar ve
    /// kullanıcı adları; listeden bağımsız sabit sayıda sorgu. Okumalar arasında silinen sandık satırdan düşer.
    /// <para>
    /// Kullanıcı adı ekranda yalnız bulunabildiğinde yazılır: kullanıcısız olayda (arka plan işi, eski kayıt) ve silinmiş
    /// kullanıcıda boştur, ön yüz kendi çevirisini gösterir. Olay yoksa da boştur; ikisini kapanış/onay tarihinin dolu
    /// olması ayırır (rapor bu ayrımla <see cref="GunlukSandikTakibiKurali.SistemKullanicisi"/> yazar).
    /// </para>
    /// </summary>
    private async Task<(List<GunlukSandikSatiri> Satirlar, Dictionary<int, IReadOnlyList<UygunsuzMadde>> Uygunsuzlar)>
        ZenginlestirAsync(GunlukSandikListesi liste, List<int> idler, DateTime baslangic, DateTime bitis,
            Dictionary<int, int>? gunIcindeKapanmalar, CancellationToken cancellationToken)
    {
        if (idler.Count == 0)
            return ([], []);
        var simdi = TurkeyTime.Now;
        var veri = await SandikVerisiAsync(idler, cancellationToken);

        // Kapanan listesinde günün son kapanışı, diğerlerinde sandığın son kapanışı.
        var kapanisSorgusu = context.SandikDurumOlaylari.AsNoTracking()
            .Where(o => o.Tur == SandikDurumOlayTuru.Kapandi && o.SandikId.HasValue && idler.Contains(o.SandikId.Value));
        if (liste == GunlukSandikListesi.Kapanan)
            kapanisSorgusu = kapanisSorgusu.Where(o => o.Tarih >= baslangic && o.Tarih < bitis);
        var kapanislar = (await kapanisSorgusu
                .GroupBy(o => o.SandikId!.Value)
                .Select(g => g.OrderByDescending(o => o.Tarih).ThenByDescending(o => o.Id)
                    .Select(o => new { SandikId = o.SandikId!.Value, o.Tarih, o.KullaniciId, o.Kaynak })
                    .First())
                .ToListAsync(cancellationToken))
            .ToDictionary(k => k.SandikId);

        // Onay Alan listesinde günün son onay kaydı (kapalı da olabilir).
        var gununOnaylari = liste != GunlukSandikListesi.OnayAlan
            ? new Dictionary<int, SandikKaliteOnayi>()
            : (await context.SandikKaliteOnaylari.AsNoTracking()
                .Where(o => o.SandikId.HasValue && idler.Contains(o.SandikId.Value) &&
                            o.OnayTarihi >= baslangic && o.OnayTarihi < bitis)
                .ToListAsync(cancellationToken))
            .GroupBy(o => o.SandikId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.OnayTarihi).ThenByDescending(o => o.Id).First());

        var kaliteler = veri.Sandiklar.Values.ToDictionary(s => s.Id, veri.Kalite);
        var kullaniciIdleri = kapanislar.Values.Select(k => k.KullaniciId)
            .Concat(veri.AcikOnaylar.Select(o => (int?)o.OnaylayanKullaniciId))
            .Concat(gununOnaylari.Values.Select(o => (int?)o.OnaylayanKullaniciId))
            .Concat(kaliteler.Values.SelectMany(k => k.GecerliUygunsuzlar).Select(m => (int?)m.IsaretleyenKullaniciId));
        var adlar = await KullaniciAdlariAsync(kullaniciIdleri, cancellationToken);
        string? Ad(int? id) => id is { } k ? adlar.GetValueOrDefault(k) : null;

        var tanimlar = veri.AktifTanimlar.ToDictionary(t => t.Id);
        var satirlar = new List<GunlukSandikSatiri>(idler.Count);
        var uygunsuzlar = new Dictionary<int, IReadOnlyList<UygunsuzMadde>>();
        foreach (var id in idler)
        {
            if (!veri.Sandiklar.TryGetValue(id, out var s))
                continue;
            var kalite = kaliteler[id];
            if (kalite.GecerliUygunsuzlar.Count > 0)
                uygunsuzlar[id] = kalite.GecerliUygunsuzlar
                    .OrderBy(m => tanimlar[m.MaddeTanimId].Sira).ThenBy(m => m.MaddeTanimId)
                    .Select(m => new UygunsuzMadde(tanimlar[m.MaddeTanimId].Baslik, m.UygunsuzlukAciklamasi,
                        Ad(m.IsaretleyenKullaniciId), m.IsaretTarihi))
                    .ToList();
            var kapanis = kapanislar.GetValueOrDefault(id);
            SandikKaliteOnayi? onay = liste switch
            {
                GunlukSandikListesi.OnayAlan => gununOnaylari.GetValueOrDefault(id),
                GunlukSandikListesi.Kapanan => kalite.GecerliOnay,
                _ => null
            };
            var bekliyor = SandikKaliteDurumuKurali.BekliyorMu(s.DurumId, kalite.GecerliOnay != null);
            satirlar.Add(new GunlukSandikSatiri
            {
                SandikId = s.Id,
                SandikNo = s.SandikNo,
                SandikAdi = s.Ad,
                ProjeId = s.ProjeId,
                ProjeNo = s.ProjeNo,
                Musteri = s.Musteri.Trim(),
                ProjeTipiId = s.ProjeTipiId,
                SandikDurumId = s.DurumId,
                KapanmaTarihi = s.KapanmaTarihi,
                KapatanAdi = kapanis is null ? null : Ad(kapanis.KullaniciId),
                KapanisTarihi = kapanis?.Tarih,
                KapanisKaynagi = kapanis?.Kaynak,
                GunIcindeKapanmaSayisi = gunIcindeKapanmalar?.GetValueOrDefault(id),
                SonradanAcildi = liste == GunlukSandikListesi.Kapanan && kapanis is not null &&
                                 GunlukSandikTakibiKurali.SonradanAcildiMi(veri.SonAcilma(id), kapanis.Tarih),
                KaliteDurumu = kalite.Durum,
                UygunSayisi = kalite.UygunSayisi,
                UygunsuzSayisi = kalite.UygunsuzSayisi,
                ToplamMadde = veri.AktifTanimlar.Count,
                OnaylayanAdi = onay is null ? null : Ad(onay.OnaylayanKullaniciId),
                OnayTarihi = onay?.OnayTarihi,
                OnayKaydiDurumu = liste == GunlukSandikListesi.OnayAlan && onay is not null
                    ? SandikKaliteOnayKurali.GecmisDurumu(onay, s.DurumId, s.KapanmaTarihi)
                    : null,
                BeklemeDakikasi = bekliyor ? SandikKaliteDurumuKurali.BeklemeDakikasi(s.KapanmaTarihi, simdi) : null
            });
        }
        return (satirlar, uygunsuzlar);
    }

    private sealed record SandikBilgisi(int Id, string SandikNo, string? Ad, int ProjeId, string ProjeNo, string Musteri,
        int ProjeTipiId, int DurumId, DateTime? KapanmaTarihi);

    private sealed record MaddeKaydi(int SandikId, int MaddeTanimId, SandikKaliteMaddeSonucu Sonuc, string? UygunsuzlukAciklamasi,
        DateTime? KapanmaTarihi, DateTime IsaretTarihi, int IsaretleyenKullaniciId);

    private sealed record KaliteOzeti(SandikKaliteOnayi? GecerliOnay, int UygunSayisi, int UygunsuzSayisi,
        SandikKaliteDurumu? Durum, IReadOnlyList<MaddeKaydi> GecerliUygunsuzlar);

    /// <summary>
    /// Sandıkların kalite durumu girdileri (aktif tanımlar, açık madde kayıtları, son "Açıldı" olayları, açık onaylar);
    /// geçerlilik ve durum Core kurallarıyla (<see cref="SandikKaliteMaddeKurali.GecerliMi(bool, DateTime?, DateTime, int, DateTime?, DateTime?)"/>,
    /// <see cref="SandikKaliteOnayKurali.GecerliMi(bool, DateTime?, int, DateTime?)"/>, <see cref="SandikKaliteDurumuKurali.Hesapla"/>).
    /// </summary>
    private sealed class SandikVerisi(
        Dictionary<int, SandikBilgisi> sandiklar,
        List<KaliteKontrolMaddeTanimi> aktifTanimlar,
        ILookup<int, MaddeKaydi> maddeler,
        Dictionary<int, DateTime> sonAcilmalar,
        List<SandikKaliteOnayi> acikOnaylar)
    {
        private readonly HashSet<int> aktifIdler = aktifTanimlar.Select(t => t.Id).ToHashSet();
        private readonly ILookup<int, SandikKaliteOnayi> onaylar = acikOnaylar.ToLookup(o => o.SandikId!.Value);

        public Dictionary<int, SandikBilgisi> Sandiklar => sandiklar;
        public List<KaliteKontrolMaddeTanimi> AktifTanimlar => aktifTanimlar;
        public List<SandikKaliteOnayi> AcikOnaylar => acikOnaylar;

        public DateTime? SonAcilma(int sandikId) => sonAcilmalar.TryGetValue(sandikId, out var t) ? t : null;

        public KaliteOzeti Kalite(SandikBilgisi s)
        {
            var gecerliOnay = onaylar[s.Id]
                .Where(o => SandikKaliteOnayKurali.GecerliMi(kayitAcik: true, o.KapanmaTarihi, s.DurumId, s.KapanmaTarihi))
                .OrderByDescending(o => o.OnayTarihi)
                .FirstOrDefault();
            // Aktif tanım başına en son geçerli kayıt (kısmi benzersiz indeks yüzünden normalde tek).
            var gecerliler = maddeler[s.Id]
                .Where(m => aktifIdler.Contains(m.MaddeTanimId) &&
                            SandikKaliteMaddeKurali.GecerliMi(kayitAcik: true, m.KapanmaTarihi, m.IsaretTarihi, s.DurumId,
                                s.KapanmaTarihi, SonAcilma(s.Id)))
                .GroupBy(m => m.MaddeTanimId)
                .Select(g => g.OrderByDescending(m => m.IsaretTarihi).First())
                .ToList();
            var uygun = gecerliler.Count(m => m.Sonuc == SandikKaliteMaddeSonucu.Uygun);
            var uygunsuzlar = gecerliler.Where(m => m.Sonuc == SandikKaliteMaddeSonucu.UygunDegil).ToList();
            return new KaliteOzeti(gecerliOnay, uygun, uygunsuzlar.Count,
                SandikKaliteDurumuKurali.Hesapla(s.DurumId, gecerliOnay != null, uygunsuzlar.Count), uygunsuzlar);
        }
    }

    private async Task<SandikVerisi> SandikVerisiAsync(List<int> idler, CancellationToken cancellationToken)
    {
        var sandiklar = await context.Sandiklar.AsNoTracking()
            .Where(s => idler.Contains(s.Id))
            .Select(s => new SandikBilgisi(s.Id, s.SandikNo, s.Ad, s.ProjeId, s.Proje.ProjeNo, s.Proje.Musteri,
                s.Proje.ProjeTipiId, s.DurumId, s.KapanmaTarihi))
            .ToDictionaryAsync(s => s.Id, cancellationToken);
        var aktifTanimlar = await context.KaliteKontrolMaddeTanimlari.AsNoTracking()
            .Where(t => t.AktifMi)
            .OrderBy(t => t.Sira).ThenBy(t => t.Id)
            .ToListAsync(cancellationToken);
        var maddeler = (await context.SandikKaliteKontrolMaddeleri.AsNoTracking()
                .Where(m => idler.Contains(m.SandikId) && m.KaldirmaTarihi == null)
                .Select(m => new MaddeKaydi(m.SandikId, m.MaddeTanimId, m.Sonuc, m.UygunsuzlukAciklamasi, m.KapanmaTarihi,
                    m.IsaretTarihi, m.IsaretleyenKullaniciId))
                .ToListAsync(cancellationToken))
            .ToLookup(m => m.SandikId);
        // "Açıldı" olayı hem sandık açıkken işaretlenen maddenin geçerliliğine hem "sonradan açıldı" işaretine girer.
        var sonAcilmalar = await context.SandikDurumOlaylari.AsNoTracking()
            .Where(o => o.Tur == SandikDurumOlayTuru.Acildi && o.SandikId.HasValue && idler.Contains(o.SandikId.Value))
            .GroupBy(o => o.SandikId!.Value)
            .Select(g => new { SandikId = g.Key, Tarih = g.Max(o => o.Tarih) })
            .ToDictionaryAsync(x => x.SandikId, x => x.Tarih, cancellationToken);
        var acikOnaylar = await context.SandikKaliteOnaylari.AsNoTracking()
            .Where(o => o.SandikId.HasValue && idler.Contains(o.SandikId.Value) && o.KaldirmaTarihi == null)
            .ToListAsync(cancellationToken);
        return new SandikVerisi(sandiklar, aktifTanimlar, maddeler, sonAcilmalar, acikOnaylar);
    }

    private async Task<Dictionary<int, string>> KullaniciAdlariAsync(IEnumerable<int?> idler, CancellationToken cancellationToken)
    {
        var liste = idler.Where(id => id is > 0).Select(id => id!.Value).Distinct().ToList();
        return liste.Count == 0
            ? new Dictionary<int, string>()
            : await context.Kullanicilar.AsNoTracking()
                .Where(k => liste.Contains(k.Id))
                .ToDictionaryAsync(k => k.Id, k => k.AdSoyad, cancellationToken);
    }

    // ── Rapor ────────────────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<byte[]> PdfOlusturAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam,
        CancellationToken cancellationToken) =>
        Pdf(await ModelAsync(kriter, kapsam, cancellationToken));

    public async Task<byte[]> ExcelOlusturAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam,
        CancellationToken cancellationToken) =>
        Excel(await ModelAsync(kriter, kapsam, cancellationToken));

    /// <summary>
    /// Raporun ortak içeriği: özet, üç liste (ekrandaki süzgeç ve sırayla; zaman eşitliğinde proje ve doğal sandık numarası
    /// sırası) ve rapordaki sandıkların geçerli Uygun değil maddeleri. Her bölüm en fazla
    /// <see cref="GunlukSandikTakibiKurali.RaporBolumSiniri"/> satırdır; aşılırsa bölüm notu yazılır.
    /// <para>
    /// Özet sayıları bölümlerin toplamlarıdır (ayrıca sayılmaz): okumalar arasında değişen veri özetle bölüm başlığındaki
    /// sayıyı ayırmaz. Uygunsuz maddeler de bölümlerin zenginleştirmesinde hesaplanan geçerli maddelerdir; sandık verisi
    /// ikinci kez okunmaz.
    /// </para>
    /// </summary>
    internal async Task<RaporModeli> ModelAsync(GunlukSandikKriteri kriter, ProjeGorunurlukKapsami kapsam,
        CancellationToken cancellationToken)
    {
        var sinir = GunlukSandikTakibiKurali.RaporBolumSiniri;
        (int, int) IlkSatirlar(int _) => (1, sinir);
        var kapananVerisi = await SayfaAsync(kriter, GunlukSandikListesi.Kapanan, kapsam, IlkSatirlar, cancellationToken);
        var onayAlanVerisi = await SayfaAsync(kriter, GunlukSandikListesi.OnayAlan, kapsam, IlkSatirlar, cancellationToken);
        var bekleyenVerisi = await SayfaAsync(kriter, GunlukSandikListesi.Bekleyen, kapsam, IlkSatirlar, cancellationToken);
        var (kapanan, onayAlan, bekleyen) = (kapananVerisi.Sonuc, onayAlanVerisi.Sonuc, bekleyenVerisi.Sonuc);
        var ozet = new GunlukSandikOzeti
        {
            Tarih = GunlukSandikTakibiKurali.GunAraligi(kriter.Gun, kriter.Gun).Baslangic,
            KapananSayisi = kapanan.TotalCount,
            OnayAlanSayisi = onayAlan.TotalCount,
            BekleyenSayisi = bekleyen.TotalCount,
            OlusturmaTarihi = TurkeyTime.Now
        };

        var kapananSatirlar = kapanan.Items
            .OrderByDescending(x => x.KapanisTarihi)
            .ThenBy(x => x.ProjeNo, StringComparer.Ordinal)
            .ThenBy(x => x.SandikNo, SandikNumarasiComparer.Instance)
            .ToList();
        var onayAlanSatirlar = onayAlan.Items
            .OrderByDescending(x => x.OnayTarihi)
            .ThenBy(x => x.ProjeNo, StringComparer.Ordinal)
            .ThenBy(x => x.SandikNo, SandikNumarasiComparer.Instance)
            .ToList();
        var bekleyenSatirlar = bekleyen.Items
            .OrderBy(x => x.KapanmaTarihi == null)
            .ThenBy(x => x.KapanmaTarihi)
            .ThenBy(x => x.ProjeNo, StringComparer.Ordinal)
            .ThenBy(x => x.SandikNo, SandikNumarasiComparer.Instance)
            .ToList();

        // Aynı sandık birden çok bölümde olabilir; maddeleri bir kez, ilk göründüğü bölümün okumasından yazılır.
        var uygunsuzMaddeler = kapananVerisi.Uygunsuzlar
            .Concat(onayAlanVerisi.Uygunsuzlar)
            .Concat(bekleyenVerisi.Uygunsuzlar)
            .DistinctBy(x => x.Key)
            .ToDictionary(x => x.Key, x => x.Value);
        var uygunsuzlar = UygunsuzSatirlari(
            kapananSatirlar.Concat(onayAlanSatirlar).Concat(bekleyenSatirlar).ToList(), uygunsuzMaddeler);

        var bolumler = new List<RaporBolumu>
        {
            new(KapananBolumu, KapananBasliklari,
                kapananSatirlar.Select((x, i) => new object?[]
                {
                    i + 1, x.ProjeNo, x.Musteri, x.SandikNo, x.KapanisTarihi, KapatanMetni(x),
                    x.KapanisKaynagi is { } k ? SandikDurumOlayKurali.KaynakEtiketi(k) : null, x.GunIcindeKapanmaSayisi,
                    x.SonradanAcildi ? "Evet" : "Hayır", SandikKaliteDurumuKurali.Etiket(x.KaliteDurumu), MaddeMetni(x),
                    OnaylayanMetni(x), x.OnayTarihi
                }).ToList(),
                kapanan.TotalCount, BolumNotu(kapanan.TotalCount, "Seçilen gün kapanan sandık yok.")),
            new(OnayAlanBolumu, OnayAlanBasliklari,
                onayAlanSatirlar.Select((x, i) => new object?[]
                {
                    i + 1, x.ProjeNo, x.Musteri, x.SandikNo, x.OnayTarihi, OnaylayanMetni(x),
                    x.OnayKaydiDurumu is { } d ? SandikKaliteDurumuKurali.OnayKaydiEtiketi(d) : null,
                    SandikKaliteDurumuKurali.Etiket(x.KaliteDurumu), MaddeMetni(x), x.KapanisTarihi
                }).ToList(),
                onayAlan.TotalCount, BolumNotu(onayAlan.TotalCount, "Seçilen gün kalite onayı alan sandık yok.")),
            new(BekleyenBolumu, BekleyenBasliklari,
                bekleyenSatirlar.Select((x, i) => new object?[]
                {
                    i + 1, x.ProjeNo, x.Musteri, x.SandikNo, x.KapanmaTarihi, KapatanMetni(x),
                    SandikKaliteDurumuKurali.Etiket(x.KaliteDurumu), MaddeMetni(x),
                    GunlukSandikTakibiKurali.BeklemeMetni(x.BeklemeDakikasi)
                }).ToList(),
                bekleyen.TotalCount, BolumNotu(bekleyen.TotalCount, "Şu an kalite onayı bekleyen sandık yok.")),
            new(UygunsuzBolumu, UygunsuzBasliklari, uygunsuzlar.Satirlar, uygunsuzlar.Toplam,
                UygunsuzBolumNotu(uygunsuzlar.Toplam))
        };

        var kapsamMetni = kriter.ProjeId is { } projeId
            ? await context.Projeler.AsNoTracking()
                .Where(p => p.Id == projeId)
                .Select(p => "Proje: " + p.ProjeNo + " – " + p.Musteri.Trim())
                .FirstOrDefaultAsync(cancellationToken) ?? "Proje: ?"
            : "Proje: görebildiğiniz bütün projeler";
        return new RaporModeli(ozet.Tarih, kapsamMetni, ozet.OlusturmaTarihi, ozet, bolumler);
    }

    /// <summary>
    /// Rapordaki sandıkların geçerli Uygun değil aktif maddeleri: sandıklar bölüm sırasıyla (her sandık bir kez), madde
    /// tanım sırasıyla. En fazla <see cref="GunlukSandikTakibiKurali.RaporBolumSiniri"/> satır yazılır. Maddeler bölümlerin
    /// zenginleştirmesinden gelir (<see cref="SayfaVerisi.Uygunsuzlar"/>).
    /// </summary>
    private static (List<object?[]> Satirlar, int Toplam) UygunsuzSatirlari(List<GunlukSandikSatiri> sandiklar,
        IReadOnlyDictionary<int, IReadOnlyList<UygunsuzMadde>> maddeler)
    {
        var kayitlar = sandiklar
            .DistinctBy(x => x.SandikId)
            .SelectMany(x => maddeler.TryGetValue(x.SandikId, out var m)
                ? m.Select(madde => (Sandik: x, Madde: madde))
                : [])
            .ToList();
        var satirlar = kayitlar
            .Take(GunlukSandikTakibiKurali.RaporBolumSiniri)
            .Select((k, i) => new object?[]
            {
                i + 1, k.Sandik.ProjeNo, k.Sandik.SandikNo, k.Madde.Baslik, k.Madde.Aciklama,
                k.Madde.IsaretleyenAdi ?? GunlukSandikTakibiKurali.SistemKullanicisi, k.Madde.IsaretTarihi
            })
            .ToList();
        return (satirlar, kayitlar.Count);
    }

    /// <summary>
    /// Raporda kapatan: kapanış olayı varken adı bulunamayan (kullanıcısız ya da silinmiş) kullanıcı
    /// <see cref="GunlukSandikTakibiKurali.SistemKullanicisi"/> olur; olay yoksa boş kalır. Ekran aynı durumda boş alır.
    /// </summary>
    private static string? KapatanMetni(GunlukSandikSatiri x) =>
        x.KapanisTarihi is null ? null : x.KapatanAdi ?? GunlukSandikTakibiKurali.SistemKullanicisi;

    /// <summary>Raporda onaylayan: <see cref="KapatanMetni"/> ile aynı ayrım (onay kaydı var mı).</summary>
    private static string? OnaylayanMetni(GunlukSandikSatiri x) =>
        x.OnayTarihi is null ? null : x.OnaylayanAdi ?? GunlukSandikTakibiKurali.SistemKullanicisi;

    private static string MaddeMetni(GunlukSandikSatiri x) =>
        x.UygunsuzSayisi > 0
            ? $"{x.UygunSayisi}/{x.ToplamMadde} uygun · {x.UygunsuzSayisi} uygun değil"
            : $"{x.UygunSayisi}/{x.ToplamMadde} uygun";

    /// <summary>Sınırı aşan liste bölümünün önerisi: bölümün ekranda sayfalı karşılığı vardır.</summary>
    internal const string ListeAsimMetni = "ekrandaki listeyi kullanın ya da proje seçin.";

    /// <summary>Sınırı aşan Uygunsuz Maddeler bölümünün önerisi: ekranda uygunsuz madde listesi yoktur.</summary>
    internal const string UygunsuzAsimMetni = "proje seçerek raporu daraltın.";

    /// <summary>
    /// Boş bölümde bilgi, sınırı aşan bölümde "ilk N satır" notu ve bölüme uygun öneri (<paramref name="asimMetni"/>);
    /// diğerlerinde not yok.
    /// </summary>
    internal static string? BolumNotu(int toplam, string bosMetni, string asimMetni = ListeAsimMetni) =>
        toplam == 0
            ? bosMetni
            : toplam > GunlukSandikTakibiKurali.RaporBolumSiniri
                ? $"{toplam.ToString("N0", Tr)} satırdan ilk {GunlukSandikTakibiKurali.RaporBolumSiniri.ToString("N0", Tr)} tanesi yazıldı; {asimMetni}"
                : null;

    /// <summary>
    /// Uygunsuz Maddeler bölümünün notu: ekranda uygunsuz madde listesi olmadığı için sınır aşımında yalnız raporu proje
    /// seçerek daraltmak önerilir.
    /// </summary>
    internal static string? UygunsuzBolumNotu(int toplam) =>
        BolumNotu(toplam, "Rapordaki sandıklarda uygun olmayan kontrol maddesi yok.", UygunsuzAsimMetni);

    private static string Hucre(object? deger) => deger switch
    {
        null => "-",
        DateTime t => t.ToString("dd.MM.yyyy HH:mm", Tr),
        int n => n.ToString(Tr),
        string s => RaporBicimleri.RaporMetni(s),
        _ => Convert.ToString(deger, Tr) ?? "-"
    };

    private static string OzetMetni(GunlukSandikOzeti o) =>
        $"Kapanan: {o.KapananSayisi} · Kalite onayı alan: {o.OnayAlanSayisi} · Şu an onay bekleyen: {o.BekleyenSayisi}";

    internal static byte[] Excel(RaporModeli model)
    {
        using var workbook = new XLWorkbook();
        OzetSayfasi(workbook, model);
        foreach (var bolum in model.Bolumler)
            BolumSayfasi(workbook, model, bolum);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void BilgiSatirlari(IXLWorksheet ws, RaporModeli model, string altBaslik, int sonSutun, string? not)
    {
        ws.Cell(1, 1).Value = $"{Baslik} – {altBaslik}";
        RaporExcelStilleri.StyleExcelTitle(ws, sonSutun);
        ws.Cell(2, 1).Value = $"Gün: {model.Gun.ToString("dd.MM.yyyy", Tr)} · {model.Kapsam}";
        ws.Cell(3, 1).Value = $"Rapor tarihi: {model.OlusturmaTarihi.ToString("dd.MM.yyyy HH:mm", Tr)}";
        RaporExcelStilleri.StyleExcelInfoRows(ws, sonSutun);
        if (not is not null)
            RaporExcelStilleri.SetNotSatiri(ws, 4, sonSutun, not);
    }

    private static void OzetSayfasi(XLWorkbook workbook, RaporModeli model)
    {
        const int baslikSatiri = 6;
        var ws = workbook.Worksheets.Add("Özet");
        BilgiSatirlari(ws, model, "Özet", 2,
            "Kapanan ve onay alan seçilen güne aittir; bekleyen raporun alındığı anı gösterir.");
        ws.Cell(baslikSatiri, 1).Value = "Gösterge";
        ws.Cell(baslikSatiri, 2).Value = "Sandık";
        RaporExcelStilleri.StyleExcelHeader(ws, baslikSatiri, 2);
        object[][] satirlar =
        [
            ["Kapanan", model.Ozet.KapananSayisi],
            ["Kalite onayı alan", model.Ozet.OnayAlanSayisi],
            ["Şu an kalite onayı bekleyen", model.Ozet.BekleyenSayisi]
        ];
        var satir = baslikSatiri + 1;
        foreach (var s in satirlar)
        {
            ws.Cell(satir, 1).Value = (string)s[0];
            ws.Cell(satir, 2).SetValue((int)s[1]);
            satir++;
        }
        RaporExcelStilleri.FinalizeExcelWorksheet(ws, baslikSatiri, satir - 1, 2);
    }

    private static void BolumSayfasi(XLWorkbook workbook, RaporModeli model, RaporBolumu bolum)
    {
        const int baslikSatiri = 6;
        // Excel sayfa adı en fazla 31 karakterdir; parantezli ek ("şu an") sayfa adına girmez.
        var sayfaAdi = bolum.Baslik.Split(" (")[0];
        var ws = workbook.Worksheets.Add(sayfaAdi.Length > 31 ? sayfaAdi[..31] : sayfaAdi);
        var sonSutun = bolum.Basliklar.Length;
        BilgiSatirlari(ws, model, bolum.Baslik, sonSutun, bolum.Not);
        for (var i = 0; i < sonSutun; i++)
            ws.Cell(baslikSatiri, i + 1).Value = bolum.Basliklar[i];
        RaporExcelStilleri.StyleExcelHeader(ws, baslikSatiri, sonSutun);

        var satir = baslikSatiri + 1;
        foreach (var degerler in bolum.Satirlar)
        {
            for (var i = 0; i < degerler.Length; i++)
            {
                var hucre = ws.Cell(satir, i + 1);
                switch (degerler[i])
                {
                    case null: break;
                    case int n: hucre.SetValue(n); break;
                    case DateTime t:
                        hucre.SetValue(t);
                        hucre.Style.DateFormat.Format = "dd.MM.yyyy HH:mm";
                        break;
                    default: hucre.SetValue(Convert.ToString(degerler[i], Tr)); break;
                }
            }
            if ((satir - baslikSatiri) % 2 == 0)
                ws.Range(satir, 1, satir, sonSutun).Style.Fill.BackgroundColor = XLColor.FromHtml(AltRowBg);
            satir++;
        }
        var sonSatir = satir - 1;
        if (sonSatir > baslikSatiri)
            ws.Range(baslikSatiri, 1, sonSatir, sonSutun).SetAutoFilter();
        RaporExcelStilleri.FinalizeExcelWorksheet(ws, baslikSatiri, sonSatir, sonSutun);
    }

    internal static byte[] Pdf(RaporModeli model)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var gun = model.Gun.ToString("dd.MM.yyyy", Tr);
        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(8));

                page.Header().Column(headerCol =>
                {
                    headerCol.Item().Background(HeaderBg).Padding(12).Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text("3K").Bold().FontSize(22).FontColor(HeaderText);
                            col.Item().Text("All Processes. One Flow.").FontSize(7).FontColor(Colors.Grey.Lighten3).Italic();
                        });
                        row.RelativeItem(2).AlignCenter().Column(col =>
                        {
                            col.Item().Text(Baslik).Bold().FontSize(16).FontColor(HeaderText);
                            col.Item().Text("3K Sevkiyat Yönetim Sistemi - Kapanan, Kalite Onayı Alan ve Bekleyen Sandıklar")
                                .FontSize(7).FontColor(Colors.Grey.Lighten3);
                        });
                        row.RelativeItem().AlignRight().Column(col =>
                        {
                            col.Item().Text($"Rapor Tarihi: {model.OlusturmaTarihi.ToString("dd.MM.yyyy HH:mm", Tr)}")
                                .FontSize(8).FontColor(Colors.Grey.Lighten3);
                        });
                    });
                    headerCol.Item().PaddingTop(10).PaddingBottom(5).Row(row =>
                    {
                        row.RelativeItem().Border(1).BorderColor(TableBorderColor).Padding(8).Column(col =>
                        {
                            col.Item().Text("GÜN").Bold().FontSize(7).FontColor(Colors.Blue.Darken1);
                            col.Item().PaddingTop(3).Text(gun).Bold().FontSize(13);
                            col.Item().Text(model.Kapsam).FontSize(8);
                        });
                        row.ConstantItem(10);
                        row.RelativeItem(2).Border(1).BorderColor(TableBorderColor).Padding(8).Column(col =>
                        {
                            col.Item().Text("ÖZET").Bold().FontSize(7).FontColor(Colors.Blue.Darken1);
                            col.Item().PaddingTop(3).Text(OzetMetni(model.Ozet)).Bold().FontSize(11);
                            col.Item().Text("Bekleyen sayısı raporun alındığı anı gösterir.").FontSize(8);
                        });
                    });
                    headerCol.Item().PaddingTop(5).LineHorizontal(1).LineColor(TableBorderColor);
                });

                page.Content().PaddingVertical(8).Column(content =>
                {
                    for (var b = 0; b < model.Bolumler.Count; b++)
                    {
                        var bolum = model.Bolumler[b];
                        if (b > 0)
                            content.Item().PaddingTop(12);
                        content.Item().PaddingBottom(4).Text($"{b + 1}. {bolum.Baslik} ({bolum.Toplam})").Bold().FontSize(11)
                            .FontColor(Colors.Blue.Darken3);
                        if (bolum.Not is not null)
                            content.Item().PaddingBottom(4).Text(bolum.Not).FontSize(8).Italic().FontColor(Colors.Grey.Darken2);
                        if (bolum.Satirlar.Count == 0)
                            continue;
                        content.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                foreach (var baslik in bolum.Basliklar)
                                {
                                    if (baslik == "#")
                                        columns.ConstantColumn(26);
                                    else if (baslik is "Uygunsuzluk Açıklaması" or "Kontrol Maddesi" or "Müşteri" or "Maddeler")
                                        columns.RelativeColumn(1.6f);
                                    else
                                        columns.RelativeColumn();
                                }
                            });
                            table.Header(header =>
                            {
                                foreach (var baslik in bolum.Basliklar)
                                    HeaderCell(header.Cell(), baslik);
                            });
                            for (var i = 0; i < bolum.Satirlar.Count; i++)
                            {
                                var bg = i % 2 == 1 ? AltRowBg : "#FFFFFF";
                                var degerler = bolum.Satirlar[i];
                                for (var c = 0; c < degerler.Length; c++)
                                    DataCell(table.Cell(), bg, Hucre(degerler[c]), bold: bolum.Basliklar[c] == "Sandık No");
                            }
                        });
                    }
                });

                page.Footer().Row(footer =>
                {
                    footer.RelativeItem().Text($"3K Ambalaj - {Baslik} | Gün: {gun}").FontSize(7).FontColor(Colors.Grey.Medium);
                    footer.RelativeItem().AlignRight().Text(x =>
                    {
                        x.Span("Sayfa ").FontSize(7).FontColor(Colors.Grey.Medium);
                        x.CurrentPageNumber().FontSize(7).FontColor(Colors.Grey.Medium);
                        x.Span(" / ").FontSize(7).FontColor(Colors.Grey.Medium);
                        x.TotalPages().FontSize(7).FontColor(Colors.Grey.Medium);
                    });
                });
            });
        });

        using var pdfStream = new MemoryStream();
        document.GeneratePdf(pdfStream);
        return pdfStream.ToArray();
    }

    private static void HeaderCell(IContainer c, string text) =>
        c.Border(0.5f).BorderColor(HeaderBg).Background(HeaderBg).Padding(4).Text(text).Bold().FontSize(7).FontColor(HeaderText);

    private static void DataCell(IContainer c, string bg, string text, bool bold = false)
    {
        var cell = c.Background(bg).Border(0.5f).BorderColor(TableBorderColor).Padding(3);
        if (bold)
            cell.Text(text).FontSize(7).Bold();
        else
            cell.Text(text).FontSize(7);
    }
}
