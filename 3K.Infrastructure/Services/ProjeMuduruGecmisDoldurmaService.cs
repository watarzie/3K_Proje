using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Services.Cekiler;

namespace _3K.Infrastructure.Services;

/// <summary>
/// Müdürü olmayan geçmiş projelere proje müdürü doldurma (Madde 2 Faz 4, Y-20).
/// <para>
/// <b>Kapsam.</b> Normal projede ad sırasıyla ana çeki dosyasından, en yeni revizyon dosyasından, sonra projede kayıtlı ham
/// ad izinden okunur; geçerli ad veren ilk kaynak belirleyicidir ve ad çeki yüklemesiyle aynı kuralla
/// (<see cref="ProjeMuduruEslesmeKurali"/>: hatırlanan yazılış, sonra tek <c>AdSoyad</c> eşleşmesi) kullanıcıya eşlenir;
/// eşleşmeyen ya da birden çok kullanıcıya inen ad sonraki kaynağa geçmez (yanlış kişiye atamaktansa elle atamaya kalır).
/// Kullanıcı oluşturulmaz. Saha projesi dosyadan okunmaz: tek kaynak normal projesinin müdürünü devralır (S-28; kaynağın
/// müdürü yoksa ve bu planda da atanmıyorsa atlanır). Kaynak kümesi sahanın çeki satırlarının Normal projelere ait kök
/// satırlarının projeleridir (yedek ya da başka tipteki kök sayılmaz; geri alınmış aktarım sayılmaz). Yedek proje kapsam
/// dışıdır: yedek çeki şablonunda müdür etiketi yoktur ve yedek yüklemesi müdür atamaz (S-28).
/// </para>
/// <para>
/// <b>Dosya güvenliği.</b> Yol kullanıcıdan alınmaz; veritabanındaki yol <c>Uploads/&lt;projeId&gt;</c> altında var olan
/// normal bir dosya olmalıdır (<see cref="RevizyonDosyaDeposu.ProjeKlasorundekiYol"/>), dosya en fazla 20 MB okunur, arşiv
/// okumadan önce <see cref="OpenXmlArsivDogrulayici"/> ile denetlenir. Satırda yalnız durum döner; yol ya da hata
/// ayrıntısı dönmez, log'a da yol yazılmaz.
/// </para>
/// <para>
/// <b>Süre ve önbellek.</b> Tarama aday kümenin tamamını değerlendirir (özet ve plan özeti için); dosyalar sırayla, yalnız
/// müdür alanı akışla okunarak açılır (<see cref="CekiProjeMuduruAkisOkuyucu"/>). Taranan plan kullanıcı başına
/// <see cref="OnbellekSuresi"/> önbellekte tutulur: sayfa ve durum süzgeci değişimi dosya açmaz. Uygulama, önbellekteki
/// plan aynı özetle duruyorsa bütün kümeyi yeniden taramaz; yalnız işlenecek ilk N projeyi (ve tek kaynaklı sahaların
/// kaynaklarını) güncel veritabanı ve dosyadan yeniden değerlendirir ve plandaki anahtarlarla karşılaştırır. Önbellek
/// yoksa (yeniden başlatma, süre doldu, başka plan) tam yeniden tarama yapılır. Başarılı uygulamadan sonra önbellek düşer;
/// reddedilen (409) uygulama planı silmez. Tarama
/// ve uygulama süreç genelinde tek çalışır (<see cref="ProjeMuduruGecmisDoldurmaKilidi"/>).
/// </para>
/// <para>
/// <b>Yazma.</b> Önizleme veri değiştirmez. Uygulamada plan özeti tutmazsa hiçbir şey yazılmadan 409 döner. Proje bağları
/// ve hareket kayıtları tek transaction'da yazılır (önce Normal, sonra Saha projeleri); bağ yalnız müdür hâlâ boşsa ve
/// kullanıcı hâlâ varsa koşullu UPDATE ile kurulur (arada elle atanan projeye dokunulmaz, hareket yazılmaz; kaynağı bu
/// çağrıda bağ alamayan saha da o çağrıda atlanır). Sevk edilmiş projeye de bağ kurulur: <c>ProjectLockInterceptor</c>
/// yalnız <c>ProjeMuduruKullaniciId</c>/<c>UpdatedDate</c>/<c>UpdatedBy</c> değişen proje kaydını kilit dışı sayar (elle
/// atama ve çeki yüklemesi bu yoldan geçer). Koşullu UPDATE aynı üç alanı yazar, bu yüzden sonuç izleyici yoluyla aynıdır;
/// tercih edilme nedeni "hâlâ boşsa" koşulunun okuma ile yazma arasında boşluk bırakmadan tek ifadede denetlenmesi ve 200
/// projenin belleğe yüklenmemesidir. Hatırlanan yazılışlar ve başka hiçbir alan değişmez.
/// </para>
/// <para>
/// <b>Ham ad izi.</b> Ham ad izi (<c>Projeler.ProjeMuduru</c>) boş olan Normal projeye dosyadan (ana çeki ya da revizyon)
/// okunan geçerli ad iz olarak yazılır ki sonraki elle atama bu yazılışı kullanıcıya hatırlatabilsin: bu çağrıda bağ alan
/// atanacak satırlar ile eşleşmeyen (<see cref="ProjeMuduruDoldurmaDurumu.KullaniciBulunamadi"/>) ve birden çok kullanıcıya
/// inen (<see cref="ProjeMuduruDoldurmaDurumu.BirdenCokKullanici"/>) satırların hepsi. Yazım koşulludur (iz hâlâ boşsa;
/// arada yazılan iz ezilmez), bağla aynı transaction'dadır, hareket yazmaz ve sonuç sayılarına girmez. Plan özetini
/// değiştirmez: dosya kaynağı ham ad izinden önce okunduğu için izi yazılan satırın durumu sonraki taramada aynı kalır. Saha
/// satırında okunan ad kaynağındır, saha projesine yazılmaz.
/// </para>
/// </summary>
internal sealed class ProjeMuduruGecmisDoldurmaService : IProjeMuduruGecmisDoldurmaService
{
    /// <summary>Okunan en büyük çeki dosyası (yükleme ve revizyon arşivi sınırıyla aynı).</summary>
    internal const long EnFazlaDosyaBoyutu = 20L * 1024 * 1024;

    /// <summary>Taranan planın kullanıcı başına önbellekte kaldığı süre.</summary>
    internal static readonly TimeSpan OnbellekSuresi = TimeSpan.FromMinutes(10);

    /// <summary>Özet log satırında en fazla yazılan proje kimliği sayısı.</summary>
    private const int LogProjeSiniri = 20;

    private const string RevizyonKlasoru = "Revizyonlar";

    private readonly AppDbContext context;
    private readonly IUnitOfWork unitOfWork;
    private readonly IProjeMuduruService projeMuduruService;
    private readonly IMemoryCache onbellek;
    private readonly ProjeMuduruGecmisDoldurmaKilidi kilit;
    private readonly ILogger<ProjeMuduruGecmisDoldurmaService> logger;
    private readonly string uploadsKoku;

    public ProjeMuduruGecmisDoldurmaService(
        AppDbContext context,
        IUnitOfWork unitOfWork,
        IProjeMuduruService projeMuduruService,
        IMemoryCache onbellek,
        ProjeMuduruGecmisDoldurmaKilidi kilit,
        ILogger<ProjeMuduruGecmisDoldurmaService> logger)
        : this(context, unitOfWork, projeMuduruService, onbellek, kilit, logger,
            Path.Combine(Directory.GetCurrentDirectory(), "Uploads"))
    {
    }

    /// <summary>Testler Uploads kökünü geçici klasöre yönlendirir; DI yalnız public kurucuyu kullanır.</summary>
    internal ProjeMuduruGecmisDoldurmaService(
        AppDbContext context,
        IUnitOfWork unitOfWork,
        IProjeMuduruService projeMuduruService,
        IMemoryCache onbellek,
        ProjeMuduruGecmisDoldurmaKilidi kilit,
        ILogger<ProjeMuduruGecmisDoldurmaService> logger,
        string uploadsKoku)
    {
        this.context = context;
        this.unitOfWork = unitOfWork;
        this.projeMuduruService = projeMuduruService;
        this.onbellek = onbellek;
        this.kilit = kilit;
        this.logger = logger;
        this.uploadsKoku = Path.GetFullPath(uploadsKoku);
    }

    /// <summary>Bu örneğin açtığı dosya sayısı (testler önbellek yolunun dosya açmadığını bununla doğrular).</summary>
    internal int OkunanDosyaSayisi { get; private set; }

    public ProjeMuduruDoldurmaOnizlemesi? OnbellektenOnizle(
        int kullaniciId, int? sayfa, int? boyut, ProjeMuduruDoldurmaDurumu? durum) =>
        onbellek.TryGetValue(OnbellekAnahtari(kullaniciId), out Plan? plan) && plan is not null
            ? OnizlemeKur(plan, sayfa, boyut, durum)
            : null;

    public async Task<ProjeMuduruDoldurmaOnizlemesi> OnizleAsync(
        int kullaniciId, int? sayfa, int? boyut, ProjeMuduruDoldurmaDurumu? durum, CancellationToken cancellationToken)
    {
        if (!await kilit.AlAsync())
            throw IsKuraliException.Cakisma(ProjeMuduruGecmisDoldurmaKurali.CalisiyorMesaji);
        try
        {
            var plan = await PlanKurAsync(null, cancellationToken);
            onbellek.Set(OnbellekAnahtari(kullaniciId), plan, OnbellekSuresi);
            return OnizlemeKur(plan, sayfa, boyut, durum);
        }
        finally
        {
            kilit.Birak();
        }
    }

    public async Task<ProjeMuduruDoldurmaSonucu> UygulaAsync(
        string planOzeti, int enFazlaProje, int aktorKullaniciId, CancellationToken cancellationToken)
    {
        // Validator ile aynı sınır; servis doğrudan çağrılsa da 200'ü aşan çağrı yapılmaz.
        if (enFazlaProje is < 1 or > ProjeMuduruGecmisDoldurmaKurali.EnFazlaProje)
            throw new IsKuraliException(ProjeMuduruGecmisDoldurmaKurali.EnFazlaProjeMesaji);

        if (!await kilit.AlAsync())
            throw IsKuraliException.Cakisma(ProjeMuduruGecmisDoldurmaKurali.CalisiyorMesaji);
        try
        {
            var anahtar = OnbellekAnahtari(aktorKullaniciId);
            onbellek.TryGetValue(anahtar, out Plan? onbellektekiPlan);

            var istenenOzet = planOzeti?.Trim();
            var (islenecekler, planAtanacak, hamAdIzleri) = onbellektekiPlan is not null &&
                                               string.Equals(onbellektekiPlan.Ozet, istenenOzet, StringComparison.OrdinalIgnoreCase)
                ? await OnbellektenIslenecekleriAsync(onbellektekiPlan, enFazlaProje, cancellationToken)
                : await TaramadanIslenecekleriAsync(istenenOzet, enFazlaProje, cancellationToken);

            var sonuc = await YazAsync(islenecekler, planAtanacak, hamAdIzleri, aktorKullaniciId, cancellationToken);

            // Plan yalnız başarılı uygulamadan sonra eskir; sonraki önizleme yeniden tarar. Ret (409) planı silmez: sayfa ve
            // süzgeç değişimi dosya açmadan önbellekten dönmeye devam eder, bayat plan da bir şey yazdıramaz (işlenecek ilk N
            // proje her uygulamada güncel veriden yeniden denetlenir); kullanıcı "yenile" ile yeniden tarar.
            onbellek.Remove(anahtar);
            return sonuc;
        }
        finally
        {
            kilit.Birak();
        }
    }

    private static string OnbellekAnahtari(int kullaniciId) =>
        $"ProjeMuduruGecmisDoldurma:{kullaniciId.ToString(CultureInfo.InvariantCulture)}";

    private static ProjeMuduruDoldurmaOnizlemesi OnizlemeKur(
        Plan plan, int? sayfa, int? boyut, ProjeMuduruDoldurmaDurumu? durum)
    {
        var satirlar = plan.Satirlar.Select(s => s.Satir).ToList();
        var suzulen = durum is { } d ? satirlar.Where(s => s.Durum == d).ToList() : satirlar;

        // Satırlar veritabanından değil dosyalardan hesaplanır; sayfa hesaplanan (önbellekteki) listeden kesilir.
        var sayfaBoyutu = SayfaKurali.Boyut(boyut);
        var gecerliSayfa = SayfaKurali.Sayfa(sayfa, sayfaBoyutu, suzulen.Count);

        return new ProjeMuduruDoldurmaOnizlemesi
        {
            Ozet = new ProjeMuduruDoldurmaOzeti
            {
                ToplamProje = satirlar.Count,
                Atanacak = Say(satirlar, ProjeMuduruDoldurmaDurumu.Atanacak),
                ZatenAtanmis = Say(satirlar, ProjeMuduruDoldurmaDurumu.ZatenAtanmis),
                DosyaYok = Say(satirlar, ProjeMuduruDoldurmaDurumu.DosyaYok),
                SatirYok = Say(satirlar, ProjeMuduruDoldurmaDurumu.SatirYok),
                Okunamadi = Say(satirlar, ProjeMuduruDoldurmaDurumu.Okunamadi),
                SahaKaynagiYok = Say(satirlar, ProjeMuduruDoldurmaDurumu.SahaKaynagiYok),
                KullaniciBulunamadi = Say(satirlar, ProjeMuduruDoldurmaDurumu.KullaniciBulunamadi),
                BirdenCokKullanici = Say(satirlar, ProjeMuduruDoldurmaDurumu.BirdenCokKullanici)
            },
            PlanOzeti = plan.Ozet,
            Satirlar = new SayfaliSonuc<ProjeMuduruDoldurmaSatiri>
            {
                Items = suzulen.Skip(SayfaKurali.Atlanan(gecerliSayfa, sayfaBoyutu)).Take(sayfaBoyutu).ToList(),
                PageNumber = gecerliSayfa,
                PageSize = sayfaBoyutu,
                TotalCount = suzulen.Count
            }
        };
    }

    /// <summary>
    /// Önbellekteki plan aynı özetle duruyor: yalnız işlenecek ilk N proje güncel veritabanı ve dosyadan yeniden
    /// değerlendirilir. Biri artık atanacak değilse ya da eşleştiği kullanıcı plandakinden farklıysa hiçbir şey yazılmadan 409.
    /// İlk N dışındaki projeler bu çağrıda yazılmaz; sonraki önizleme onları yeniden tarar.
    /// </summary>
    private async Task<(IReadOnlyList<PlanSatiri> Islenecekler, int PlanAtanacak, IReadOnlyList<PlanSatiri> HamAdIzleri)> OnbellektenIslenecekleriAsync(
        Plan plan, int enFazlaProje, CancellationToken cancellationToken)
    {
        var atanacaklar = plan.Atanacaklar();
        var secilen = atanacaklar.Take(enFazlaProje).ToList();
        var guncel = (await PlanKurAsync(secilen.Select(s => s.Satir.ProjeId).ToHashSet(), cancellationToken))
            .Satirlar.ToDictionary(s => s.Satir.ProjeId);

        var islenecekler = new List<PlanSatiri>(secilen.Count);
        foreach (var satir in secilen)
        {
            if (!guncel.TryGetValue(satir.Satir.ProjeId, out var yeni) ||
                yeni.Satir.Durum != ProjeMuduruDoldurmaDurumu.Atanacak ||
                yeni.Satir.KullaniciId != satir.Satir.KullaniciId)
                throw IsKuraliException.Cakisma(ProjeMuduruGecmisDoldurmaKurali.OnizlemeGuncelDegilMesaji);
            islenecekler.Add(yeni);
        }

        return (islenecekler, atanacaklar.Count, plan.HamAdIzleri());
    }

    /// <summary>Önbellek yok ya da başka plan: bütün küme yeniden taranır ve özet karşılaştırılır.</summary>
    private async Task<(IReadOnlyList<PlanSatiri> Islenecekler, int PlanAtanacak, IReadOnlyList<PlanSatiri> HamAdIzleri)> TaramadanIslenecekleriAsync(
        string? istenenOzet, int enFazlaProje, CancellationToken cancellationToken)
    {
        var plan = await PlanKurAsync(null, cancellationToken);
        if (!string.Equals(plan.Ozet, istenenOzet, StringComparison.OrdinalIgnoreCase))
            throw IsKuraliException.Cakisma(ProjeMuduruGecmisDoldurmaKurali.OnizlemeGuncelDegilMesaji);

        var atanacaklar = plan.Atanacaklar();
        return (atanacaklar.Take(enFazlaProje).ToList(), atanacaklar.Count, plan.HamAdIzleri());
    }

    private async Task<ProjeMuduruDoldurmaSonucu> YazAsync(
        IReadOnlyList<PlanSatiri> islenecekler, int planAtanacak, IReadOnlyList<PlanSatiri> hamAdIzleri,
        int aktorKullaniciId, CancellationToken cancellationToken)
    {
        // Önce Normal projeler: saha bağı kaynağının bu çağrıdaki sonucuna bakar.
        var sirali = islenecekler
            .OrderBy(s => s.Satir.ProjeTipiId == (int)ProjeTipi.Saha ? 1 : 0)
            .ThenBy(s => s.Satir.ProjeId)
            .ToList();

        // Proje bağları ve hareketler tek transaction'da; bağ yalnız müdür hâlâ boşsa ve kullanıcı hâlâ varsa kurulur.
        var guncelleyen = aktorKullaniciId.ToString(CultureInfo.InvariantCulture);
        var islenenIdler = sirali.Select(s => s.Satir.ProjeId).ToHashSet();
        var (guncellenen, atlananSaha) = await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            var baglanan = new HashSet<int>();
            var atlanan = 0;
            var simdi = TurkeyTime.Now;
            var hamAdlar = new Dictionary<int, string>();
            foreach (var satir in sirali)
            {
                if (satir.Satir.KullaniciId is not int kullaniciId)
                    continue;

                // Kaynağı bu çağrıda işlenip bağ alamayan (arada başka yoldan atanan) saha atlanır: kaynağın yeni müdürü
                // plandakinden farklı olabilir; sonraki önizleme sahayı kaynağın güncel müdüründen değerlendirir.
                if (satir.KaynakProjeId is int kaynakId && islenenIdler.Contains(kaynakId) && !baglanan.Contains(kaynakId))
                {
                    atlanan++;
                    continue;
                }

                var projeId = satir.Satir.ProjeId;
                var etkilenen = await context.Projeler
                    .Where(p => p.Id == projeId && p.ProjeMuduruKullaniciId == null &&
                                context.Kullanicilar.Any(k => k.Id == kullaniciId))
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.ProjeMuduruKullaniciId, (int?)kullaniciId)
                        .SetProperty(p => p.UpdatedDate, (DateTime?)simdi)
                        .SetProperty(p => p.UpdatedBy, guncelleyen), token);
                if (etkilenen == 0)
                    continue;

                baglanan.Add(projeId);
                context.HareketGecmisleri.Add(ProjeMuduruHareketi.Atandi(
                    new Proje { Id = projeId, ProjeNo = satir.Satir.ProjeNo },
                    kullaniciId,
                    satir.Satir.KullaniciAdSoyad!,
                    eskiAdSoyad: null,
                    aktorKullaniciId,
                    $"geçmiş doldurma ({KaynakMetni(satir.Satir.Kaynak)})"));

                if (satir.YazilacakHamAd is { } hamAd)
                    hamAdlar.TryAdd(projeId, hamAd);
            }

            // Eşleşmeyen ya da birden çok kullanıcıya inen adlar: bağ yok, yalnız boş ham ad izi (sonraki elle atama için).
            foreach (var satir in hamAdIzleri)
                hamAdlar.TryAdd(satir.Satir.ProjeId, satir.YazilacakHamAd!);

            await HamAdlariYazAsync(hamAdlar, simdi, guncelleyen, token);
            await unitOfWork.SaveChangesAsync(token);
            return (baglanan.Count, atlanan);
        }, cancellationToken);

        return new ProjeMuduruDoldurmaSonucu
        {
            GuncellenenProje = guncellenen,
            // Bu çağrıya alınmayanlar ve kaynağı bağ alamadığı için atlanan sahalar; arada başka yoldan atanan proje kalan
            // değildir (önizlemede zaten atanmış görünür).
            KalanAtanacak = planAtanacak - islenecekler.Count + atlananSaha
        };
    }

    /// <summary>
    /// Ham ad izlerini tek küme güncellemesiyle yazar: eşleşmeyen adların izi çağrı sınırına bağlı değildir, bütün planı
    /// kapsayabilir; satır başına komut transaction'ı uzatırdı.
    /// İz yalnız hâlâ boşsa yazılır (okuma ile yazma arasında yazılan iz ezilmez; koşul <c>string.IsNullOrWhiteSpace</c>'in
    /// Npgsql karşılığıdır). Sevk edilmiş projede de yazılır: iz, müdür bağı gibi kilit dışı müdür bilgisidir ve çeki
    /// yüklemesinde yazılan izle aynı biçimdedir.
    /// </summary>
    private Task<int> HamAdlariYazAsync(
        IReadOnlyDictionary<int, string> hamAdlar, DateTime simdi, string guncelleyen, CancellationToken token)
    {
        if (hamAdlar.Count == 0)
            return Task.FromResult(0);

        var idler = hamAdlar.Keys.ToArray();
        var adlar = idler.Select(id => hamAdlar[id]).ToArray();
        return context.Database.ExecuteSqlAsync($"""
            UPDATE "Projeler" AS p
            SET "ProjeMuduru" = v.ad, "UpdatedDate" = {simdi}, "UpdatedBy" = {guncelleyen}
            FROM unnest({idler}::integer[], {adlar}::text[]) AS v(id, ad)
            WHERE p."Id" = v.id AND (p."ProjeMuduru" IS NULL OR btrim(p."ProjeMuduru", E' \t\n\r') = '')
            """, token);
    }

    private static int Say(IEnumerable<ProjeMuduruDoldurmaSatiri> satirlar, ProjeMuduruDoldurmaDurumu durum) =>
        satirlar.Count(s => s.Durum == durum);

    private static string KaynakMetni(ProjeMuduruDoldurmaKaynagi? kaynak) => kaynak switch
    {
        ProjeMuduruDoldurmaKaynagi.AnaCeki => "ana çeki",
        ProjeMuduruDoldurmaKaynagi.Revizyon => "revizyon",
        ProjeMuduruDoldurmaKaynagi.HamMetin => "kayıtlı ham ad",
        ProjeMuduruDoldurmaKaynagi.KaynakProje => "saha kaynak projesi",
        _ => "bilinmeyen kaynak"
    };

    // ===== Plan =====

    private sealed record Aday(
        int Id, string ProjeNo, int ProjeTipiId, int? MudurKullaniciId, string? MudurAdSoyad, string? HamAd);

    /// <summary>Değerlendirme ara sonucu: okunan ad (saha satırında kaynağın adı) ve eşleşme.</summary>
    private sealed record Degerlendirme(
        Aday Aday,
        ProjeMuduruDoldurmaDurumu Durum,
        ProjeMuduruDoldurmaKaynagi? Kaynak,
        string? OkunanAd = null,
        int? KullaniciId = null,
        string? KullaniciAdSoyad = null,
        ProjeMuduruEslesmeTuru? Eslesme = null,
        int? KaynakProjeId = null);

    /// <summary>Plan satırı; <paramref name="YazilacakHamAd"/> ham ad izi boş Normal projeye yazılacak okunan addır.</summary>
    private sealed record PlanSatiri(ProjeMuduruDoldurmaSatiri Satir, int? KaynakProjeId, string? YazilacakHamAd);

    private sealed record Plan(IReadOnlyList<PlanSatiri> Satirlar, string Ozet)
    {
        public List<PlanSatiri> Atanacaklar() =>
            Satirlar.Where(s => s.Satir.Durum == ProjeMuduruDoldurmaDurumu.Atanacak).ToList();

        /// <summary>Bağ almayan (eşleşmeyen ya da birden çok kullanıcıya inen) ama ham ad izi yazılacak satırlar.</summary>
        public List<PlanSatiri> HamAdIzleri() =>
            Satirlar.Where(s => s.YazilacakHamAd is not null && s.Satir.Durum != ProjeMuduruDoldurmaDurumu.Atanacak).ToList();
    }

    private sealed record OkumaHatasi(int ProjeId, string Tur);

    /// <summary>
    /// Aday kümeyi değerlendirir; veri değiştirmez. Satırlar proje kimliğine göre sıralıdır. <paramref name="kapsam"/>
    /// verilirse yalnız o projeler (ve tek kaynaklı sahalarının kaynak projeleri, satır olarak dönmeden) değerlendirilir;
    /// bu durumda plan özeti kapsamın özetidir ve karşılaştırmada kullanılmaz.
    /// </summary>
    private async Task<Plan> PlanKurAsync(IReadOnlySet<int>? kapsam, CancellationToken cancellationToken)
    {
        // Saha projesinin kaynakları: satırlarının Normal projelere ait kök satırlarının (KaynakCekiSatiriId) projeleri.
        // Yedek ya da başka tipteki kök kaynak sayılmaz; iki ayrı Normal kaynak çok kaynaktır (S-28).
        var sahaSatirlari = context.CekiSatirlari.AsNoTracking()
            .Where(s => s.KaynakCekiSatiriId != null &&
                        s.Ceki.Proje.ProjeTipiId == (int)ProjeTipi.Saha &&
                        s.Ceki.Proje.ProjeMuduruKullaniciId == null);
        if (kapsam is not null)
        {
            var kapsamListesi = kapsam.ToList();
            sahaSatirlari = sahaSatirlari.Where(s => kapsamListesi.Contains(s.Ceki.ProjeId));
        }

        var sahaKaynaklari = (await (
                from satir in sahaSatirlari
                join kok in context.CekiSatirlari.AsNoTracking() on satir.KaynakCekiSatiriId equals (int?)kok.Id
                where kok.Ceki.Proje.ProjeTipiId == (int)ProjeTipi.Normal
                select new { SahaId = satir.Ceki.ProjeId, KaynakId = kok.Ceki.ProjeId })
            .Distinct()
            .ToListAsync(cancellationToken))
            .GroupBy(x => x.SahaId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.KaynakId).Distinct().ToList());

        List<int>? degerlendirilecek = null;
        if (kapsam is not null)
        {
            degerlendirilecek = kapsam
                .Concat(sahaKaynaklari.Values.Where(k => k.Count == 1).Select(k => k[0]))
                .Distinct()
                .ToList();
        }

        var adayQuery = context.Projeler.AsNoTracking()
            .Where(p => p.ProjeTipiId == (int)ProjeTipi.Normal || p.ProjeTipiId == (int)ProjeTipi.Saha);
        if (degerlendirilecek is not null)
            adayQuery = adayQuery.Where(p => degerlendirilecek.Contains(p.Id));
        var adaylar = await adayQuery
            .OrderBy(p => p.Id)
            .Select(p => new Aday(
                p.Id,
                p.ProjeNo,
                p.ProjeTipiId,
                p.ProjeMuduruKullaniciId,
                p.ProjeMuduruKullanici != null ? p.ProjeMuduruKullanici.AdSoyad : null,
                p.ProjeMuduru))
            .ToListAsync(cancellationToken);

        var cekiQuery = context.Cekiler.AsNoTracking()
            .Where(c => (c.CekiTipiId == (int)CekiTipi.Normal || c.CekiTipiId == (int)CekiTipi.Revizyon) &&
                        c.Proje.ProjeTipiId == (int)ProjeTipi.Normal && c.Proje.ProjeMuduruKullaniciId == null);
        if (degerlendirilecek is not null)
            cekiQuery = cekiQuery.Where(c => degerlendirilecek.Contains(c.ProjeId));
        var cekiler = await cekiQuery
            .Select(c => new { c.Id, c.ProjeId, c.CekiTipiId, c.OrijinalDosyaYolu, c.YuklemeTarihi })
            .ToListAsync(cancellationToken);
        var anaCekiler = cekiler.Where(c => c.CekiTipiId == (int)CekiTipi.Normal)
            .GroupBy(c => c.ProjeId)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Id).First().OrijinalDosyaYolu);
        var revizyonlar = cekiler.Where(c => c.CekiTipiId == (int)CekiTipi.Revizyon)
            .GroupBy(c => c.ProjeId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.YuklemeTarihi).ThenByDescending(c => c.Id).First().OrijinalDosyaYolu);

        // Eşleşme kuralı (hatırlanan yazılışlar ve kullanıcılar) tarama başına bir kez kurulur; bütün adlar aynı anlık
        // görüntüyle eşlenir.
        var eslesmeKurali = await projeMuduruService.EslesmeKuraliAsync(cancellationToken);

        var hatalar = new List<OkumaHatasi>();
        var degerlendirmeler = new Dictionary<int, Degerlendirme>();
        foreach (var aday in adaylar.Where(a => a.ProjeTipiId == (int)ProjeTipi.Normal))
        {
            degerlendirmeler[aday.Id] = aday.MudurKullaniciId is int mudurId
                ? Atanmis(aday, mudurId)
                : await NormalDegerlendirAsync(
                    aday, anaCekiler.GetValueOrDefault(aday.Id), revizyonlar.GetValueOrDefault(aday.Id), eslesmeKurali,
                    hatalar, cancellationToken);
        }

        var adayById = adaylar.ToDictionary(a => a.Id);
        foreach (var aday in adaylar.Where(a => a.ProjeTipiId == (int)ProjeTipi.Saha))
        {
            degerlendirmeler[aday.Id] = aday.MudurKullaniciId is int mudurId
                ? Atanmis(aday, mudurId)
                : SahaDegerlendir(aday, sahaKaynaklari.GetValueOrDefault(aday.Id), adayById, degerlendirmeler);
        }

        OkumaHatalariniLogla(hatalar);

        var satirlar = adaylar
            .Where(a => kapsam is null || kapsam.Contains(a.Id))
            .Select(a => PlanSatiriKur(degerlendirmeler[a.Id]))
            .ToList();
        var ozet = ProjeMuduruGecmisDoldurmaKurali.PlanOzeti(satirlar
            .Where(s => s.Satir.Durum == ProjeMuduruDoldurmaDurumu.Atanacak)
            .Select(s => (s.Satir.ProjeId, s.Satir.KullaniciId!.Value)));
        return new Plan(satirlar, ozet);
    }

    /// <summary>
    /// Okunamayan dosyalar çağrı başına tek uyarıda özetlenir: tür başına sayı ve en fazla <see cref="LogProjeSiniri"/>
    /// proje kimliği. Yol ve hata mesajı yazılmaz (dosya adı istemciden gelmiş olabilir); tür teşhise yeter.
    /// </summary>
    private void OkumaHatalariniLogla(IReadOnlyCollection<OkumaHatasi> hatalar)
    {
        if (hatalar.Count == 0)
            return;

        logger.LogWarning(
            "Proje müdürü geçmiş doldurma: {DosyaSayisi} dosya okunamadı; hata türleri {HataTurleri}; ilk projeler {ProjeIdleri}.",
            hatalar.Count,
            hatalar.GroupBy(h => h.Tur, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal),
            hatalar.Select(h => h.ProjeId).Distinct().Take(LogProjeSiniri).ToList());
    }

    private static Degerlendirme Atanmis(Aday aday, int mudurId) =>
        new(aday, ProjeMuduruDoldurmaDurumu.ZatenAtanmis, null, KullaniciId: mudurId, KullaniciAdSoyad: aday.MudurAdSoyad);

    private static PlanSatiri PlanSatiriKur(Degerlendirme d) => new(
        new ProjeMuduruDoldurmaSatiri
        {
            ProjeId = d.Aday.Id,
            ProjeNo = d.Aday.ProjeNo,
            ProjeTipiId = d.Aday.ProjeTipiId,
            Durum = d.Durum,
            Kaynak = d.Kaynak,
            OkunanAd = d.OkunanAd,
            KullaniciId = d.KullaniciId,
            KullaniciAdSoyad = d.KullaniciAdSoyad,
            Eslesme = d.Durum == ProjeMuduruDoldurmaDurumu.Atanacak ? d.Eslesme : null
        },
        d.KaynakProjeId,
        YazilacakHamAd(d));

    /// <summary>
    /// Ham ad izi boş Normal projede dosyadan okunan geçerli ad (atanacak, eşleşmeyen ya da birden çok kullanıcıya inen);
    /// saha satırındaki ad kaynağındır, ham ad kaynağı zaten dolu izdir.
    /// </summary>
    private static string? YazilacakHamAd(Degerlendirme d) =>
        d.Aday.ProjeTipiId == (int)ProjeTipi.Normal &&
        string.IsNullOrWhiteSpace(d.Aday.HamAd) &&
        d.Kaynak is ProjeMuduruDoldurmaKaynagi.AnaCeki or ProjeMuduruDoldurmaKaynagi.Revizyon &&
        d.Durum is ProjeMuduruDoldurmaDurumu.Atanacak or ProjeMuduruDoldurmaDurumu.KullaniciBulunamadi
            or ProjeMuduruDoldurmaDurumu.BirdenCokKullanici &&
        !string.IsNullOrWhiteSpace(d.OkunanAd)
            ? d.OkunanAd
            : null;

    /// <summary>
    /// Normal proje: ana çeki → en yeni revizyon → ham ad izi; geçerli ad veren ilk kaynak kullanıcıyla eşlenir (sınıf
    /// özeti). Hiçbiri ad vermezse dosya sonuçlarından durum.
    /// </summary>
    private async Task<Degerlendirme> NormalDegerlendirAsync(
        Aday aday, string? anaCekiYolu, string? revizyonYolu, ProjeMuduruEslesmeKurali eslesmeKurali,
        List<OkumaHatasi> hatalar, CancellationToken cancellationToken)
    {
        var sonuclar = new List<(ProjeMuduruDoldurmaDurumu Durum, ProjeMuduruDoldurmaKaynagi Kaynak)>();

        var dosyalar = new List<(string? Yol, string? AltKlasor, ProjeMuduruDoldurmaKaynagi Kaynak)>
        {
            (anaCekiYolu, null, ProjeMuduruDoldurmaKaynagi.AnaCeki)
        };
        if (revizyonYolu is not null)
            dosyalar.Add((revizyonYolu, RevizyonKlasoru, ProjeMuduruDoldurmaKaynagi.Revizyon));

        foreach (var (yol, altKlasor, kaynak) in dosyalar)
        {
            OkunanDosyaSayisi++;
            var okuma = await DosyadanOkuAsync(uploadsKoku, aday.Id, yol, altKlasor, cancellationToken);
            if (okuma.Hata is not null)
                hatalar.Add(new OkumaHatasi(aday.Id, okuma.Hata.GetType().Name));

            if (okuma.Durum == ProjeMuduruDoldurmaDurumu.Atanacak)
                return Eslestir(aday, eslesmeKurali.Eslestir(okuma.HamAd), kaynak);
            sonuclar.Add((okuma.Durum, kaynak));
        }

        var hamEslesme = eslesmeKurali.Eslestir(aday.HamAd);
        if (hamEslesme.Sonuc != ProjeMuduruEslesmeSonucu.AdYok)
            return Eslestir(aday, hamEslesme, ProjeMuduruDoldurmaKaynagi.HamMetin);

        var durum = ProjeMuduruGecmisDoldurmaKurali.BasarisizDurum(sonuclar.Select(s => s.Durum));
        return new Degerlendirme(aday, durum, sonuclar.First(s => s.Durum == durum).Kaynak);
    }

    /// <summary>Geçerli adın eşleşmesinden satır: tek kullanıcı atanacak, yoksa kullanıcı bulunamadı ya da birden çok.</summary>
    private static Degerlendirme Eslestir(Aday aday, ProjeMuduruEslesmesi eslesme, ProjeMuduruDoldurmaKaynagi kaynak) =>
        eslesme.Sonuc switch
        {
            ProjeMuduruEslesmeSonucu.Eslesti => new Degerlendirme(aday, ProjeMuduruDoldurmaDurumu.Atanacak, kaynak,
                eslesme.GorunenAd, eslesme.KullaniciId, eslesme.KullaniciAdSoyad, eslesme.Tur),
            ProjeMuduruEslesmeSonucu.BirdenCokKullanici =>
                new Degerlendirme(aday, ProjeMuduruDoldurmaDurumu.BirdenCokKullanici, kaynak, eslesme.GorunenAd),
            _ => new Degerlendirme(aday, ProjeMuduruDoldurmaDurumu.KullaniciBulunamadi, kaynak, eslesme.GorunenAd)
        };

    /// <summary>
    /// Saha projesi (S-28): tek kaynak normal projesi varsa onun müdürü — atanmış kullanıcısı ya da bu planda atanacak
    /// kullanıcı — devralınır; çok kaynaklı, kaynağı bilinmeyen ya da kaynağı müdürsüz kalan saha atlanır.
    /// </summary>
    private static Degerlendirme SahaDegerlendir(
        Aday aday,
        IReadOnlyList<int>? kaynaklar,
        IReadOnlyDictionary<int, Aday> adayById,
        IReadOnlyDictionary<int, Degerlendirme> degerlendirmeler)
    {
        var atla = new Degerlendirme(aday, ProjeMuduruDoldurmaDurumu.SahaKaynagiYok, null);
        if (kaynaklar is not { Count: 1 } ||
            !adayById.TryGetValue(kaynaklar[0], out var kaynak) ||
            kaynak.ProjeTipiId != (int)ProjeTipi.Normal)
            return atla;

        if (kaynak.MudurKullaniciId is int kaynakMuduru)
        {
            return new Degerlendirme(aday, ProjeMuduruDoldurmaDurumu.Atanacak, ProjeMuduruDoldurmaKaynagi.KaynakProje,
                kaynak.MudurAdSoyad, kaynakMuduru, kaynak.MudurAdSoyad, ProjeMuduruEslesmeTuru.KaynakProje,
                KaynakProjeId: kaynak.Id);
        }

        return degerlendirmeler.TryGetValue(kaynak.Id, out var kaynakPlani) &&
               kaynakPlani.Durum == ProjeMuduruDoldurmaDurumu.Atanacak
            ? new Degerlendirme(aday, ProjeMuduruDoldurmaDurumu.Atanacak, ProjeMuduruDoldurmaKaynagi.KaynakProje,
                kaynakPlani.OkunanAd, kaynakPlani.KullaniciId, kaynakPlani.KullaniciAdSoyad, ProjeMuduruEslesmeTuru.KaynakProje,
                KaynakProjeId: kaynak.Id)
            : atla;
    }

    /// <summary>Bir dosya kaynağının okuma sonucu: atanacaksa ham ad; okunamadıysa teşhis için istisna (yanıta dönmez).</summary>
    internal readonly record struct DosyaOkumasi(ProjeMuduruDoldurmaDurumu Durum, string? HamAd = null, Exception? Hata = null);

    /// <summary>
    /// Kayıtlı yoldaki çeki dosyasından müdür adını okur. Yol proje klasörünün (ve verilirse alt klasörünün) dışındaysa ya
    /// da dosya yoksa <see cref="ProjeMuduruDoldurmaDurumu.DosyaYok"/>; boş, 20 MB'ı aşan, güvenli Open XML arşivi olmayan
    /// ya da Open XML paketi olarak açılamayan dosya <see cref="ProjeMuduruDoldurmaDurumu.Okunamadi"/>; sayfa, etiket ya da
    /// geçerli ad yoksa <see cref="ProjeMuduruDoldurmaDurumu.SatirYok"/>. Okuma kuralı ana çeki yüklemesiyle aynıdır
    /// (K-065); yalnız müdür alanı akışla okunur (<see cref="CekiProjeMuduruAkisOkuyucu"/>).
    /// </summary>
    internal static async Task<DosyaOkumasi> DosyadanOkuAsync(
        string uploadsKoku, int projeId, string? kayitliYol, string? altKlasor, CancellationToken cancellationToken)
    {
        var yol = RevizyonDosyaDeposu.ProjeKlasorundekiYol(uploadsKoku, projeId, kayitliYol, altKlasor);
        if (yol is null)
            return new DosyaOkumasi(ProjeMuduruDoldurmaDurumu.DosyaYok);

        byte[] bytes;
        try
        {
            var uzunluk = new FileInfo(yol).Length;
            if (uzunluk == 0 || uzunluk > EnFazlaDosyaBoyutu)
                return new DosyaOkumasi(ProjeMuduruDoldurmaDurumu.Okunamadi);
            bytes = await File.ReadAllBytesAsync(yol, cancellationToken);
        }
        catch (Exception hata) when (hata is IOException or UnauthorizedAccessException)
        {
            return new DosyaOkumasi(ProjeMuduruDoldurmaDurumu.Okunamadi, Hata: hata);
        }

        try
        {
            OpenXmlArsivDogrulayici.Dogrula(bytes, cancellationToken);
        }
        catch (CekiImportValidationException hata)
        {
            return new DosyaOkumasi(ProjeMuduruDoldurmaDurumu.Okunamadi, Hata: hata);
        }

        string? hamAd;
        try
        {
            using var akis = new MemoryStream(bytes, writable: false);
            hamAd = CekiProjeMuduruAkisOkuyucu.OkuProjeMuduru(akis, cancellationToken);
        }
        catch (Exception hata) when (hata is not OperationCanceledException)
        {
            // Arşiv denetiminden geçen ama Open XML paketi olarak açılamayan içerik (bozuk XML, eksik parça) çeşitli
            // istisnalar fırlatır; hepsi aynı durumdur ve öteki projelerin işlenmesini durdurmaz.
            return new DosyaOkumasi(ProjeMuduruDoldurmaDurumu.Okunamadi, Hata: hata);
        }

        return ProjeMuduruAdKurali.Anahtar(hamAd) is null
            ? new DosyaOkumasi(ProjeMuduruDoldurmaDurumu.SatirYok)
            : new DosyaOkumasi(ProjeMuduruDoldurmaDurumu.Atanacak, hamAd);
    }
}
