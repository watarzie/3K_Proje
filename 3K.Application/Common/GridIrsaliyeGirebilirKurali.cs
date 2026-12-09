using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Common;

/// <summary>Satırın irsaliyeye yeni sevkle nasıl gireceği.</summary>
public enum GridIrsaliyeSevkTuru
{
    /// <summary>Girmez (engel ya da girecek miktar yok).</summary>
    Yok = 0,

    /// <summary>
    /// 3K işlem yapmamış: tekil sevkin mutlak düzeltmesi (G-031). Açık parti varsa aynı partiye ek (yeni mutlak = açık parti
    /// + eklenen), yoksa ilk parti; üst sınır Grid'e gelen adet.
    /// </summary>
    AyniPartiyeEk = 1,

    /// <summary>3K işlemi sonrası merkezi devam kararıyla yeni parti (G-039–G-042); üst sınır kararın üst sınırı.</summary>
    DevamPartisi = 2
}

/// <summary>Satırın kilit/engel bayrakları (veritabanından okunur; kural saf kalır).</summary>
/// <param name="Tadilatta">Kalite metni tam "Tadilatta" (G-014).</param>
/// <param name="SevkEdilmisSandikta">Satır sevk edilmiş (düzeltmesi kapalı) sandıkta (G-013).</param>
/// <param name="SahayaAktarildi">Normal kaynak satır aktif saha tamamlamasına bağlı (G-013).</param>
public sealed record GridIrsaliyeSatirBayraklari(bool Tadilatta, bool SevkEdilmisSandikta, bool SahayaAktarildi);

/// <summary>
/// Satırın irsaliyeye girebilir miktarı ve nasıl gireceği. <see cref="Engel"/> doluysa miktar 0'dır.
/// <see cref="MevcutPartiMiktari"/> aynı partiye ekte ekten önceki (yoldaki) parti miktarıdır.
/// </summary>
public sealed record GridIrsaliyeGirebilir(
    decimal Miktar, string? Engel, GridIrsaliyeSevkTuru Tur, decimal MevcutPartiMiktari)
{
    /// <summary>
    /// Tekil Grid sevkine gidecek mutlak sevk miktarı: aynı partiye ekte mevcut parti + eklenen, aksi hâlde eklenen; ölçeği
    /// <see cref="OlcekTemizle"/> ile temizlenir.
    /// </summary>
    public decimal MutlakSevkMiktari(decimal eklenen) =>
        OlcekTemizle(Tur == GridIrsaliyeSevkTuru.AyniPartiyeEk ? MevcutPartiMiktari + eklenen : eklenen);

    /// <summary>
    /// Veritabanından gelen ölçekli değeri (6,0000) sondaki sıfırlarından arındırır; değer değişmez. Tekil Grid sevkine giden
    /// her irsaliye miktarı bundan geçer ki hareket açıklaması ("(10 Adet)") ekrandan girilen tekil sevkle aynı yazılsın.
    /// </summary>
    public static decimal OlcekTemizle(decimal miktar) => miktar / 1.0000000000000000000000000000m;
}

/// <summary>
/// "İrsaliyeye girebilir" miktarın tek kuralı (Grid Nakliye Faz 5): Grid'de bekleyen, 3K'ya sevk edilmemiş miktarın mevcut
/// tekil Grid sevk kurallarıyla ne kadarının şimdi sevk edilebileceği. Grid Sahası okuması ve irsaliye komutunun doğrulaması
/// bu fonksiyonu kullanır; komut ayrıca her kalemi tekil Grid sevkinin kendisiyle uygular (<c>GridSevkIslemi</c>), yani bu
/// kural sevki gevşetemez, yalnız önceden söyler. Saf kuraldır; veritabanı okumaz.
/// <list type="bullet">
/// <item>Kilitler (sevk edilmiş sandık, sahaya aktarılmış kaynak satır, Tadilatta) ve Grid durumu Tam/Eksik Geldi ya da
/// Trafo Sevk değilse (Grid İptal, Kapandı, gelmemiş) engel.</item>
/// <item>Merkezi devam kararı yeni parti veriyorsa (yeniden sevk, transfer telafisi, parçalı devam): yeni parti; girebilir
/// miktar kararın üst sınırı ile Grid'de bekleyenin küçüğü. Eksik tamamlama devamı Grid'e gelen adedi yükselttiği için
/// irsaliyeye girmez (Grid ürünler ekranından sevk edilip irsaliyesiz kayıt olarak eklenir). Grid'de bekleyen yoksa (ör.
/// transfer telafisi) "Grid'de bekleyen yok" engeli.</item>
/// <item>3K işlem yapmışsa ve devam yoksa engel ("Önceki sevk 3K'da işlemde" ya da devam uygun değil).</item>
/// <item>3K işlem yapmamışsa aynı partiye ek (G-031): üst sınır Grid'e gelen − yoldaki açık parti; bu sayı Grid Sahası'ndaki
/// "Grid'de bekleyen" miktardır.</item>
/// <item>İrsaliye Grid'e gelen adedi asla değiştirmez: tekil komutun mevcut durumu yeniden uygularken Grid'e geleni ya da
/// Trafo payını değiştireceği satır (Tam Geldi'de gelen ≠ istenen ya da Trafo payı var; Eksik Geldi'de Trafo payı var;
/// çeki revizyonu istenen adedi Grid durumuna dokunmadan değiştirebilir) "miktar uyumsuz" engelidir.</item>
/// <item>Her durumda sandık tahsis kapasitesi (G-028) üst sınırı daraltır.</item>
/// </list>
/// </summary>
public static class GridIrsaliyeGirebilirKurali
{
    public const string GridDurumuMesaji = "Ürün Grid'de teslim alınmamış ya da Grid'de sonuçlanmış (Tam Geldi, Eksik Geldi ya da Trafo Sevk olmalı).";
    public const string SevkliSandikMesaji = "Ürün sevk edilmiş bir sandıkta.";
    public const string SahayaAktarildiMesaji = "Ürün sahaya aktarılmış; işlem saha projesinde yürütülür.";
    public const string TadilattaMesaji = "Ürün kalite tarafından 'Tadilatta' olarak işaretlenmiş.";
    public const string UcKIslemdeMesaji = "Önceki sevk 3K'da işlemde.";
    public const string UcKIslemYapilmisMesaji = "3K tarafında işlem yapılmış; yeni sevk partisi açılamaz.";
    public const string MiktarUyumsuzMesaji = "Grid'e gelen miktar çeki miktarıyla uyumsuz; Grid ekranından düzeltin.";
    public const string KapasiteMesaji = "Sandık tahsis kapasitesi yeni sevki karşılamıyor; sandık tahsislerini güncelleyin.";
    public const string EksikTamamlamaMesaji =
        "Eksik gelen ürünün tamamlanması Grid'e gelen adedi değiştirir; Grid ürünler ekranından sevk edip irsaliyesiz kaydı ekleyin.";
    public const string GriddeBekleyenYokMesaji =
        "Grid'de bekleyen ürün yok; Grid ürünler ekranından sevk edip yoldaki irsaliyesiz kaydı ekleyin.";

    public static string FazlaMiktarMesaji(decimal girebilir) =>
        $"Miktar, irsaliyeye girebilir miktarı ({GridSeferBelgeKurali.Sayi(girebilir)}) aşıyor.";

    public static GridIrsaliyeGirebilir Hesapla(
        CekiSatiri satir, GridIrsaliyeSatirBayraklari bayraklar, IReadOnlyCollection<SandikIcerik> icerikler)
    {
        ArgumentNullException.ThrowIfNull(satir);
        ArgumentNullException.ThrowIfNull(bayraklar);
        ArgumentNullException.ThrowIfNull(icerikler);

        // Tekil sevkle aynı sıra: saha aktarımı, sevkli sandık, (3K kilidi), Tadilatta.
        if (bayraklar.SahayaAktarildi)
            return Engel(SahayaAktarildiMesaji);
        if (bayraklar.SevkEdilmisSandikta)
            return Engel(SevkliSandikMesaji);
        if (!GridSahaBekleyenKurali.BekleyebilenDurumlar.Contains(satir.GridDurumuId))
            return Engel(GridDurumuMesaji);

        var devam = GridUcKSevkPartisiKurali.DevamSevkiniDegerlendir(satir);
        if (!devam.YeniPartiMi && GridUcKSevkPartisiKurali.UcKTarafindaIslemVar(satir))
            return Engel(GridUcKSevkPartisiKurali.AktifPartiTeslimEdilebilirMi(satir) ? UcKIslemdeMesaji : UcKIslemYapilmisMesaji);
        if (bayraklar.Tadilatta)
            return Engel(TadilattaMesaji);

        if (devam.YeniPartiMi)
        {
            // Eksik tamamlama devamı satırı Tam Geldi'ye çeker ve Grid'e geleni yükseltir: irsaliye bunu yapmaz.
            if (devam.Tip == GridUcKDevamSevkTipi.EksikGridTamamlama)
                return Engel(EksikTamamlamaMesaji);
            // Diğer devamlarda tekil komut Grid durumunu ve miktarlarını değiştirmez. Girebilir miktar Grid'de fiziksel
            // bekleyenle de sınırlıdır; kapasite satırın Trafo payıyla.
            var bekleyenDevam = Math.Min(devam.UstSinir, GridSahaBekleyenKurali.BekleyenMiktar(satir));
            // Devam hakkı var ama Grid'de fiziksel bekleyen yok (ör. transfer telafisi): kullanıcıya gerekçe gösterilir.
            if (bekleyenDevam <= 0m)
                return Engel(GriddeBekleyenYokMesaji);
            var ust = KapasiteyleSinirla(bekleyenDevam, GridUcKSevkPartisiKurali.YeniSevkTahsisUstSiniri(satir, icerikler));
            return ust > 0m
                ? new GridIrsaliyeGirebilir(ust, null, GridIrsaliyeSevkTuru.DevamPartisi, 0m)
                : Engel(KapasiteMesaji);
        }

        var trafo = satir.TrafoSevkAdet;
        if (!GrideGelenleUyumlu(satir))
            return Engel(MiktarUyumsuzMesaji);

        // Aynı partiye ek: yoldaki açık parti (G-112 "yolda") ekten önceki mutlak miktardır; Grid'de bekleyen kadar eklenir.
        var yolda = GridSahaBekleyenKurali.YoldakiMiktar(satir);
        var bekleyen = Math.Max(satir.GridGelenAdet - yolda, 0m);
        if (bekleyen <= 0m)
            return new GridIrsaliyeGirebilir(0m, null, GridIrsaliyeSevkTuru.Yok, yolda);
        var kapasite = GridUcKSevkPartisiKurali.YeniSevkTahsisUstSiniri(satir, icerikler, trafo);
        var girebilir = KapasiteyleSinirla(yolda + bekleyen, kapasite) - yolda;
        return girebilir > 0m
            ? new GridIrsaliyeGirebilir(girebilir, null, GridIrsaliyeSevkTuru.AyniPartiyeEk, yolda)
            : Engel(KapasiteMesaji);
    }

    /// <summary>
    /// İstenen eklenen miktarın engeli (komut doğrulaması): satırın engeli, ya da miktar girebilir miktarı aşıyorsa
    /// <see cref="FazlaMiktarMesaji"/>; girebiliyorsa <c>null</c>.
    /// </summary>
    public static string? MiktarEngeli(GridIrsaliyeGirebilir girebilir, decimal eklenen)
    {
        ArgumentNullException.ThrowIfNull(girebilir);
        if (girebilir.Engel is { } engel)
            return engel;
        return eklenen > girebilir.Miktar ? FazlaMiktarMesaji(girebilir.Miktar) : null;
    }

    /// <summary>
    /// İrsaliyesiz sevk kaydının bir kısmının geri alınabilmesi (GN-43): gönderilmeyen <paramref name="geriAlinan"/> miktar
    /// satırın aktif partisinden düşülür ve Grid'de bekler. Geri alma tekil Grid sevkinin mutlak düzeltmesidir (G-031, G-033;
    /// komut onu tekil sevkin kendisiyle uygular), bu yüzden aynı kilitler geçerlidir: sahaya aktarılmış, sevk edilmiş sandıkta,
    /// Grid'de sonuçlanmış ya da gelmemiş, Tadilatta ya da Grid'e geleni yeniden yazılacak satır geri alınamaz. 3K tarafında
    /// işlem yapılmışsa (G-036; devam partisi dahil) parti düzeltilemez. Kayıt yoldaki partinin parçası olmalı ve parti
    /// geri almadan sonra da 0'dan büyük kalmalıdır (kayıt en az seçilen miktarı taşır). Geri alınabiliyorsa <c>null</c>.
    /// </summary>
    public static string? KismiGeriAlmaEngeli(CekiSatiri satir, GridIrsaliyeSatirBayraklari bayraklar, decimal geriAlinan)
    {
        ArgumentNullException.ThrowIfNull(satir);
        ArgumentNullException.ThrowIfNull(bayraklar);

        // Tekil sevkle aynı sıra: saha aktarımı, sevkli sandık, (3K kilidi), Tadilatta.
        if (bayraklar.SahayaAktarildi)
            return SahayaAktarildiMesaji;
        if (bayraklar.SevkEdilmisSandikta)
            return SevkliSandikMesaji;
        if (!GridSahaBekleyenKurali.BekleyebilenDurumlar.Contains(satir.GridDurumuId))
            return GridDurumuMesaji;
        if (GridUcKSevkPartisiKurali.UcKTarafindaIslemVar(satir) || GridUcKSevkPartisiKurali.DevamSevkiniDegerlendir(satir).YeniPartiMi)
            return GridIrsaliyeKurali.KismiUcKIslemMesaji;
        if (bayraklar.Tadilatta)
            return TadilattaMesaji;
        if (!GrideGelenleUyumlu(satir))
            return MiktarUyumsuzMesaji;
        if (geriAlinan <= 0m || satir.GridSevkDurumuId != (int)GridSevkDurum.SevkEdildi ||
            (satir.GridSevkMiktari ?? 0m) - geriAlinan <= 0m)
            return GridIrsaliyeKurali.KismiPartiUyusmuyorMesaji;
        return null;
    }

    /// <summary>
    /// Tekil komut mevcut durumu yeniden uygular ve satırın miktarları ona göre yazılır (G-018, G-019, G-021, G-026): Tam
    /// Geldi Grid'e geleni istenene eşitler ve Trafo'yu 0 yapar, Eksik Geldi Trafo'yu 0 yapar. İrsaliye Grid'e gelen adedi ve
    /// Trafo payını değiştirmemeli: ancak bu yeniden yazımın değeri değiştirmediği satır girer.
    /// </summary>
    private static bool GrideGelenleUyumlu(CekiSatiri satir) => satir.GridDurumuId switch
    {
        (int)GridDurum.TamGeldi => satir.GridGelenAdet > 0m && satir.GridGelenAdet == satir.IstenenAdet && satir.TrafoSevkAdet == 0m,
        (int)GridDurum.EksikGeldi => satir.GridGelenAdet > 0m && satir.GridGelenAdet < satir.IstenenAdet && satir.TrafoSevkAdet == 0m,
        _ => satir.GridGelenAdet > 0m && satir.TrafoSevkAdet > 0m && satir.TrafoSevkAdet <= satir.IstenenAdet &&
             satir.GridGelenAdet + satir.TrafoSevkAdet <= satir.IstenenAdet
    };

    private static decimal KapasiteyleSinirla(decimal ust, decimal? kapasite) => kapasite is { } k ? Math.Min(ust, k) : ust;

    private static GridIrsaliyeGirebilir Engel(string mesaj) => new(0m, mesaj, GridIrsaliyeSevkTuru.Yok, 0m);
}
