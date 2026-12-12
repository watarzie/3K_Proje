namespace _3K.Core.Models;

/// <summary>
/// Dashboard genel bakışının zaman pencereleri ve üst sınırları (saf kural; veritabanı ve saat okumaz). Gün sınırları
/// Türkiye saatine göre verilen "şimdi"den kurulur; hafta Pazartesi 00:00'da başlar. Pencereler [başlangıç, bitiş)
/// yarı açık aralıktır: sorgu ".Date" yerine aralık karşılaştırmasıyla süzer (aynı sonuç, indekse uygun).
/// </summary>
public static class DashboardGenelBakisKurali
{
    /// <summary>Haftalık eğilimdeki hafta sayısı (bu hafta dahil, eskiden yeniye).</summary>
    public const int HaftaSayisi = 12;

    /// <summary>Yaklaşan sevk penceresi: bugün dahil bugün + 14. güne kadar.</summary>
    public const int YaklasanSevkGun = 14;

    /// <summary>Sevk edilen sandık karşılaştırma penceresi (son N gün ile önceki N gün).</summary>
    public const int SevkPenceresiGun = 30;

    /// <summary>Sevk takviminde dönen en fazla kayıt (sabit üst-N özet).</summary>
    public const int SevkTakvimiUstSiniri = 8;

    /// <summary>Onay özetinde dönen en eski bekleyen kayıt sayısı.</summary>
    public const int OnayUstSiniri = 5;

    /// <summary>Son hareketler listesindeki kayıt sayısı.</summary>
    public const int HareketUstSiniri = 10;

    /// <summary><paramref name="zaman"/>'ın içinde bulunduğu haftanın Pazartesi 00:00'ı.</summary>
    public static DateTime HaftaBaslangici(DateTime zaman)
    {
        var gun = zaman.Date;
        // DayOfWeek Pazar = 0; Pazartesi'ye geri sayım: Pzt 0, Sal 1 … Paz 6.
        var geri = ((int)gun.DayOfWeek + 6) % 7;
        return gun.AddDays(-geri);
    }

    /// <summary>Planlanan sevk gününe kalan gün; negatif değer gecikmedir (saat yok sayılır).</summary>
    public static int KalanGun(DateTime planlananSevkTarihi, DateTime bugun) =>
        (planlananSevkTarihi.Date - bugun.Date).Days;

    /// <summary>Eğilim başlangıcından itibaren hafta sırası (0 = en eski hafta). Sorgudaki gruplama anahtarıyla aynıdır.</summary>
    public static int HaftaSirasi(DateTime zaman, DateTime egilimBaslangici) => (zaman - egilimBaslangici).Days / 7;

    /// <summary>"Şimdi"den bütün pencereleri kurar.</summary>
    public static DashboardZamanPencereleri Pencereler(DateTime simdi)
    {
        var bugun = simdi.Date;
        var haftaBasi = HaftaBaslangici(bugun);
        return new DashboardZamanPencereleri(
            Bugun: bugun,
            Yarin: bugun.AddDays(1),
            BuHaftaBasi: haftaBasi,
            GecenHaftaBasi: haftaBasi.AddDays(-7),
            SonrakiHaftaBasi: haftaBasi.AddDays(7),
            YaklasanSevkBitisi: bugun.AddDays(YaklasanSevkGun + 1),
            Son30Baslangici: bugun.AddDays(-(SevkPenceresiGun - 1)),
            Onceki30Baslangici: bugun.AddDays(-(2 * SevkPenceresiGun - 1)),
            EgilimBaslangici: haftaBasi.AddDays(-7 * (HaftaSayisi - 1)));
    }

    /// <summary>
    /// Haftalık eğilimi tam <see cref="HaftaSayisi"/> öğeyle kurar (eskiden yeniye); sayısı gelmeyen hafta 0'dır. Sözlük
    /// anahtarı <see cref="HaftaSirasi"/>'dır; pencere dışı sıra yok sayılır.
    /// </summary>
    public static IReadOnlyList<DashboardHaftaSayaci> HaftalikEgilim(
        DateTime egilimBaslangici,
        IReadOnlyDictionary<int, int> kapananlar,
        IReadOnlyDictionary<int, int> sevkEdilenler)
    {
        ArgumentNullException.ThrowIfNull(kapananlar);
        ArgumentNullException.ThrowIfNull(sevkEdilenler);
        return Enumerable.Range(0, HaftaSayisi)
            .Select(sira => new DashboardHaftaSayaci(
                egilimBaslangici.AddDays(7 * sira),
                kapananlar.GetValueOrDefault(sira),
                sevkEdilenler.GetValueOrDefault(sira)))
            .ToList();
    }
}

/// <summary>Dashboard zaman pencereleri; her bitiş hariçtir.</summary>
public sealed record DashboardZamanPencereleri(
    DateTime Bugun,
    DateTime Yarin,
    DateTime BuHaftaBasi,
    DateTime GecenHaftaBasi,
    DateTime SonrakiHaftaBasi,
    DateTime YaklasanSevkBitisi,
    DateTime Son30Baslangici,
    DateTime Onceki30Baslangici,
    DateTime EgilimBaslangici);

/// <summary>Haftalık eğilimin bir haftası.</summary>
public sealed record DashboardHaftaSayaci(DateTime HaftaBaslangici, int KapananSandik, int SevkEdilenSandik);
