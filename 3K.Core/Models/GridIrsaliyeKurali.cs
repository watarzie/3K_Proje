using System.Globalization;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>
/// Bir seferin sevk ya da kayıt bağlama için uygunluğu (<see cref="GridIrsaliyeKurali.EkDurumu"/>). Yalnız kural sonucudur;
/// veritabanında saklanmaz.
/// </summary>
public enum GridSeferEkDurumu
{
    /// <summary>Sefer yükleniyor: sevk ve bağlama bugünkü gibi eklenir.</summary>
    Yukleniyor,

    /// <summary>Sefer yola çıkmış ve irsaliye ek süresi içinde: eklenen kalem irsaliyeye sonradan eklenmiş sayılır.</summary>
    IrsaliyeyeEk,

    /// <summary>Sefer iptal edilmiş: eklenemez.</summary>
    Iptal,

    /// <summary>Sefer yola çıkmış ama irsaliye ek süresini aşmış: eklenemez, yeni sefer açılır.</summary>
    IrsaliyeEski
}

/// <summary>
/// Grid sefer irsaliyesinin kuralları (Grid Nakliye Faz 3): numara, sonradan ek süresi, revizyon, sınırlar ve mesajlar.
/// İrsaliye sistem içi sevk belgesidir, resmi e-İrsaliye değildir. Numara seferin "yola çıktı" anında verilir ve sonradan
/// eklenen kalemle değişmez; yalnız revizyon numarası artar.
/// </summary>
public static class GridIrsaliyeKurali
{
    /// <summary>"IRS-2026-000123" 15 karakterdir; kolon ileride daha uzun sıraya yer bırakır.</summary>
    public const int IrsaliyeNoEnFazla = 20;

    /// <summary>Yola çıkmış seferin irsaliyesine çıkıştan sonra kaç gün içinde kalem eklenebilir.</summary>
    public const int EkSuresiGun = 30;

    /// <summary>Sefer ekranından tek seferde sefere bağlanabilecek en çok sevk kaydı.</summary>
    public const int BaglamaEnFazla = 200;

    /// <summary>Dönem raporunda en çok sefer; aşılırsa süzgeç daraltılır.</summary>
    public const int RaporEnFazlaSefer = 1000;

    /// <summary>Dönem raporu Excel'inin "Kalemler" sayfasında en çok kalem; aşarsa ilk bu kadarı yazılır ve belirtilir.</summary>
    public const int RaporEnFazlaKalem = 50_000;

    /// <summary>Bağlanacak sevk kaydı seferin açılışından en çok bu kadar gün önce yapılmış olabilir.</summary>
    public const int BaglamaOncesiGun = 1;

    /// <summary>Sevk penceresinde yola çıkmış (irsaliyesi kesilmiş) seferlerin üst sınırı; yükleniyor seferlerden ayrıdır.</summary>
    public const int AcikYoldaSeferEnFazla = 100;

    public const string IptalSevkMesaji = "Sefer iptal edilmiş; sevk eklenemez.";
    public static readonly string IrsaliyeEskiMesaji = $"İrsaliye {EkSuresiGun} günden eski; yeni sefer açın.";
    public const string IrsaliyeyeEkOnayiMesaji =
        "Seçilen sefer yola çıkmış; ürünü mevcut irsaliyeye eklemek için seçimi onaylayın.";
    public const string IrsaliyeNoCakismasiMesaji =
        "İrsaliye numarası aynı anda yola çıkan başka bir seferle çakıştı; tekrar deneyin.";
    public const string IrsaliyeYokMesaji = "İrsaliye yalnız yola çıkmış sefer için alınır.";
    public const string BaglamaTarihMesaji = "Bu sevk kaydı seferin açılışından önce yapılmış; bu araçla gitmiş olamaz.";
    public const string GeriAlinanlarBasligi = "İrsaliye kesildikten sonra geri alınan kalemler";
    public static readonly string KalemSiniriMetni = $"İlk {RaporEnFazlaKalem.ToString("#,##0", CultureInfo.GetCultureInfo("tr-TR"))} kalem";
    public static readonly string BaglamaSayisiMesaji = $"En az 1, en çok {BaglamaEnFazla} farklı sevk kaydı seçilmelidir.";
    public const string BaglanamazKayitMesaji = "Seçilen sevk kayıtlarından biri bulunamadı ya da görüntüleme yetkiniz yok.";
    public const string BaglanmisKayitMesaji =
        "Seçilen sevk kayıtlarından biri başka bir sefere bağlanmış ya da geri alınmış; listeyi yenileyin.";
    public const string RaporBosMesaji = "Seçilen süzgeçlere uyan sefer bulunamadı.";
    public const string RaporBicimiMesaji = "Rapor biçimi pdf veya excel olmalıdır.";
    public const string KimlikKayitliDegil = "Kayıtlı değil";
    public const string KimlikOkunamadi = "Okunamadı";
    public const string CikisYeri = "Grid sahası";
    public const string VarisYeri = "3K";
    public const string BelgeUyarisi = "Bu belge 3K sistem içi sevk belgesidir; resmi e-İrsaliye değildir.";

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
    /// Sefere sevk ya da kayıt eklenebilir mi: yükleniyor sefere her zaman; yola çıkmış sefere çıkıştan sonra
    /// <see cref="EkSuresiGun"/> gün içinde, saat bazlı (<c>CikisTarihi + 30 gün ≥ şimdi</c>, sınır dahil; ön yüz aynı
    /// denetimi yapar); iptal edilmiş sefere hiçbir zaman.
    /// </summary>
    public static GridSeferEkDurumu EkDurumu(GridSeferDurum durum, DateTime? cikisTarihi, DateTime simdi) => durum switch
    {
        GridSeferDurum.Yukleniyor => GridSeferEkDurumu.Yukleniyor,
        GridSeferDurum.Yolda when cikisTarihi is { } cikis && simdi <= cikis.AddDays(EkSuresiGun) => GridSeferEkDurumu.IrsaliyeyeEk,
        GridSeferDurum.Yolda => GridSeferEkDurumu.IrsaliyeEski,
        _ => GridSeferEkDurumu.Iptal
    };

    /// <summary>Eklenemeyen seferin ret mesajı (409); eklenebiliyorsa <c>null</c>.</summary>
    public static string? EkRetMesaji(GridSeferEkDurumu durum) => durum switch
    {
        GridSeferEkDurumu.Iptal => IptalSevkMesaji,
        GridSeferEkDurumu.IrsaliyeEski => IrsaliyeEskiMesaji,
        _ => null
    };

    /// <summary>
    /// Sevk komutunun ön denetimi: <see cref="EkRetMesaji"/> ve ayrıca yola çıkmış sefere ek için kullanıcının açık onayı
    /// (<paramref name="irsaliyeyeEkOnayi"/>; yoksa 409). Yükleniyor seferde onay yok sayılır.
    /// </summary>
    public static string? SevkRetMesaji(GridSeferEkDurumu durum, bool irsaliyeyeEkOnayi) =>
        EkRetMesaji(durum) ?? (durum == GridSeferEkDurumu.IrsaliyeyeEk && !irsaliyeyeEkOnayi ? IrsaliyeyeEkOnayiMesaji : null);

    /// <summary>Ek süresi içindeki yola çıkmış seferin çıkışı bu andan önce olamaz (sorgu süzgeci; <see cref="EkDurumu"/> ile aynı sınır).</summary>
    public static DateTime EkSuresiBaslangici(DateTime simdi) => simdi.AddDays(-EkSuresiGun);

    /// <summary>
    /// İrsaliyeye sonradan kalem eklenince revizyon bir artar; aynı uzlaştırmada ya da aynı bağlamada kaç kalem eklenirse
    /// eklensin tek artıştır. Kalem eklenmediyse revizyon değişmez. İlk kesim revizyon 0'dır.
    /// </summary>
    public static int YeniRevizyonNo(int mevcut, int eklenenKayitSayisi) => eklenenKayitSayisi > 0 ? mevcut + 1 : mevcut;

    /// <summary>
    /// Bağlanabilecek kaydın en erken sevk anı: seferin açılışından <see cref="BaglamaOncesiGun"/> gün önce. Daha önce
    /// sevk edilmiş ürün bu araçla gitmiş olamaz. Sorgu süzgeci ve bağlama denetimi bu sınırı kullanır.
    /// </summary>
    public static DateTime BaglamaTarihSiniri(DateTime seferOlusturma) => seferOlusturma.AddDays(-BaglamaOncesiGun);

    /// <summary>Kayıt sefere bağlanabilir mi (tarih): sevk tarihi <see cref="BaglamaTarihSiniri"/>'ndan önce olamaz.</summary>
    public static bool BaglamaTarihiGecerli(DateTime sevkTarihi, DateTime seferOlusturma) => sevkTarihi >= BaglamaTarihSiniri(seferOlusturma);

    /// <summary>
    /// Kesilmiş irsaliyenin içeriği değişti mi: kaydın miktarı değişti ya da kayıt geri alındı / geri alınmışlıktan çıktı.
    /// Teslim dağıtımı ve parti kapanışı içerik değildir (irsaliyede yazan yük değişmez).
    /// </summary>
    public static bool IcerikDegisti(decimal eskiMiktar, GridSevkKaydiDurum eskiDurum, decimal yeniMiktar, GridSevkKaydiDurum yeniDurum) =>
        eskiMiktar != yeniMiktar || (eskiDurum == GridSevkKaydiDurum.GeriAlindi) != (yeniDurum == GridSevkKaydiDurum.GeriAlindi);

    /// <summary>
    /// İrsaliye PDF'inin "geri alınan kalemler" bölümü: kayıt geri alınmış, irsaliyede yer almış (kesimde vardı ya da
    /// sonradan eklendi) ve geri alma anı (<c>GeriAlinmaTarihi</c>) kesimden sonradır. Kesimden önce geri alınmış kayıt,
    /// sonradan başka bir alanı (ör. parti kapanışı) yazılsa da bölüme girmez.
    /// </summary>
    public static bool KesimSonrasiGeriAlindi(
        GridSevkKaydiDurum durum, DateTime olusturma, DateTime? geriAlinmaTarihi, bool irsaliyeSonrasiEklendi, DateTime irsaliyeTarihi) =>
        durum == GridSevkKaydiDurum.GeriAlindi && (olusturma <= irsaliyeTarihi || irsaliyeSonrasiEklendi) &&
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

    /// <summary>Kayıt bağlama seçimi: 1–<see cref="BaglamaEnFazla"/> kimlik; hepsi pozitif ve tekrarsız.</summary>
    public static bool BaglamaSecimiGecerli(IReadOnlyCollection<int>? kayitIdler) =>
        kayitIdler is { Count: > 0 and <= BaglamaEnFazla } && kayitIdler.All(id => id > 0) &&
        kayitIdler.Distinct().Count() == kayitIdler.Count;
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
