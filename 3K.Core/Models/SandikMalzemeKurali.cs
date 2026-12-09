using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using _3K.Core.Entities;
using _3K.Core.Enums;

namespace _3K.Core.Models
{
    /// <summary>
    /// Sandık malzeme kullanımı kuralı (C-19). Satır doğrulaması (ad, birim, miktar, açıklama), satır sınırı, aynı malzeme
    /// ve birimin tekrarı, düzenlenebilirlik, liste sürümü ve proje toplamları yalnız buradadır; doğrulayıcı, kaydetme
    /// komutu, okuma sorgusu ve rapor aynı fonksiyonları kullanır.
    /// </summary>
    public static class SandikMalzemeKurali
    {
        public const int AdEnFazlaUzunluk = 200;
        public const int AciklamaEnFazlaUzunluk = 500;
        /// <summary>Bir sandıktaki en fazla malzeme satırı.</summary>
        public const int EnFazlaSatir = 100;
        /// <summary>Miktarın en fazla ondalık basamağı (kolon <c>numeric(18,4)</c>).</summary>
        public const int MiktarOndalikBasamak = 4;
        /// <summary>
        /// Miktarın üst sınırı (dahil değil): en fazla 10 tam + 4 ondalık hane. Kolon <c>numeric(18,4)</c> daha büyüğünü
        /// tutar ama ön yüz miktarı JS number (double) ile taşır; 14 anlamlı hane double'da kayıpsızdır, daha fazlası
        /// yuvarlanabilir. Ön yüz aynı sınırı ayrıca uygular.
        /// </summary>
        public const decimal MiktarUstSiniri = 10_000_000_000m;
        /// <summary>Malzeme adı önerisinde en fazla ad.</summary>
        public const int OneriEnFazla = 20;
        /// <summary>
        /// Öneride veritabanından okunan en fazla farklı yazım (en sık olanlar). Türkçe büyük harf anahtarı veritabanında
        /// güvenilir hesaplanamadığı için (<c>upper()</c> veritabanı yereline bağlıdır) yazımlar bellekte birleştirilir.
        /// </summary>
        public const int OneriAdayEnFazla = 500;
        public const int AramaEnFazlaUzunluk = 100;
        /// <summary>Liste sürümünün uzunluğu (SHA-256'nın ilk 16 onaltılık hanesi).</summary>
        public const int SurumUzunlugu = 16;

        public const string AdBosMesaji = "Malzeme adı boş olamaz.";
        public const string AdUzunMesaji = "Malzeme adı en fazla 200 karakter olabilir.";
        public const string BirimGecersizMesaji = "Geçerli bir birim seçin.";
        public const string MiktarPozitifMesaji = "Kullanılan miktar sıfırdan büyük olmalıdır.";
        public const string MiktarOndalikMesaji = "Kullanılan miktar en fazla 4 ondalık basamak olabilir.";
        public const string MiktarBuyukMesaji = "Kullanılan miktar çok büyük.";
        public const string AciklamaUzunMesaji = "Açıklama en fazla 500 karakter olabilir.";
        public const string SatirSiniriMesaji = "Bir sandığa en fazla 100 malzeme satırı girilebilir.";
        public const string SatirKimligiGecersizMesaji = "Geçersiz malzeme satırı.";
        public const string SatirTekrarMesaji = "Aynı malzeme satırı birden fazla gönderilmiş.";
        public const string TekrarMesaji = "Aynı malzeme ve birim bir kez girilir.";
        public const string SurumBosMesaji = "Malzeme listesinin sürümü eksik; ekranı yenileyip tekrar deneyin.";
        public const string SevkEdilmisMesaji = "Sevk edilmiş sandığın malzemesi değiştirilemez.";
        public const string KaliteOnayliMesaji = "Kalite onaylı sandığın malzemesi değiştirilemez; önce kalite onayını kaldırın.";
        public const string ProjeKilitliMesaji = "Proje sevk edilmiş ve kilitli; sandığın malzemesi değiştirilemez.";
        public const string SahaKaynagiMesaji =
            "Sahaya aktarılan ürünlerin kaynağı olan sandığın malzemesi sevk sonrası düzeltmede değiştirilemez.";
        public const string EszamanliDegisiklikMesaji =
            "Sandığın malzeme listesi bu sırada başka bir kullanıcı tarafından değiştirildi; ekranı yenileyip tekrar deneyin.";
        public const string SatirBulunamadiMesaji = "Malzeme satırı bu sandıkta bulunamadı; ekranı yenileyip tekrar deneyin.";
        public const string AramaUzunMesaji = "Arama metni en fazla 100 karakter olabilir.";
        public const string KontrolKarakteriMesaji = "Malzeme adı, açıklama ve arama metni satır sonu ya da kontrol karakteri içeremez.";

        private static readonly CultureInfo Turkce = CultureInfo.GetCultureInfo("tr-TR");

        /// <summary>Kullanıcının yazdığı ad ya da açıklama: boşluklar kırpılır, boşsa yoktur.</summary>
        public static string? Normalize(string? metin)
        {
            var temiz = metin?.Trim();
            return string.IsNullOrEmpty(temiz) ? null : temiz;
        }

        /// <summary>
        /// Aynı malzemenin anahtarı: kırpılmış ad, Türkçe büyük harf (çivi = ÇİVİ). Tekrar denetimi ve proje toplamı aynı
        /// anahtarı kullanır; yazım farkı (büyük/küçük harf, baş/son boşluk) ayrı malzeme sayılmaz.
        /// </summary>
        public static string AdAnahtari(string? ad) => (Normalize(ad) ?? string.Empty).ToUpper(Turkce);

        public static bool BirimGecerli(int birimId) => Enum.IsDefined(typeof(Birim), birimId);

        /// <summary>
        /// Metinde kontrol karakteri (satır sonu, sekme, NUL…) var mı. Ad, açıklama ve arama tek satırlık metindir: satır sonu
        /// hata mesajı üzerinden log satırı taklit edebilir, NUL ise PostgreSQL'de 400 yerine 500 üretir.
        /// </summary>
        public static bool KontrolKarakteriVar(string? metin) => metin is not null && metin.Any(char.IsControl);

        /// <summary>Tek satırın ilk hatası; geçerliyse null.</summary>
        public static string? SatirHatasi(string? malzemeAdi, int birimId, decimal miktar, string? aciklama)
        {
            var ad = Normalize(malzemeAdi);
            if (ad is null)
                return AdBosMesaji;
            if (ad.Length > AdEnFazlaUzunluk)
                return AdUzunMesaji;
            if (KontrolKarakteriVar(ad) || KontrolKarakteriVar(aciklama))
                return KontrolKarakteriMesaji;
            if (!BirimGecerli(birimId))
                return BirimGecersizMesaji;
            if (miktar <= 0)
                return MiktarPozitifMesaji;
            if (decimal.Round(miktar, MiktarOndalikBasamak) != miktar)
                return MiktarOndalikMesaji;
            if (miktar >= MiktarUstSiniri)
                return MiktarBuyukMesaji;
            return Normalize(aciklama) is { Length: > AciklamaEnFazlaUzunluk } ? AciklamaUzunMesaji : null;
        }

        /// <summary>
        /// Kaydedilecek bütün listenin ilk hatası: satır sınırı, satır kimlikleri (pozitif ve tekrarsız), her satır ve aynı
        /// malzeme + birim tekrarı. Boş liste geçerlidir (bütün malzemeler silinir).
        /// </summary>
        public static string? ListeHatasi(IReadOnlyList<SandikMalzemeSatiri>? satirlar)
        {
            if (satirlar is null)
                return SatirKimligiGecersizMesaji;
            if (satirlar.Count > EnFazlaSatir)
                return SatirSiniriMesaji;
            if (satirlar.Any(s => s is null || s.Id is <= 0))
                return SatirKimligiGecersizMesaji;
            var idler = satirlar.Where(s => s.Id.HasValue).Select(s => s.Id!.Value).ToList();
            if (idler.Distinct().Count() != idler.Count)
                return SatirTekrarMesaji;
            foreach (var satir in satirlar)
            {
                if (SatirHatasi(satir.MalzemeAdi, satir.BirimId, satir.Miktar, satir.Aciklama) is { } hata)
                    return hata;
            }
            var tekrar = satirlar
                .GroupBy(s => (AdAnahtari(s.MalzemeAdi), s.BirimId))
                .FirstOrDefault(g => g.Count() > 1);
            return tekrar is null ? null : $"{TekrarMesaji} ({Normalize(tekrar.First().MalzemeAdi)})";
        }

        /// <summary>
        /// Proje kilitli mi: proje kilidi interceptor'ıyla (<c>ProjectLockInterceptor</c>) aynı tanım, yalnız Sevk Edildi
        /// durumundaki proje (Eksik Sevk Edildi kilitli değildir).
        /// </summary>
        public static bool ProjeKilitliMi(int projeDurumId) => projeDurumId == (int)ProjeDurum.SevkEdildi;

        /// <summary>
        /// Kilitli projede sandığın kendisine yazımı interceptor yalnız sevk sonrası düzeltmede kabul eder: sandık Sevk edildi
        /// ve düzeltmeye açık. O durumda sahaya aktarım kaynağı denetimi de gerekir (<see cref="DuzenlemeHatasi"/>);
        /// başka durumda denetim sonucu kullanılmaz, okunmaz.
        /// </summary>
        public static bool SahaKaynagiDenetimiGerekir(int sandikDurumId, bool sevkiyatDuzeltmeAcik, bool projeKilitli) =>
            projeKilitli && sandikDurumId == (int)SandikDurum.Sevkedildi && sevkiyatDuzeltmeAcik;

        /// <summary>
        /// Malzeme listesi değiştirilebilir mi; değilse neden. Malzeme satırı proje kilidi zincirinde değildir; bu yüzden
        /// sandığın kendisine yazımı proje kilidi interceptor'ının reddedeceği her durumda malzeme de reddedilir:
        /// <list type="bullet">
        /// <item>Sevk edilmiş sandık, sevk sonrası düzeltmeye açık değilse (proje kilitli olsun olmasın).</item>
        /// <item>Kilitli projede (<see cref="ProjeKilitliMi"/>) sevk edilmemiş sandık: düzeltme istisnası yalnız Sevk edildi
        /// ve düzeltmeye açık sandığa açılır.</item>
        /// <item>Kilitli projede düzeltmeye açık sandık, aktif sahaya aktarımın kaynağıysa (<paramref name="sahaKaynagi"/>:
        /// sandığın kendisi ya da içeriğinin çeki satırı; interceptor'ın düzeltmede koruduğu kaynaklar).</item>
        /// <item>Geçerli kalite onayı olan sandık (<see cref="SandikKaliteOnayKurali.GecerliMi(SandikKaliteOnayi, Sandik)"/>);
        /// önce onay kaldırılır.</item>
        /// </list>
        /// Sandığın açık/kapalı olması engel değildir. Kilitsiz projede sahaya aktarım kaynağı olmak engel değildir (sandık
        /// ve içerik yazımında da değildir; kaynak sandığın silinmesi ayrıca engellenir).
        /// </summary>
        public static string? DuzenlemeHatasi(
            int sandikDurumId, bool sevkiyatDuzeltmeAcik, bool projeKilitli, bool sahaKaynagi, bool gecerliKaliteOnayiVar)
        {
            if (sandikDurumId == (int)SandikDurum.Sevkedildi && !sevkiyatDuzeltmeAcik)
                return SevkEdilmisMesaji;
            if (projeKilitli)
            {
                if (!SahaKaynagiDenetimiGerekir(sandikDurumId, sevkiyatDuzeltmeAcik, projeKilitli))
                    return ProjeKilitliMesaji;
                if (sahaKaynagi)
                    return SahaKaynagiMesaji;
            }
            return gecerliKaliteOnayiVar ? KaliteOnayliMesaji : null;
        }

        /// <summary>
        /// Malzeme listesinin sürümü: satırların kimlik, ad, birim, miktar, açıklama ve sırasından üretilen özet. Kaydetme,
        /// ekranda görülen sürüm güncel değilse 409 döner (araya giren kayıt ezilmez). Miktar ölçeğinden bağımsızdır
        /// (2 ile 2.0000 aynıdır). Boş liste de sabit bir sürüm taşır.
        /// </summary>
        public static string Surum(IEnumerable<SandikMalzemeKullanimi> satirlar)
        {
            var metin = new StringBuilder();
            foreach (var s in satirlar.OrderBy(s => s.Sira).ThenBy(s => s.Id))
            {
                metin.Append(s.Id.ToString(CultureInfo.InvariantCulture)).Append('\u001f')
                    .Append(s.MalzemeAdi).Append('\u001f')
                    .Append(s.BirimId.ToString(CultureInfo.InvariantCulture)).Append('\u001f')
                    .Append(s.Miktar.ToString("0.####", CultureInfo.InvariantCulture)).Append('\u001f')
                    .Append(s.Aciklama).Append('\u001f')
                    .Append(s.Sira.ToString(CultureInfo.InvariantCulture)).Append('\u001e');
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metin.ToString())))[..SurumUzunlugu];
        }

        /// <summary>
        /// Malzeme adı önerisi: aynı malzemenin yazımları (<see cref="AdAnahtari"/>; "Çivi", "çivi", "ÇİVİ") tek öneridir ve
        /// sayıları toplanır. Önerilen yazım o malzemenin en sık yazımıdır (eşitlikte sıralamada önce gelen). Sıra: toplam
        /// sıklık (çoktan aza), sonra ad (Türkçe); en fazla <see cref="OneriEnFazla"/>. Boş ad öneri değildir.
        /// </summary>
        public static IReadOnlyList<string> OneriAdlari(IEnumerable<SandikMalzemeAdSayisi> yazimlar) =>
            yazimlar
                .Select(y => (Ad: Normalize(y.MalzemeAdi), y.Sayi))
                .Where(y => y.Ad is not null)
                .GroupBy(y => AdAnahtari(y.Ad))
                .Select(g => (
                    Ad: g.GroupBy(y => y.Ad!)
                        .Select(y => (Ad: y.Key, Sayi: y.Sum(x => x.Sayi)))
                        .OrderByDescending(y => y.Sayi)
                        .ThenBy(y => y.Ad, StringComparer.Ordinal)
                        .First().Ad,
                    Sayi: g.Sum(y => y.Sayi)))
                .OrderByDescending(o => o.Sayi)
                .ThenBy(o => o.Ad, StringComparer.Create(Turkce, ignoreCase: true))
                .ThenBy(o => o.Ad, StringComparer.Ordinal)
                .Take(OneriEnFazla)
                .Select(o => o.Ad)
                .ToList();

        /// <summary>
        /// Proje toplamı: aynı malzeme (<see cref="AdAnahtari"/>) ve birim bir satırdır; miktarlar toplanır, kaç sandıkta
        /// geçtiği sayılır. Görünen ad en çok kullanılan yazımdır (eşitlikte sıralamada önce gelen). Birimler ayrı kalır
        /// (2 Kg ile 3 Metre toplanmaz). Sıra: ad (Türkçe), sonra birim kimliği.
        /// </summary>
        public static IReadOnlyList<SandikMalzemeToplami> ProjeToplamlari(IEnumerable<SandikMalzemeRaporSatiri> satirlar) =>
            satirlar
                .GroupBy(s => (Anahtar: AdAnahtari(s.MalzemeAdi), s.BirimId))
                .Select(g => new SandikMalzemeToplami(
                    g.GroupBy(s => Normalize(s.MalzemeAdi) ?? string.Empty)
                        .OrderByDescending(y => y.Count())
                        .ThenBy(y => y.Key, StringComparer.Ordinal)
                        .First().Key,
                    g.Key.BirimId,
                    g.Sum(s => s.Miktar),
                    g.Select(s => s.SandikId).Distinct().Count()))
                .OrderBy(t => t.MalzemeAdi, StringComparer.Create(Turkce, ignoreCase: true))
                .ThenBy(t => t.BirimId)
                .ToList();
    }

    /// <summary>Malzeme adı önerisinin girdisi: veritabanındaki bir yazım ve kaç satırda geçtiği.</summary>
    public sealed record SandikMalzemeAdSayisi(string MalzemeAdi, int Sayi);

    /// <summary>Kaydedilecek malzeme satırı; <see cref="Id"/> boşsa yeni satırdır.</summary>
    public sealed record SandikMalzemeSatiri(int? Id, string? MalzemeAdi, int BirimId, decimal Miktar, string? Aciklama);

    /// <summary>Proje toplamının girdisi: bir sandığın bir malzeme satırı.</summary>
    public sealed record SandikMalzemeRaporSatiri(int SandikId, string MalzemeAdi, int BirimId, decimal Miktar);

    /// <summary>Proje toplamının bir satırı: malzeme + birim, toplam miktar ve geçtiği sandık sayısı.</summary>
    public sealed record SandikMalzemeToplami(string MalzemeAdi, int BirimId, decimal ToplamMiktar, int SandikSayisi);
}
