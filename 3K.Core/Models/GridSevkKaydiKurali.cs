using _3K.Core.Entities;
using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>
/// Çeki satırının aktif Grid sevk partisini belirleyen alanların bir anlık görüntüsü. Karşılanan miktar
/// <see cref="GridSahaBekleyenKurali.AktifPartidenKarsilananMiktar(decimal?, decimal?, int, decimal)"/> ile okunur:
/// sayaçsız (eski) partide G-112 istisnası aynen uygulanır.
/// </summary>
public sealed record GridSevkPartiDegerleri(
    decimal? GridSevkMiktari,
    decimal? KarsilananMiktari,
    bool? ErkenSonuclandirildiMi,
    int UcKDurumuId,
    decimal GelenMiktar)
{
    public static GridSevkPartiDegerleri Satirdan(CekiSatiri satir)
    {
        ArgumentNullException.ThrowIfNull(satir);
        return new(satir.GridSevkMiktari, satir.AktifGridSevkKarsilananMiktari,
            satir.AktifGridSevkPartisiErkenSonuclandirildiMi, satir.UcKDurumuId, satir.GelenMiktar);
    }

    /// <summary>Aktif partinin miktarı (en az 0).</summary>
    public decimal PartiMiktari => Math.Max(GridSevkMiktari ?? 0m, 0m);

    public bool PartiVar => PartiMiktari > 0m;

    /// <summary>Aktif partiden 3K'nın karşıladığı miktar, [0, parti] aralığında; parti yoksa 0.</summary>
    public decimal Karsilanan => PartiVar
        ? Math.Clamp(GridSahaBekleyenKurali.AktifPartidenKarsilananMiktar(GridSevkMiktari, KarsilananMiktari, UcKDurumuId, GelenMiktar), 0m, PartiMiktari)
        : 0m;

    public bool ErkenSonuclandi => ErkenSonuclandirildiMi == true;

    /// <summary>Parti alanları (miktar, karşılanan, erken sonuç bayrağı) aynı mı (ipucunun tazelik denetimi).</summary>
    public bool PartiAlanlariAyni(GridSevkPartiDegerleri diger)
    {
        ArgumentNullException.ThrowIfNull(diger);
        return GridSevkMiktari == diger.GridSevkMiktari &&
               KarsilananMiktari == diger.KarsilananMiktari &&
               ErkenSonuclandirildiMi == diger.ErkenSonuclandirildiMi;
    }
}

/// <summary>
/// Bir commit'te satırın partisi hakkında yakalanan ipucu. Uzlaştırma güncel değerlerle yapılır; ipucu yalnız partinin
/// yeni mi yoksa aynı partinin düzeltmesi mi olduğunu ve yeni kaydın seferini/türünü belirler.
/// </summary>
/// <param name="MiktarDegisti">Bu commit parti miktarını (<c>GridSevkMiktari</c>) değiştirdi.</param>
/// <param name="YeniParti">
/// Yeni parti açıldı: sevk komutunun devam kararı (İlk Sevk dışında tür) ya da önceki parti yok/0 iken parti yazıldı.
/// Sevk komutu dışındaki yolların miktar değişikliği aynı partinin düzeltmesidir.
/// </param>
/// <param name="SeferId">Sevk komutunda seçilen sefer (yalnız gerçek sevkte).</param>
/// <param name="PartiTuru">Sevk komutunun parti türü; sevk komutu dışındaki yolda <c>null</c>.</param>
/// <param name="Yeni">
/// Commit'in yazdığı parti değerleri. Satırın güncel parti alanları bunlarla aynıysa ipucu tazedir; değilse sonraki bir
/// commit satırı değiştirmiştir ve ipucu eskidir (saate dayanmayan, belirlenimci denetim): eskimiş ipucu yeni parti
/// açmaz, sefer ve tür vermez.
/// </param>
public sealed record GridSevkIpucu(
    bool MiktarDegisti, bool YeniParti, int? SeferId, GridSevkPartiTuru? PartiTuru, GridSevkPartiDegerleri Yeni)
{
    /// <summary>
    /// Kaydetme anındaki eski ve yeni değerlerden ipucu. <paramref name="sevkPartiTuru"/> sevk komutunun bu satır için
    /// bildirdiği türdür (yoksa <c>null</c>).
    /// </summary>
    public static GridSevkIpucu Yakala(
        GridSevkPartiDegerleri eski, GridSevkPartiDegerleri yeni, GridSevkPartiTuru? sevkPartiTuru, int? seferId)
    {
        ArgumentNullException.ThrowIfNull(eski);
        ArgumentNullException.ThrowIfNull(yeni);
        var devam = sevkPartiTuru is { } tur && tur != GridSevkPartiTuru.IlkSevk;
        return new(
            eski.PartiMiktari != yeni.PartiMiktari,
            yeni.PartiVar && (devam || !eski.PartiVar),
            sevkPartiTuru.HasValue ? seferId : null,
            sevkPartiTuru,
            yeni);
    }

    /// <summary>
    /// Aynı commit'teki iki kaydetmenin ipucu: değişiklikler birleşir, sefer ve tür son sevkten, yazılan değerler son
    /// kaydetmeden gelir.
    /// </summary>
    public GridSevkIpucu Birlestir(GridSevkIpucu sonraki)
    {
        ArgumentNullException.ThrowIfNull(sonraki);
        return new(
            MiktarDegisti || sonraki.MiktarDegisti,
            YeniParti || sonraki.YeniParti,
            sonraki.PartiTuru.HasValue ? sonraki.SeferId : SeferId,
            sonraki.PartiTuru ?? PartiTuru,
            sonraki.Yeni);
    }

    /// <summary>Hiçbir şeyin değişmediğini söyleyen ipucu (yalnız güncel durum uzlaştırılır).</summary>
    public static GridSevkIpucu Degismedi(GridSevkPartiDegerleri yeni) => new(false, false, null, null, yeni);

    /// <summary>İpucu satırın güncel değerleri için hâlâ geçerli mi (sonraki bir commit parti alanlarını değiştirmedi mi).</summary>
    public bool Taze(GridSevkPartiDegerleri guncel) => Yeni.PartiAlanlariAyni(guncel);
}

/// <summary>Kuralın çıktısı: eklenecek yeni kayıtlar ve değeri değişen mevcut kayıtlar.</summary>
public sealed class GridSevkKaydiKarari
{
    public List<GridSevkKaydi> Yeni { get; } = [];
    public List<GridSevkKaydi> Degisen { get; } = [];
    public bool BosMu => Yeni.Count == 0 && Degisen.Count == 0;
}

/// <summary>
/// Grid sevk kayıtlarının tek kuralı (Grid Nakliye Faz 2). Kayıtlar Grid/3K sayaçlarının girdisi değildir: iş commit'i
/// tamamlandıktan sonra satırın GÜNCEL parti değerleriyle durum tabanlı uzlaştırılır (aynı uzlaştırma ikinci kez koşarsa
/// hiçbir şey yazmaz). Saf kuraldır, veritabanı okumaz:
/// <list type="number">
/// <item>Parti temizlendi (<c>GridSevkMiktari</c> boş/0): açık partinin kayıtları kapanır; teslim alınan kısım kalır
/// (Teslim Alındı / Eksik Teslim), hiç alınmayan kayıt Geri Alındı.</item>
/// <item>Yeni parti (ipucunda yeni parti ya da açık parti yokken miktar yazıldı): açık parti son hâliyle kapanır,
/// <c>PartiNo + 1</c> ile parti miktarı kadar tek kayıt yazılır (seçili sefer ya da sefersiz).</item>
/// <item>Aynı partide mutlak düzeltme (G-031): fark = güncel miktar − etkin kayıtların toplamı; artış yeni kayıt, azalış
/// en yeni kayıttan düşülür (tamamı düşülen kayıt Geri Alındı olur, miktarı iz için kalır). Artış kaydı yalnız taze ve
/// miktarı değiştiren ipucunda seçili sefere yazılır; aksi hâlde (sıra dışı ya da başarısız uzlaştırmanın bıraktığı
/// tutarsızlık) sefersiz yazılır. Böylece her uzlaştırmadan sonra etkin parti için etkin kayıtların toplamı
/// <c>GridSevkMiktari</c>'dır; ters sırada yalnız sefer dağılımı kaybolabilir.</item>
/// <item>Karşılama: güncel karşılanan etkin kayıtlara eskiden yeniye (FIFO) dağıtılır (her uzlaştırmada).</item>
/// <item><c>GridSevkMiktari</c> değişmediyse yeni kayıt yazılmaz: kaydı olmayan eski parti ancak miktarı ilk kez
/// değişince kayda girer.</item>
/// </list>
/// </summary>
public static class GridSevkKaydiKurali
{
    /// <summary>
    /// <paramref name="aktifPartiKayitlari"/> satırın en büyük parti numaralı kayıtlarıdır (yoksa boş); kural bu nesneleri
    /// yerinde değiştirir ve değişenleri <see cref="GridSevkKaydiKarari.Degisen"/>'e koyar. Yeni kayıtlarda yalnız parti,
    /// miktar, durum ve sefer alanları doldurulur; satır/proje kopyalarını çağıran yazar.
    /// </summary>
    public static GridSevkKaydiKarari Uzlastir(
        GridSevkPartiDegerleri guncel,
        IReadOnlyList<GridSevkKaydi> aktifPartiKayitlari,
        GridSevkIpucu ipucu)
    {
        ArgumentNullException.ThrowIfNull(guncel);
        ArgumentNullException.ThrowIfNull(aktifPartiKayitlari);
        ArgumentNullException.ThrowIfNull(ipucu);

        var karar = new GridSevkKaydiKarari();
        var aktifPartiNo = aktifPartiKayitlari.Count == 0 ? 0 : aktifPartiKayitlari.Max(k => k.PartiNo);
        var kayitlar = Sirala(aktifPartiKayitlari.Where(k => k.PartiNo == aktifPartiNo));
        var acikParti = kayitlar.Any(Etkin) && !kayitlar.All(k => k.PartiKapandi);
        // Sonraki bir commit parti alanlarını değiştirdiyse ipucu eskidir: yeni parti açmaz, sefer ve tür vermez (o commit'in
        // kendi uzlaştırması ayrıca koşar). Denetim saate değil değerlere dayanır.
        var taze = ipucu.Taze(guncel);
        var yeniParti = taze && ipucu.YeniParti;
        var miktarDegisti = taze && ipucu.MiktarDegisti;
        var seferId = taze ? ipucu.SeferId : null;
        var partiTuru = taze ? ipucu.PartiTuru : null;

        // 1. Parti temizlendi.
        if (!guncel.PartiVar)
        {
            if (acikParti)
                Kapat(kayitlar, Kapanis.Temizlendi, karar);
            return karar;
        }

        // 2. Yeni parti.
        if (yeniParti || (!acikParti && miktarDegisti))
        {
            if (acikParti)
                Kapat(kayitlar, Kapanis.Yenilendi, karar);
            var yeni = YeniKayit(aktifPartiNo + 1, Tur(partiTuru, aktifPartiNo + 1), guncel.PartiMiktari, seferId);
            karar.Yeni.Add(yeni);
            Dagit([yeni], guncel, karar);
            return karar;
        }

        // 5. Kaydı olmayan ya da kapanmış parti, miktarı değişmeden: yeni kayıt yok.
        if (!acikParti)
            return karar;

        // 3. Aynı partide mutlak düzeltme; taze miktar ipucu yoksa da toplam onarılır (sefersiz).
        var etkinler = kayitlar.Where(Etkin).ToList();
        var fark = guncel.PartiMiktari - etkinler.Sum(k => k.Miktar);
        if (fark != 0m)
        {
            if (fark > 0m)
            {
                var ek = YeniKayit(aktifPartiNo, kayitlar[0].PartiTuru, fark, miktarDegisti ? seferId : null);
                karar.Yeni.Add(ek);
                kayitlar.Add(ek);
            }
            else
            {
                Azalt(etkinler, -fark, karar);
            }
        }

        // 4. Karşılama.
        Dagit(kayitlar, guncel, karar);
        return karar;
    }

    /// <summary>Geri alınmamış (sefer toplamına ve parti toplamına giren) kayıt.</summary>
    public static bool Etkin(GridSevkKaydi kayit) => kayit.Durum != GridSevkKaydiDurum.GeriAlindi;

    /// <summary>Sevk komutu dışındaki yolda parti türü: ilk partide İlk Sevk, sonrakilerde Bilinmiyor.</summary>
    public static GridSevkPartiTuru Tur(GridSevkPartiTuru? sevkPartiTuru, int partiNo) =>
        sevkPartiTuru ?? (partiNo <= 1 ? GridSevkPartiTuru.IlkSevk : GridSevkPartiTuru.Bilinmiyor);

    /// <summary>
    /// Satır silinirken kaydın son durumu (satır ve proje silme yolları; uzlaştırma artık koşamaz): hiç teslim
    /// alınmamış kayıt Geri Alındı, kısmen alınmış Eksik Teslim, tamamı alınmış Teslim Alındı.
    /// </summary>
    public static GridSevkKaydiDurum SilinenSatirDurumu(decimal miktar, decimal teslimAlinan) =>
        teslimAlinan <= 0m ? GridSevkKaydiDurum.GeriAlindi
        : teslimAlinan < miktar ? GridSevkKaydiDurum.EksikTeslim
        : GridSevkKaydiDurum.TeslimAlindi;

    private enum Kapanis
    {
        /// <summary>Partinin yerine yeni parti açıldı: alınmayan kayıt teslim alınmamış sayılır.</summary>
        Yenilendi,

        /// <summary>Parti temizlendi (Gelmedi, İptal, Siparişte, sıfırlama…): alınmayan kayıt geri alınır.</summary>
        Temizlendi
    }

    /// <summary>
    /// Açık partiyi son uzlaştırılmış teslim miktarlarıyla kapatır: tamamı alınan Teslim Alındı, kısmen alınan Eksik
    /// Teslim, hiç alınmayan Teslim Alınmadı (temizlenen partide Geri Alındı). Partinin bütün kayıtları kapanmış işaretlenir.
    /// </summary>
    private static void Kapat(List<GridSevkKaydi> kayitlar, Kapanis kapanis, GridSevkKaydiKarari karar)
    {
        foreach (var kayit in kayitlar)
        {
            if (Etkin(kayit))
            {
                var durum = kayit.TeslimAlinanMiktar >= kayit.Miktar ? GridSevkKaydiDurum.TeslimAlindi
                    : kayit.TeslimAlinanMiktar > 0m ? GridSevkKaydiDurum.EksikTeslim
                    : kapanis == Kapanis.Temizlendi ? GridSevkKaydiDurum.GeriAlindi
                    : GridSevkKaydiDurum.TeslimAlinmadi;
                Yaz(kayit, kayit.TeslimAlinanMiktar, durum, karar);
            }
            if (!kayit.PartiKapandi)
            {
                kayit.PartiKapandi = true;
                Isaretle(kayit, karar);
            }
        }
    }

    /// <summary>
    /// 4. Karşılanan miktarı etkin kayıtlara eskiden yeniye dağıtır: tamamı alınan Teslim Alındı; erken sonuçlanmış
    /// partide kısmen alınan Eksik Teslim, hiç alınmayan Teslim Alınmadı; açık partide alınmayan kısmı olan kayıt Yolda.
    /// 3K geri alması partiyi yeniden açınca kayıtlar Yolda'ya döner.
    /// </summary>
    private static void Dagit(List<GridSevkKaydi> kayitlar, GridSevkPartiDegerleri guncel, GridSevkKaydiKarari karar)
    {
        var kalan = guncel.Karsilanan;
        foreach (var kayit in kayitlar.Where(Etkin))
        {
            var alinan = Math.Min(kayit.Miktar, kalan);
            kalan -= alinan;
            var durum = alinan == kayit.Miktar ? GridSevkKaydiDurum.TeslimAlindi
                : !guncel.ErkenSonuclandi ? GridSevkKaydiDurum.Yolda
                : alinan > 0m ? GridSevkKaydiDurum.EksikTeslim
                : GridSevkKaydiDurum.TeslimAlinmadi;
            Yaz(kayit, alinan, durum, karar);
        }
    }

    /// <summary>Azalış en yeni kayıttan başlayarak düşülür; tamamı düşülen kayıt Geri Alındı olur ve miktarı iz için kalır.</summary>
    private static void Azalt(List<GridSevkKaydi> etkinler, decimal azalis, GridSevkKaydiKarari karar)
    {
        for (var i = etkinler.Count - 1; i >= 0 && azalis > 0m; i--)
        {
            var kayit = etkinler[i];
            if (kayit.Miktar <= azalis)
            {
                azalis -= kayit.Miktar;
                Yaz(kayit, 0m, GridSevkKaydiDurum.GeriAlindi, karar);
                continue;
            }

            kayit.Miktar -= azalis;
            azalis = 0m;
            Isaretle(kayit, karar);
        }
    }

    private static void Yaz(GridSevkKaydi kayit, decimal alinan, GridSevkKaydiDurum durum, GridSevkKaydiKarari karar)
    {
        if (kayit.TeslimAlinanMiktar == alinan && kayit.Durum == durum)
            return;
        kayit.TeslimAlinanMiktar = alinan;
        kayit.Durum = durum;
        Isaretle(kayit, karar);
    }

    private static void Isaretle(GridSevkKaydi kayit, GridSevkKaydiKarari karar)
    {
        if (!karar.Yeni.Contains(kayit) && !karar.Degisen.Contains(kayit))
            karar.Degisen.Add(kayit);
    }

    /// <summary>Eskiden yeniye: kayıtlı olanlar kimlik sırasıyla, henüz yazılmamışlar (kimlik 0) en sonda.</summary>
    private static List<GridSevkKaydi> Sirala(IEnumerable<GridSevkKaydi> kayitlar) =>
        kayitlar.OrderBy(k => k.Id == 0 ? 1 : 0).ThenBy(k => k.Id).ToList();

    private static GridSevkKaydi YeniKayit(int partiNo, GridSevkPartiTuru tur, decimal miktar, int? seciliSeferId) => new()
    {
        PartiNo = partiNo,
        PartiTuru = tur,
        Miktar = miktar,
        TeslimAlinanMiktar = 0m,
        Durum = GridSevkKaydiDurum.Yolda,
        GridSeferiId = seciliSeferId
    };
}
