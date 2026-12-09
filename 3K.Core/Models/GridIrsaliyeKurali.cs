using System.Globalization;
using System.Linq.Expressions;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>
/// Bir seferin mevcut irsaliyeye ek için uygunluğu (<see cref="GridIrsaliyeKurali.EkDurumu"/>). Yalnız kural sonucudur;
/// veritabanında saklanmaz.
/// </summary>
public enum GridSeferEkDurumu
{
    /// <summary>
    /// Sefer yükleniyor (yalnız Faz 5 öncesi kayıt; Faz 5'ten beri sefer yalnız irsaliye oluşturmayla, doğrudan yolda doğar):
    /// irsaliyesi olmadığı için ek yapılamaz.
    /// </summary>
    Yukleniyor,

    /// <summary>Sefer yola çıkmış ve irsaliye ek süresi içinde: eklenen kalem irsaliyeye sonradan eklenmiş sayılır.</summary>
    IrsaliyeyeEk,

    /// <summary>Sefer iptal edilmiş: eklenemez.</summary>
    Iptal,

    /// <summary>Sefer yola çıkmış ama irsaliye ek süresini aşmış: eklenemez, yeni sefer açılır.</summary>
    IrsaliyeEski
}

/// <summary>
/// Grid sefer irsaliyesinin kuralları (Grid Nakliye Faz 3, Faz 5): numara, sonradan ek süresi, revizyon, sınırlar ve
/// mesajlar. İrsaliye sistem içi sevk belgesidir, resmi e-İrsaliye değildir. Faz 5'ten beri sefer yalnız Grid Sahası'nda
/// irsaliye oluşturulunca açılır: numara o anda verilir, sefer doğrudan yoldadır ve sonradan eklenen kalemle numara
/// değişmez; yalnız revizyon numarası artar.
/// </summary>
public static class GridIrsaliyeKurali
{
    /// <summary>"IRS-2026-000123" 15 karakterdir; kolon ileride daha uzun sıraya yer bırakır.</summary>
    public const int IrsaliyeNoEnFazla = 20;

    /// <summary>Yola çıkmış seferin irsaliyesine çıkıştan sonra kaç gün içinde kalem eklenebilir.</summary>
    public const int EkSuresiGun = 30;

    /// <summary>
    /// Tek irsaliye isteğinde en çok yeni sevk kalemi (çeki satırı). İrsaliye kayıt tablosunu ve satırları tek Serializable
    /// transaction'da tutar; izole PostgreSQL ölçümünde (03.12.2026) 200 kalem ~1,6-1,9 sn, 300 kalem ~3,3 sn, 500 kalem
    /// ~8 sn sürdü. Bu sürede eşzamanlı Grid sevklerinin commit sonrası uzlaştırması tablo kilidini bekler (en çok iki kez
    /// 5 sn) ve uzun transaction eşzamanlı Grid/3K yazımıyla Serializable çakışmasına (409) daha açıktır; sınır birkaç
    /// saniyenin altında kalacak biçimde seçildi. Ön yüz aynı değeri kullanır.
    /// </summary>
    public const int KalemEnFazla = 200;

    /// <summary>Tek irsaliye isteğinde en çok irsaliyesiz sevk kaydı (bağlama); kalem sınırıyla aynı sabit.</summary>
    public const int KayitEnFazla = KalemEnFazla;

    /// <summary>İrsaliye miktarlarının en çok ondalık basamağı (Grid sevk miktarıyla aynı, G-011).</summary>
    public const int MiktarOndalikBasamak = 4;

    /// <summary>Dönem raporunda en çok sefer; aşılırsa süzgeç daraltılır.</summary>
    public const int RaporEnFazlaSefer = 1000;

    /// <summary>Dönem raporu Excel'inin "Kalemler" sayfasında en çok kalem; aşarsa ilk bu kadarı yazılır ve belirtilir.</summary>
    public const int RaporEnFazlaKalem = 50_000;

    /// <summary>"Mevcut irsaliyeye ekle" penceresinde listelenen en çok sefer (ek süresi içinde yola çıkmış seferler).</summary>
    public const int EklenebilirSeferEnFazla = 100;

    public const string IptalSevkMesaji = "Sefer iptal edilmiş; irsaliyeye ekleme yapılamaz.";
    public static readonly string IrsaliyeEskiMesaji = $"İrsaliye {EkSuresiGun} günden eski; yeni irsaliye oluşturun.";
    public const string IrsaliyesizSeferMesaji = "Bu seferin irsaliyesi yok; ekleme yapılamaz.";
    public const string IrsaliyeNoCakismasiMesaji =
        "İrsaliye numarası aynı anda oluşturulan başka bir irsaliyeyle çakıştı; tekrar deneyin.";
    public const string IrsaliyeYokMesaji = "İrsaliye yalnız yola çıkmış sefer için alınır.";
    public const string GeriAlinanlarBasligi = "İrsaliye kesildikten sonra geri alınan kalemler";
    public static readonly string KalemSiniriMetni = $"İlk {RaporEnFazlaKalem.ToString("#,##0", CultureInfo.GetCultureInfo("tr-TR"))} kalem";
    public static readonly string SecimMesaji =
        $"En az bir kalem ya da irsaliyesiz sevk kaydı seçilmelidir (en çok {KalemEnFazla} kalem ve {KayitEnFazla} kayıt).";
    public const string TekrarliKalemMesaji = "Aynı ürün irsaliyede birden çok kez seçilemez.";
    public const string TekrarliKayitMesaji = "Aynı sevk kaydı birden çok kez seçilemez.";
    public static readonly string MiktarMesaji =
        $"Kalem miktarı 0'dan büyük olmalı ve en çok {MiktarOndalikBasamak} ondalık basamak içermelidir.";
    public const string IslemAnahtariMesaji = "İşlem anahtarı zorunludur.";
    public const string TekrarFarkliMesaji = "İşlem anahtarı farklı bir irsaliye isteği için kullanılmış.";
    public const string EngelMesaji = "Seçilen kalemlerden bazıları irsaliyeye giremiyor; hiçbir şey kaydedilmedi.";
    public const string EsZamanliMesaji =
        "İrsaliye sırasında seçilen ürünler ya da sevk kayıtları başka bir işlemle değişti; hiçbir şey kaydedilmedi. Listeyi yenileyip tekrar deneyin.";
    public const string KayitBulunamadiMesaji = "Sevk kaydı bulunamadı.";
    public const string KilitMesgulMesaji = "Başka bir irsaliye işlemi sürüyor; birkaç saniye sonra tekrar deneyin. Hiçbir şey kaydedilmedi.";
    public const string KayitBaglanmisMesaji =
        "Sevk kaydı irsaliyeye eklenemez: başka bir irsaliyede, 3K'da (kısmen de olsa) teslim alınmış, kapanmış ya da geri alınmış; listeyi yenileyin.";
    public static readonly string KayitMiktarMesaji =
        $"Sevk kaydından seçilen miktar 0'dan büyük olmalı ve en çok {MiktarOndalikBasamak} ondalık basamak içermelidir.";
    public const string KismiUcKIslemMesaji =
        "Ürün için 3K tarafında işlem yapılmış; sevk kaydının bir kısmı geri alınamaz. Kaydın tamamını seçin.";
    public const string KismiPartiUyusmuyorMesaji =
        "Sevk kaydı ürünün yoldaki sevkiyle uyuşmuyor; kaydın bir kısmı geri alınamaz. Listeyi yenileyin.";
    public const string GizliKalemExcelMesaji =
        "Bu irsaliyede görüntüleme yetkiniz olmayan proje tiplerinden kalem var; irsaliye Excel'i alınamaz.";
    public const string RevizyonEkiYokMesaji = "Bu revizyonda eklenen kalem yok.";
    public const string RevizyonMesaji = "Revizyon 1 ya da daha büyük olmalıdır.";
    public const string RaporBosMesaji = "Seçilen süzgeçlere uyan sefer bulunamadı.";
    public const string RaporBicimiMesaji = "Rapor biçimi pdf veya excel olmalıdır.";
    public const string KimlikKayitliDegil = "Kayıtlı değil";
    public const string KimlikOkunamadi = "Okunamadı";
    public const string CikisYeri = "Grid sahası";
    public const string VarisYeri = "3K";
    public const string BelgeUyarisi = "Bu belge 3K sistem içi sevk belgesidir; resmi e-İrsaliye değildir.";

    /// <summary>
    /// İrsaliyesiz (irsaliyeye bağlanabilir) sevk kaydı: sefersiz, yolda (teslim alınan, eksik kapanan, teslim alınmayan ve
    /// geri alınan değil), 3K'ya hiçbir kısmı ulaşmamış (açık partide kısmen teslim alınmış kayıt Yolda kalır ama araç 3K'ya
    /// varmıştır; irsaliyeye eklenmez), partisi kapanmamış ve projesi duran. Grid Sahası listesi, kapsamı,
    /// özet sayısı, satırın irsaliyesiz kayıt kimlikleri ve irsaliye komutunun kayıt denetimi bu tek tanımı kullanır (sorguda
    /// SQL'e çevrilir; komutta <see cref="IrsaliyesizMi"/>).
    /// </summary>
    public static readonly Expression<Func<Entities.GridSevkKaydi, bool>> IrsaliyesizKayitIfadesi =
        k => k.GridSeferiId == null && k.Durum == GridSevkKaydiDurum.Yolda && k.TeslimAlinanMiktar == 0 && !k.PartiKapandi &&
             k.ProjeId != null;

    private static readonly Func<Entities.GridSevkKaydi, bool> IrsaliyesizDerlenmis = IrsaliyesizKayitIfadesi.Compile();

    /// <summary>Kayıt irsaliyesiz mi (<see cref="IrsaliyesizKayitIfadesi"/> ile aynı tanım, bellekteki kayıt için).</summary>
    public static bool IrsaliyesizMi(Entities.GridSevkKaydi kayit) => IrsaliyesizDerlenmis(kayit);

    /// <summary>Seçilen miktar kaydın miktarını aşıyor (kayıt bazında engel, 409).</summary>
    public static string KayitMiktarFazlaMesaji(decimal kayitMiktari) =>
        $"Seçilen miktar, sevk kaydının miktarını ({GridSeferBelgeKurali.Sayi(kayitMiktari)}) aşıyor.";

    /// <summary>
    /// İsteğin bağlayacağı bütün kayıt kimlikleri: miktarsız seçim (<paramref name="kayitIdler"/>, kaydın tamamı) ve
    /// miktarlı seçim (<paramref name="kayitlar"/>). Sınır, tekrarsızlık, kilit ve yetki bu birleşik listeyle denetlenir.
    /// </summary>
    public static IReadOnlyList<int> KayitIdleri(IReadOnlyCollection<int>? kayitIdler, IReadOnlyCollection<GridIrsaliyeKayitSecimi?>? kayitlar) =>
        [.. kayitIdler ?? [], .. (kayitlar ?? []).Where(k => k is not null).Select(k => k!.KayitId)];

    public static string RaporSiniriMesaji(int seferSayisi) =>
        $"Süzgece uyan {seferSayisi} sefer var; bir raporda en çok {RaporEnFazlaSefer} sefer olabilir. Süzgeci daraltın.";

    /// <summary>İrsaliye numarası: yola çıkış yılı ve o yılın sırası (ör. IRS-2026-000123); benzersizdir.</summary>
    public static string IrsaliyeNo(int yil, int sira) => $"IRS-{yil}-{sira:D6}";

    public static string YilOneki(int yil) => $"IRS-{yil}-";

    /// <summary>Yılın son irsaliye numarasından sonraki numara; o yıl için ilk irsaliyeyse 1.</summary>
    public static string SonrakiIrsaliyeNo(int yil, string? yilinSonNumarasi)
    {
        var onek = YilOneki(yil);
        var sira = yilinSonNumarasi != null && yilinSonNumarasi.StartsWith(onek, StringComparison.Ordinal) &&
                   int.TryParse(yilinSonNumarasi.AsSpan(onek.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var son)
            ? son + 1
            : 1;
        return IrsaliyeNo(yil, sira);
    }

    /// <summary>
    /// Seferin ek durumu: yola çıkmış sefere çıkıştan sonra <see cref="EkSuresiGun"/> gün içinde, saat bazlı
    /// (<c>CikisTarihi + 30 gün ≥ şimdi</c>, sınır dahil; ön yüz aynı denetimi yapar) mevcut irsaliyeye eklenir; iptal
    /// edilmiş sefere hiçbir zaman. Yükleniyor (Faz 5 öncesi) seferin irsaliyesi yoktur (<see cref="EkRetMesaji"/>).
    /// </summary>
    public static GridSeferEkDurumu EkDurumu(GridSeferDurum durum, DateTime? cikisTarihi, DateTime simdi) => durum switch
    {
        GridSeferDurum.Yukleniyor => GridSeferEkDurumu.Yukleniyor,
        GridSeferDurum.Yolda when cikisTarihi is { } cikis && simdi <= cikis.AddDays(EkSuresiGun) => GridSeferEkDurumu.IrsaliyeyeEk,
        GridSeferDurum.Yolda => GridSeferEkDurumu.IrsaliyeEski,
        _ => GridSeferEkDurumu.Iptal
    };

    /// <summary>
    /// Mevcut irsaliyeye eklenemeyen seferin ret mesajı (409); eklenebiliyorsa <c>null</c>. Yalnız ek süresi içindeki yola
    /// çıkmış sefere eklenir; irsaliyesi olmayan (Faz 5 öncesi yükleniyor) sefere eklenmez.
    /// </summary>
    public static string? EkRetMesaji(GridSeferEkDurumu durum) => durum switch
    {
        GridSeferEkDurumu.IrsaliyeyeEk => null,
        GridSeferEkDurumu.Iptal => IptalSevkMesaji,
        GridSeferEkDurumu.IrsaliyeEski => IrsaliyeEskiMesaji,
        _ => IrsaliyesizSeferMesaji
    };

    /// <summary>Ek süresi içindeki yola çıkmış seferin çıkışı bu andan önce olamaz (sorgu süzgeci; <see cref="EkDurumu"/> ile aynı sınır).</summary>
    public static DateTime EkSuresiBaslangici(DateTime simdi) => simdi.AddDays(-EkSuresiGun);

    /// <summary>
    /// İrsaliyenin içeriği değişince revizyon bir artar; aynı uzlaştırmada, aynı ekte ya da aynı düzenlemede kaç kalem
    /// değişirse değişsin tek artıştır. Değişiklik yoksa revizyon değişmez. İlk kesim revizyon 0'dır.
    /// </summary>
    public static int YeniRevizyonNo(int mevcut, int degisenSayisi) => degisenSayisi > 0 ? mevcut + 1 : mevcut;

    /// <summary>
    /// İrsaliye isteğinin seçimi: en az bir kalem ya da kayıt; en çok <see cref="KalemEnFazla"/> kalem ve
    /// <see cref="KayitEnFazla"/> kayıt; kimlikler pozitif.
    /// </summary>
    public static bool SecimGecerli(IReadOnlyCollection<int>? kalemSatirIdleri, IReadOnlyCollection<int>? kayitIdler)
    {
        var kalem = kalemSatirIdleri?.Count ?? 0;
        var kayit = kayitIdler?.Count ?? 0;
        return kalem + kayit > 0 && kalem <= KalemEnFazla && kayit <= KayitEnFazla &&
               (kalemSatirIdleri ?? []).All(id => id > 0) && (kayitIdler ?? []).All(id => id > 0);
    }

    /// <summary>Kimlikler tekrarsız mı (aynı çeki satırı ya da aynı kayıt iki kez seçilemez).</summary>
    public static bool Tekrarsiz(IReadOnlyCollection<int>? idler) => idler is null || idler.Distinct().Count() == idler.Count;

    /// <summary>Kalem miktarı: 0'dan büyük, en çok <see cref="MiktarOndalikBasamak"/> ondalık basamak.</summary>
    public static bool MiktarGecerli(decimal miktar) =>
        miktar > 0m && decimal.Round(miktar, MiktarOndalikBasamak) == miktar;

    /// <summary>
    /// Kesilmiş irsaliyenin içeriği değişti mi: kaydın miktarı değişti ya da kayıt geri alındı / geri alınmışlıktan çıktı.
    /// Teslim dağıtımı ve parti kapanışı içerik değildir (irsaliyede yazan yük değişmez).
    /// </summary>
    public static bool IcerikDegisti(decimal eskiMiktar, GridSevkKaydiDurum eskiDurum, decimal yeniMiktar, GridSevkKaydiDurum yeniDurum) =>
        eskiMiktar != yeniMiktar || (eskiDurum == GridSevkKaydiDurum.GeriAlindi) != (yeniDurum == GridSevkKaydiDurum.GeriAlindi);

    /// <summary>
    /// İrsaliye PDF'inin "geri alınan kalemler" bölümü: kayıt geri alınmış, irsaliyede yer almış (kesimde vardı, sonradan
    /// eklendi ya da irsaliyeye girdiği revizyon yazılı) ve geri alma anı (<c>GeriAlinmaTarihi</c>) kesimden sonradır.
    /// Faz 5'te irsaliyeyle aynı işlemde yazılan kaydın oluşturma anı kesimden birkaç milisaniye sonra olabildiği için
    /// <paramref name="eklendigiRevizyonNo"/> ayrıca sayılır. Kesimden önce geri alınmış kayıt, sonradan başka bir alanı
    /// (ör. parti kapanışı) yazılsa da bölüme girmez.
    /// </summary>
    public static bool KesimSonrasiGeriAlindi(
        GridSevkKaydiDurum durum, DateTime olusturma, DateTime? geriAlinmaTarihi, bool irsaliyeSonrasiEklendi, int? eklendigiRevizyonNo,
        DateTime irsaliyeTarihi) =>
        durum == GridSevkKaydiDurum.GeriAlindi &&
        (olusturma <= irsaliyeTarihi || irsaliyeSonrasiEklendi || eklendigiRevizyonNo.HasValue) &&
        geriAlinmaTarihi > irsaliyeTarihi;

    /// <summary>
    /// Kaydın geri alınma anı: Geri Alındı'ya geçerken <paramref name="simdi"/>, Geri Alındı'dan çıkarken boş, durum
    /// değişmediyse mevcut değer. Uzlaştırma, satır silme ve proje silme aynı kuralı kullanır.
    /// </summary>
    public static DateTime? GeriAlinmaTarihi(GridSevkKaydiDurum eskiDurum, GridSevkKaydiDurum yeniDurum, DateTime? mevcut, DateTime simdi) =>
        (eskiDurum == GridSevkKaydiDurum.GeriAlindi, yeniDurum == GridSevkKaydiDurum.GeriAlindi) switch
        {
            (false, true) => simdi,
            (true, false) => null,
            _ => mevcut
        };
}

/// <summary>Grid sefer ve sevk kaydı enum'larının rapor etiketleri (raporda enum adı yazılmaz).</summary>
public static class GridSeferEtiketleri
{
    public static string Durum(GridSeferDurum durum) => durum switch
    {
        GridSeferDurum.Yukleniyor => "Yükleniyor",
        GridSeferDurum.Yolda => "Yolda",
        GridSeferDurum.Iptal => "İptal",
        _ => "-"
    };

    public static string KayitDurumu(GridSevkKaydiDurum durum) => durum switch
    {
        GridSevkKaydiDurum.Yolda => "Yolda",
        GridSevkKaydiDurum.TeslimAlindi => "Teslim Alındı",
        GridSevkKaydiDurum.EksikTeslim => "Eksik Teslim",
        GridSevkKaydiDurum.TeslimAlinmadi => "Teslim Alınmadı",
        GridSevkKaydiDurum.GeriAlindi => "Geri Alındı",
        _ => "-"
    };

    public static string PartiTuru(GridSevkPartiTuru tur) => tur switch
    {
        GridSevkPartiTuru.IlkSevk => "İlk Sevk",
        GridSevkPartiTuru.ParcaliDevam => "Parçalı Devam",
        GridSevkPartiTuru.EksikTamamlama => "Eksik Tamamlama",
        GridSevkPartiTuru.YenidenSevk => "Yeniden Sevk",
        GridSevkPartiTuru.TransferTelafi => "Transfer Telafisi",
        GridSevkPartiTuru.Bilinmiyor => "Bilinmiyor",
        _ => "-"
    };
}
