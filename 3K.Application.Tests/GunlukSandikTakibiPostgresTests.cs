using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// Günlük Sandık Takibi sorguları gerçek PostgreSQL'de (C-22/R-10): gün sınırı (23:59:59.999 o güne, 00:00 ertesi güne),
/// aynı gün kapan-aç-kapan tek satır ve kapanış sayısı, "sonradan açıldı", bütün kapanış kaynakları, silinmiş sandığın
/// olayı sayılmaz; o gün verilip kaldırılan ve düşen onay kayıt durumuyla listede kalır; Bekleyen = Kapandı ve geçerli
/// onaysız (bayat onaylı ve Düzeltme Bekliyor dahil, sevkli hariç); proje süzgeci ve müdür kapsamı sayfalama ve toplamdan
/// önce; sayfa son sayfaya çekilir. "Geçerli onay" SQL ifadesinin <see cref="SandikKaliteOnayKurali.GecerliMi(bool, DateTime?, int, DateTime?)"/>
/// ile eşdeğerliği bütün durum × onay birleşimlerinde sabitlenir. Rapor modeli ekranla aynı kümeyi yazar; örnek PDF/Excel
/// <c>THREEK_REPORT_OUTPUT</c> verilmişse oraya kaydedilir.
/// </summary>
public sealed class GunlukSandikTakibiPostgresTests
{
    private static readonly DateTime Gun = new(2026, 12, 3);

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Kapanan_GunSiniriTekSatirSonradanAcildiKaynaklarVeSilinmisSandik()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var v = await Veri.KurAsync(temel);
            await using var db = new AppDbContext(temel);
            // S1: aynı gün kapan-aç-kapan → tek satır, son kapanış (kullanıcısız Toplu; ekranda ad boş), 2 kapanış, sonradan açılmadı.
            var s1 = await v.SandikAsync(db, v.ProjeA, "10", SandikDurum.Kapandi, Gun.AddHours(11));
            v.Olay(db, s1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, Gun.AddHours(8), v.KullaniciId);
            v.Olay(db, s1, SandikDurumOlayTuru.Acildi, SandikDurumOlayKaynagi.Elle, Gun.AddHours(9), v.KullaniciId);
            v.Olay(db, s1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Toplu, Gun.AddHours(11), null);
            // S2: günün son anında Grid'den kapandı, ertesi gün açıldı → sonradan açıldı, kalite durumu yok.
            var s2 = await v.SandikAsync(db, v.ProjeA, "2", SandikDurum.Hazirlaniyor, null);
            v.Olay(db, s2, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Grid, Gun.AddDays(1).AddMilliseconds(-1), v.KullaniciId);
            v.Olay(db, s2, SandikDurumOlayTuru.Acildi, SandikDurumOlayKaynagi.Elle, Gun.AddDays(1).AddHours(10), v.KullaniciId);
            // S3: ertesi günün 00:00'ında kapandı → bu güne sayılmaz.
            var s3 = await v.SandikAsync(db, v.ProjeA, "3", SandikDurum.Kapandi, Gun.AddDays(1));
            v.Olay(db, s3, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, Gun.AddDays(1), v.KullaniciId);
            v.Olay(db, s3, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, Gun.AddMilliseconds(-1), v.KullaniciId);
            // S4: başka (müdürsüz) proje, otomatik kapanış.
            var s4 = await v.SandikAsync(db, v.ProjeB, "1", SandikDurum.Kapandi, Gun.AddHours(10));
            v.Olay(db, s4, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Otomatik, Gun.AddHours(10), v.KullaniciId);
            // Silinmiş sandığın olayı (sandık kimliği boşalmış) sayılmaz.
            db.SandikDurumOlaylari.Add(new SandikDurumOlayi
            {
                ProjeId = v.ProjeA, SandikId = null, SandikNo = "99", Tur = SandikDurumOlayTuru.Kapandi,
                Kaynak = SandikDurumOlayKaynagi.Elle, YeniDurumId = (int)SandikDurum.Kapandi, Tarih = Gun.AddHours(12)
            });
            await db.SaveChangesAsync();

            var servis = new GunlukSandikTakibiService(db);
            var kriter = new GunlukSandikKriteri(Gun, null);
            var ozet = await servis.OzetAsync(kriter, ProjeGorunurlukKapsami.Tumu, default);
            Assert.Equal((Gun, 3), (ozet.Tarih, ozet.KapananSayisi));

            var liste = await servis.SandiklarAsync(kriter, GunlukSandikListesi.Kapanan, ProjeGorunurlukKapsami.Tumu, 1, 25, default);
            Assert.Equal(3, liste.TotalCount);
            Assert.Equal(["2", "10", "1"], liste.Items.Select(x => x.SandikNo));
            var (ikinci, birinci, dorduncu) = (liste.Items[0], liste.Items[1], liste.Items[2]);
            Assert.Equal((Gun.AddDays(1).AddMilliseconds(-1), (SandikDurumOlayKaynagi?)SandikDurumOlayKaynagi.Grid, (int?)1, true,
                    (SandikKaliteDurumu?)null, "Kalite Sorumlusu"),
                (ikinci.KapanisTarihi!.Value, ikinci.KapanisKaynagi, ikinci.GunIcindeKapanmaSayisi, ikinci.SonradanAcildi,
                    ikinci.KaliteDurumu, ikinci.KapatanAdi));
            Assert.Equal((Gun.AddHours(11), (SandikDurumOlayKaynagi?)SandikDurumOlayKaynagi.Toplu, (int?)2, false,
                    (SandikKaliteDurumu?)SandikKaliteDurumu.OnayBekliyor, (string?)null),
                (birinci.KapanisTarihi!.Value, birinci.KapanisKaynagi, birinci.GunIcindeKapanmaSayisi, birinci.SonradanAcildi,
                    birinci.KaliteDurumu, birinci.KapatanAdi));
            Assert.Equal(("PA-B", (SandikDurumOlayKaynagi?)SandikDurumOlayKaynagi.Otomatik, 5), (dorduncu.ProjeNo, dorduncu.KapanisKaynagi,
                dorduncu.ToplamMadde));

            // Ertesi gün: yalnız S3 (00:00) ve S2'nin değil — S2 o gün açıldı, kapanmadı.
            var ertesi = await servis.SandiklarAsync(new GunlukSandikKriteri(Gun.AddDays(1), null), GunlukSandikListesi.Kapanan,
                ProjeGorunurlukKapsami.Tumu, 1, 25, default);
            Assert.Equal(["3"], ertesi.Items.Select(x => x.SandikNo));

            // Proje süzgeci ve müdür kapsamı toplamdan ve sayfalamadan önce.
            Assert.Equal(2, (await servis.OzetAsync(new GunlukSandikKriteri(Gun, v.ProjeA), ProjeGorunurlukKapsami.Tumu, default)).KapananSayisi);
            var mudur = await servis.SandiklarAsync(kriter, GunlukSandikListesi.Kapanan, ProjeGorunurlukKapsami.Mudur(v.KullaniciId), 1, 25, default);
            Assert.Equal(2, mudur.TotalCount);
            Assert.Equal(["2", "10"], mudur.Items.Select(x => x.SandikNo));
            Assert.Equal(0, (await servis.OzetAsync(kriter, ProjeGorunurlukKapsami.Hicbiri, default)).KapananSayisi);

            // Sınır dışı sayfa son sayfaya çekilir.
            var son = await servis.SandiklarAsync(kriter, GunlukSandikListesi.Kapanan, ProjeGorunurlukKapsami.Tumu, 99, 1, default);
            Assert.Equal((3, 1, 3, "1"), (son.PageNumber, son.PageSize, son.TotalCount, Assert.Single(son.Items).SandikNo));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OnayAlan_KaldirilanVeDusenOnayKayitDurumuylaKalir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var v = await Veri.KurAsync(temel);
            await using var db = new AppDbContext(temel);
            var gecerli = await v.SandikAsync(db, v.ProjeA, "20", SandikDurum.Kapandi, Gun.AddHours(8));
            v.Onay(db, gecerli, Gun.AddHours(8), Gun.AddHours(9), kaldirma: null);
            var kaldirilan = await v.SandikAsync(db, v.ProjeA, "21", SandikDurum.Kapandi, Gun.AddHours(8));
            v.Onay(db, kaldirilan, Gun.AddHours(8), Gun.AddHours(9).AddMinutes(30), kaldirma: Gun.AddHours(9).AddMinutes(45));
            v.Onay(db, kaldirilan, Gun.AddHours(8), Gun.AddHours(10), kaldirma: Gun.AddHours(12));
            // Açıp yeniden kapanmış sandık: onay açık ama bayat (Düştü) ve sandık şu an bekliyor.
            var dusen = await v.SandikAsync(db, v.ProjeB, "22", SandikDurum.Kapandi, Gun.AddHours(15));
            v.Onay(db, dusen, Gun.AddHours(8), Gun.AddHours(9).AddMinutes(10), kaldirma: null);
            // Önceki günün onayı sayılmaz.
            var dunku = await v.SandikAsync(db, v.ProjeA, "23", SandikDurum.Kapandi, Gun.AddDays(-1));
            v.Onay(db, dunku, Gun.AddDays(-1), Gun.AddDays(-1).AddHours(23), kaldirma: null);
            await db.SaveChangesAsync();

            var servis = new GunlukSandikTakibiService(db);
            var kriter = new GunlukSandikKriteri(Gun, null);
            var ozet = await servis.OzetAsync(kriter, ProjeGorunurlukKapsami.Tumu, default);
            // Kaldırılan ("21") ve düşen ("22") onayın sandığı şu an bekler.
            Assert.Equal((3, 2), (ozet.OnayAlanSayisi, ozet.BekleyenSayisi));

            var liste = await servis.SandiklarAsync(kriter, GunlukSandikListesi.OnayAlan, ProjeGorunurlukKapsami.Tumu, 1, 25, default);
            Assert.Equal(["21", "22", "20"], liste.Items.Select(x => x.SandikNo));
            Assert.Equal(
                [
                    (Gun.AddHours(10), SandikKaliteOnayGecmisDurumu.Kaldirildi, SandikKaliteDurumu.OnayBekliyor),
                    (Gun.AddHours(9).AddMinutes(10), SandikKaliteOnayGecmisDurumu.Dustu, SandikKaliteDurumu.OnayBekliyor),
                    (Gun.AddHours(9), SandikKaliteOnayGecmisDurumu.Gecerli, SandikKaliteDurumu.Onaylandi)
                ],
                liste.Items.Select(x => (x.OnayTarihi!.Value, x.OnayKaydiDurumu!.Value, x.KaliteDurumu!.Value)));
            Assert.All(liste.Items, x => Assert.Equal("Kalite Sorumlusu", x.OnaylayanAdi));
            Assert.All(liste.Items, x => Assert.Null(x.GunIcindeKapanmaSayisi));
            Assert.Equal(["21", "22"], (await servis.SandiklarAsync(kriter, GunlukSandikListesi.Bekleyen, ProjeGorunurlukKapsami.Tumu, 1, 25,
                default)).Items.Select(x => x.SandikNo));
        });
    }

    /// <summary>
    /// "Geçerli onay" SQL ifadesi Core kuralıyla eşdeğer: her sandık durumu × (onay yok / açık eşit / açık farklı / kapalı
    /// eşit / ikisi de boş kapanma / onay boş sandık dolu) birleşimi. Bekleyen sırası en eski kapanış önce, kapanması
    /// bilinmeyen sonda; Düzeltme Bekliyor dahil, sevkli hariç.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_BekliyorIfadesi_CoreKuraliylaEsdeger_BekleyenSirasiVeDurumu()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var v = await Veri.KurAsync(temel);
            await using var db = new AppDbContext(temel);
            var kapanma = Gun.AddHours(6);
            var no = 100;
            foreach (var durum in new[] { SandikDurum.Bos, SandikDurum.Hazirlaniyor, SandikDurum.Kapandi, SandikDurum.Sevkedildi })
            {
                foreach (var tur in Enumerable.Range(0, 7))
                {
                    var sandikKapanma = durum is SandikDurum.Kapandi or SandikDurum.Sevkedildi
                        ? tur == 4 ? (DateTime?)null : kapanma.AddMinutes(tur)
                        : null;
                    var s = await v.SandikAsync(db, v.ProjeA, (no++).ToString(), durum, sandikKapanma);
                    switch (tur)
                    {
                        case 1: v.Onay(db, s, sandikKapanma, Gun.AddHours(7), null); break;
                        case 2: v.Onay(db, s, kapanma.AddDays(-1), Gun.AddHours(7), null); break;
                        case 3: v.Onay(db, s, sandikKapanma, Gun.AddHours(7), Gun.AddHours(8)); break;
                        case 4: v.Onay(db, s, null, Gun.AddHours(7), null); break;
                        case 5: v.Onay(db, s, null, Gun.AddHours(7), null); break;
                        case 6:
                            // Uygun değil madde: Düzeltme Bekliyor da bekler.
                            db.SandikKaliteKontrolMaddeleri.Add(new SandikKaliteKontrolMaddesi
                            {
                                SandikId = s.Id, MaddeTanimId = 2, MaddeBasligi = "Malzeme", KapanmaTarihi = sandikKapanma,
                                IsaretleyenKullaniciId = v.KullaniciId, IsaretTarihi = Gun.AddHours(7),
                                Sonuc = SandikKaliteMaddeSonucu.UygunDegil, UygunsuzlukAciklamasi = "Kapak hasarlı"
                            });
                            break;
                    }
                }
            }
            await db.SaveChangesAsync();

            var sql = await db.Sandiklar.AsNoTracking()
                .Where(GunlukSandikTakibiSorgulari.BekliyorIfadesi(db.SandikKaliteOnaylari.AsNoTracking()))
                .Select(s => s.Id).OrderBy(id => id).ToListAsync();
            var sandiklar = await db.Sandiklar.AsNoTracking().ToListAsync();
            var onaylar = await db.SandikKaliteOnaylari.AsNoTracking().ToListAsync();
            var bellek = sandiklar
                .Where(s => SandikKaliteDurumuKurali.BekliyorMu(s.DurumId, onaylar.Any(o => o.SandikId == s.Id &&
                    SandikKaliteOnayKurali.GecerliMi(o.KaldirmaTarihi == null, o.KapanmaTarihi, s.DurumId, s.KapanmaTarihi))))
                .Select(s => s.Id).OrderBy(id => id).ToList();
            Assert.Equal(bellek, sql);
            // Kapandı × {onaysız, açık farklı, kapalı eşit, onay boş/sandık dolu, uygunsuz} = 5; açık eşit ve ikisi boş beklemez.
            Assert.Equal(5, sql.Count);

            var servis = new GunlukSandikTakibiService(db);
            var bekleyen = await servis.SandiklarAsync(new GunlukSandikKriteri(Gun, null), GunlukSandikListesi.Bekleyen,
                ProjeGorunurlukKapsami.Tumu, 1, 25, default);
            Assert.Equal(["114", "116", "117", "119", "120"], bekleyen.Items.Select(x => x.SandikNo));
            var duzeltme = Assert.Single(bekleyen.Items, x => x.SandikNo == "120");
            Assert.Equal(((SandikKaliteDurumu?)SandikKaliteDurumu.DuzeltmeBekliyor, 1, 0), (duzeltme.KaliteDurumu, duzeltme.UygunsuzSayisi,
                duzeltme.UygunSayisi));
            Assert.All(bekleyen.Items, x => Assert.NotNull(x.BeklemeDakikasi));
            Assert.All(bekleyen.Items, x => Assert.Null(x.OnaylayanAdi));

            // Sevkli onaysız sandığın durumu "Onaysız sevk edildi"dir ve beklemez (Kapanan listesinde görünür).
            var sevkli = sandiklar.Single(s => s.SandikNo == "121");
            v.Olay(db, sevkli, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, Gun.AddHours(6), v.KullaniciId);
            await db.SaveChangesAsync();
            var kapanan = await servis.SandiklarAsync(new GunlukSandikKriteri(Gun, null), GunlukSandikListesi.Kapanan,
                ProjeGorunurlukKapsami.Tumu, 1, 25, default);
            Assert.Equal(((SandikKaliteDurumu?)SandikKaliteDurumu.OnaysizSevkEdildi, (int?)null),
                (Assert.Single(kapanan.Items).KaliteDurumu, kapanan.Items[0].BeklemeDakikasi));
        });
    }

    /// <summary>
    /// Rapor modeli ekranla aynı kümeyi yazar: özet, üç bölüm ve rapordaki sandıkların geçerli Uygun değil maddeleri; Excel
    /// sayfaları ve başlıkları, Türkçe etiketler (enum adı yok). Örnek PDF/Excel <c>THREEK_REPORT_OUTPUT</c>'a yazılır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_RaporModeli_EkranlaAyniKumeTurkceEtiketlerOrnekDosyalar()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var v = await Veri.KurAsync(temel);
            await using var db = new AppDbContext(temel);
            var onayli = await v.SandikAsync(db, v.ProjeA, "10", SandikDurum.Kapandi, Gun.AddHours(8));
            v.Olay(db, onayli, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, Gun.AddHours(8), v.KullaniciId);
            v.Onay(db, onayli, Gun.AddHours(8), Gun.AddHours(9), null);
            for (var tanim = 1; tanim <= 5; tanim++)
                v.Madde(db, onayli, tanim, SandikKaliteMaddeSonucu.Uygun, null);
            var duzeltme = await v.SandikAsync(db, v.ProjeA, "2", SandikDurum.Kapandi, Gun.AddHours(10));
            v.Olay(db, duzeltme, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Toplu, Gun.AddHours(10), null);
            v.Madde(db, duzeltme, 1, SandikKaliteMaddeSonucu.Uygun, null);
            v.Madde(db, duzeltme, 5, SandikKaliteMaddeSonucu.UygunDegil, "ISPM 15 damgası okunmuyor");
            v.Madde(db, duzeltme, 3, SandikKaliteMaddeSonucu.UygunDegil, "Fotoğraf eksik");
            var eski = await v.SandikAsync(db, v.ProjeB, "7", SandikDurum.Kapandi, null);
            await db.SaveChangesAsync();

            var servis = new GunlukSandikTakibiService(db);
            var model = await servis.ModelAsync(new GunlukSandikKriteri(Gun, null), ProjeGorunurlukKapsami.Tumu, default);

            Assert.Equal((2, 1, 2), (model.Ozet.KapananSayisi, model.Ozet.OnayAlanSayisi, model.Ozet.BekleyenSayisi));
            Assert.Equal([GunlukSandikTakibiService.KapananBolumu, GunlukSandikTakibiService.OnayAlanBolumu,
                GunlukSandikTakibiService.BekleyenBolumu, GunlukSandikTakibiService.UygunsuzBolumu], model.Bolumler.Select(b => b.Baslik));
            Assert.Equal([2, 1, 2, 2], model.Bolumler.Select(b => b.Toplam));
            Assert.All(model.Bolumler, b => Assert.Null(b.Not));
            var kapanan = model.Bolumler[0].Satirlar;
            Assert.Equal(["2", "10"], kapanan.Select(r => (string)r[3]!));
            Assert.Equal(["Toplu işlem", "Düzeltme bekliyor", "1/5 uygun · 2 uygun değil", "Hayır"],
                new[] { kapanan[0][6], kapanan[0][9], kapanan[0][10], kapanan[0][8] }.Select(x => (string)x!));
            Assert.Equal(GunlukSandikTakibiKurali.SistemKullanicisi, kapanan[0][5]);
            Assert.Equal(["Geçerli", "Onaylandı"], new[] { model.Bolumler[1].Satirlar[0][6], model.Bolumler[1].Satirlar[0][7] }.Select(x => (string)x!));
            // Bekleyen: kapanması bilinen önce, bilinmeyen (eski kapanış) sonda ve bekleme "—".
            var bekleyen = model.Bolumler[2].Satirlar;
            Assert.Equal(["2", "7"], bekleyen.Select(r => (string)r[3]!));
            Assert.Equal("—", bekleyen[1][8]);
            // Uygunsuz maddeler tanım sırasıyla, açıklamayla.
            Assert.Equal([("2", "Fotoğraf ve arşiv", "Fotoğraf eksik"), ("2", "Mühür ve ISPM 15 kontrolü", "ISPM 15 damgası okunmuyor")],
                model.Bolumler[3].Satirlar.Select(r => ((string)r[2]!, (string)r[3]!, (string)r[4]!)));

            var excel = GunlukSandikTakibiService.Excel(model);
            var pdf = GunlukSandikTakibiService.Pdf(model);
            using (var wb = new XLWorkbook(new MemoryStream(excel)))
            {
                Assert.Equal(["Özet", "Kapanan Sandıklar", "Kalite Onayı Alan Sandıklar", "Kalite Onayı Bekleyen Sandıklar", "Uygunsuz Maddeler"],
                    wb.Worksheets.Select(w => w.Name));
                var sayfa = wb.Worksheet("Kapanan Sandıklar");
                Assert.Equal(GunlukSandikTakibiService.KapananBasliklari,
                    Enumerable.Range(1, GunlukSandikTakibiService.KapananBasliklari.Length).Select(c => sayfa.Cell(6, c).GetString()));
                Assert.Equal("Düzeltme bekliyor", sayfa.Cell(7, 10).GetString());
                var metin = string.Join("|", wb.Worksheets.SelectMany(w => w.CellsUsed()).Select(c => c.GetString()));
                foreach (var enumAdi in new[] { "DuzeltmeBekliyor", "OnayBekliyor", "Onaylandi", "Gecerli", "Toplu|", "UygunDegil" })
                    Assert.DoesNotContain(enumAdi, metin);
            }
            Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
            await OrnekKaydetAsync("GunlukSandikTakibi.xlsx", excel);
            await OrnekKaydetAsync("GunlukSandikTakibi.pdf", pdf);
            Assert.NotNull(eski);
        });
    }

    /// <summary>
    /// Müdür kapsamı (Y-21, KK-18) Onay Alan, Bekleyen ve rapor modelinde de sayfalama ve toplamdan önce uygulanır: müdürün
    /// projesi dışındaki onay ve bekleyen sandıklar ne sayaçta, ne listede, ne rapor bölümlerinde, ne de uygunsuz maddeler
    /// bölümünde görünür. Projesi olmayan müdür hiçbir şey görmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_MudurKapsami_OnayAlanBekleyenVeRaporYalnizMudurunProjeleri()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var v = await Veri.KurAsync(temel);
            await using var db = new AppDbContext(temel);
            // A (müdür test kullanıcısı): bir onaylı, iki bekleyen (biri uygunsuz maddeli).
            var a1 = await v.SandikAsync(db, v.ProjeA, "30", SandikDurum.Kapandi, Gun.AddHours(8));
            v.Olay(db, a1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, Gun.AddHours(8), v.KullaniciId);
            v.Onay(db, a1, Gun.AddHours(8), Gun.AddHours(9), null);
            await v.SandikAsync(db, v.ProjeA, "31", SandikDurum.Kapandi, Gun.AddHours(6));
            var a3 = await v.SandikAsync(db, v.ProjeA, "32", SandikDurum.Kapandi, Gun.AddHours(7));
            v.Madde(db, a3, 2, SandikKaliteMaddeSonucu.UygunDegil, "A uygunsuz");
            // B (müdürsüz): bir onaylı, iki bekleyen (biri uygunsuz maddeli).
            var b1 = await v.SandikAsync(db, v.ProjeB, "40", SandikDurum.Kapandi, Gun.AddHours(8));
            v.Olay(db, b1, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, Gun.AddHours(8), v.KullaniciId);
            v.Onay(db, b1, Gun.AddHours(8), Gun.AddHours(10), null);
            await v.SandikAsync(db, v.ProjeB, "41", SandikDurum.Kapandi, Gun.AddHours(5));
            var b3 = await v.SandikAsync(db, v.ProjeB, "42", SandikDurum.Kapandi, Gun.AddHours(4));
            v.Madde(db, b3, 2, SandikKaliteMaddeSonucu.UygunDegil, "B uygunsuz");
            await db.SaveChangesAsync();

            var servis = new GunlukSandikTakibiService(db);
            var kriter = new GunlukSandikKriteri(Gun, null);
            var mudur = ProjeGorunurlukKapsami.Mudur(v.KullaniciId);

            var tumu = await servis.OzetAsync(kriter, ProjeGorunurlukKapsami.Tumu, default);
            Assert.Equal((2, 2, 4), (tumu.KapananSayisi, tumu.OnayAlanSayisi, tumu.BekleyenSayisi));
            var ozet = await servis.OzetAsync(kriter, mudur, default);
            Assert.Equal((1, 1, 2), (ozet.KapananSayisi, ozet.OnayAlanSayisi, ozet.BekleyenSayisi));

            var onayAlan = await servis.SandiklarAsync(kriter, GunlukSandikListesi.OnayAlan, mudur, 1, 25, default);
            Assert.Equal((1, "30"), (onayAlan.TotalCount, Assert.Single(onayAlan.Items).SandikNo));
            // Sayfa boyutu 1 iken toplam ve ikinci sayfa da yalnız müdürün projesinden.
            var bekleyen = await servis.SandiklarAsync(kriter, GunlukSandikListesi.Bekleyen, mudur, 2, 1, default);
            Assert.Equal((2, "32"), (bekleyen.TotalCount, Assert.Single(bekleyen.Items).SandikNo));
            Assert.Equal(["31", "32"], (await servis.SandiklarAsync(kriter, GunlukSandikListesi.Bekleyen, mudur, 1, 25, default))
                .Items.Select(x => x.SandikNo));

            var model = await servis.ModelAsync(kriter, mudur, default);
            Assert.Equal((1, 1, 2), (model.Ozet.KapananSayisi, model.Ozet.OnayAlanSayisi, model.Ozet.BekleyenSayisi));
            Assert.Equal([1, 1, 2, 1], model.Bolumler.Select(b => b.Toplam));
            Assert.All(model.Bolumler.Take(3).SelectMany(b => b.Satirlar), r => Assert.Equal("PA-A", r[1]));
            var uygunsuz = Assert.Single(model.Bolumler[3].Satirlar);
            Assert.Equal(("PA-A", "32", "A uygunsuz"), ((string)uygunsuz[1]!, (string)uygunsuz[2]!, (string)uygunsuz[4]!));

            var bos = await servis.ModelAsync(kriter, ProjeGorunurlukKapsami.Mudur(v.KullaniciId + 1000), default);
            Assert.Equal([0, 0, 0, 0], bos.Bolumler.Select(b => b.Toplam));
            Assert.Equal((0, 0, 0), (bos.Ozet.KapananSayisi, bos.Ozet.OnayAlanSayisi, bos.Ozet.BekleyenSayisi));
        });
    }

    /// <summary>
    /// Kullanıcı adı sözleşmesi: ekranda kullanıcısız olayın (Toplu) ve silinmiş kullanıcının adı boştur (ön yüz çevirir),
    /// kapanış olayı olmayan sandıkta da boştur; ikisini kapanış tarihi ayırır. Rapor aynı ayrımla olay varken
    /// "Sistem / bilinmiyor", olay yokken boş yazar.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KullaniciAdi_EkrandaBos_RapordaSistemYalnizOlayVarken()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var v = await Veri.KurAsync(temel);
            await using var db = new AppDbContext(temel);
            var toplu = await v.SandikAsync(db, v.ProjeA, "50", SandikDurum.Kapandi, Gun.AddHours(8));
            v.Olay(db, toplu, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Toplu, Gun.AddHours(8), null);
            var silinmis = await v.SandikAsync(db, v.ProjeA, "51", SandikDurum.Kapandi, Gun.AddHours(9));
            v.Olay(db, silinmis, SandikDurumOlayTuru.Kapandi, SandikDurumOlayKaynagi.Elle, Gun.AddHours(9), v.KullaniciId + 1000);
            await v.SandikAsync(db, v.ProjeA, "52", SandikDurum.Kapandi, null);
            await db.SaveChangesAsync();

            var servis = new GunlukSandikTakibiService(db);
            var kriter = new GunlukSandikKriteri(Gun, null);
            var kapanan = await servis.SandiklarAsync(kriter, GunlukSandikListesi.Kapanan, ProjeGorunurlukKapsami.Tumu, 1, 25, default);
            Assert.Equal(["51", "50"], kapanan.Items.Select(x => x.SandikNo));
            Assert.All(kapanan.Items, x => Assert.Equal((true, (string?)null), (x.KapanisTarihi.HasValue, x.KapatanAdi)));
            var bekleyen = await servis.SandiklarAsync(kriter, GunlukSandikListesi.Bekleyen, ProjeGorunurlukKapsami.Tumu, 1, 25, default);
            Assert.Equal(["50", "51", "52"], bekleyen.Items.Select(x => x.SandikNo));
            Assert.Equal((false, (string?)null), (bekleyen.Items[2].KapanisTarihi.HasValue, bekleyen.Items[2].KapatanAdi));

            var model = await servis.ModelAsync(kriter, ProjeGorunurlukKapsami.Tumu, default);
            Assert.All(model.Bolumler[0].Satirlar, r => Assert.Equal(GunlukSandikTakibiKurali.SistemKullanicisi, r[5]));
            Assert.Equal([GunlukSandikTakibiKurali.SistemKullanicisi, GunlukSandikTakibiKurali.SistemKullanicisi, null],
                model.Bolumler[2].Satirlar.Select(r => (string?)r[5]));
        });
    }

    internal static async Task OrnekKaydetAsync(string ad, byte[] icerik)
    {
        var klasor = Environment.GetEnvironmentVariable("THREEK_REPORT_OUTPUT");
        if (string.IsNullOrWhiteSpace(klasor)) return;
        Directory.CreateDirectory(klasor);
        await File.WriteAllBytesAsync(Path.Combine(klasor, ad), icerik);
    }

    /// <summary>İki proje (A'nın müdürü test kullanıcısı, B müdürsüz), bir kullanıcı ve beş madde tanımı.</summary>
    private sealed class Veri
    {
        public int ProjeA { get; private set; }
        public int ProjeB { get; private set; }
        public int KullaniciId { get; private set; }

        public static async Task<Veri> KurAsync(DbContextOptions<AppDbContext> temel)
        {
            var v = new Veri();
            await using var db = new AppDbContext(temel);
            var kullanici = new Kullanici { AdSoyad = "Kalite Sorumlusu", BasHarf = "KS", Email = "ks@ornek.invalid", RolId = 1 };
            db.Kullanicilar.Add(kullanici);
            await db.SaveChangesAsync();
            var a = new Proje { ProjeNo = "PA-A", Musteri = " Müşteri A ", ProjeTipiId = (int)ProjeTipi.Normal, ProjeMuduruKullaniciId = kullanici.Id };
            var b = new Proje { ProjeNo = "PA-B", Musteri = "Müşteri B", ProjeTipiId = (int)ProjeTipi.Saha };
            db.Projeler.AddRange(a, b);
            await db.SaveChangesAsync();
            await KaliteMaddeTestDestegi.TanimlariEkleAsync(db);
            (v.ProjeA, v.ProjeB, v.KullaniciId) = (a.Id, b.Id, kullanici.Id);
            return v;
        }

        public async Task<Sandik> SandikAsync(AppDbContext db, int projeId, string no, SandikDurum durum, DateTime? kapanma)
        {
            var sandik = new Sandik { ProjeId = projeId, SandikNo = no, DurumId = (int)durum, KapanmaTarihi = kapanma };
            db.Sandiklar.Add(sandik);
            await db.SaveChangesAsync();
            return sandik;
        }

        public void Olay(AppDbContext db, Sandik s, SandikDurumOlayTuru tur, SandikDurumOlayKaynagi kaynak, DateTime tarih, int? kullaniciId) =>
            db.SandikDurumOlaylari.Add(new SandikDurumOlayi
            {
                ProjeId = s.ProjeId, SandikId = s.Id, SandikNo = s.SandikNo, Tur = tur, Kaynak = kaynak,
                YeniDurumId = tur == SandikDurumOlayTuru.Kapandi ? (int)SandikDurum.Kapandi : (int)SandikDurum.Hazirlaniyor,
                Tarih = tarih, KullaniciId = kullaniciId
            });

        public void Onay(AppDbContext db, Sandik s, DateTime? kapanma, DateTime onayTarihi, DateTime? kaldirma) =>
            db.SandikKaliteOnaylari.Add(new SandikKaliteOnayi
            {
                ProjeId = s.ProjeId, SandikId = s.Id, SandikNo = s.SandikNo, KapanmaTarihi = kapanma,
                OnaylayanKullaniciId = KullaniciId, OnayTarihi = onayTarihi, KaldirmaTarihi = kaldirma,
                KaldirmaTuruId = kaldirma is null ? null : (int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi,
                KaldiranKullaniciId = kaldirma is null ? null : KullaniciId
            });

        public void Madde(AppDbContext db, Sandik s, int tanimId, SandikKaliteMaddeSonucu sonuc, string? aciklama) =>
            db.SandikKaliteKontrolMaddeleri.Add(new SandikKaliteKontrolMaddesi
            {
                SandikId = s.Id, MaddeTanimId = tanimId, MaddeBasligi = "?", KapanmaTarihi = s.KapanmaTarihi,
                IsaretleyenKullaniciId = KullaniciId, IsaretTarihi = Gun.AddHours(9), Sonuc = sonuc, UygunsuzlukAciklamasi = aciklama
            });
    }
}
