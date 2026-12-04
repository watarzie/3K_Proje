using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using _3K.Core.Models;

namespace _3K.Infrastructure.Services.YuklemePlanlama;

/// <summary>
/// Yükleme simülasyonuna Excel ile toplu yük girişi (saha isteği, 4 Aralık 2026): şablon ve okuma aynı sütun tanımını
/// kullanır. "Yukler" sayfasında 1. satır başlık, 2. satır birim/açıklama, veri 3. satırdan başlar; her satır bir yük
/// grubudur (Adet kadar birim). Yükler projeye bağlanmaz. Tamamen boş satır atlanır; kısmen dolu satırda eksik zorunlu
/// alan sorundur. Sorunlar satır numarasıyla döner; hepsi-ya-da-hiçbiri kararı çağıranındır.
/// </summary>
internal static partial class PlanYukExcelDosyasi
{
    public const string YukSayfasi = "Yukler";
    public const string AciklamaSayfasi = "Aciklama";

    public const string Kod = "Kod";
    public const string Aciklama = "Açıklama";
    public const string Boy = "Boy (mm)";
    public const string En = "En (mm)";
    public const string Yukseklik = "Yükseklik (mm)";
    public const string Brut = "Brüt (kg)";
    public const string Adet = "Adet";
    public const string YukTuru = "Yük türü";
    public const string Dondurulebilir = "Döndürülebilir (E/H)";
    public const string UstuneYukKonabilir = "Üstüne yük konabilir (E/H)";
    public const string UsteKonabilir = "Başka yükün üstüne konabilir (E/H)";

    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    private sealed record Sutun(string Baslik, string Ipucu, bool Zorunlu, string Kural);

    private static readonly Sutun[] Sutunlar =
    [
        new(Kod, $"en fazla {YuklemePlaniKurali.ManuelKodEnFazla} karakter", true,
            "Yükün kodu. Dosyada her kod bir kez geçer; aynı yükten birden çok varsa Adet sütununu kullanın."),
        new(Aciklama, "isteğe bağlı", false, $"Serbest metin, en fazla {YuklemePlaniKurali.ManuelAciklamaEnFazla} karakter."),
        new(Boy, "mm", true, "Uzunluk, milimetre."),
        new(En, "mm", true, "Genişlik, milimetre."),
        new(Yukseklik, "mm", true, "Yükseklik, milimetre."),
        new(Brut, "kg", true, "Bir adedin brüt ağırlığı, kilogram."),
        new(Adet, $"1–{YuklemePlaniKurali.ManuelAdetEnFazla}", true, "Aynı ölçü ve ağırlıktaki yük sayısı."),
        new(YukTuru, "boşsa Sandık", false, "Yük türü; boşsa Sandık."),
        new(Dondurulebilir, "E / H", false, "Tabanda 90° döndürülebilir mi. Boşsa yük türünün varsayılanı."),
        new(UstuneYukKonabilir, "E / H", false, "Bu yükün üstüne başka yük konabilir mi. Boşsa yük türünün varsayılanı."),
        new(UsteKonabilir, "E / H", false, "Bu yük başka bir yükün üstüne konabilir mi. Boşsa yük türünün varsayılanı.")
    ];

    private static readonly (bool Deger, string Ad)[] EvetHayir = [(true, "E"), (false, "H"), (true, "Evet"), (false, "Hayır")];

    /// <summary>Boş şablon: Yukler (başlık ve birim satırı) ve sütunları ve kuralları anlatan Aciklama sayfası.</summary>
    public static byte[] SablonYaz(IReadOnlyList<SecimOgesi> yukTurleri)
    {
        using var wb = new XLWorkbook();
        var yukler = YuklemeExcelOrtak.SayfaKur(wb, YukSayfasi, Sutunlar.Select(s => (s.Baslik, s.Ipucu, s.Zorunlu)).ToList());
        yukler.Column(1).Width = 22;
        yukler.Column(2).Width = 30;
        foreach (var no in new[] { 8, 9, 10, 11 })
            yukler.Column(no).Width = 22;

        var aciklama = YuklemeExcelOrtak.SayfaKur(wb, AciklamaSayfasi,
            [("Sütun", "Yukler sayfasındaki başlık", false), ("Zorunlu", "Evet / Hayır", false), ("Açıklama", "", false)]);
        var satir = YuklemeExcelOrtak.IlkVeriSatiri;
        foreach (var s in Sutunlar)
        {
            aciklama.Cell(satir, 1).Value = s.Baslik;
            aciklama.Cell(satir, 2).Value = s.Zorunlu ? "Evet" : "Hayır";
            // Yük türleri lookup tablosundan yazılır; liste kodda sabitlenmez.
            var kural = s.Baslik == YukTuru ? $"{s.Kural} Kabul edilen: {string.Join(" / ", yukTurleri.Select(t => t.Ad))}." : s.Kural;
            aciklama.Cell(satir, 3).Value = kural;
            satir++;
        }

        satir++;
        string[] kurallar =
        [
            "Kurallar",
            "Yükleri Yukler sayfasına yazın; veri 3. satırdan başlar. Başlıkları değiştirmeyin, sütun silmeyin.",
            "Tamamen boş satırlar atlanır. Kısmen dolu satırda zorunlu (*) alanlar doldurulmalıdır.",
            "Sayılar Excel sayısı ya da Türkçe biçimde metin olabilir (1250 ya da 1.250,5).",
            "E/H sütunlarında E, H, Evet veya Hayır yazın; boş bırakılan izin yük türünün varsayılanını alır.",
            $"Dosyadaki yüklerin toplam adedi en fazla {YuklemePlaniKurali.EnFazlaYuk} olabilir.",
            "Yükler projeye bağlanmaz. Dosyada bir sorun varsa hiçbir yük eklenmez; sorunlar satır numarasıyla listelenir."
        ];
        foreach (var metin in kurallar)
            aciklama.Cell(satir++, 1).Value = metin;
        aciklama.Cell(satir - kurallar.Length, 1).Style.Font.Bold = true;
        aciklama.Column(1).Width = 36;
        aciklama.Column(2).Width = 10;
        aciklama.Column(3).Width = 90;

        using var akis = new MemoryStream();
        wb.SaveAs(akis);
        return akis.ToArray();
    }

    /// <summary>
    /// Dosyayı okur. Sayı hücresi doğrudan, metin hücresi Türkçe biçimle ("1.250,5") okunur; formüllü hücrede Excel'in
    /// sakladığı değer kullanılır. Hata, DOĞRU/YANLIŞ ve tarih hücresi satır numaralı sorundur. Yük türü
    /// <paramref name="yukTurleri"/> adlarıyla Türkçe harf ve büyük/küçük harf duyarsız eşlenir; boşsa Sandık'tır. Kod
    /// tekrarı Türkçe kültürle, büyük/küçük harf duyarsız denetlenir (İ/i, I/ı). Hücre metni mesaja ve kod alanına kısaltılarak girer.
    /// </summary>
    public static PlanYukExcelOkumasi Oku(Stream dosya, IReadOnlyList<SecimOgesi> yukTurleri, CancellationToken cancellationToken = default)
    {
        var sorunlar = new List<PlanYukExcelSorunu>();
        // Bozuk, .xlsx olmayan ya da sıkıştırma bombası şüphesi olan içerik: iç ayrıntı kullanıcıya dönmez.
        var wb = YuklemeExcelOrtak.GuvenliAc(dosya);
        if (wb == null)
            return new PlanYukExcelOkumasi([], [new(null, null, YuklemePlaniKurali.ExcelDosyaOkunamadiMesaji)]);

        using (wb)
        {
            if (!wb.Worksheets.TryGetWorksheet(YukSayfasi, out var ws))
                return new PlanYukExcelOkumasi([], [new(null, null, $"'{YukSayfasi}' sayfası bulunamadı; şablonu kullanın.")]);

            var sutunlar = BasliklariEsle(ws);
            var eksik = Sutunlar.Where(s => !sutunlar.ContainsKey(s.Baslik)).Select(s => s.Baslik).ToList();
            if (eksik.Count > 0)
                return new PlanYukExcelOkumasi([], [new(YuklemeExcelOrtak.BaslikSatiri, null, $"Sütun bulunamadı: {string.Join(", ", eksik)}. Başlıkları değiştirmeyin.")]);

            var sonSatir = ws.LastRowUsed()?.RowNumber() ?? 0;
            if (sonSatir - YuklemeExcelOrtak.IlkVeriSatiri + 1 > YuklemePlaniKurali.ExcelYukSatirEnFazla)
                return new PlanYukExcelOkumasi([], [new(null, null, YuklemePlaniKurali.ExcelSatirSiniriMesaji)]);

            var sandikTuru = (int)_3K.Core.Enums.YukTuru.Sandik;
            var turler = yukTurleri.Select(t => (t.Id, t.Ad)).ToArray();
            // Türkçe kültürle büyük/küçük harf duyarsız: "KIRMIZI" ile "kırmızı", "İ" ile "i" aynı koddur.
            var kodlar = new HashSet<string>(StringComparer.Create(Tr, ignoreCase: true));
            var satirlar = new List<PlanYukExcelSatiri>();
            var okuyucu = new Satir(ws, sutunlar, sorunlar);
            for (var r = YuklemeExcelOrtak.IlkVeriSatiri; r <= sonSatir; r++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Sutunlar.All(s => okuyucu.Bos(r, s.Baslik)))
                    continue;

                var hata = sorunlar.Count;
                var kod = okuyucu.Metin(r, Kod, null);
                var kodBilgisi = string.IsNullOrEmpty(kod) ? null : YuklemePlaniKurali.ExcelMetniKisalt(kod);
                if (kod == null)
                {
                    // Okunamayan hücre sorunu Metin'de yazıldı.
                }
                else if (kod.Length == 0)
                    sorunlar.Add(new(r, null, $"{Kod} zorunludur."));
                else if (kod.Length > YuklemePlaniKurali.ManuelKodEnFazla)
                    sorunlar.Add(new(r, kodBilgisi, $"{Kod} en fazla {YuklemePlaniKurali.ManuelKodEnFazla} karakter olabilir."));
                else if (!kodlar.Add(kod))
                    sorunlar.Add(new(r, kodBilgisi, YuklemePlaniKurali.ExcelKodTekrariMesaji));

                var aciklama = okuyucu.Metin(r, Aciklama, kodBilgisi) ?? string.Empty;
                if (aciklama.Length > YuklemePlaniKurali.ManuelAciklamaEnFazla)
                    sorunlar.Add(new(r, kodBilgisi, $"{Aciklama} en fazla {YuklemePlaniKurali.ManuelAciklamaEnFazla} karakter olabilir."));
                var boy = okuyucu.ZorunluSayi(r, Boy, kodBilgisi);
                var en = okuyucu.ZorunluSayi(r, En, kodBilgisi);
                var yukseklik = okuyucu.ZorunluSayi(r, Yukseklik, kodBilgisi);
                var brut = okuyucu.ZorunluSayi(r, Brut, kodBilgisi);
                var adet = okuyucu.ZorunluSayi(r, Adet, kodBilgisi);
                if (adet is { } a && a != decimal.Truncate(a))
                {
                    sorunlar.Add(new(r, kodBilgisi, $"{Adet} tam sayı olmalıdır."));
                    adet = null;
                }
                var yukTuru = okuyucu.Etiket(r, YukTuru, turler, kodBilgisi) ?? sandikTuru;
                var dondurulebilir = okuyucu.Etiket(r, Dondurulebilir, EvetHayir, kodBilgisi, "E ya da H");
                var ustuneYuk = okuyucu.Etiket(r, UstuneYukKonabilir, EvetHayir, kodBilgisi, "E ya da H");
                var usteKonabilir = okuyucu.Etiket(r, UsteKonabilir, EvetHayir, kodBilgisi, "E ya da H");

                if (sorunlar.Count == hata && kod != null && adet is { } tamAdet && tamAdet is >= int.MinValue and <= int.MaxValue)
                {
                    satirlar.Add(new PlanYukExcelSatiri(
                        r, kod, aciklama.Length == 0 ? null : aciklama, boy!.Value, en!.Value, yukseklik!.Value, brut!.Value, (int)tamAdet,
                        yukTuru, dondurulebilir, usteKonabilir, ustuneYuk));
                }
                else if (sorunlar.Count == hata)
                {
                    sorunlar.Add(new(r, kodBilgisi, $"{Adet} 1–{YuklemePlaniKurali.ManuelAdetEnFazla} arasında olmalıdır."));
                }
            }

            if (sorunlar.Count == 0 && satirlar.Count == 0)
                sorunlar.Add(new(null, null, YuklemePlaniKurali.ExcelYukYokMesaji));
            return new PlanYukExcelOkumasi(satirlar, sorunlar);
        }
    }

    /// <summary>Başlık satırı: "*" ve fazla boşluk atılır, Türkçe harf ve büyük/küçük harf duyarsız eşlenir.</summary>
    private static Dictionary<string, int> BasliklariEsle(IXLWorksheet ws)
    {
        var bulunan = new Dictionary<string, int>(StringComparer.Ordinal);
        var sonSutun = ws.Row(YuklemeExcelOrtak.BaslikSatiri).LastCellUsed()?.Address.ColumnNumber ?? 0;
        for (var c = 1; c <= sonSutun; c++)
        {
            var baslik = BaslikAnahtari(YuklemeExcelOrtak.Metin(ws.Cell(YuklemeExcelOrtak.BaslikSatiri, c)) ?? string.Empty);
            if (baslik.Length > 0)
                bulunan.TryAdd(baslik, c);
        }
        var sonuc = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in Sutunlar)
        {
            if (bulunan.TryGetValue(BaslikAnahtari(s.Baslik), out var c))
                sonuc[s.Baslik] = c;
        }
        return sonuc;
    }

    private static string BaslikAnahtari(string baslik) =>
        BoslukRegex().Replace(YuklemeExcelOrtak.Sadelestir(baslik.Replace("*", string.Empty, StringComparison.Ordinal)), " ");

    /// <summary>
    /// Türkçe sayı metni: binlik ayırıcı nokta yalnız üçlü gruplarda kabul edilir ("1.250,5"). Böylece İngilizce biçimli
    /// "1250.5" sessizce 12505 okunmaz, sorun olur.
    /// </summary>
    [GeneratedRegex(@"^-?(\d{1,3}(\.\d{3})+|\d+)(,\d+)?$")]
    private static partial Regex TurkceSayiRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex BoslukRegex();

    /// <summary>Başlıkları sütun numarasına eşlenmiş sayfadan hücre okuma; sorunlar satır numarasıyla eklenir.</summary>
    private sealed class Satir(IXLWorksheet ws, Dictionary<string, int> sutunlar, List<PlanYukExcelSorunu> sorunlar)
    {
        private IXLCell Hucre(int satir, string baslik) => ws.Cell(satir, sutunlar[baslik]);

        public bool Bos(int satir, string baslik)
        {
            var deger = YuklemeExcelOrtak.Deger(Hucre(satir, baslik));
            return deger.IsBlank || (deger.IsText && deger.GetText().Trim().Length == 0);
        }

        /// <summary>Metin ya da sayı hücresi; hata, DOĞRU/YANLIŞ ya da tarih hücresinde sorun yazılır ve null döner.</summary>
        public string? Metin(int satir, string baslik, string? kod)
        {
            var hucre = Hucre(satir, baslik);
            if (YuklemeExcelOrtak.Metin(hucre) is { } metin)
                return metin;
            sorunlar.Add(new(satir, kod, $"{baslik}: hücrede {TurAdi(YuklemeExcelOrtak.Deger(hucre))} var; değeri metin ya da sayı olarak yazın."));
            return null;
        }

        public decimal? ZorunluSayi(int satir, string baslik, string? kod)
        {
            var deger = YuklemeExcelOrtak.Deger(Hucre(satir, baslik));
            if (Bos(satir, baslik))
            {
                sorunlar.Add(new(satir, kod, $"{baslik} zorunludur."));
                return null;
            }
            if (deger.IsNumber)
            {
                var sayi = deger.GetNumber();
                if (double.IsFinite(sayi) && Math.Abs(sayi) < 1e15)
                    return Math.Round((decimal)sayi, 6);
            }
            else if (deger.IsText)
            {
                var metin = deger.GetText().Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
                if (TurkceSayiRegex().IsMatch(metin) &&
                    decimal.TryParse(metin, NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, Tr, out var sonuc))
                    return sonuc;
            }
            sorunlar.Add(new(satir, kod, $"{baslik} sayı olmalıdır (ör. 1250 ya da 1.250,5)."));
            return null;
        }

        /// <summary>Etiketli değer: boşsa null; tanınmayan değer sorundur (hücre metni kısaltılarak yazılır).</summary>
        public T? Etiket<T>(int satir, string baslik, (T Deger, string Ad)[] etiketler, string? kod, string? beklenen = null) where T : struct
        {
            var metin = Metin(satir, baslik, kod);
            if (string.IsNullOrEmpty(metin))
                return null;
            var sade = YuklemeExcelOrtak.Sadelestir(metin);
            foreach (var (deger, ad) in etiketler)
            {
                if (string.Equals(sade, YuklemeExcelOrtak.Sadelestir(ad), StringComparison.Ordinal))
                    return deger;
            }
            sorunlar.Add(new(satir, kod,
                $"{baslik} '{YuklemePlaniKurali.ExcelMetniKisalt(metin)}' tanınmadı ({beklenen ?? string.Join(" / ", etiketler.Select(e => e.Ad))})."));
            return null;
        }

        private static string TurAdi(XLCellValue deger) => deger.Type switch
        {
            XLDataType.Error => "hata değeri (#REF!, #DEĞER! vb.)",
            XLDataType.Boolean => "DOĞRU/YANLIŞ değeri",
            XLDataType.DateTime => "tarih",
            XLDataType.TimeSpan => "süre",
            _ => "okunamayan değer"
        };
    }
}
