using _3K.Core.Entities;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>
/// Aylık özetin bir satırının kimliği: aylık özet kayıtları bu anahtarla gruplar, satır yuvarlaması da aynı anahtarla
/// satırı bulur (tek kaynak). Özel İş satırı kayıt başınadır (<see cref="OzelIsId"/>). Ay, <see cref="FinansIsKaydi.FinansDonemi"/>'nin
/// ay başıdır (aylık özet ayı bu alanla süzer).
/// </summary>
public readonly record struct FinansSatirAnahtari(
    int? OzelIsId,
    int? ProjeId,
    string? ProjeNo,
    string? Musteri,
    FinansIsTuru IsTuru,
    string? SandikTipi,
    decimal? Boy,
    decimal? En,
    decimal? Yukseklik,
    int? IcSandikSablonId,
    int? FinansUrunId,
    FinansFiyatlandirmaBirimi FiyatlandirmaBirimi,
    decimal BirimFiyat,
    decimal? AhsapBirimFiyat,
    string ParaBirimi,
    decimal KdvOrani,
    DateTime Donem)
{
    /// <summary>Satır m³ ile fiyatlanır (malzemeli fiyat da m³'tür); satır yuvarlaması yalnız bu satırlarda uygulanır.</summary>
    public bool M3Satiri => FiyatlandirmaBirimi == FinansFiyatlandirmaBirimi.Metrekup || AhsapBirimFiyat.HasValue;
}

/// <summary>
/// Güvenlik sınırını aştığı için dağıtım yapılmayan satır: <paramref name="Fark"/> dağıtılacak kuruş farkı (D),
/// <paramref name="Sinir"/> satırın meşru üst sınırı (<see cref="FinansSatirYuvarlamasi.GuvenlikSiniri"/>).
/// </summary>
public sealed record FinansSatirYuvarlamaAtlanan(FinansSatirAnahtari Anahtar, decimal Fark, decimal Sinir, int KayitSayisi);

/// <summary>Satır yuvarlamasının sonucu: serbest kayıtlara yazılacak farklar ve güvenlik sınırı yüzünden atlanan satırlar.</summary>
public sealed record FinansSatirYuvarlamaSonucu(
    IReadOnlyDictionary<FinansIsKaydi, decimal> Farklar,
    IReadOnlyList<FinansSatirYuvarlamaAtlanan> Atlananlar);

/// <summary>
/// Satır düzeyinde m³ yuvarlaması (11.12.2026, PA600-27): aylık satırın neti görünen 3 basamaklı m³ × birim fiyattır
/// (malzemelide kontra ve ahşap ayrı ayrı). Sandık neti görünen sandık m³'üyle hesaplanır (<see cref="FinansTutarKurallari.TabanNet"/>);
/// satır toplamıyla aradaki kuruş farkı satırın serbest kayıtlarına <see cref="FinansIsKaydi.SatirYuvarlamaFarki"/> olarak
/// dağıtılır. Donuk kayıt (<see cref="Donuk"/>) değişmez; neti (farkı dahil) hedeften düşülür.
/// SQL karşılığı 20261211_01_Finans_Satir_Yuvarlama_Farki.sql (pencere fonksiyonları).
/// </summary>
public static class FinansSatirYuvarlamasi
{
    private const decimal Kurus = 0.01m;

    /// <summary>Kaydın aylık özet satırı. Aylık özetin ayırmadığı alanlar (ör. ana ambalajın ölçüsü) anahtara girmez.</summary>
    public static FinansSatirAnahtari Anahtar(FinansIsKaydi kayit)
    {
        var olculu = FinansIsRaporAlanlari.OlculuIsTuru(kayit.IsTuru);
        return new FinansSatirAnahtari(
            kayit.IsTuru == FinansIsTuru.OzelIs ? kayit.Id : null,
            kayit.ProjeId,
            kayit.ProjeId.HasValue ? null : kayit.ProjeNo,
            kayit.ProjeId.HasValue ? null : kayit.Musteri,
            kayit.IsTuru,
            OzelSandikTuru(kayit.IsTuru) ? kayit.SandikTipi : null,
            olculu ? kayit.Boy : null,
            olculu ? kayit.En : null,
            olculu ? kayit.Yukseklik : null,
            kayit.IsTuru == FinansIsTuru.IcSandik ? kayit.IcSandikSablonId : null,
            kayit.FinansUrunId,
            kayit.FiyatlandirmaBirimiSnapshot,
            kayit.BirimFiyatSnapshot,
            kayit.AhsapBirimFiyatSnapshot,
            kayit.ParaBirimiSnapshot,
            kayit.KdvOraniSnapshot,
            FinansTarihKurallari.AyBasi(kayit.FinansDonemi));
    }

    /// <summary>Aylık satırı sandık tipine göre ayrılan tek seferlik sandık türleri (İlave, İç, Saha, Yedek).</summary>
    public static bool OzelSandikTuru(FinansIsTuru tur) => tur is
        FinansIsTuru.IlaveSandik or FinansIsTuru.IcSandik or FinansIsTuru.SahaSandigi or FinansIsTuru.YedekSandik;

    /// <summary>
    /// Kayıt aylık satırda yer alır: Özel İş her durumda, proje kaydı kaynağı aktif ve iptal edilmemişse (aylık özetin süzgeci).
    /// </summary>
    public static bool SatirdaYerAlir(FinansIsKaydi kayit) =>
        kayit.IsTuru == FinansIsTuru.OzelIs || (kayit.KaynakAktif && !kayit.IptalEdildi);

    /// <summary>
    /// Donuk kayıt: aktif PO kalemi, elle girilmiş net, PO öncesi onaylanmış net (<see cref="FinansIsKaydi.PoOnayNetTutar"/>,
    /// onay düşmüş olsa da) ya da karar bekleyen PO onay talebi vardır. Neti satır yuvarlamasıyla değişmez; böylece
    /// müşteriye sunulan ya da onaylanan tutar ve onay kendiliğinden düşmez. <paramref name="onayBekliyor"/> kaydın son
    /// onay talebinin hâlâ karar/yürütme beklediğini söyler (<see cref="FinansPoOnayKurali.KararBekliyor"/>); talep
    /// reddedilince kayıt serbest kalır.
    /// </summary>
    public static bool Donuk(FinansIsKaydi kayit, Func<FinansIsKaydi, bool> onayBekliyor) =>
        kayit.ManuelNetTutar.HasValue ||
        kayit.PoOnayNetTutar.HasValue ||
        kayit.SiparisKalemleri.Any(x => !x.FinansSiparis.IptalEdildi) ||
        (kayit.PoOnayTalebiId.HasValue && onayBekliyor(kayit));

    /// <summary>Aylık satırda gösterilen m³: 3 basamak, sıfırdan uzağa.</summary>
    public static decimal GorunenM3(decimal m3) => FinansTutarKurallari.FiyatM3(m3, FinansTutarKurallari.YeniM3FiyatBasamagi);

    /// <summary>
    /// m³ satırının neti: görünen toplam m³ × birim fiyat; malzemelide görünen kontra × kontra fiyatı + görünen ahşap ×
    /// ahşap fiyatı. m³ ile fiyatlanmayan satırda null. Kayıtların hepsi aynı satırdan olmalıdır.
    /// </summary>
    public static decimal? SatirHedefi(IReadOnlyCollection<FinansIsKaydi> satir)
    {
        if (satir.Count == 0)
            return null;
        var anahtar = Anahtar(satir.First());
        if (!anahtar.M3Satiri)
            return null;
        return anahtar.AhsapBirimFiyat is { } ahsapFiyati
            ? FinansTutarKurallari.Para(anahtar.BirimFiyat * GorunenM3(satir.Sum(FinansTutarKurallari.MalzemeliKontraM3))
                + ahsapFiyati * GorunenM3(satir.Sum(FinansTutarKurallari.MalzemeliAhsapM3)))
            : FinansTutarKurallari.Para(anahtar.BirimFiyat * GorunenM3(satir.Sum(x => x.ToplamM3)));
    }

    /// <summary>
    /// Satırda dağıtılabilecek farkın meşru üst sınırı: her kayıt m³ yuvarlamasından en çok fiyat × 0,0005 (malzemelide
    /// kontra + ahşap fiyatı), kuruş yuvarlamasından 0,005 kaydırır; satır hedefinin kendi yuvarlaması için 0,01 eklenir.
    /// |D| bunu aşıyorsa fark yuvarlamadan değil (ör. elle girilmiş ya da eski kuralla donmuş net) gelir ve dağıtılmaz.
    /// </summary>
    public static decimal GuvenlikSiniri(IReadOnlyCollection<FinansIsKaydi> satir)
    {
        if (satir.Count == 0)
            return 0m;
        var anahtar = Anahtar(satir.First());
        var fiyat = anahtar.BirimFiyat + (anahtar.AhsapBirimFiyat ?? 0m);
        return satir.Count * (fiyat * 0.0005m + 0.005m) + Kurus;
    }

    /// <summary><see cref="Hesapla"/>'nın yalnız farkları.</summary>
    public static IReadOnlyDictionary<FinansIsKaydi, decimal> Farklar(
        IReadOnlyCollection<FinansIsKaydi> kayitlar, Func<FinansIsKaydi, bool> onayBekliyor)
        => Hesapla(kayitlar, onayBekliyor).Farklar;

    /// <summary>
    /// Verilen kayıtların serbest olanlarına yazılacak satır farkı. Kayıtlar satırlarına (<see cref="Anahtar"/>) ayrılır;
    /// çağıran her satırın bütün kayıtlarını vermelidir. Donuk kayıt sonuçta yer almaz. Satırda yer almayan ya da m³ ile
    /// fiyatlanmayan serbest kaydın farkı 0'dır.
    /// <para>D = (hedef − Σ donuk net) − Σ serbest taban, kuruş birimleriyle. |D| <see cref="GuvenlikSiniri"/>'nı aşarsa
    /// satır atlanır: kayıtları sonuçta yer almaz (farkları olduğu gibi kalır), satır <see cref="FinansSatirYuvarlamaSonucu.Atlananlar"/>'a
    /// yazılır.</para>
    /// <para>Dağıtım yalnız uygun kayıtlara yapılır: serbest, m³'ü ve taban neti sıfırdan büyük; diğer serbest kayıtların
    /// farkı 0'dır. D &gt; 0 ise kesin tutarı tabana göre en çok aşağı yuvarlanmış kayıttan, D &lt; 0 ise en çok yukarı
    /// yuvarlanmıştan başlanır; eşitlikte Id sırası. Kuruşlar tur atarak birer birer verilir; D &lt; 0 iken bir kayda
    /// tabanından fazlası düşülmez (net eksiye inmez), dolan kayıt sonraki turlarda atlanır. Uygun kayıt kalmazsa kalan
    /// fark dağıtılmaz. Girdi sırasından bağımsızdır.</para>
    /// </summary>
    public static FinansSatirYuvarlamaSonucu Hesapla(
        IReadOnlyCollection<FinansIsKaydi> kayitlar, Func<FinansIsKaydi, bool> onayBekliyor)
    {
        ArgumentNullException.ThrowIfNull(onayBekliyor);
        var sonuc = new Dictionary<FinansIsKaydi, decimal>(ReferenceEqualityComparer.Instance);
        var atlananlar = new List<FinansSatirYuvarlamaAtlanan>();
        foreach (var kayit in kayitlar.Where(x => !Donuk(x, onayBekliyor) && !SatirdaYerAlir(x)))
            sonuc[kayit] = 0m;

        foreach (var grup in kayitlar.Where(SatirdaYerAlir).GroupBy(Anahtar))
        {
            var satir = grup.ToList();
            var serbest = satir.Where(x => !Donuk(x, onayBekliyor)).ToList();
            if (serbest.Count == 0)
                continue;
            if (SatirHedefi(satir) is not { } hedef)
            {
                serbest.ForEach(x => sonuc[x] = 0m);
                continue;
            }

            var donukNet = satir.Where(x => Donuk(x, onayBekliyor)).Sum(FinansTutarKurallari.IsNet);
            var fark = hedef - donukNet - serbest.Sum(FinansTutarKurallari.TabanNet);
            var sinir = GuvenlikSiniri(satir);
            if (Math.Abs(fark) > sinir)
            {
                atlananlar.Add(new FinansSatirYuvarlamaAtlanan(grup.Key, fark, sinir, satir.Count));
                continue;
            }

            serbest.ForEach(x => sonuc[x] = 0m);
            // Tutarlar kuruşa yuvarlıdır; elle girilmiş eski net kuruş altı taşırsa en yakın kuruşa çekilir.
            var birim = (long)decimal.Round(Math.Abs(fark) / Kurus, 0, MidpointRounding.AwayFromZero);
            var isaret = Math.Sign(fark);
            var uygun = serbest.Where(x => x.ToplamM3 > 0m && FinansTutarKurallari.TabanNet(x) > 0m);
            var sirali = (isaret >= 0 ? uygun.OrderByDescending(Kalinti) : uygun.OrderBy(Kalinti))
                .ThenBy(x => x.Id)
                .ToList();
            var tavanlar = sirali
                .Select(x => isaret >= 0 ? birim : (long)(FinansTutarKurallari.TabanNet(x) / Kurus))
                .ToArray();
            var paylar = TurAtarakDagit(birim, tavanlar);
            for (var i = 0; i < sirali.Count; i++)
                sonuc[sirali[i]] = isaret * Kurus * paylar[i];
        }

        return new FinansSatirYuvarlamaSonucu(sonuc, atlananlar);
    }

    /// <summary>
    /// <paramref name="birim"/> kuruşu öncelik sırasındaki kayıtlara tur atarak verir: her turda payı tavanına ulaşmamış
    /// her kayda bir kuruş; son turda baştaki kayıtlar alır. Tavanların toplamı yetmezse kalan dağıtılmaz. Eşdeğeri: (tur,
    /// sıra) çiftleri tur ≤ tavan iken sıralanır ve ilk <paramref name="birim"/> çift alınır (SQL bu biçimi kullanır).
    /// </summary>
    private static long[] TurAtarakDagit(long birim, IReadOnlyList<long> tavanlar)
    {
        var paylar = new long[tavanlar.Count];
        var kalan = birim;
        while (kalan > 0)
        {
            var acik = Enumerable.Range(0, tavanlar.Count).Where(i => paylar[i] < tavanlar[i]).ToList();
            if (acik.Count == 0)
                break;
            if (kalan < acik.Count)
            {
                foreach (var i in acik.Take((int)kalan))
                    paylar[i]++;
                break;
            }

            // Hiçbir kayıt dolmadan atılabilecek tam tur sayısı kadar birlikte verilir.
            var tur = Math.Min(kalan / acik.Count, acik.Min(i => tavanlar[i] - paylar[i]));
            foreach (var i in acik)
                paylar[i] += tur;
            kalan -= tur * acik.Count;
        }

        return paylar;
    }

    /// <summary>Kesin tutarın (m³ yuvarlanmadan) taban nete göre kalan kısmı; pozitifse kayıt aşağı yuvarlanmıştır.</summary>
    private static decimal Kalinti(FinansIsKaydi kayit) =>
        (kayit.AhsapBirimFiyatSnapshot is { } ahsapFiyati
            ? kayit.BirimFiyatSnapshot * FinansTutarKurallari.MalzemeliKontraM3(kayit)
              + ahsapFiyati * FinansTutarKurallari.MalzemeliAhsapM3(kayit)
            : kayit.BirimFiyatSnapshot * kayit.ToplamM3)
        - FinansTutarKurallari.TabanNet(kayit);
}
