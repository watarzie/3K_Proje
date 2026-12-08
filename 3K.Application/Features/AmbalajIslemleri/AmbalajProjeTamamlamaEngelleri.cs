using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Features.AmbalajIslemleri;

/// <summary>
/// Proje bazlı tamamlamayı engelleyen sandıkları tek geçişte toplar: üretim formu olmayan, üretime alınmamış ve
/// ölçüsü/manuel m³ değeri eksik plan kayıtları; özel sandıkta (formu yoktur) yalnız finansa aktarılmamış olanlar. Mesaj her sandığı numarası ve grubuyla söyler; aynı liste 409 yanıtının
/// <c>issues</c> alanında döner ki ekran engelleyen satırları vurgulayabilsin. Proje bazında üretimi geri almada (A7)
/// aynı biçimle tamamlanmış ve PO/fatura geçmişli sandıklar toplanır (<see cref="GeriAlmaEngelleriniBelirle"/>).
/// </summary>
internal static class AmbalajProjeTamamlamaEngelleri
{
    public const string FormYok = "FormYok";
    public const string UretimeAlinmadi = "UretimeAlinmadi";
    public const string OlcuEksik = "OlcuEksik";
    public const string FinansaAktarilmadi = "FinansaAktarilmadi";

    /// <summary>Uzun projelerde mesaj okunur kalsın diye grup başına yazılan sandık numarası sınırı.</summary>
    private const int GrupBasinaEnFazlaNo = 15;

    private static readonly (string Neden, string Baslik, string Aciklama)[] Nedenler =
    [
        (FormYok, "Üretim formu olmayan", "üretim formu yok"),
        (UretimeAlinmadi, "Üretime alınmamış", "üretime alınmamış"),
        (OlcuEksik, "Ölçüsü veya manuel m³ değeri eksik", "ölçüsü veya manuel m³ değeri eksik"),
        (FinansaAktarilmadi, "Finansa aktarılmamış özel sandık", "finansa aktarılmamış"),
        (AmbalajUretimGeriAlmaKurali.Tamamlandi, "Üretimi tamamlanmış", "üretimi tamamlanmış"),
        (AmbalajUretimGeriAlmaKurali.PoGecmisi, "Finans kaleminin PO/fatura geçmişi olan", "finans kaleminin PO/fatura geçmişi var")
    ];

    /// <summary>Her kayıt için değişiklik öncesi hâliyle ilk engel; engeli olmayan kayıt listeye girmez.</summary>
    public static IReadOnlyList<AmbalajTamamlamaEngeliDto> Belirle(IEnumerable<AmbalajKayitDegisikligi> degisiklikler) =>
        Sirala(degisiklikler.Select(d => (d.Kayit, Neden: Neden(d))));

    /// <summary>
    /// A7: projenin üretimini plana geri almayı engelleyen sandıklar; neden tekil durum değişikliğindeki kuralla
    /// aynıdır (<see cref="AmbalajUretimGeriAlmaKurali.Engel"/>).
    /// </summary>
    public static IReadOnlyList<AmbalajTamamlamaEngeliDto> GeriAlmaEngelleriniBelirle(
        IEnumerable<AmbalajKayitDegisikligi> degisiklikler) =>
        Sirala(degisiklikler.Select(d =>
            (d.Kayit, Neden: AmbalajUretimGeriAlmaKurali.Engel(d, AmbalajUretimDurumu.Planlandi))));

    private static IReadOnlyList<AmbalajTamamlamaEngeliDto> Sirala(IEnumerable<(AmbalajUretimKaydi Kayit, string? Neden)> adaylar) =>
        adaylar
            .Where(x => x.Neden != null)
            .OrderBy(x => AmbalajPlanlamaYardimcisi.SandikSiraAnahtari(x.Kayit.SandikNo))
            .ThenBy(x => x.Kayit.SandikNo, StringComparer.OrdinalIgnoreCase)
            .Select(x => Engel(x.Kayit, x.Neden!))
            .ToList();

    /// <summary>"Üretim tamamlanamıyor. Üretim formu olmayan: 12, 14 (İlave). Üretime alınmamış: 7 (Normal). …"</summary>
    public static string Mesaj(IReadOnlyList<AmbalajTamamlamaEngeliDto> engeller)
    {
        var bolumler = Bolumler(engeller);
        var ozel = engeller.Any(e => e.Neden == FinansaAktarilmadi)
            ? " Özel sandıkları Özel Sandıklar listesinden finansa aktarın."
            : string.Empty;
        return $"Üretim tamamlanamıyor. {string.Join(". ", bolumler)}. Bu sandıkları üretim planında forma alın ve " +
               "eksiklerini tamamlayın; ambalaj yapılmayacak kaynak sandığı \"Yapılmaz\" olarak işaretleyin." + ozel;
    }

    /// <summary>"Üretim geri alınamıyor. Üretimi tamamlanmış: 3 (Normal). …"</summary>
    public static string GeriAlmaMesaji(IReadOnlyList<AmbalajTamamlamaEngeliDto> engeller) =>
        $"Üretim geri alınamıyor. {string.Join(". ", Bolumler(engeller))}. Tamamlanan sandıkları önce " +
        "\"Tamamlanmayı geri al\" ile üretimde durumuna alın; PO/fatura geçmişi olan kalemlerin düzeltmesi Finans'ta yapılır.";

    private static IEnumerable<string> Bolumler(IReadOnlyList<AmbalajTamamlamaEngeliDto> engeller) =>
        Nedenler
            .Select(n => (n.Baslik, Engeller: engeller.Where(e => e.Neden == n.Neden).ToList()))
            .Where(n => n.Engeller.Count > 0)
            .Select(n => $"{n.Baslik}: {GrupListesi(n.Engeller)}");

    private static string? Neden(AmbalajKayitDegisikligi degisiklik) =>
        degisiklik.Kayit.BagimsizKayitMi ? (degisiklik.Kayit.UretimeAlindi ? null : FinansaAktarilmadi)
        : !degisiklik.FormuVar ? FormYok
        : !degisiklik.Kayit.UretimeAlindi ? UretimeAlinmadi
        : !AmbalajUretimYardimcilari.UretimMiktariGecerli(degisiklik.Kayit) ? OlcuEksik
        : null;

    private static AmbalajTamamlamaEngeliDto Engel(AmbalajUretimKaydi kayit, string neden)
    {
        var grup = GrupMetni(kayit);
        var aciklama = Nedenler.First(n => n.Neden == neden).Aciklama;
        return new AmbalajTamamlamaEngeliDto(
            kayit.Id,
            kayit.BagimsizKayitMi ? null : kayit.KaynakKayitId,
            kayit.SandikNo,
            grup,
            kayit.BagimsizKayitMi,
            neden,
            $"{kayit.SandikNo} ({grup}): {aciklama}");
    }

    /// <summary>Plan grubu (Normal, İlave, İç); Özel Sandıklar listesindeki bağımsız kayıt ayrıca belirtilir.</summary>
    private static string GrupMetni(AmbalajUretimKaydi kayit)
    {
        var tur = AmbalajUretimYardimcilari.TurMetni(kayit.Tur);
        return kayit.BagimsizKayitMi ? $"{tur} özel sandık" : tur;
    }

    private static string GrupListesi(IReadOnlyList<AmbalajTamamlamaEngeliDto> engeller) =>
        string.Join("; ", engeller
            .GroupBy(e => e.GrupMetni)
            .Select(g =>
            {
                var numaralar = g.Select(e => e.SandikNo).ToList();
                var gorunen = string.Join(", ", numaralar.Take(GrupBasinaEnFazlaNo));
                var kalan = numaralar.Count - GrupBasinaEnFazlaNo;
                return kalan > 0 ? $"{gorunen} ve {kalan} sandık daha ({g.Key})" : $"{gorunen} ({g.Key})";
            }));
}
