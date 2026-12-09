using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Services
{
    /// <summary>
    /// Kalite kontrol maddelerinin (C-20) okunması: aktif madde tanımları, sandıkların açık madde kayıtları ve geçerlilik
    /// için son "Açıldı" olayı tarihleri, sandık sayısından bağımsız sorgularla. İşaretleme komutu, kalite onayı (eksik
    /// aktif maddelerin işaretlenmesi), onayı kaldırma ve düzeltmeye açma aynı okumayı kullanır; transaction sınırını
    /// çağıran yönetir.
    /// </summary>
    internal sealed class SandikKaliteMaddeIslemi(IUnitOfWork unitOfWork)
    {
        /// <summary>Bir sandıkta her maddenin tek açık kaydı; eşzamanlı ikinci işaret bu kısmi benzersiz indekse takılır.</summary>
        public const string AktifMaddeIndeksi = "IX_SandikKaliteKontrolMaddeleri_SandikId_MaddeTanimId_Aktif";

        /// <summary>
        /// Aktif madde tanımları, sıra ve kimlik sırasıyla (izlenmeyen). Liste en fazla
        /// <see cref="KaliteMaddeTanimKurali.EnFazlaAktifMadde"/> maddedir. İşaretleme ve onay komutları bu okumayı kendi
        /// Serializable transaction'larında yapar: eşzamanlı tanım değişikliğiyle çakışan işlem 409 alır.
        /// </summary>
        public async Task<List<KaliteKontrolMaddeTanimi>> AktifTanimlarAsync() =>
            (await unitOfWork.GetRepository<KaliteKontrolMaddeTanimi>().FindAsync(t => t.AktifMi))
                .OrderBy(t => t.Sira).ThenBy(t => t.Id)
                .ToList();

        /// <summary>Sandıkların açık (izlenmeyen) madde kayıtları ve son "Açıldı" olay tarihleri.</summary>
        public async Task<SandikKaliteMaddeDurumu> OkuAsync(IReadOnlyCollection<int> sandikIdleri)
        {
            var idler = sandikIdleri.Distinct().ToList();
            if (idler.Count == 0)
                return new SandikKaliteMaddeDurumu([], []);
            var aciklar = (await unitOfWork.GetRepository<SandikKaliteKontrolMaddesi>()
                    .FindAsync(m => idler.Contains(m.SandikId) && m.KaldirmaTarihi == null))
                .ToList();
            // "Açıldı" olayı yalnız sandık açıkken işaretlenmiş maddenin geçerliliğine girer; açık kayıt yoksa okunmaz.
            var sonAcilmalar = aciklar.Count == 0
                ? new Dictionary<int, DateTime>()
                : (await unitOfWork.GetRepository<SandikDurumOlayi>().FindAsync(o =>
                        o.SandikId.HasValue && idler.Contains(o.SandikId.Value) && o.Tur == SandikDurumOlayTuru.Acildi))
                    .GroupBy(o => o.SandikId!.Value)
                    .ToDictionary(g => g.Key, g => g.Max(o => o.Tarih));
            return new SandikKaliteMaddeDurumu(aciklar, sonAcilmalar);
        }

        /// <summary>
        /// Geçerli aktif Uygun değil maddesi olan sandıklar (C-21): tekil/toplu onay ve "Onayı tamamla" bu sandıkları reddeder.
        /// </summary>
        public async Task<HashSet<int>> UygunsuzSandikIdleriAsync(IReadOnlyCollection<Sandik> sandiklar)
        {
            var aktifTanimlar = await AktifTanimlarAsync();
            var durum = await OkuAsync(sandiklar.Select(s => s.Id).ToList());
            return sandiklar.Where(s => durum.GecerliUygunsuzAktifSayisi(s, aktifTanimlar) > 0).Select(s => s.Id).ToHashSet();
        }

        /// <summary>
        /// Kalite onayı verilen (ya da zaten onaylı) Kapandı sandıkların eksik AKTİF maddelerini Uygun işaretlemeye hazırlar:
        /// bayat açık kayıtlar "geçersizleşti" ile kapatılır (izlenir, kaydedilmez), geçerli kaydı olmayan aktif maddeler için
        /// yeni Uygun kayıt döner (sıra sırasıyla). Geçerli kaydı olan madde (Uygun değil dahil) değiştirilmez: onay uygunsuz
        /// maddeyi asla Uygun'a çevirmez; böyle bir sandık buraya gelirse (çağıran önce reddetmeliydi) işlem 400 ile durur.
        /// Yeni kayıtlar kısmi benzersiz indekse ancak bayat kayıtların kapanışı kaydedildikten sonra sığar; sırayı
        /// çağıran (<see cref="SandikKaliteOnayIslemi"/>) yönetir.
        /// </summary>
        /// <returns>Bayat kayıt kapatıldı mı ve eklenecek madde kayıtları.</returns>
        public async Task<(bool BayatKapandi, List<SandikKaliteKontrolMaddesi> Eklenecekler)> EksikleriHazirlaAsync(
            IReadOnlyCollection<Sandik> sandiklar, int kullaniciId, DateTime simdi)
        {
            var repo = unitOfWork.GetRepository<SandikKaliteKontrolMaddesi>();
            var aktifTanimlar = await AktifTanimlarAsync();
            var durum = await OkuAsync(sandiklar.Select(s => s.Id).ToList());
            // Son savunma: onay uygunsuz madde varken yazılmaz (C-21); handler'lar bu reddi kendi mesajlarıyla önce verir.
            if (sandiklar.Any(s => durum.GecerliUygunsuzAktifSayisi(s, aktifTanimlar) > 0))
                throw new IsKuraliException(SandikKaliteDurumuKurali.OnayEngeliMesaji);
            var bayatKapandi = false;
            var eklenecekler = new List<SandikKaliteKontrolMaddesi>();
            foreach (var sandik in sandiklar)
            {
                var gecerliTanimlar = durum.Gecerliler(sandik).Select(m => m.MaddeTanimId).ToHashSet();
                foreach (var bayat in durum.Bayatlar(sandik))
                {
                    SandikKaliteMaddeKurali.Kapat(bayat, SandikKaliteOnayKaldirmaTuru.Gecersizlesti, kullaniciId, simdi);
                    repo.Update(bayat);
                    bayatKapandi = true;
                }
                eklenecekler.AddRange(aktifTanimlar
                    .Where(t => !gecerliTanimlar.Contains(t.Id))
                    .Select(t => YeniMadde(sandik, t, kullaniciId, simdi)));
            }
            return (bayatKapandi, eklenecekler);
        }

        /// <summary>
        /// Sandıkların geçerli maddelerini (aktif ya da pasif tanımın) verilen türle kapatır (izlenir, çağıranın
        /// kaydetmesinde yazılır). Bayat açık kayıtlara dokunulmaz: zaten geçersizdir, yeni işarette "geçersizleşti" ile
        /// kapanır. Pasif tanımın geçerli işareti de kapanır: tanım yeniden etkinleşmez ama iz olayla tutarlı kalır.
        /// </summary>
        public async Task<int> GecerlileriKapatAsync(IReadOnlyCollection<Sandik> sandiklar, SandikKaliteOnayKaldirmaTuru tur,
            int? kullaniciId, DateTime simdi, string? gerekce = null)
        {
            if (sandiklar.Count == 0)
                return 0;
            var repo = unitOfWork.GetRepository<SandikKaliteKontrolMaddesi>();
            var durum = await OkuAsync(sandiklar.Select(s => s.Id).ToList());
            var kapanan = 0;
            foreach (var sandik in sandiklar.GroupBy(s => s.Id).Select(g => g.First()))
            {
                foreach (var madde in durum.Gecerliler(sandik))
                {
                    SandikKaliteMaddeKurali.Kapat(madde, tur, kullaniciId, simdi, gerekce);
                    repo.Update(madde);
                    kapanan++;
                }
            }
            return kapanan;
        }

        /// <summary>
        /// Yeni açık madde kaydı; sandığın o anki kapanma tarihini (açık sandıkta boş), tanımın o anki başlığını ve sonucu
        /// taşır. Uygunsuzluk açıklaması yalnız Uygun değil sonucunda saklanır.
        /// </summary>
        public static SandikKaliteKontrolMaddesi YeniMadde(Sandik sandik, KaliteKontrolMaddeTanimi tanim, int kullaniciId,
            DateTime simdi, SandikKaliteMaddeSonucu sonuc = SandikKaliteMaddeSonucu.Uygun, string? uygunsuzlukAciklamasi = null) => new()
        {
            SandikId = sandik.Id,
            MaddeTanimId = tanim.Id,
            MaddeBasligi = tanim.Baslik,
            Sonuc = sonuc,
            UygunsuzlukAciklamasi = SandikKaliteMaddeKurali.AciklamaNormalize(sonuc, uygunsuzlukAciklamasi),
            KapanmaTarihi = sandik.KapanmaTarihi,
            IsaretleyenKullaniciId = kullaniciId,
            IsaretTarihi = simdi
        };
    }

    /// <summary>Sandıkların açık madde kayıtları ve son "Açıldı" tarihleri; geçerlilik <see cref="SandikKaliteMaddeKurali"/>'ndan.</summary>
    internal sealed class SandikKaliteMaddeDurumu(
        List<SandikKaliteKontrolMaddesi> aciklar, Dictionary<int, DateTime> sonAcilmalar)
    {
        public DateTime? SonAcilma(int sandikId) => sonAcilmalar.TryGetValue(sandikId, out var tarih) ? tarih : null;

        public List<SandikKaliteKontrolMaddesi> Gecerliler(int sandikId, int sandikDurumId, DateTime? sandikKapanmaTarihi) =>
            aciklar.Where(m => m.SandikId == sandikId &&
                    SandikKaliteMaddeKurali.GecerliMi(m, sandikDurumId, sandikKapanmaTarihi, SonAcilma(sandikId)))
                .OrderBy(m => m.IsaretTarihi).ThenBy(m => m.Id)
                .ToList();

        public List<SandikKaliteKontrolMaddesi> Gecerliler(Sandik sandik) =>
            Gecerliler(sandik.Id, sandik.DurumId, sandik.KapanmaTarihi);

        /// <summary>Geçerli Uygun kaydı olan AKTİF tanım sayısı (pasif tanımın kaydı sayılmaz).</summary>
        public int GecerliUygunAktifSayisi(Sandik sandik, IReadOnlyCollection<KaliteKontrolMaddeTanimi> aktifTanimlar) =>
            GecerliAktifSayisi(sandik, aktifTanimlar, SandikKaliteMaddeSonucu.Uygun);

        /// <summary>Geçerli Uygun değil kaydı olan AKTİF tanım sayısı (C-21; kalite durumu ve onay engeli).</summary>
        public int GecerliUygunsuzAktifSayisi(Sandik sandik, IReadOnlyCollection<KaliteKontrolMaddeTanimi> aktifTanimlar) =>
            GecerliAktifSayisi(sandik, aktifTanimlar, SandikKaliteMaddeSonucu.UygunDegil);

        private int GecerliAktifSayisi(Sandik sandik, IReadOnlyCollection<KaliteKontrolMaddeTanimi> aktifTanimlar,
            SandikKaliteMaddeSonucu sonuc)
        {
            var aktifIdler = aktifTanimlar.Select(t => t.Id).ToHashSet();
            return Gecerliler(sandik).Where(m => m.Sonuc == sonuc).Select(m => m.MaddeTanimId).Where(aktifIdler.Contains)
                .Distinct().Count();
        }

        /// <summary>Açık ama geçersiz (sandık açıldı ya da yeniden kapandı) kayıtlar.</summary>
        public List<SandikKaliteKontrolMaddesi> Bayatlar(Sandik sandik) =>
            aciklar.Where(m => m.SandikId == sandik.Id &&
                    !SandikKaliteMaddeKurali.GecerliMi(m, sandik, SonAcilma(sandik.Id)))
                .ToList();
    }

    /// <summary>
    /// Kalite kontrol penceresinin yanıtı (<see cref="SandikKaliteKontrolDto"/>): işaretleme komutu ve okuma sorgusu aynı
    /// yanıtı kurar. Okuma salt okunurdur; düşmüş açık kayıt kapatılmaz.
    /// </summary>
    internal static class SandikKaliteKontrolOkuyucu
    {
        public static async Task<SandikKaliteKontrolDto> OkuAsync(
            IUnitOfWork unitOfWork, IReadQueryExecutor readQueries, int sandikId, string sandikNo, int sandikDurumId,
            DateTime? sandikKapanmaTarihi, CancellationToken cancellationToken)
        {
            var islem = new SandikKaliteMaddeIslemi(unitOfWork);
            var aktifTanimlar = await islem.AktifTanimlarAsync();
            var durum = await islem.OkuAsync([sandikId]);
            // Liste aktif tanımlardır; pasif tanımın işareti gösterilmez ve sayılmaz.
            var aktifIdler = aktifTanimlar.Select(t => t.Id).ToHashSet();
            var gecerliler = durum.Gecerliler(sandikId, sandikDurumId, sandikKapanmaTarihi)
                .Where(m => aktifIdler.Contains(m.MaddeTanimId))
                .GroupBy(m => m.MaddeTanimId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.IsaretTarihi).First());
            var acikOnaylar = await readQueries.ToListAsync(readQueries.AsNoTracking(unitOfWork.GetRepository<SandikKaliteOnayi>().Queryable())
                .Where(o => o.SandikId == sandikId && o.KaldirmaTarihi == null)
                .Select(o => o.KapanmaTarihi), cancellationToken);

            // Kullanıcı silinemez (işaretleyenin yabancı anahtarı RESTRICT); bulunamazsa ad boş döner.
            var kullaniciIdleri = gecerliler.Values.Select(m => m.IsaretleyenKullaniciId).Distinct().ToList();
            var adlar = kullaniciIdleri.Count == 0
                ? new Dictionary<int, string>()
                : (await readQueries.ToListAsync(readQueries.AsNoTracking(unitOfWork.GetRepository<Kullanici>().Queryable())
                        .Where(k => kullaniciIdleri.Contains(k.Id))
                        .Select(k => new { k.Id, k.AdSoyad }), cancellationToken))
                    .ToDictionary(k => k.Id, k => k.AdSoyad);

            var gecerliOnayVar = acikOnaylar.Any(k =>
                SandikKaliteOnayKurali.GecerliMi(kayitAcik: true, k, sandikDurumId, sandikKapanmaTarihi));
            var uygunsuzSayisi = gecerliler.Values.Count(m => m.Sonuc == SandikKaliteMaddeSonucu.UygunDegil);
            return new SandikKaliteKontrolDto
            {
                SandikId = sandikId,
                SandikNo = sandikNo,
                GecerliOnayVar = gecerliOnayVar,
                KaliteDurumu = SandikKaliteDurumuKurali.Hesapla(sandikDurumId, gecerliOnayVar, uygunsuzSayisi),
                UygunSayisi = gecerliler.Values.Count(m => m.Sonuc == SandikKaliteMaddeSonucu.Uygun),
                UygunsuzSayisi = uygunsuzSayisi,
                ToplamMadde = aktifTanimlar.Count,
                Maddeler = aktifTanimlar.Select(t =>
                {
                    var isaret = gecerliler.GetValueOrDefault(t.Id);
                    return new SandikKaliteMaddesiDto
                    {
                        TanimId = t.Id,
                        Sira = t.Sira,
                        Baslik = t.Baslik,
                        Aciklama = t.Aciklama,
                        Sonuc = isaret?.Sonuc,
                        UygunsuzlukAciklamasi = isaret?.UygunsuzlukAciklamasi,
                        IsaretleyenAdi = isaret != null ? adlar.GetValueOrDefault(isaret.IsaretleyenKullaniciId) : null,
                        IsaretTarihi = isaret?.IsaretTarihi
                    };
                }).ToList()
            };
        }
    }

    /// <summary>Tanım uçlarının yanıtı: aktif tanımlar sıra sırasıyla (<see cref="KaliteMaddeTanimiDto"/>).</summary>
    internal static class KaliteMaddeTanimiOkuyucu
    {
        public static List<KaliteMaddeTanimiDto> Dtolar(IEnumerable<KaliteKontrolMaddeTanimi> aktifler) =>
            aktifler.OrderBy(t => t.Sira).ThenBy(t => t.Id)
                .Select(t => new KaliteMaddeTanimiDto { Id = t.Id, Baslik = t.Baslik, Aciklama = t.Aciklama, Sira = t.Sira })
                .ToList();
    }
}
