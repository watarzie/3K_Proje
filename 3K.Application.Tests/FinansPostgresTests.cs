using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using _3K.Application.Features.AmbalajIslemleri.Commands;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Services.Finans;

namespace _3K.Application.Tests;

public sealed class FinansPostgresTests
{
    private static readonly DateTime Date = new(2026, 9, 19);
    private static readonly CancellationToken Ct = CancellationToken.None;

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task TutarDagitimi_KismiPoFatura_AsimRollback_Tamamlama_ve_GunHassasPanel()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            var work = Work("Sabit", 10000m); db.Add(work); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            var finans = Finans(db);
            var po = await finans.SiparisFatura.SiparisOlusturAsync(Po("PO-6", work.Id, 6000), Ct);
            Assert.Equal(0m, Assert.Single(po.Kalemler).Adet);
            Assert.True(po.Kalemler[0].TutarBazli);
            Assert.Equal(4000, (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!.KalanSiparisNetTutar);
            var beforeAudits = await db.Set<FinansDegisiklikGecmisi>().CountAsync();
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.SiparisFatura.FaturaOlusturAsync(Invoice("INV-BAD", po.Id, po.Kalemler[0].Id, 6001), Ct));
            db.ChangeTracker.Clear();
            Assert.Empty(await db.Set<FinansFatura>().ToArrayAsync());
            Assert.Equal(beforeAudits, await db.Set<FinansDegisiklikGecmisi>().CountAsync());
            await finans.SiparisFatura.FaturaOlusturAsync(Invoice("INV-6", po.Id, po.Kalemler[0].Id, 6000), Ct);
            var partial = (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!;
            Assert.Equal(FinansIsDurumu.KismiFaturalandi, partial.Durum);
            var second = await finans.SiparisFatura.SiparisOlusturAsync(Po("PO-4", work.Id, 4000), Ct);
            await finans.SiparisFatura.FaturaOlusturAsync(Invoice("INV-4", second.Id, second.Kalemler[0].Id, 4000), Ct);
            Assert.Equal(FinansIsDurumu.Faturalandi, (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!.Durum);
            var category = new FinansGiderKategori { Ad = "Ücret", Aktif = true }; db.Add(category); await db.SaveChangesAsync();
            var advance = await finans.Gider.GiderOlusturAsync(Expense(category.Id, 1000, true), Ct);
            var expense = await finans.Gider.GiderOlusturAsync(Expense(category.Id, 2500, false, advance.Id), Ct);
            Assert.Equal(Date, expense.FinansTarihi);
            Assert.Equal("BELGE-QA", expense.BelgeNo);
            var panel = await finans.Panel.PanelAsync(new(2026, 9, 15), new(2026, 9, 30), Ct);
            var euro = Assert.Single(panel.Tutarlar, x => x.ParaBirimi == "EUR");
            Assert.Equal(10000m, euro.Gelir); Assert.Equal(2500m, euro.Gider); Assert.Equal(7500m, euro.TahminiKar);
            // Finansal durum raporu aynı dönemde Kontrol Paneliyle aynı tutarları verir (ay ortası başlangıç, avans hariç).
            var durum = await finans.Raporlar.OnizlemeAsync("finansal-durum",
                new(Baslangic: new(2026, 9, 15), Bitis: new(2026, 9, 30), ParaBirimi: "EUR"), new FinansRaporSecenekleri(), Ct);
            var eurSutunu = durum.Sutunlar.ToList().IndexOf("EUR");
            string Kalem(string ad) => durum.Satirlar.Single(x => x[0] == ad)[eurSutunu];
            Assert.Equal(("10.000,00", "2.500,00", "1.000,00", "7.500,00"), (Kalem("Faturalanan net gelir"),
                Kalem("Net gider (avans hariç)"), Kalem("Avans (bilgi; maliyete dahil değil)"), Kalem("Tahmini kâr (iş net − gider)")));
            Assert.Equal(["Özet", "Gelir kırılımı", "Gider kırılımı", "Aylık trend", "Proje bazlı"], durum.Tablolar);
            var listed = await finans.Panel.GenelAramaAsync(new() { PageSize = 1 }, Ct);
            Assert.Equal(10000, Assert.Single(listed.Toplamlar).NetTutar);
            Assert.Equal(10000, Assert.Single((await finans.SiparisFatura.SiparislerAsync(new() { PageSize = 1 }, Ct)).Toplamlar).NetTutar);
            Assert.Equal(10000, Assert.Single((await finans.SiparisFatura.FaturalarAsync(new() { PageSize = 1 }, Ct)).Toplamlar).NetTutar);
            var reports = finans.Raporlar;
            var filter = new FinansListeFiltre(Baslangic: new(2026, 9, 15), Bitis: new(2026, 9, 30));
            foreach (var reportType in new[] { "genel", "gider-kategori", "proje-maliyet", "siparis-bekleyen", "fatura-bekleyen" })
            {
                var excel = await reports.OzetRaporAsync(reportType, true, filter, Ct);
                using var workbook = new XLWorkbook(new MemoryStream(excel));
                Assert.Equal(2, workbook.Worksheets.Count);
                if (reportType is "genel" or "gider-kategori")
                {
                    var headers = reportType == "genel"
                        ? new[] { "Para Birimi", "İş Net Bedeli", "Faturalanan Net Gelir", "Net Gider", "Fark", "Tahmini Kâr" }
                        : new[] { "Kategori", "Para Birimi", "Kayıt", "Net Gider", "KDV", "Brüt" };
                    var sheet = workbook.Worksheet("Finans Özeti");
                    for (var index = 0; index < headers.Length; index++)
                    {
                        var header = sheet.Cell(1, index + 1);
                        Assert.Equal(headers[index], header.GetString());
                        Assert.True(header.Style.Font.Bold);
                        Assert.Equal(XLColor.White.Color.ToArgb(), header.Style.Font.FontColor.Color.ToArgb());
                        Assert.Equal(XLFillPatternValues.Solid, header.Style.Fill.PatternType);
                        Assert.Equal(XLColor.FromHtml("#3F51B5").Color.ToArgb(), header.Style.Fill.BackgroundColor.Color.ToArgb());
                    }
                    Assert.Contains("15.09.2026", workbook.Worksheet("Kapsam").Cell(2, 1).GetString());
                    Assert.Contains("30.09.2026", workbook.Worksheet("Kapsam").Cell(2, 1).GetString());
                }
                var pdf = await reports.OzetRaporAsync(reportType, false, filter, Ct);
                Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
                var qaOutput = Environment.GetEnvironmentVariable("THREEK_REPORT_QA_OUTPUT");
                if (!string.IsNullOrWhiteSpace(qaOutput) && reportType is "genel" or "gider-kategori")
                {
                    // Yalnız açıkça istenen sentetik görsel QA; normal test koşumu dosya üretmez.
                    var output = Path.GetFullPath(qaOutput);
                    Directory.CreateDirectory(output);
                    await File.WriteAllBytesAsync(Path.Combine(output, $"finans-{reportType}.xlsx"), excel);
                    await File.WriteAllBytesAsync(Path.Combine(output, $"finans-{reportType}.pdf"), pdf);
                }
            }
            var movement = await finans.Panel.HareketlerAsync(new() { Baslangic = new(2026, 9, 15), Bitis = new(2026, 9, 30), PageSize = 1 }, "IsKaydi", Ct);
            Assert.Equal(1, movement.TotalCount); Assert.Equal("IsKaydi", Assert.Single(movement.Items).Tur);
            Assert.False((await finans.KaliciSilme.KaliciSilOnizlemeAsync("IsKaydi", work.Id, Ct))!.Silinebilir);
            var audit = await finans.Panel.DegisiklikGecmisiAsync("IsKaydi", work.Id, 1, 250, Ct);
            Assert.NotEmpty(audit.Items);
            await finans.IsKaydi.FinansTarihiDegistirAsync(work.Id, new(new(2026, 10, 3), "Dönem düzeltmesi"), Ct);
            Assert.Equal(10000m, (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!.NetTutar);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task EszamanliPo_KapasiteyiAsamaz_ve_HataliBelgeHicKayitBirakmaz()
    {
        await InDatabase(async options =>
        {
            int id;
            await using (var db = new AppDbContext(options)) { var work = Work("Yarış", 10000); db.Add(work); await db.SaveChangesAsync(); id = work.Id; }
            async Task<bool> Attempt(string number)
            {
                await using var concurrent = new AppDbContext(options);
                try { await Finans(concurrent).SiparisFatura.SiparisOlusturAsync(Po(number, id, 6000), Ct); return true; }
                catch (IsKuraliException) { return false; }
            }
            var results = await Task.WhenAll(Attempt("RACE-A"), Attempt("RACE-B"));
            Assert.Single(results, x => x);
            await using var verify = new AppDbContext(options);
            Assert.Equal(6000m, await verify.Set<FinansSiparisKalemi>().SumAsync(x => x.NetTutarSnapshot));
            var finans = Finans(verify);
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.Belge.BelgeYukleAsync(new("Siparis", 99999, "test.pdf", Encoding.ASCII.GetBytes("%PDF-1.7\n%%EOF")), Ct));
            Assert.Empty(await verify.Set<FinansBelge>().ToArrayAsync());
        });
    }

    /// <summary>
    /// Panel detay dökümü gruplu ve sıralıdır: Normal → Saha → Yedek projeler → Bağımsız işler; grup içinde iş bedeli
    /// büyükten küçüğe. Projesiz işler müşteriye göre ayrı satırlardır (eskiden tek "BAĞIMSIZ" satırında birleşip ilk
    /// müşteriyi gösteriyordu).
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task PanelDokumu_ProjeTipineGoreGruplanir_GrupIcindeTutaraGoreSiralanir_BagimsizMusteriyeBolunur()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            db.Projeler.AddRange(new Proje { Id = 101, ProjeNo = "PA-N", ProjeTipiId = (int)ProjeTipi.Normal },
                new Proje { Id = 102, ProjeNo = "PA-N2", ProjeTipiId = (int)ProjeTipi.Normal },
                new Proje { Id = 103, ProjeNo = "PA-S", ProjeTipiId = (int)ProjeTipi.Saha },
                new Proje { Id = 104, ProjeNo = "PA-Y", ProjeTipiId = (int)ProjeTipi.Yedek });
            FinansIsKaydi Is(int? projeId, string projeNo, string musteri, decimal tutar)
            {
                var w = Work($"{projeNo} {musteri}", tutar);
                w.ProjeId = projeId; w.ProjeNo = projeNo; w.Musteri = musteri;
                return w;
            }
            db.Set<FinansIsKaydi>().AddRange(Is(101, "PA-N", "GE", 100m), Is(102, "PA-N2", "GE", 300m), Is(103, "PA-S", "GE", 900m),
                Is(104, "PA-Y", "GE", 500m), Is(null, "BAĞIMSIZ", "GE Vernova", 50m), Is(null, "BAĞIMSIZ", "ACME", 70m),
                Is(null, "BAĞIMSIZ", "ACME", 5m));
            await db.SaveChangesAsync();

            var panel = await finans.Panel.PanelAsync(new(2026, 9, 1), new(2026, 9, 30), Ct);

            Assert.Equal(
                [("PA-N2", "GE", FinansPanelProjeGrubu.Normal, 1), ("PA-N", "GE", FinansPanelProjeGrubu.Normal, 1),
                 ("PA-S", "GE", FinansPanelProjeGrubu.Saha, 1), ("PA-Y", "GE", FinansPanelProjeGrubu.Yedek, 1),
                 ("BAĞIMSIZ", "ACME", FinansPanelProjeGrubu.Bagimsiz, 2), ("BAĞIMSIZ", "GE Vernova", FinansPanelProjeGrubu.Bagimsiz, 1)],
                panel.ProjeOzetleri!.Select(x => (x.ProjeNo, x.Musteri, x.ProjeGrubu, x.IsKaydi)));
            Assert.Equal(75m, panel.ProjeOzetleri!.Single(x => x.Musteri == "ACME").IsBedeli);
        });
    }

    /// <summary>
    /// Ambalaj → Finans → İş Takibi gerçek akışı (canlı PA600-25: Ambalaj 11,068 m³): sandığın Ambalaj m³'ü Finans kaydına
    /// aynen aktarılır (6 basamak). Aylık Ana ambalaj satırı görünen 3 basamaklı m³'ü gösterir ve neti görünen m³ × fiyattır
    /// (satır yuvarlaması, 11.12.2026): sandık başına yuvarlamadan kalan kuruş PO'suz sandıklara dağıtılır. Yeni sandık,
    /// iptal ve finans tarihinin ay değiştirmesi satırı (eski ve yeni ayı) aynı transaction'da yeniden tutturur; reddedilen
    /// işlem farkı değiştirmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task AnaAmbalaj_AylikSatirGorunenM3CarpiFiyat_YeniSandikIptalVeAyDegisimiSatiriYenidenTutturur()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            await AnaAmbalajUrunuAsync(finans);
            db.ChangeTracker.Clear();
            await SandiklariAktarAsync(finans, 1, 2, 3);
            db.ChangeTracker.Clear();

            var kayitlar = await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            Assert.Equal(3, kayitlar.Count);
            Assert.All(kayitlar, x => Assert.Equal((0.553416m, 561m, (short)3, 310.23m), (x.ToplamM3, x.BirimFiyatSnapshot, x.M3FiyatBasamagi, FinansTutarKurallari.TabanNet(x))));
            // Satır 561 × 1,660 = 931,26; taban 3 × 310,23 = 930,69 → 57 kuruş üç sandığa eşit (kalıntılar eşit).
            Assert.Equal([0.19m, 0.19m, 0.19m], kayitlar.Select(x => x.SatirYuvarlamaFarki));
            var satir = Assert.Single((await finans.AylikOzet.AylikOzetSayfaliAsync(2026, 9, new(), Ct)).Items);
            Assert.Equal((FinansIsTuru.AnaAmbalaj, 3m, 1.660m, 1.660m), (satir.IsTuru, satir.SandikAdedi, satir.Miktar, satir.AhsapM3));
            // KDV satır neti × oran: 931,26 × %20 = 186,25 (sandık KDV'lerinin toplamı 3 × 62,08 = 186,24 olurdu).
            Assert.Equal((561m, 931.26m, 186.25m, 1117.51m), (satir.BirimFiyat, satir.NetTutar, satir.KdvTutari, satir.ToplamTutar));
            Assert.True(await db.Set<FinansDegisiklikGecmisi>().AnyAsync(x => x.AlanAdi == nameof(FinansIsKaydi.SatirYuvarlamaFarki)));

            // Yeni sandık: 2,214 m³ × 561 = 1.242,05; taban 1.240,92 → 113 kuruş, ilk kayıt bir kuruş fazla.
            await SandiklariAktarAsync(finans, 4);
            db.ChangeTracker.Clear();
            kayitlar = await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            Assert.Equal([0.29m, 0.28m, 0.28m, 0.28m], kayitlar.Select(x => x.SatirYuvarlamaFarki));
            satir = Assert.Single((await finans.AylikOzet.AylikOzetSayfaliAsync(2026, 9, new(), Ct)).Items);
            Assert.Equal((2.214m, 1242.05m), (satir.Miktar, satir.NetTutar));

            // İptal edilen sandık satırdan çıkar: farkı sıfırlanır, kalan üç sandık yeniden 0,19 alır.
            Assert.True(await finans.IsKaydi.IsKaydiIptalAsync(kayitlar[3].Id, "Sandık iptal edildi", Ct));
            db.ChangeTracker.Clear();
            kayitlar = await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            Assert.Equal([0.19m, 0.19m, 0.19m, 0m], kayitlar.Select(x => x.SatirYuvarlamaFarki));

            // Ret: iptal edilmiş işin tarihi değişmez; farklar da değişmez.
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.FinansTarihiDegistirAsync(kayitlar[3].Id, new(new(2026, 10, 3), "Deneme"), Ct));
            db.ChangeTracker.Clear();
            Assert.Equal([0.19m, 0.19m, 0.19m, 0m],
                await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).Select(x => x.SatirYuvarlamaFarki).ToListAsync());

            // Ay değişimi: Eylül satırı 1,107 × 561 = 621,03 (taban 620,46 → 57 kuruş), Ekim satırı tek sandık (fark yok).
            await finans.IsKaydi.FinansTarihiDegistirAsync(kayitlar[2].Id, new(new(2026, 10, 3), "Dönem düzeltmesi"), Ct);
            db.ChangeTracker.Clear();
            kayitlar = await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            Assert.Equal([0.29m, 0.28m, 0m, 0m], kayitlar.Select(x => x.SatirYuvarlamaFarki));
            var eylul = Assert.Single((await finans.AylikOzet.AylikOzetSayfaliAsync(2026, 9, new(), Ct)).Items);
            var ekim = Assert.Single((await finans.AylikOzet.AylikOzetSayfaliAsync(2026, 10, new(), Ct)).Items);
            Assert.Equal((1.107m, 621.03m, 0.553m, 310.23m), (eylul.Miktar, eylul.NetTutar, ekim.Miktar, ekim.NetTutar));
        });
    }

    /// <summary>
    /// PO açılışı satır farkını değiştirmez (PO kalemi işin netini, farkı dahil, alır); PO'lu sandık donuktur, satıra
    /// eklenen yeni sandıkta kuruş farkı PO'suz sandıklara dağılır. PO iptal edilince sandık serbest kalır ve satır
    /// yeniden tutturulur.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task SatirYuvarlamasi_PoAcilisiDegistirmez_PoluSandikDonuk_PoIptaliSatiriYenidenTutturur()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            await PoOnayiniKapatAsync(db);
            await AnaAmbalajUrunuAsync(finans);
            db.ChangeTracker.Clear();
            await SandiklariAktarAsync(finans, 1, 2, 3);
            db.ChangeTracker.Clear();
            var ilk = await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).FirstAsync();

            var po = await finans.SiparisFatura.SiparisOlusturAsync(new("PO-SATIR", Date, "QA", [new(ilk.Id, 0, ilk.ToplamM3)], "EUR"), Ct);
            Assert.Equal(310.42m, Assert.Single(po.Kalemler).NetTutar);
            db.ChangeTracker.Clear();
            Assert.Equal([0.19m, 0.19m, 0.19m],
                await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).Select(x => x.SatirYuvarlamaFarki).ToListAsync());

            // PO'lu sandık 310,42'de kalır: serbest hedef 1.242,05 − 310,42 = 931,63; taban 930,69 → 94 kuruş üç sandığa.
            await SandiklariAktarAsync(finans, 4);
            db.ChangeTracker.Clear();
            var kayitlar = await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            Assert.Equal([0.19m, 0.32m, 0.31m, 0.31m], kayitlar.Select(x => x.SatirYuvarlamaFarki));
            Assert.Equal(1242.05m, kayitlar.Sum(FinansTutarKurallari.IsNet));

            Assert.True(await finans.SiparisFatura.SiparisIptalAsync(po.Id, "PO iptal edildi", Ct));
            db.ChangeTracker.Clear();
            kayitlar = await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            Assert.Equal([0.29m, 0.28m, 0.28m, 0.28m], kayitlar.Select(x => x.SatirYuvarlamaFarki));
            Assert.Equal(1242.05m, kayitlar.Sum(FinansTutarKurallari.IsNet));
        });
    }

    private static Task AnaAmbalajUrunuAsync(FinansTestServisleri finans) =>
        finans.Urun.UrunOlusturAsync(new("ANA-M3", "Ana ambalaj m³", FinansFiyatlandirmaBirimi.Metrekup, true, 0,
            [new(null, FinansIsTuru.AnaAmbalaj, null, null, null, null)], 561m, "EUR", 20, new DateTime(2026, 1, 1)), Ct);

    /// <summary>PA600-25 sandıkları (0,553416 m³) Ambalaj aktarımıyla Finans'a girer.</summary>
    private static Task SandiklariAktarAsync(FinansTestServisleri finans, params int[] numaralar) =>
        finans.UretimAktarim.UretimKayitlariniAktarAsync(numaralar.Select(no => AmbalajFinansSenkronizasyonu.ModelOlustur(new AmbalajUretimKaydi
        {
            IsAkisKimligi = Guid.NewGuid(), ManuelProjeNo = "PA600-25", ManuelProjeAdi = "SONELGAZ",
            Tur = AmbalajSandikTuru.Normal, SandikNo = no.ToString(), Ad = "Ana Sandık", Adet = 1,
            SandikCinsi = AmbalajSandikCinsi.AhsapKapali, Boy = 1400, En = 1000, Yukseklik = 1375,
            AmbalajaDahil = true, UretimeAlindi = true, UretimDurumu = AmbalajUretimDurumu.Tamamlandi, UretimTarihi = Date,
            HesaplananBirimM3 = 0.553416m, HesaplananToplamM3 = 0.553416m
        }, null)).ToArray(), Ct);

    /// <summary>
    /// <see cref="FinansSorgulari.IsNetIfadesi"/> PostgreSQL'de C# kuralıyla (<see cref="FinansTutarKurallari.IsNet"/>) aynı:
    /// m³ kaydın basamağına (3 yeni, 6 eski) yarımları sıfırdan uzağa yuvarlanır; malzemeli dalda kontra ve ahşap m³ ayrı
    /// yuvarlanır; satır yuvarlama farkı iki dalda da tabana eklenir. Derlenen ifade bankacı yuvarlaması yaptığı için yarım
    /// değerler yalnız gerçek PostgreSQL'de sınanır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task IsNetIfadesi_M3BasamagiVeYarimDegerde_KuralIleAyni()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            FinansIsKaydi M3(decimal m3, decimal fiyat, short basamak, decimal? ahsapM3 = null, decimal? kontraM3 = null, decimal? ahsapFiyat = null)
            {
                var w = Work($"m3 {m3} / {basamak}", fiyat);
                w.FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup;
                (w.BirimM3, w.ToplamM3, w.M3FiyatBasamagi) = (m3, m3, basamak);
                (w.AhsapM3, w.KontraM3, w.AhsapBirimFiyatSnapshot) = (ahsapM3, kontraM3, ahsapFiyat);
                return w;
            }
            var kayitlar = new[]
            {
                M3(11.0812m, 561m, 3), M3(11.0812m, 561m, 6), M3(1.0005m, 100m, 3), M3(1.0005m, 100m, 6),
                M3(1.6789m, 300m, 3, 0.4444m, 1.2345m, 150m), M3(1.6789m, 300m, 6, 0.4444m, 1.2345m, 150m),
                // Kontra elle girilmemiş: 1,6789 − 0,4445 = 1,2344 → 1,234; ahşap 0,4445 → 0,445.
                M3(1.6789m, 300m, 3, 0.4445m, null, 150m),
                // Satır yuvarlama farkı tabana eklenir (normal ve malzemeli dal).
                M3(1.0005m, 100m, 3), M3(1.6789m, 300m, 3, 0.4444m, 1.2345m, 150m)
            };
            (kayitlar[7].SatirYuvarlamaFarki, kayitlar[8].SatirYuvarlamaFarki) = (0.57m, -0.13m);
            db.AddRange(kayitlar);
            await db.SaveChangesAsync();

            var sqlNetler = await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.Id).Select(FinansSorgulari.IsNetIfadesi).ToListAsync();

            Assert.Equal([6216.44m, 6216.55m, 100.10m, 100.05m, 437.10m, 437.01m, 436.95m, 100.67m, 436.97m], sqlNetler);
            Assert.Equal(kayitlar.Select(FinansTutarKurallari.IsNet), sqlNetler);
        });
    }

    /// <summary>
    /// Kontra sandıkta Ambalaj m³ hesaplamaz: ahşap ve kontra m³ elle girilir, bileşik toplam m³ tarifesiyle fiyatlanır,
    /// kayıt otomatik fiyatlamada kalır (FinansMiktariManuel değişmez), üretim aktarımı hacmi ezmez ve PO'ya bağlı
    /// kaydın hacmi değiştirilemez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task KontraHacim_ElleGirilir_BilesikToplamTarifeyleFiyatlanir_AktarimEzmez()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            await FinansPostgresTests.PoOnayiniKapatAsync(db);
            var kaynak = new FinansUretimAktarimModel("AMBALAJURETIM", "kontra-1", true, null, "QA", "Sentetik", FinansIsTuru.AnaAmbalaj,
                "Kontra kasa", 2, 0m, Date, Date, SandikTipi: "Kontrplak Sandık", SandikCinsi: AmbalajSandikCinsi.Kontrplak,
                UretimM3Hesaplanabilir: false);
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([kaynak], Ct);
            var kayit = await db.Set<FinansIsKaydi>().SingleAsync();
            Assert.Equal(0m, kayit.ToplamM3);
            kayit.FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup;
            kayit.BirimFiyatSnapshot = 100m;
            kayit.TarifeYiliSnapshot = 2026;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.HacimGirAsync(kayit.Id, new(0m, 0m, "Boş hacim"), Ct));
            var girilen = (await finans.IsKaydi.HacimGirAsync(kayit.Id, new(1.2m, 0.8m, "Kontra ölçüsü girildi"), Ct))!;

            Assert.Equal((1.2m, 0.8m, 2m, 1m, true), (girilen.AhsapM3, girilen.KontraM3, girilen.ToplamM3, girilen.BirimM3, girilen.HacimManuel));
            Assert.Equal(200m, girilen.NetTutar);
            Assert.False(girilen.FinansMiktariManuel);

            db.ChangeTracker.Clear();
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([kaynak with { Adet = 4 }], Ct);
            var aktarimSonrasi = (await finans.IsKaydi.IsKaydiGetirAsync(kayit.Id, Ct))!;
            Assert.Equal((4m, 2m, 0.5m, 1.2m, 0.8m, 200m),
                (aktarimSonrasi.Adet, aktarimSonrasi.ToplamM3, aktarimSonrasi.BirimM3, aktarimSonrasi.AhsapM3, aktarimSonrasi.KontraM3, aktarimSonrasi.NetTutar));

            db.ChangeTracker.Clear();
            await finans.SiparisFatura.SiparisOlusturAsync(Po("PO-HACIM", kayit.Id, 200m), Ct);
            db.ChangeTracker.Clear();
            var hata = await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.HacimGirAsync(kayit.Id, new(2m, 1m, "PO sonrası deneme"), Ct));
            Assert.Contains("PO'ya bağlı", hata.Message);

            // Ahşap kapalı sandığın m³'ü üretimden gelir; elle hacim reddedilir.
            db.ChangeTracker.Clear();
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([new FinansUretimAktarimModel("AMBALAJURETIM", "ahsap-1", true, null, "QA",
                "Sentetik", FinansIsTuru.AnaAmbalaj, "Ahşap kasa", 1, 1.5m, Date, Date, SandikTipi: "Ahşap Kapalı",
                SandikCinsi: AmbalajSandikCinsi.AhsapKapali)], Ct);
            var ahsap = await db.Set<FinansIsKaydi>().SingleAsync(x => x.KaynakKayitId == "ahsap-1");
            var ahsapHata = await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.HacimGirAsync(ahsap.Id, new(0m, 0.5m, "Kontra kapak"), Ct));
            Assert.Contains("yalnız kontrplak", ahsapHata.Message);
        });
    }

    /// <summary>
    /// Yalnız ahşap malzemeli tarife tanımlıysa kontrplak sandığın kontra tarafı malzemesiz genel m³ tarifesiyle fiyatlanır;
    /// adetle fiyatlanan genel tarife (sırası önde olsa da) kontra m³'ü fiyatlamak için kullanılmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task MalzemeliTarife_KontraTarifesiYoksa_GenelM3TarifesiKullanilir_AdetTarifesiKullanilmaz()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            var baslangic = new DateTime(2026, 1, 1);
            FinansUrunEslesmesiModel Eslesme(FinansSandikMalzemesi? malzeme) => new(null, FinansIsTuru.AnaAmbalaj, null, null, null, malzeme);
            await finans.Urun.UrunOlusturAsync(new("ADET", "Adet kasa", FinansFiyatlandirmaBirimi.Adet, true, 0, [Eslesme(null)], 999m, "EUR", 20, baslangic), Ct);
            await finans.Urun.UrunOlusturAsync(new("GENEL", "Genel m³", FinansFiyatlandirmaBirimi.Metrekup, true, 1, [Eslesme(null)], 280m, "EUR", 20, baslangic), Ct);
            await finans.Urun.UrunOlusturAsync(new("AHSAP", "Ahşap m³", FinansFiyatlandirmaBirimi.Metrekup, true, 2,
                [Eslesme(FinansSandikMalzemesi.Ahsap)], 150m, "EUR", 20, baslangic), Ct);
            db.ChangeTracker.Clear();
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([new FinansUretimAktarimModel("AMBALAJURETIM", "kontra-genel", true, null, "QA",
                "Sentetik", FinansIsTuru.AnaAmbalaj, "Kontra kasa", 1, 0m, Date, Date, SandikTipi: "Kontrplak Sandık",
                SandikCinsi: AmbalajSandikCinsi.Kontrplak, UretimM3Hesaplanabilir: false)], Ct);
            var id = (await db.Set<FinansIsKaydi>().AsNoTracking().SingleAsync()).Id;
            db.ChangeTracker.Clear();

            var kayit = (await finans.IsKaydi.HacimGirAsync(id, new(1.2m, 0.8m), Ct))!;

            Assert.Equal((280m, 150m, 0.8m * 280m + 1.2m * 150m), (kayit.BirimFiyat, kayit.AhsapBirimFiyat, kayit.NetTutar));
        });
    }

    /// <summary>
    /// Malzemeli tarife: kontrplak sandıkta ahşap m³ ahşap, kontra m³ kontra tarifesiyle fiyatlanır. Ahşap tarifesi
    /// sonradan tanımlanınca fiyatsız kalan ahşap tarafı tamamlanır; ahşap kapalı sandık ahşap tarifesini tek tarife
    /// olarak kullanır; m³ ile kısmi PO işin netinden m³ oranıyla pay alır ve kalan m³ kalan neti kapatır. Katlanır
    /// sandık bu hesaba girmez (<see cref="KatlanirSandik_TarifeVeM3Hesaplanmaz_ElleFiyatPoVeFaturadaAynenKullanilir"/>).
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task MalzemeliTarife_AhsapVeKontraM3KendiTarifesiyle_KismiPoOranli()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            await FinansPostgresTests.PoOnayiniKapatAsync(db);
            var baslangic = new DateTime(2026, 1, 1);
            FinansUretimAktarimModel Sandik(string id, string tipi, AmbalajSandikCinsi cinsi, decimal birimM3) =>
                new("AMBALAJURETIM", id, true, null, "QA", "Sentetik", FinansIsTuru.AnaAmbalaj, tipi, 1, birimM3, Date, Date,
                    SandikTipi: tipi, SandikCinsi: cinsi, UretimM3Hesaplanabilir: birimM3 > 0);
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([
                Sandik("kontra-m", "Kontrplak Sandık", AmbalajSandikCinsi.Kontrplak, 0m),
                Sandik("ahsap-m", "Ahşap Kapalı", AmbalajSandikCinsi.AhsapKapali, 1.5m)], Ct);
            var kayitlar = await db.Set<FinansIsKaydi>().AsNoTracking().ToDictionaryAsync(x => x.KaynakKayitId!, x => x.Id);
            db.ChangeTracker.Clear();

            await finans.Urun.UrunOlusturAsync(new("KONTRA", "Kontra m³", FinansFiyatlandirmaBirimi.Metrekup, true, 0,
                [new FinansUrunEslesmesiModel(null, FinansIsTuru.AnaAmbalaj, null, null, null, FinansSandikMalzemesi.Kontra)],
                300m, "EUR", 20, baslangic), Ct);
            db.ChangeTracker.Clear();
            await finans.IsKaydi.HacimGirAsync(kayitlar["kontra-m"], new(1.2m, 0.8m), Ct);
            db.ChangeTracker.Clear();
            var ahsapsiz = (await finans.IsKaydi.IsKaydiGetirAsync(kayitlar["kontra-m"], Ct))!;
            Assert.Equal((300m, 0m, 240m), (ahsapsiz.BirimFiyat, ahsapsiz.AhsapBirimFiyat, ahsapsiz.NetTutar));

            await finans.Urun.UrunOlusturAsync(new("AHSAP", "Ahşap m³", FinansFiyatlandirmaBirimi.Metrekup, true, 1,
                [new FinansUrunEslesmesiModel(null, FinansIsTuru.AnaAmbalaj, null, null, null, FinansSandikMalzemesi.Ahsap)],
                150m, "EUR", 20, baslangic), Ct);
            db.ChangeTracker.Clear();
            var kontra = (await finans.IsKaydi.IsKaydiGetirAsync(kayitlar["kontra-m"], Ct))!;
            var ahsap = (await finans.IsKaydi.IsKaydiGetirAsync(kayitlar["ahsap-m"], Ct))!;
            Assert.Equal((300m, 150m, 0.8m * 300m + 1.2m * 150m), (kontra.BirimFiyat, kontra.AhsapBirimFiyat, kontra.NetTutar));
            Assert.Equal((150m, (decimal?)null, 225m), (ahsap.BirimFiyat, ahsap.AhsapBirimFiyat, ahsap.NetTutar));

            // SQL tutar ifadesi (panel/iş takibi) domain kuralıyla aynı neti verir.
            var sqlNetler = await db.Set<FinansIsKaydi>().AsNoTracking().Select(FinansSorgulari.IsNetIfadesi).ToListAsync();
            Assert.Equal(420m + 225m, sqlNetler.Sum());

            db.ChangeTracker.Clear();
            await finans.SiparisFatura.SiparisOlusturAsync(new("PO-MALZ-1", Date, "QA", [new(kontra.Id, 0, 0.5m)], "EUR"), Ct);
            db.ChangeTracker.Clear();
            Assert.Equal(105m, (await finans.IsKaydi.IsKaydiGetirAsync(kontra.Id, Ct))!.SiparisNetTutar);
            await finans.SiparisFatura.SiparisOlusturAsync(new("PO-MALZ-2", Date, "QA", [new(kontra.Id, 0, 1.5m)], "EUR"), Ct);
            db.ChangeTracker.Clear();
            Assert.Equal(420m, (await finans.IsKaydi.IsKaydiGetirAsync(kontra.Id, Ct))!.SiparisNetTutar);
        });
    }

    /// <summary>
    /// Katlanır sandık (2026-10-26): tarife, m³ veya hacimden fiyat hesaplanmaz. Aktarımda (katlanıra özel eski eşleşme
    /// ve genel m³/adet tarifeleri olsa da) fiyatsız gelir ve PO açılamaz; hacim ve m³ yöntemi reddedilir. Elle girilen
    /// adet × birim fiyat (gerekçesiz) işin bedeli olur, m³ tutulmaz, PO/fatura bu tutarla açılır ve SQL tutarı aynıdır.
    /// Tarifeyle fiyatlanmış eski katlanır kaydın fiyatı yeniden fiyatlamada korunur; diğer işlerde gerekçe zorunlu kalır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task KatlanirSandik_TarifeVeM3Hesaplanmaz_ElleFiyatPoVeFaturadaAynenKullanilir()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            await PoOnayiniKapatAsync(db);
            var baslangic = new DateTime(2026, 1, 1);
            FinansUrunEslesmesiModel Eslesme(FinansSandikMalzemesi? malzeme) => new(null, FinansIsTuru.AnaAmbalaj, null, null, null, malzeme);
            var adetUrun = await finans.Urun.UrunOlusturAsync(new("ADET", "Adet kasa", FinansFiyatlandirmaBirimi.Adet, true, 0, [Eslesme(null)], 999m, "EUR", 20, baslangic), Ct);
            await finans.Urun.UrunOlusturAsync(new("KONTRA", "Kontra m³", FinansFiyatlandirmaBirimi.Metrekup, true, 1,
                [Eslesme(FinansSandikMalzemesi.Kontra)], 300m, "EUR", 20, baslangic), Ct);
            // Doğrulayıcıdan önce tanımlanmış eski katlanır eşleşmesi: en özgül olsa da artık kullanılmaz.
            db.Add(new FinansUrunEslesmesi { FinansUrunId = adetUrun.Id, IsTuru = FinansIsTuru.AnaAmbalaj, SandikTipi = FinansKatlanirKurali.SandikTipiAdi, Aktif = true });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            FinansUretimAktarimModel Sandik(string id, string tipi, AmbalajSandikCinsi cinsi) =>
                new("AMBALAJURETIM", id, true, null, "QA", "Sentetik", FinansIsTuru.AnaAmbalaj, tipi, 3, 0m, Date, Date,
                    SandikTipi: tipi, SandikCinsi: cinsi, UretimM3Hesaplanabilir: false);
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([
                Sandik("katlanir-1", "Katlanır Sandık", AmbalajSandikCinsi.Katlanir),
                Sandik("katlanir-eski", "Katlanır Sandık", AmbalajSandikCinsi.Katlanir),
                Sandik("kontra-1", "Kontrplak Sandık", AmbalajSandikCinsi.Kontrplak)], Ct);
            var kayitlar = await db.Set<FinansIsKaydi>().AsNoTracking().ToDictionaryAsync(x => x.KaynakKayitId!, x => x.Id);
            db.ChangeTracker.Clear();

            var fiyatsiz = (await finans.IsKaydi.IsKaydiGetirAsync(kayitlar["katlanir-1"], Ct))!;
            Assert.Equal((true, FinansSandikMalzemesi.Bilinmiyor, (int?)null, FinansFiyatlandirmaBirimi.Adet, 0m, 0m, 0m),
                (fiyatsiz.ElleFiyatlanir, fiyatsiz.SandikMalzemesi, fiyatsiz.FinansUrunId, fiyatsiz.FiyatlandirmaBirimi, fiyatsiz.BirimFiyat, fiyatsiz.NetTutar, fiyatsiz.ToplamM3));
            var kontraKaydi = (await finans.IsKaydi.IsKaydiGetirAsync(kayitlar["kontra-1"], Ct))!;
            Assert.Equal((false, FinansFiyatlandirmaBirimi.Metrekup, 300m), (kontraKaydi.ElleFiyatlanir, kontraKaydi.FiyatlandirmaBirimi, kontraKaydi.BirimFiyat));

            // Aktarımdan sonra tanımlanan tarife (geriye dönük doldurma) fiyatsız katlanır işi fiyatlamaz.
            await finans.Urun.UrunOlusturAsync(new("GENEL", "Genel m³", FinansFiyatlandirmaBirimi.Metrekup, true, 2, [Eslesme(null)], 280m, "EUR", 20, baslangic), Ct);
            db.ChangeTracker.Clear();
            var doldurmaSonrasi = (await finans.IsKaydi.IsKaydiGetirAsync(kayitlar["katlanir-1"], Ct))!;
            Assert.Equal(((int?)null, 0m, 0m), (doldurmaSonrasi.FinansUrunId, doldurmaSonrasi.BirimFiyat, doldurmaSonrasi.NetTutar));

            // Fiyat girilmeden PO açılamaz; hacim, m³ yöntemi ve m³ bileşeni reddedilir, kayıt değişmez.
            db.ChangeTracker.Clear();
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.SiparisFatura.SiparisOlusturAsync(Po("PO-FIYATSIZ", fiyatsiz.Id, 100m), Ct));
            db.ChangeTracker.Clear();
            var hacimHata = await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.HacimGirAsync(fiyatsiz.Id, new(0.5m, 1m), Ct));
            Assert.Equal((409, FinansKatlanirKurali.HacimMesaji), (hacimHata.StatusCode, hacimHata.Message));
            db.ChangeTracker.Clear();
            var m3Hata = await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.FiyatlandirAsync(fiyatsiz.Id,
                new(FinansFiyatlandirmaBirimi.Metrekup, 3, 0.4m, 450m, "EUR", 20, ""), Ct));
            Assert.Equal(FinansKatlanirKurali.YontemMesaji, m3Hata.Message);
            db.ChangeTracker.Clear();
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.FiyatlandirAsync(fiyatsiz.Id,
                new(FinansFiyatlandirmaBirimi.ManuelToplam, 3, 0, 0, "EUR", 20, "", Bilesenler: [new("Kontra", FinansFiyatlandirmaBirimi.Metrekup, 2m, 300m)]), Ct));
            db.ChangeTracker.Clear();
            var reddedilen = (await finans.IsKaydi.IsKaydiGetirAsync(fiyatsiz.Id, Ct))!;
            Assert.Equal((0m, 0m, 0m), (reddedilen.BirimFiyat, reddedilen.NetTutar, reddedilen.ToplamM3));

            // Elle fiyat (gerekçesiz): girilen adet × birim fiyat bedel olur; gönderilen birim m³ yok sayılır.
            db.ChangeTracker.Clear();
            var fiyatli = (await finans.IsKaydi.FiyatlandirAsync(fiyatsiz.Id, new(FinansFiyatlandirmaBirimi.Adet, 3, 0.4m, 450m, "EUR", 20, ""), Ct))!;
            Assert.Equal((1350m, 270m, 0m, 0m, 0m, 0m, (int?)null),
                (fiyatli.NetTutar, fiyatli.KdvTutari, fiyatli.ToplamM3, fiyatli.BirimM3, fiyatli.AhsapM3, fiyatli.KontraM3, fiyatli.FinansUrunId));
            var gecmis = await db.Set<FinansDegisiklikGecmisi>().AsNoTracking()
                .Where(x => x.VarlikTuru == nameof(FinansIsKaydi) && x.VarlikId == fiyatsiz.Id).ToListAsync();
            Assert.Contains(gecmis, x => x.AlanAdi == nameof(FinansIsKaydi.BirimFiyatSnapshot));
            Assert.DoesNotContain(gecmis, x => x.AlanAdi == "Gerekçe");

            // Net toplamla da fiyatlanabilir (PO'dan önce düzeltme); yazılan gerekçe geçmişe eklenir.
            db.ChangeTracker.Clear();
            fiyatli = (await finans.IsKaydi.FiyatlandirAsync(fiyatsiz.Id,
                new(FinansFiyatlandirmaBirimi.ManuelToplam, 3, 0, 0, "EUR", 20, "Toplam fiyat anlaşıldı", ManuelNetTutar: 1500m), Ct))!;
            Assert.Equal((1500m, (decimal?)1500m), (fiyatli.NetTutar, fiyatli.ManuelNetTutar));
            Assert.Contains(await db.Set<FinansDegisiklikGecmisi>().AsNoTracking().Where(x => x.VarlikId == fiyatsiz.Id).ToListAsync(),
                x => x.AlanAdi == "Gerekçe" && x.Aciklama == "Toplam fiyat anlaşıldı");

            // Tarifeyle fiyatlanmış eski katlanır kayıt: yeniden fiyatlama fiyatını değiştirmez.
            db.ChangeTracker.Clear();
            var eski = await db.Set<FinansIsKaydi>().SingleAsync(x => x.Id == kayitlar["katlanir-eski"]);
            var adetTarife = await db.Set<FinansFiyatTarifesi>().AsNoTracking().SingleAsync(x => x.FinansUrunId == adetUrun.Id);
            eski.FinansUrunId = adetUrun.Id; eski.TarifeIdSnapshot = adetTarife.Id; eski.TarifeYiliSnapshot = adetTarife.Yil;
            eski.FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Adet; eski.BirimFiyatSnapshot = 500m; eski.KdvOraniSnapshot = 20;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var yeniden = (await finans.Urun.YenidenFiyatlaAsync(adetUrun.Id, "Tarife güncellemesi uygulandı", Ct))!;
            Assert.Equal((0, 0), (yeniden.IncelenenKalem, yeniden.FiyatlananKalem));
            db.ChangeTracker.Clear();
            Assert.Equal(1500m, (await finans.IsKaydi.IsKaydiGetirAsync(kayitlar["katlanir-eski"], Ct))!.NetTutar);

            // PO ve fatura girilen tutarla açılır; SQL tutar ifadesi aynı bedeli verir.
            db.ChangeTracker.Clear();
            var po = await finans.SiparisFatura.SiparisOlusturAsync(Po("PO-KAT", fiyatsiz.Id, 1500m), Ct);
            await finans.SiparisFatura.FaturaOlusturAsync(Invoice("INV-KAT", po.Id, po.Kalemler[0].Id, 1500m), Ct);
            db.ChangeTracker.Clear();
            Assert.Equal(FinansIsDurumu.Faturalandi, (await finans.IsKaydi.IsKaydiGetirAsync(fiyatsiz.Id, Ct))!.Durum);
            Assert.Equal(1500m, await db.Set<FinansIsKaydi>().AsNoTracking().Where(x => x.Id == fiyatsiz.Id)
                .Select(FinansSorgulari.IsNetIfadesi).SingleAsync());

            // Diğer işlerde fiyatlandırma gerekçesi zorunlu kalır (400).
            db.ChangeTracker.Clear();
            var gerekceHata = await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.FiyatlandirAsync(kontraKaydi.Id,
                new(FinansFiyatlandirmaBirimi.Adet, 3, 0, 100m, "EUR", 20, ""), Ct));
            Assert.Equal((400, FinansGerekceKurali.Mesaj), (gerekceHata.StatusCode, gerekceHata.Message));
        });
    }

    /// <summary>
    /// İç sandık katlanır (2026-11-23): tarifeyle hesaplanır, tutar = adet × işin iç sandık tipine eşlenmiş adet ürününün
    /// fiyatı. Tipsiz genel iç sandık eşleşmesi bu tipi fiyatlamaz; tipe bağlı olmayan veya eşleşmesi olmayan iş fiyatsız
    /// kalır; aynı tipe m³ ürünü bağlanamaz. "Katlanır Sandık" aynı tipe bağlı olsa da elle fiyat kuralında kalır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task IcSandikKatlanir_TipinAdetTarifesiyleHesaplanir_KatlanirElleKalir()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            var baslangic = new DateTime(2026, 1, 1);
            var tipA = new AmbalajIcSandikSablonu { Ad = "QA iç A", SandikCinsi = AmbalajSandikCinsi.IcKatlanir, Boy = 800, En = 400, Yukseklik = 350 };
            var tipB = new AmbalajIcSandikSablonu { Ad = "QA iç B", SandikCinsi = AmbalajSandikCinsi.IcKatlanir, Boy = 500, En = 500, Yukseklik = 500 };
            db.AddRange(tipA, tipB);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            FinansUrunEslesmesiModel Ic(int? sablonId) => new(null, FinansIsTuru.IcSandik, null, null, sablonId);
            var urunA = await finans.Urun.UrunOlusturAsync(new("ICA", "İç katlanır A", FinansFiyatlandirmaBirimi.Adet, true, 0, [Ic(tipA.Id)], 120m, "EUR", 20, baslangic), Ct);
            await finans.Urun.UrunOlusturAsync(new("ICGENEL", "Genel iç adet", FinansFiyatlandirmaBirimi.Adet, true, 1, [Ic(null)], 999m, "EUR", 20, baslangic), Ct);
            db.ChangeTracker.Clear();
            var m3Hata = await Assert.ThrowsAsync<IsKuraliException>(() => finans.Urun.UrunOlusturAsync(
                new("ICM3", "İç m³", FinansFiyatlandirmaBirimi.Metrekup, true, 2, [Ic(tipB.Id)], 300m, "EUR", 20, baslangic), Ct));
            Assert.Equal((409, IcSandikKatlanirKurali.EslesmeMesaji), (m3Hata.StatusCode, m3Hata.Message));
            db.ChangeTracker.Clear();
            // İç sandık katlanır tipine başka iş türüyle bağlanan eşleşme ve var olmayan tip kimliği de reddedilir.
            var isTuruHata = await Assert.ThrowsAsync<IsKuraliException>(() => finans.Urun.UrunOlusturAsync(
                new("ICSAHA", "Saha", FinansFiyatlandirmaBirimi.Adet, true, 2, [new(null, FinansIsTuru.SahaSandigi, null, null, tipB.Id)], 50m, "EUR", 20, baslangic), Ct));
            Assert.Equal(IcSandikKatlanirKurali.EslesmeMesaji, isTuruHata.Message);
            db.ChangeTracker.Clear();
            var yokHata = await Assert.ThrowsAsync<IsKuraliException>(() => finans.Urun.UrunOlusturAsync(
                new("ICYOK", "Yok", FinansFiyatlandirmaBirimi.Adet, true, 2, [Ic(999_999)], 50m, "EUR", 20, baslangic), Ct));
            Assert.Equal("Seçilen kayıtlı iç sandık tipi bulunamadı.", yokHata.Message);
            Assert.False(await db.Set<FinansUrun>().AnyAsync(x => x.Kod == "ICSAHA" || x.Kod == "ICYOK"));
            db.ChangeTracker.Clear();

            FinansUretimAktarimModel Sandik(string id, int? sablonId, AmbalajSandikCinsi cinsi) =>
                new("AMBALAJURETIM", id, true, null, "QA", "Sentetik", FinansIsTuru.IcSandik, id, 3, 0m, Date, Date,
                    SandikTipi: FinansEtiketleri.SandikCinsi(cinsi), IcSandikSablonId: sablonId, SandikCinsi: cinsi, UretimM3Hesaplanabilir: false);
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([
                Sandik("ic-a", tipA.Id, AmbalajSandikCinsi.IcKatlanir),
                Sandik("ic-b", tipB.Id, AmbalajSandikCinsi.IcKatlanir),
                Sandik("ic-tipsiz", null, AmbalajSandikCinsi.IcKatlanir),
                Sandik("katlanir-a", tipA.Id, AmbalajSandikCinsi.Katlanir),
                Sandik("ahsap", null, AmbalajSandikCinsi.AhsapKapali)], Ct);
            var kayitlar = await db.Set<FinansIsKaydi>().AsNoTracking().ToDictionaryAsync(x => x.KaynakKayitId!, x => x.Id);
            db.ChangeTracker.Clear();
            async Task<(bool, int?, FinansFiyatlandirmaBirimi, decimal, decimal)> Fiyat(string id)
            {
                var x = (await finans.IsKaydi.IsKaydiGetirAsync(kayitlar[id], Ct))!;
                return (x.ElleFiyatlanir, x.FinansUrunId, x.FiyatlandirmaBirimi, x.BirimFiyat, x.NetTutar);
            }

            Assert.Equal((false, (int?)urunA.Id, FinansFiyatlandirmaBirimi.Adet, 120m, 360m), await Fiyat("ic-a"));
            Assert.Equal((false, (int?)null, FinansFiyatlandirmaBirimi.Adet, 0m, 0m), await Fiyat("ic-b"));
            Assert.Equal((false, (int?)null, FinansFiyatlandirmaBirimi.Adet, 0m, 0m), await Fiyat("ic-tipsiz"));
            Assert.Equal((true, (int?)null, FinansFiyatlandirmaBirimi.Adet, 0m, 0m), await Fiyat("katlanir-a"));
            // Diğer iç sandıklar genel eşleşmeyle eskisi gibi fiyatlanır.
            Assert.Equal(2997m, (await Fiyat("ahsap")).Item5);
            Assert.Equal(360m, await db.Set<FinansIsKaydi>().AsNoTracking().Where(x => x.Id == kayitlar["ic-a"])
                .Select(FinansSorgulari.IsNetIfadesi).SingleAsync());

            // Tip B'ye sonradan adet tarifesi tanımlanınca fiyatsız iş geriye dönük doldurmayla fiyatlanır.
            await finans.Urun.UrunOlusturAsync(new("ICB", "İç katlanır B", FinansFiyatlandirmaBirimi.Adet, true, 3, [Ic(tipB.Id)], 80m, "EUR", 20, baslangic), Ct);
            db.ChangeTracker.Clear();
            Assert.Equal(240m, (await Fiyat("ic-b")).Item5);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task KaynakNetSarf_ManuelFinansSahipligi_SilmeBastirmasi_Duzenli31Catchup()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            var source = new FinansUretimAktarimModel("AMBALAJURETIM", "qa-source", true, null, "QA", "Sentetik", FinansIsTuru.AnaAmbalaj, "Kasa", 2, 1.25m, Date, Date, SarfM3: .6m);
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([source], Ct);
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([source], Ct);
            var jobs = await db.Set<FinansIsKaydi>().AsNoTracking().OrderBy(x => x.KaynakBileseni).ToArrayAsync();
            Assert.Equal(2, jobs.Length); Assert.Equal(2.5m, jobs[0].ToplamM3); Assert.Equal(.6m, jobs[1].ToplamM3);
            await finans.IsKaydi.FiyatlandirAsync(jobs[0].Id, new(FinansFiyatlandirmaBirimi.Metrekup, 2, 2, 120, "EUR", 20, "Manuel finans ölçüsü"), Ct);
            await finans.IsKaydi.FinansTarihiDegistirAsync(jobs[0].Id, new(new(2026, 10, 3), "Manuel finans tarihi"), Ct);
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([source with { Adet = 5, BirimM3 = 9, UretimM3Hesaplanabilir = false, SarfM3 = 0 }], Ct);
            var preserved = (await finans.IsKaydi.IsKaydiGetirAsync(jobs[0].Id, Ct))!;
            Assert.Equal(4m, preserved.ToplamM3); Assert.Equal(480m, preserved.NetTutar); Assert.Equal(new DateTime(2026, 10, 3), preserved.FinansTarihi);
            var preview = (await finans.KaliciSilme.KaliciSilOnizlemeAsync("IsKaydi", jobs[0].Id, Ct))!;
            Assert.True(preview.Silinebilir);
            await finans.IsKaydi.FinansTarihiDegistirAsync(jobs[0].Id, new(new(2026, 10, 4), "İkinci tarih düzenlemesi"), Ct);
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.KaliciSilme.KaliciSilAsync(new("IsKaydi", jobs[0].Id, preview.Surum, true, "Eski sürüm ile silme"), Ct));
            preview = (await finans.KaliciSilme.KaliciSilOnizlemeAsync("IsKaydi", jobs[0].Id, Ct))!;
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.KaliciSilme.KaliciSilAsync(new("IsKaydi", jobs[0].Id, preview.Surum, false, "Deneme silme gerekçesi"), Ct));
            await finans.KaliciSilme.KaliciSilAsync(new("IsKaydi", jobs[0].Id, preview.Surum, true, "Deneme silme gerekçesi"), Ct);
            db.ChangeTracker.Clear();
            await finans.UretimAktarim.UretimKayitlariniAktarAsync([source], Ct);
            Assert.Equal(1, await db.Set<FinansIsKaydi>().CountAsync());
            Assert.Single(await db.Set<FinansKaynakBastirma>().ToArrayAsync());
            db.Add(new FinansDuzenliIs { IsAdi = "Aylık", IsTuru = FinansIsTuru.OzelIs, OzelIsTuru = "Aylık", Musteri = "QA", BaslangicTarihi = new(2026, 1, 1), OlusturmaGunu = 31, Miktar = 1, BirimFiyat = 500, ParaBirimi = "EUR", KdvOrani = 20, Aktif = true, HesaplamaYontemi = FinansHesaplamaYontemi.SabitAylik });
            await db.SaveChangesAsync();
            Assert.Equal(3, (await finans.DuzenliIs.DuzenliIsDonemiOlusturAsync(new(2026, 3, 31), Ct)).Olusturulan);
            Assert.Equal(0, (await finans.DuzenliIs.DuzenliIsDonemiOlusturAsync(new(2026, 3, 31), Ct)).Olusturulan);
            var dates = await db.Set<FinansIsKaydi>().Where(x => x.DuzenliIsId != null).OrderBy(x => x.FinansTarihi).Select(x => x.FinansTarihi).ToArrayAsync();
            Assert.Equal(new[] { new DateTime(2026, 1, 31), new(2026, 2, 28), new(2026, 3, 31) }, dates);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task RaporOnizleme_DosyaylaAyniSutunlarVeFiltrelenmisSatirlariGosterir()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            var a = Work("Montaj A", 1000); a.ProjeNo = "PA-1";
            var b = Work("Montaj B", 2500); b.ProjeNo = "PA-2";
            db.AddRange(a, b); await db.SaveChangesAsync();

            var tumu = await finans.Raporlar.OnizlemeAsync("is", new(), new FinansRaporSecenekleri(), Ct);
            Assert.Equal("Finans İşleri Raporu — Siparişi açılan ve açılmayan işler", tumu.Baslik);
            Assert.Equal(31, tumu.Sutunlar.Count);
            Assert.Contains("Net kg", tumu.Sutunlar);
            Assert.Contains("Brüt kg", tumu.Sutunlar);
            Assert.Contains("Ahşap m³", tumu.Sutunlar);
            Assert.Contains("Kontra m³", tumu.Sutunlar);
            Assert.Contains("Sandık Cinsi", tumu.Sutunlar);
            // ToplamSatir yalnız iş satırlarını sayar; bölüm ve toplam satırları türleriyle gelir, en sonda genel toplam.
            Assert.Equal(2, tumu.ToplamSatir);
            Assert.All(tumu.Satirlar, satir => Assert.Equal(tumu.Sutunlar.Count, satir.Count));
            Assert.Equal(tumu.Satirlar.Count, tumu.SatirTurleri!.Count);
            Assert.Equal(FinansRaporOnizlemeModel.SatirGenelToplam, tumu.SatirTurleri[^1]);

            var filtreli = await finans.Raporlar.OnizlemeAsync("is", new() { ProjeNo = "PA-2" }, new FinansRaporSecenekleri(), Ct);
            var veriSatirlari = filtreli.Satirlar.Where((_, i) => filtreli.SatirTurleri![i] == FinansRaporOnizlemeModel.SatirVeri).ToList();
            var satir = Assert.Single(veriSatirlari);
            var sutunlar = tumu.Sutunlar.ToList();
            Assert.Equal("PA-2", satir[1]);
            Assert.Equal("2.500,00", satir[sutunlar.IndexOf("Net")]);
            // Enum değerleri raporda Türkçe adlarıyla yazılır ("OzelIs" değil "Özel İş").
            Assert.Equal(("Özel İş", "Sipariş Bekliyor", "Açılmadı"), (satir[sutunlar.IndexOf("İş Türü")],
                satir[sutunlar.IndexOf("Durum")], satir[sutunlar.IndexOf("Sipariş Durumu")]));

            var genel = await finans.Raporlar.OnizlemeAsync("genel", new(), new FinansRaporSecenekleri(), Ct);
            Assert.Equal("Genel Finans Özeti", genel.Baslik);
            Assert.Equal("EUR", Assert.Single(genel.Satirlar)[0]);
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.Raporlar.OnizlemeAsync("yok", new(), new FinansRaporSecenekleri(), Ct));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task AylikDeger_DuzenliIsMiktarVeTarifesiBirlikteGuncellenir_BilesenliVePoluDegismez()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            var kira = Work("Seymen Kira", 360000); kira.FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Adet;
            kira.HesaplamaYontemi = FinansHesaplamaYontemi.SabitAylik; kira.Birim = "Hizmet"; kira.ManuelNetTutar = 360000;
            var bilesenli = Work("Bileşenli", 100); bilesenli.HesaplamaYontemi = FinansHesaplamaYontemi.Bilesenli;
            var sabit = Work("Sabit tutar", 500);
            db.AddRange(kira, bilesenli, sabit); await db.SaveChangesAsync();

            Assert.True(await finans.IsKaydi.OzelIsAylikDegerGuncelleAsync(kira.Id, new(Miktar: 2, NetBirimFiyat: 380000), Ct));
            db.ChangeTracker.Clear();
            var guncel = (await finans.IsKaydi.IsKaydiGetirAsync(kira.Id, Ct))!;
            Assert.Equal(2m, guncel.Adet); Assert.Equal(760000m, guncel.NetTutar); Assert.Null(guncel.ManuelNetTutar);

            // Sabit tutarlı satırda gösterilen miktar adetten gelmez; yalnız tarife düzenlenir.
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.OzelIsAylikDegerGuncelleAsync(sabit.Id, new(Miktar: 3), Ct));
            Assert.True(await finans.IsKaydi.OzelIsAylikDegerGuncelleAsync(sabit.Id, new(NetBirimFiyat: 650), Ct));
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.OzelIsAylikDegerGuncelleAsync(bilesenli.Id, new(NetBirimFiyat: 1), Ct));

            await finans.SiparisFatura.SiparisOlusturAsync(Po("AYLIK-PO", kira.Id, 760000), Ct);
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.OzelIsAylikDegerGuncelleAsync(kira.Id, new(NetBirimFiyat: 1), Ct));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Bilesenler_Malzemeli_ve_BelgeSurumuKalici()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            var work = Work("Bileşen", 10000); db.Add(work); await db.SaveChangesAsync();
            // F11: kontra sandıkta birden çok m³ satırı; her satır m³, birim fiyat ve malzemesini taşır.
            var price = new FinansFiyatlandirmaModel(FinansFiyatlandirmaBirimi.ManuelToplam, 1, 0, 0, "EUR", 20, "Bileşenli hesaplama",
                Bilesenler: [new("Ahşap hacmi", FinansFiyatlandirmaBirimi.Metrekup, 1.2m, 500, FinansSandikMalzemesi.Ahsap),
                    new("Kontra hacmi", FinansFiyatlandirmaBirimi.Metrekup, .5m, 800, FinansSandikMalzemesi.Kontra),
                    new("Sabit", FinansFiyatlandirmaBirimi.SabitTutar, 1, 200)]);
            var beforeAudit = await db.Set<FinansDegisiklikGecmisi>().CountAsync();
            var invalid = await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.FiyatlandirAsync(work.Id,
                price with { Bilesenler = [new("Sabit", FinansFiyatlandirmaBirimi.SabitTutar, 1, 200, FinansSandikMalzemesi.Kontra)] }, Ct));
            Assert.Contains("m³", invalid.Message);
            var undefinedCurrency = await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.FiyatlandirAsync(work.Id,
                price with { ParaBirimi = "GBP" }, Ct));
            Assert.Contains("GBP", undefinedCurrency.Message);
            db.ChangeTracker.Clear();
            Assert.Equal(10000m, (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!.NetTutar);
            Assert.Equal(beforeAudit, await db.Set<FinansDegisiklikGecmisi>().CountAsync());
            Assert.Equal(1200m, (await finans.IsKaydi.FiyatlandirAsync(work.Id, price, Ct))!.NetTutar);
            var detail = (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!;
            Assert.Equal(1200m, detail.ManuelNetTutar);
            Assert.Equal(price.Bilesenler, detail.Bilesenler);
            // Detaydan yeniden açılan aynı form bileşenleri ve malzemeleri kaybetmeden kaydedilir.
            await finans.IsKaydi.FiyatlandirAsync(work.Id, price with { Bilesenler = detail.Bilesenler, ManuelNetTutar = detail.ManuelNetTutar }, Ct);
            Assert.Equal(1200m, (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!.NetTutar);
            var po = await finans.SiparisFatura.SiparisOlusturAsync(Po("DOC", work.Id, 1200), Ct);
            var pdf = await finans.Raporlar.OzetRaporAsync("genel", false, new(), Ct);
            var first = await finans.Belge.BelgeYukleAsync(new("Siparis", po.Id, "../../test.pdf", pdf), Ct);
            var second = await finans.Belge.BelgeYukleAsync(new("Siparis", po.Id, "test.pdf", pdf), Ct);
            Assert.Equal(1, first.Surum); Assert.Equal(2, second.Surum); Assert.DoesNotContain("/", first.OrijinalAd);
            Assert.Equal(pdf, (await finans.Belge.BelgeIndirAsync(first.Id, Ct))!.Icerik);
            await finans.SiparisFatura.FaturaOlusturAsync(Invoice("MIGRATE", po.Id, po.Kalemler[0].Id, 1200), Ct);
            var auditCount = await db.Set<FinansDegisiklikGecmisi>().CountAsync();
            db.ChangeTracker.Clear();
            Assert.Equal(1200, (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!.NetTutar);
            Assert.Equal(pdf, (await finans.Belge.BelgeIndirAsync(first.Id, Ct))!.Icerik);
            Assert.Equal(2, await db.Set<FinansBelge>().CountAsync());
            Assert.Equal(auditCount, await db.Set<FinansDegisiklikGecmisi>().CountAsync());
        });
    }

    [Theory]
    [InlineData(14, "0–14")][InlineData(15, "15–29")][InlineData(29, "15–29")][InlineData(30, "30–59")][InlineData(60, "60–89")][InlineData(90, "90+")]
    public void YaslandirmaAraliklari_Cakismiyor(int day, string bucket) => Assert.Equal(bucket, FinansPanelService.YasGrubu(day));

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task CokProjePo_MixedCurrencyRollback_PdfAuditFailOrphanYok()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            var a = Work("Proje A", 10000); a.ProjeNo = "A";
            var b = Work("Proje B", 1500); b.ProjeNo = "B";
            var usd = Work("USD", 2000); usd.ParaBirimiSnapshot = "USD";
            db.AddRange(a, b, usd); await db.SaveChangesAsync();
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.SiparisFatura.SiparisOlusturAsync(new("MIXED", Date, "QA",
                [new(a.Id, 0, 0, NetTutar: 500), new(usd.Id, 0, 0, NetTutar: 500)]), Ct));
            db.ChangeTracker.Clear(); Assert.Empty(await db.Set<FinansSiparis>().ToArrayAsync());
            var po = await finans.SiparisFatura.SiparisOlusturAsync(new("MULTI", Date, "QA", [new(a.Id, 0, 0, NetTutar: 1000), new(b.Id, 0, 0, NetTutar: 500)], "EUR", 1500), Ct);
            Assert.Equal(2, po.Kalemler.Count); Assert.Contains("A", po.ProjeNo); Assert.Contains("B", po.ProjeNo);
            // K36: geçerli önizleme sürümü ve açık ikinci onay, bağımlılık korumasını aşamaz.
            var beforeLines = await db.Set<FinansSiparisKalemi>().AsNoTracking()
                .Where(x => x.FinansSiparisId == po.Id).OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.FinansSiparisId, x.FinansIsKaydiId, x.NetTutarSnapshot,
                    x.KdvTutariSnapshot, x.ToplamTutarSnapshot, x.ParaBirimiSnapshot }).ToArrayAsync();
            var workSnapshotSql = "SELECT to_jsonb(w)::text AS \"Value\" FROM \"FinansIsKayitlari\" w ORDER BY w.\"Id\"";
            var auditSnapshotSql = "SELECT to_jsonb(a)::text AS \"Value\" FROM \"FinansDegisiklikGecmisleri\" a ORDER BY a.\"Id\"";
            var beforeWorks = await db.Database.SqlQueryRaw<string>(workSnapshotSql).ToArrayAsync();
            var beforeAudits = await db.Database.SqlQueryRaw<string>(auditSnapshotSql).ToArrayAsync();
            var deletePreview = (await finans.KaliciSilme.KaliciSilOnizlemeAsync("IsKaydi", a.Id, Ct))!;
            Assert.False(deletePreview.Silinebilir);
            Assert.NotEmpty(deletePreview.Bagimliliklar);
            var blockedDelete = await Assert.ThrowsAsync<IsKuraliException>(() => finans.KaliciSilme.KaliciSilAsync(
                new("IsKaydi", a.Id, deletePreview.Surum, true, "Bağlı iş için zorlanmış silme denemesi"), Ct));
            // RR Q7/§3.18: engel, işi kullanan PO'yu adıyla belirtir.
            Assert.Contains("Bu kayıt PO MULTI içerisinde kullanılmaktadır.", blockedDelete.Message);
            db.ChangeTracker.Clear();
            var afterLines = await db.Set<FinansSiparisKalemi>().AsNoTracking()
                .Where(x => x.FinansSiparisId == po.Id).OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.FinansSiparisId, x.FinansIsKaydiId, x.NetTutarSnapshot,
                    x.KdvTutariSnapshot, x.ToplamTutarSnapshot, x.ParaBirimiSnapshot }).ToArrayAsync();
            Assert.Equal(beforeLines, afterLines);
            Assert.Equal(1000m, Assert.Single(afterLines, x => x.FinansIsKaydiId == a.Id).NetTutarSnapshot);
            Assert.Equal(500m, Assert.Single(afterLines, x => x.FinansIsKaydiId == b.Id).NetTutarSnapshot);
            Assert.Equal(beforeWorks, await db.Database.SqlQueryRaw<string>(workSnapshotSql).ToArrayAsync());
            Assert.Equal(beforeAudits, await db.Database.SqlQueryRaw<string>(auditSnapshotSql).ToArrayAsync());
            Assert.Equal(1500m, (await finans.SiparisFatura.SiparisGetirAsync(po.Id, Ct))!.Tutarlar.Single().NetTutar);
            var pdf = await finans.Raporlar.OzetRaporAsync("genel", false, new(), Ct);
            await db.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION qa_reject_pdf_audit() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN IF NEW."Islem" = 'PDF Yükleme' THEN RAISE EXCEPTION 'QA sentetik audit hatası'; END IF; RETURN NEW; END $$;
                CREATE TRIGGER qa_reject_pdf BEFORE INSERT ON "FinansDegisiklikGecmisleri" FOR EACH ROW EXECUTE FUNCTION qa_reject_pdf_audit();
                """);
            await Assert.ThrowsAsync<DbUpdateException>(() => finans.Belge.BelgeYukleAsync(new("Siparis", po.Id, "gercek.pdf", pdf), Ct));
            db.ChangeTracker.Clear(); Assert.Empty(await db.Set<FinansBelge>().ToArrayAsync());
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task TutarRevizyonu_GerceklestirilenTutarinAltinaInemez_FaturaAsimiRollback()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            var work = Work("Düzeltme", 10000); db.Add(work); await db.SaveChangesAsync();
            var po = await finans.SiparisFatura.SiparisOlusturAsync(Po("REV-PO", work.Id, 6000), Ct);
            var invoice = await finans.SiparisFatura.FaturaOlusturAsync(Invoice("REV-INV", po.Id, po.Kalemler[0].Id, 3000), Ct);
            Assert.Single(invoice.Kalemler);
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.SiparisFatura.SiparisGuncelleAsync(po.Id,
                new(po.PoNumarasi, Date, "QA", [new(work.Id, 0, 0, NetTutar: 2999)], "Geçersiz azaltma"), Ct));
            db.ChangeTracker.Clear();
            Assert.Equal(6000, (await finans.SiparisFatura.SiparisGetirAsync(po.Id, Ct))!.Tutarlar[0].NetTutar);
            await finans.SiparisFatura.SiparisGuncelleAsync(po.Id, new(po.PoNumarasi, Date, "QA", [new(work.Id, 0, 0, NetTutar: 7000)], "PO tutar düzeltmesi"), Ct);
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.SiparisFatura.FaturaGuncelleAsync(invoice.Id,
                new(invoice.FaturaNumarasi, Date, "QA", "EUR", 7001, 1400.2m, 8401.2m, Kalemler: [new(po.Kalemler[0].Id, 0, 0, 7001)], Gerekce: "Geçersiz artış"), Ct));
            db.ChangeTracker.Clear();
            Assert.Equal(3000, (await finans.SiparisFatura.FaturaGetirAsync(invoice.Id, Ct))!.Kalemler[0].NetTutar);
            await finans.SiparisFatura.FaturaGuncelleAsync(invoice.Id,
                new(invoice.FaturaNumarasi, Date, "QA", "EUR", 7000, 1400, 8400, Kalemler: [new(po.Kalemler[0].Id, 0, 0, 7000)], Gerekce: "Fatura tutar düzeltmesi"), Ct);
            var result = (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!;
            Assert.Equal(7000, result.FaturalananNetTutar); Assert.Equal(3000, result.KalanSiparisNetTutar); Assert.Equal(FinansIsDurumu.KismiFaturalandi, result.Durum);
            const string cancellationReason = "K34 yanlış fatura tutarı nedeniyle iptal";
            var beforeCancel = _3K.Core.Helpers.TurkeyTime.Now.AddSeconds(-1);
            Assert.True(await finans.SiparisFatura.FaturaIptalAsync(invoice.Id, cancellationReason, Ct));
            var afterCancel = _3K.Core.Helpers.TurkeyTime.Now.AddSeconds(1);
            db.ChangeTracker.Clear();
            var restored = (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!;
            Assert.Equal(0m, restored.FaturalananNetTutar);
            Assert.Equal(7000m, restored.KalanFaturaNetTutar);
            Assert.Equal(3000m, restored.KalanSiparisNetTutar);
            Assert.Equal(FinansIsDurumu.KismiSiparis, restored.Durum);
            var cancelled = await db.Set<FinansFatura>().AsNoTracking().SingleAsync(x => x.Id == invoice.Id);
            Assert.True(cancelled.IptalEdildi);
            Assert.Equal(FinansFaturaDurumu.IptalEdildi, cancelled.Durum);
            Assert.Equal(cancellationReason, cancelled.IptalAciklamasi);
            Assert.InRange(cancelled.IptalTarihi!.Value, beforeCancel, afterCancel);
            Assert.Equal(7000m, await db.Set<FinansFaturaKalemi>().Where(x => x.FinansFaturaId == invoice.Id).SumAsync(x => x.NetTutarSnapshot));
            var cancellationAudit = await db.Set<FinansDegisiklikGecmisi>().AsNoTracking().SingleAsync(x =>
                x.VarlikTuru == nameof(FinansFatura) && x.VarlikId == invoice.Id && x.Islem == "İptal");
            Assert.Equal("7", cancellationAudit.IslemYapan);
            Assert.Equal("7", cancellationAudit.CreatedBy);
            Assert.Equal(cancellationReason, cancellationAudit.Aciklama);
            Assert.Equal("false", cancellationAudit.EskiDeger);
            Assert.Equal("true", cancellationAudit.YeniDeger);
            Assert.InRange(cancellationAudit.CreatedDate, beforeCancel, afterCancel);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task K15_GenelArama_SeciliAyDisindakiProjePoVeFaturayiBulur_DigerFiltreleriKorur()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            var old = Work("Geçmiş dönem işi", 10000); old.ProjeNo = "K15-PROJE-GECMIS";
            old.UretimTarihi = new(2025, 12, 19); old.FinansTarihi = old.UretimTarihi;
            old.FinansDonemi = new(2025, 12, 1); old.KayitTarihi = old.UretimTarihi;
            var current = Work("Seçili ayın işi", 4000); current.ProjeNo = "K15-SIMDI";
            db.AddRange(old, current); await db.SaveChangesAsync();
            var po = await finans.SiparisFatura.SiparisOlusturAsync(Po("K15-PO-ESKI", old.Id, 6000) with { SiparisTarihi = new(2025, 12, 20) }, Ct);
            await finans.SiparisFatura.FaturaOlusturAsync(Invoice("K15-FATURA-ESKI", po.Id, po.Kalemler[0].Id, 3000) with { FaturaTarihi = new(2025, 12, 21) }, Ct);
            var selectedMonth = new FinansListeFiltre(Baslangic: new(2026, 9, 1), Bitis: new(2026, 9, 30), PageSize: 1);
            foreach (var term in new[] { old.ProjeNo, "K15-PO-ESKI", "K15-FATURA-ESKI", "k15-proje-gecmis", "k15-po-eski", "k15-fatura-eski" })
            {
                var filter = selectedMonth with { Arama = term };
                var global = await finans.Panel.GenelAramaAsync(filter, Ct);
                Assert.True(global.TotalCount == 1, $"Genel arama terimi '{term}' seçili ay dışında da bulunmalıdır; kültür={System.Globalization.CultureInfo.CurrentCulture.Name}.");
                var found = Assert.Single(global.Items);
                Assert.Equal(old.Id, found.Id);
                Assert.Equal(new DateTime(2025, 12, 19), found.FinansTarihi);
                Assert.Contains("K15-PO-ESKI", found.PoNumaralari);
                Assert.Contains("K15-FATURA-ESKI", found.FaturaNumaralari);
                Assert.Equal(10000m, Assert.Single(global.Toplamlar).NetTutar);
                Assert.Empty((await finans.Panel.GenelAramaAsync(filter with { ParaBirimi = "USD" }, Ct)).Items);
            }
            var specific = await finans.Panel.GenelAramaAsync(selectedMonth with { ProjeNo = old.ProjeNo, PoNumarasi = "K15-PO-ESKI", FaturaNumarasi = "K15-FATURA-ESKI" }, Ct);
            Assert.Equal(old.Id, Assert.Single(specific.Items).Id);

            var literal = Work("K15-LITERAL %_\\ ISI", 1000);
            literal.Musteri = "K15-FIRMA %_\\"; literal.TalepEdenKisi = "K15-KISI %_\\";
            var category = new FinansGiderKategori { Ad = "K15 gider", Aktif = true };
            db.AddRange(literal, category); await db.SaveChangesAsync();
            var literalPo = await finans.SiparisFatura.SiparisOlusturAsync(Po("K15-PO-%_\\", literal.Id, 100), Ct);
            await finans.SiparisFatura.FaturaOlusturAsync(Invoice("K15-FATURA-%_\\", literalPo.Id, literalPo.Kalemler[0].Id, 50), Ct);
            var expense = await finans.Gider.GiderOlusturAsync(Expense(category.Id, 100, false) with
                { Aciklama = "K15-ESKI %_\\", FirmaVeyaKisi = literal.Musteri }, Ct);
            // Kullanıcı metnindeki LIKE jokerleri yalnız gerçek karakterleri eşleştirir.
            foreach (var term in new[] { "%", "_", "\\" })
            {
                foreach (var filter in new[] { new FinansListeFiltre(Arama: term), new(Firma: term),
                    new(TalepEden: term), new(PoNumarasi: term), new(FaturaNumarasi: term) })
                    Assert.Equal(literal.Id, Assert.Single((await finans.Panel.GenelAramaAsync(filter, Ct)).Items).Id);
                foreach (var filter in new[] { new FinansListeFiltre(Arama: term), new(Firma: term) })
                    Assert.Equal(expense.Id, Assert.Single((await finans.Panel.HareketlerAsync(filter, "Gider", Ct)).Items).Id);
            }
            Assert.Equal(expense.Id, Assert.Single((await finans.Panel.HareketlerAsync(new(Arama: "K15-ESKI"), "Gider", Ct)).Items).Id);
            Assert.Equal(expense.Id, Assert.Single((await finans.Panel.HareketlerAsync(new(Firma: "K15-FIRMA"), "Gider", Ct)).Items).Id);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task CokProjePo_7000_3000Fatura_SarfAcikTamamlanmaz_PoZorunlu_TarihYaslandirmayiDegistirmez()
    {
        await InDatabase(async options =>
        {
            await using var db = new AppDbContext(options); var finans = Finans(db);
            await FinansPostgresTests.PoOnayiniKapatAsync(db);
            var main = Work("Ana iş", 10000); main.ProjeNo = "K12-A"; main.IsTuru = FinansIsTuru.AnaAmbalaj;
            var sarf = Work("Ayrı sarf", 500); sarf.ProjeNo = main.ProjeNo; sarf.IsTuru = FinansIsTuru.SarfKereste;
            sarf.KaynakBileseni = "SARF"; sarf.KayitTarihi = new(2026, 8, 1);
            // Liste dönemi dışındaki sarf da proje tamamlanmasının parçasıdır.
            sarf.FinansTarihi = new(2026, 10, 1); sarf.FinansDonemi = new(2026, 10, 1);
            var other = Work("Diğer proje", 2000); other.ProjeNo = "K22-B";
            db.AddRange(main, sarf, other); await db.SaveChangesAsync();

            var missing = await Assert.ThrowsAsync<IsKuraliException>(() =>
                finans.SiparisFatura.FaturaOlusturAsync(Invoice("NO-PO", 999999, 999999, 1), Ct));
            Assert.Contains("Sipariş bulunamadı", missing.Message);
            Assert.Empty(await db.Set<FinansFatura>().ToArrayAsync());
            var cancelled = await finans.SiparisFatura.SiparisOlusturAsync(Po("CANCEL-PO", sarf.Id, 500), Ct);
            await finans.SiparisFatura.SiparisIptalAsync(cancelled.Id, "İptal edilmiş PO kontrolü", Ct);
            var inactive = await Assert.ThrowsAsync<IsKuraliException>(() =>
                finans.SiparisFatura.FaturaOlusturAsync(Invoice("CANCEL-INV", cancelled.Id, cancelled.Kalemler[0].Id, 500), Ct));
            Assert.Contains("İptal edilmiş sipariş", inactive.Message);
            db.ChangeTracker.Clear();
            Assert.Empty(await db.Set<FinansFatura>().ToArrayAsync());

            var po = await finans.SiparisFatura.SiparisOlusturAsync(new("MULTI-12000", Date, "K22",
                [new(main.Id, 0, 0, NetTutar: 10000), new(other.Id, 0, 0, NetTutar: 2000)], "EUR", 12000), Ct);
            var mainLine = Assert.Single(po.Kalemler, x => x.IsKaydiId == main.Id);
            var otherLine = Assert.Single(po.Kalemler, x => x.IsKaydiId == other.Id);
            var first = await finans.SiparisFatura.FaturaOlusturAsync(new(po.Id, "MULTI-INV-1", Date, "K21/K22",
                [new(mainLine.Id, 0, 0, 7000), new(otherLine.Id, 0, 0, 1000)], "EUR", 8000, 1600, 9600), Ct);
            Assert.Equal(2, first.Kalemler.Count);
            var partial = (await finans.IsKaydi.IsKaydiGetirAsync(main.Id, Ct))!;
            Assert.Equal(7000m, partial.FaturalananNetTutar);
            Assert.Equal(3000m, partial.KalanFaturaNetTutar);
            Assert.Equal(FinansIsDurumu.KismiFaturalandi, partial.Durum);

            var filter = new FinansListeFiltre(ProjeNo: main.ProjeNo);
            var beforeAge = await finans.Panel.YaslandirmaAsync(new(2026, 10, 19), 0, null, filter, Ct);
            Assert.Equal(30, Assert.Single(beforeAge.Items, x => x.IsKaydiId == main.Id).Gun);
            Assert.Equal(79, Assert.Single(beforeAge.Items, x => x.IsKaydiId == sarf.Id).Gun);
            await finans.IsKaydi.FinansTarihiDegistirAsync(main.Id, new(new(2026, 11, 10), "Finans dönemi revizyonu"), Ct);
            await finans.IsKaydi.FinansTarihiDegistirAsync(sarf.Id, new(new(2026, 11, 11), "Sarf dönemi revizyonu"), Ct);
            var afterAge = await finans.Panel.YaslandirmaAsync(new(2026, 10, 19), 0, null, filter, Ct);
            Assert.Equal(beforeAge.Items, afterAge.Items);
            var moved = (await finans.IsKaydi.IsKaydiGetirAsync(main.Id, Ct))!;
            Assert.Equal(Date, moved.UretimTarihi);
            Assert.Equal(partial.BirimFiyat, moved.BirimFiyat);
            Assert.Equal(partial.NetTutar, moved.NetTutar);

            var second = await finans.SiparisFatura.FaturaOlusturAsync(new(po.Id, "MULTI-INV-2", Date, "K22 ikinci fatura",
                [new(mainLine.Id, 0, 0, 3000), new(otherLine.Id, 0, 0, 1000)], "EUR", 4000, 800, 4800), Ct);
            Assert.Equal(2, second.Kalemler.Count);
            Assert.Equal(12000m, await db.Set<FinansFaturaKalemi>().SumAsync(x => x.NetTutarSnapshot));
            Assert.Equal(FinansSiparisDurumu.Faturalandi, (await finans.SiparisFatura.SiparisGetirAsync(po.Id, Ct))!.Durum);
            Assert.Equal(FinansIsDurumu.Faturalandi, (await finans.IsKaydi.IsKaydiGetirAsync(main.Id, Ct))!.Durum);
            Assert.Equal(FinansIsDurumu.SiparisBekliyor, (await finans.IsKaydi.IsKaydiGetirAsync(sarf.Id, Ct))!.Durum);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task IkiWorkerEszamanliCatchup_TarifeTarihSnapshotlariVeDortFiyatYontemi()
    {
        await InDatabase(async options =>
        {
            int productId;
            await using (var seed = new AppDbContext(options))
            {
                var product = new FinansUrun { Kod = "K26-TARIFE", Ad = "Dönem fiyatı", Aktif = true, FiyatlandirmaBirimi = FinansFiyatlandirmaBirimi.Adet };
                seed.Add(product); await seed.SaveChangesAsync(); productId = product.Id;
                seed.AddRange(
                    new FinansFiyatTarifesi { FinansUrunId = productId, Yil = 2026, GecerlilikBaslangici = new(2026, 1, 1), GecerlilikBitisi = new(2026, 3, 31), BirimFiyat = 100, ParaBirimi = "EUR", KdvOrani = 20, Aktif = true },
                    new FinansFiyatTarifesi { FinansUrunId = productId, Yil = 2026, GecerlilikBaslangici = new(2026, 4, 1), GecerlilikBitisi = new(2026, 12, 31), BirimFiyat = 200, ParaBirimi = "EUR", KdvOrani = 20, Aktif = true },
                    new FinansDuzenliIs { IsAdi = "İki worker", IsTuru = FinansIsTuru.OzelIs, OzelIsTuru = "Düzenli", Musteri = "QA",
                        BaslangicTarihi = new(2026, 1, 1), OlusturmaGunu = 31, Miktar = 2, Birim = "Adet", FinansUrunId = productId,
                        BirimFiyat = 9999, ParaBirimi = "EUR", KdvOrani = 20, Aktif = true, HesaplamaYontemi = FinansHesaplamaYontemi.DegiskenAdet });
                await seed.SaveChangesAsync();
            }
            var ready = 0;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task<int> Worker()
            {
                await using var db = new AppDbContext(options);
                await db.Database.OpenConnectionAsync(Ct);
                if (Interlocked.Increment(ref ready) == 2) gate.SetResult();
                await gate.Task;
                var sonuc = await Finans(db).DuzenliIs.DuzenliIsDonemiOlusturAsync(new(2026, 5, 31), Ct);
                if (sonuc.Hatalar.Count == 0) return sonuc.Olusturulan;
                // Serializable/unique yarışını kaybeden şablon hata olarak raporlanır; sonraki tur tamamlar.
                Assert.All(sonuc.Hatalar, hata => Assert.True(hata.Contains("değiştirildi") || hata.Contains("benzersiz"), hata));
                return sonuc.Olusturulan + (await Finans(db).DuzenliIs.DuzenliIsDonemiOlusturAsync(new(2026, 5, 31), Ct)).Olusturulan;
            }
            Assert.Equal(5, (await Task.WhenAll(Worker(), Worker())).Sum());
            await using var verify = new AppDbContext(options); var finans = Finans(verify);
            var generated = await verify.Set<FinansIsKaydi>().AsNoTracking().Where(x => x.DuzenliIsId != null).OrderBy(x => x.FinansTarihi).ToArrayAsync();
            Assert.Equal(new[] { new DateTime(2026, 1, 31), new(2026, 2, 28), new(2026, 3, 31), new(2026, 4, 30), new(2026, 5, 31) }, generated.Select(x => x.FinansTarihi));
            Assert.Equal(5, generated.Select(x => x.KaynakKayitId).Distinct().Count());
            Assert.Equal(new decimal[] { 100, 100, 100, 200, 200 }, generated.Select(x => x.BirimFiyatSnapshot));
            Assert.All(generated, item => Assert.NotNull(item.TarifeIdSnapshot));
            var tariff = await verify.Set<FinansFiyatTarifesi>().SingleAsync(x => x.FinansUrunId == productId && x.BirimFiyat == 200);
            tariff.BirimFiyat = 300; await verify.SaveChangesAsync();
            Assert.Equal(0, (await finans.DuzenliIs.DuzenliIsDonemiOlusturAsync(new(2026, 5, 31), Ct)).Olusturulan);
            Assert.Equal(1, (await finans.DuzenliIs.DuzenliIsDonemiOlusturAsync(new(2026, 6, 30), Ct)).Olusturulan);
            var after = await verify.Set<FinansIsKaydi>().AsNoTracking().Where(x => x.DuzenliIsId != null).OrderBy(x => x.FinansTarihi).ToArrayAsync();
            Assert.Equal(new decimal[] { 100, 100, 100, 200, 200, 300 }, after.Select(x => x.BirimFiyatSnapshot));
            Assert.Equal(600m, (await finans.IsKaydi.IsKaydiGetirAsync(after[^1].Id, Ct))!.NetTutar);

            foreach (var (method, expected) in new[] { (FinansFiyatlandirmaBirimi.Adet, 200m), (FinansFiyatlandirmaBirimi.Metrekup, 250m),
                (FinansFiyatlandirmaBirimi.SabitTutar, 100m), (FinansFiyatlandirmaBirimi.ManuelToplam, 1200m) })
            {
                var work = Work($"Yöntem {method}", 1); verify.Add(work); await verify.SaveChangesAsync();
                var priced = (await finans.IsKaydi.FiyatlandirAsync(work.Id, new(method, 2, 1.25m, 100, "EUR", 20, "Yöntem doğrulaması",
                    ManuelNetTutar: method == FinansFiyatlandirmaBirimi.ManuelToplam ? expected : null), Ct))!;
                Assert.Equal(expected, priced.NetTutar);
                Assert.Equal(expected * 1.2m, priced.ToplamTutar);
                var po = await finans.SiparisFatura.SiparisOlusturAsync(Po($"METHOD-{method}", work.Id, expected / 2), Ct);
                Assert.Equal(expected / 2, Assert.Single(po.Kalemler).NetTutar);
                Assert.Equal(0m, po.Kalemler[0].Adet); Assert.Equal(0m, po.Kalemler[0].M3);
                Assert.Equal(expected / 2, (await finans.IsKaydi.IsKaydiGetirAsync(work.Id, Ct))!.KalanSiparisNetTutar);
            }
        });
    }

    private static FinansGiderKaydetModel Expense(int category, decimal amount, bool advance, int? linked = null) => new(Date, new(2026, 9, 1), category, null, null, "QA Kişi", "Sentetik gider", 1, "Adet", amount, "EUR", false, 0, null, "QA", null, "BELGE-QA", advance, linked);
    private static FinansSiparisOlusturModel Po(string number, int work, decimal amount) => new(number, Date, "QA", [new(work, 0, 0, NetTutar: amount)], "EUR", amount);
    private static FinansFaturaOlusturModel Invoice(string number, int po, int line, decimal amount) => new(po, number, Date, "QA", [new(line, 0, 0, amount)], "EUR", amount, amount * .2m, amount * 1.2m);
    private static FinansTestServisleri Finans(AppDbContext db) => new(db, new User());
    private sealed class User : ICurrentUserService { public int? UserId => 7; public bool IsAuthenticated => true; }
    private static FinansIsKaydi Work(string name, decimal amount) => new() { IsAdi = name, ProjeNo = "QA", Musteri = "QA", IsTuru = FinansIsTuru.OzelIs, KaynakTuru = "Manuel", KaynakAktif = true, Adet = 1, Birim = "Adet", FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.SabitTutar, BirimFiyatSnapshot = amount, ParaBirimiSnapshot = "EUR", KdvOraniSnapshot = 20, UretimTarihi = Date, FinansTarihi = Date, FinansDonemi = new(2026, 9, 1), KayitTarihi = Date };

    /// <summary>
    /// Onay Merkezi'nde PO öncesi iş onayını kapatır. PO dağıtımını, faturayı veya fiyatlamayı sınayan testler onayı konu
    /// almaz; kural kaydı yoksa onay açık sayılır. Onay akışı <see cref="FinansPoOnayPostgresTests"/> sınıfındadır.
    /// </summary>
    internal static async Task PoOnayiniKapatAsync(AppDbContext db)
    {
        db.Set<OnayOperasyonKurali>().Add(new OnayOperasyonKurali { IslemKodu = _3K.Core.Constants.OnayIslemKodlari.FinansPoIsOnayi, OnayGerektirirMi = false });
        await db.SaveChangesAsync();
    }

    internal static async Task InDatabase(Func<DbContextOptions<AppDbContext>, Task> test)
    {
        var cs = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("THREEK_TEST_POSTGRES"));
        Assert.True(cs.Host is "127.0.0.1" or "localhost"); Assert.Equal(55439, cs.Port); Assert.Equal("postgres", cs.Database);
        var name = $"finans_test_{Guid.NewGuid():N}";
        await using var admin = new NpgsqlConnection(cs.ConnectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            cs.Database = name;
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs.ConnectionString).Options;
            await using (var schema = new AppDbContext(options)) await schema.Database.EnsureCreatedAsync();
            await test(options);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{name}\" WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
    }
}
