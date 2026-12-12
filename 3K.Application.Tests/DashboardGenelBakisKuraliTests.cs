using System.Reflection;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Dashboard genel bakışının saf kuralları: hafta Pazartesi başlar, pencereler yarı açık, kalan gün saat yok sayar,
/// eğilim tam 12 haftadır ve boş hafta 0'dır; Finans/Ambalaj onay kaydı dashboard'a girmez; proje tipi süzgeci bütün
/// tiplerde sorguyu değiştirmez.
/// </summary>
public sealed class DashboardGenelBakisKuraliTests
{
    [Theory]
    [InlineData("2026-12-14 09:30", "2026-12-14")] // Pazartesi
    [InlineData("2026-12-12 23:59", "2026-12-07")] // Cumartesi
    [InlineData("2026-12-13 00:00", "2026-12-07")] // Pazar haftanın son günüdür
    [InlineData("2026-01-01 12:00", "2025-12-29")] // yıl geçişi
    public void HaftaBaslangici_PazartesiGeceYarisi(string zaman, string beklenen)
    {
        var sonuc = DashboardGenelBakisKurali.HaftaBaslangici(DateTime.Parse(zaman));
        Assert.Equal(DateTime.Parse(beklenen), sonuc);
        Assert.Equal(DayOfWeek.Monday, sonuc.DayOfWeek);
        Assert.Equal(TimeSpan.Zero, sonuc.TimeOfDay);
    }

    [Theory]
    [InlineData("2026-12-12 23:00", "2026-12-12 08:00", 0)]
    [InlineData("2026-12-13 00:01", "2026-12-12 23:59", 1)]
    [InlineData("2026-12-09 18:00", "2026-12-12 08:00", -3)]
    [InlineData("2026-12-26 00:00", "2026-12-12 23:59", 14)]
    public void KalanGun_SaatYokSayilir_NegatifGecikme(string planlanan, string bugun, int beklenen) =>
        Assert.Equal(beklenen, DashboardGenelBakisKurali.KalanGun(DateTime.Parse(planlanan), DateTime.Parse(bugun)));

    [Fact]
    public void Pencereler_BugundenKurulur_BitislerHaric()
    {
        // 12.12.2026 Cumartesi 15:40.
        var p = DashboardGenelBakisKurali.Pencereler(new DateTime(2026, 12, 12, 15, 40, 0));
        Assert.Equal(new DateTime(2026, 12, 12), p.Bugun);
        Assert.Equal(new DateTime(2026, 12, 13), p.Yarin);
        Assert.Equal(new DateTime(2026, 12, 7), p.BuHaftaBasi);
        Assert.Equal(new DateTime(2026, 11, 30), p.GecenHaftaBasi);
        Assert.Equal(new DateTime(2026, 12, 14), p.SonrakiHaftaBasi);
        // Yaklaşan: bugün ≤ gün ≤ bugün + 14 → bitiş (hariç) bugün + 15.
        Assert.Equal(new DateTime(2026, 12, 27), p.YaklasanSevkBitisi);
        // Son 30 gün: bugün-29 .. bugün; önceki 30 gün: bugün-59 .. bugün-30.
        Assert.Equal(new DateTime(2026, 11, 13), p.Son30Baslangici);
        Assert.Equal(new DateTime(2026, 10, 14), p.Onceki30Baslangici);
        Assert.Equal(30, (p.Yarin - p.Son30Baslangici).Days);
        Assert.Equal(30, (p.Son30Baslangici - p.Onceki30Baslangici).Days);
        // Eğilim: 12 hafta, bu hafta son hafta.
        Assert.Equal(new DateTime(2026, 9, 21), p.EgilimBaslangici);
        Assert.Equal(DashboardGenelBakisKurali.HaftaSayisi * 7, (p.SonrakiHaftaBasi - p.EgilimBaslangici).Days);
    }

    [Fact]
    public void HaftalikEgilim_Tam12Oge_EskidenYeniye_BosHaftaSifir_PencereDisiYokSayilir()
    {
        var baslangic = new DateTime(2026, 9, 21);
        var egilim = DashboardGenelBakisKurali.HaftalikEgilim(
            baslangic,
            new Dictionary<int, int> { [0] = 2, [11] = 5, [12] = 99, [-1] = 99 },
            new Dictionary<int, int> { [3] = 4 });

        Assert.Equal(12, egilim.Count);
        Assert.Equal(Enumerable.Range(0, 12).Select(i => baslangic.AddDays(7 * i)), egilim.Select(h => h.HaftaBaslangici));
        Assert.Equal([2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5], egilim.Select(h => h.KapananSandik));
        Assert.Equal([0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0, 0], egilim.Select(h => h.SevkEdilenSandik));
        Assert.All(egilim, h => Assert.Equal(DayOfWeek.Monday, h.HaftaBaslangici.DayOfWeek));
    }

    [Theory]
    [InlineData("2026-09-21 00:00", 0)]
    [InlineData("2026-09-27 23:59", 0)]
    [InlineData("2026-09-28 00:00", 1)]
    [InlineData("2026-12-13 23:59", 11)]
    public void HaftaSirasi_GunFarkiYediyeBolunur(string zaman, int beklenen) =>
        Assert.Equal(beklenen, DashboardGenelBakisKurali.HaftaSirasi(DateTime.Parse(zaman), new DateTime(2026, 9, 21)));

    [Theory]
    [InlineData(OnayIslemKodlari.FinansPoIsOnayi, OnayReferansTipleri.FinansPoOnayTalebi, false)]
    [InlineData(OnayIslemKodlari.FinansPoIsOnayi, null, false)]
    [InlineData(OnayIslemKodlari.Genel, OnayReferansTipleri.FinansPoOnayTalebi, false)]
    [InlineData(OnayIslemKodlari.SandikKilidiAc, OnayReferansTipleri.Sandik, true)]
    [InlineData(OnayIslemKodlari.CekiRevizyonuUygula, OnayReferansTipleri.CekiRevizyonTalebi, true)]
    [InlineData(OnayIslemKodlari.Genel, null, true)]
    public void OnayKurali_FinansKaydiGorunmez_IfadeBellektekiKararlaAyni(string islemKodu, string? referansTipi, bool gorunur)
    {
        Assert.Equal(gorunur, DashboardOnayKurali.Gorunur(islemKodu, referansTipi));
        var kayit = new OnayBekleyenIslem { IslemKodu = islemKodu, ReferansTipi = referansTipi };
        Assert.Equal(gorunur, DashboardOnayKurali.GorunurIfadesi.Compile()(kayit));
    }

    [Fact]
    public void OnayKurali_FinansVeAmbalajSabitlerininHepsiHaricListesinde()
    {
        // Yeni bir Finans/Ambalaj onay kodu ya da referans tipi eklenince dashboard'dan çıkarılması unutulmasın.
        static IEnumerable<string> Sabitler(Type tip) => tip.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Where(d => d.Contains("FINANS", StringComparison.OrdinalIgnoreCase) ||
                        d.Contains("AMBALAJ", StringComparison.OrdinalIgnoreCase));

        var kodlar = Sabitler(typeof(OnayIslemKodlari)).ToList();
        var referanslar = Sabitler(typeof(OnayReferansTipleri)).ToList();
        Assert.NotEmpty(kodlar);
        Assert.NotEmpty(referanslar);
        Assert.All(kodlar, k => Assert.Contains(k, DashboardOnayKurali.HaricIslemKodlari));
        Assert.All(referanslar, r => Assert.Contains(r, DashboardOnayKurali.HaricReferansTipleri));
    }

    [Fact]
    public void ProjeTipiKapsami_TumTiplerdeSorguAynen_DigerlerindeSuzer()
    {
        var projeler = new[]
        {
            new Proje { Id = 1, ProjeTipiId = (int)ProjeTipi.Normal },
            new Proje { Id = 2, ProjeTipiId = (int)ProjeTipi.Saha },
            new Proje { Id = 3, ProjeTipiId = (int)ProjeTipi.Yedek }
        }.AsQueryable();

        Assert.Same(projeler, ProjeTipiKapsami.Tumu.Suz(projeler, p => p.ProjeTipiId));
        Assert.True(ProjeTipiKapsami.Yalniz([3, 1, 2, 2]).Hepsi);

        var normalSaha = ProjeTipiKapsami.Yalniz([(int)ProjeTipi.Saha, (int)ProjeTipi.Normal, 99]);
        Assert.Equal([1, 2], normalSaha.Tipler);
        Assert.Equal([1, 2], normalSaha.Suz(projeler, p => p.ProjeTipiId).Select(p => p.Id));

        var bos = ProjeTipiKapsami.Yalniz([]);
        Assert.True(bos.Bos);
        Assert.Empty(bos.Suz(projeler, p => p.ProjeTipiId));
    }
}
