using System.IO.Compression;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Behaviors;
using _3K.Application.Features.ProjeMuduruIslemleri.Commands;
using _3K.Application.Features.ProjeMuduruIslemleri.Queries;
using _3K.Application.Features.ProjeMuduruIslemleri.Validators;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.Cekiler;

namespace _3K.Application.Tests;

/// <summary>
/// Geçmiş projelere proje müdürü doldurma (Madde 2 Faz 4, Y-20), veritabanısız: plan özeti kuralı, başarısız durum
/// önceliği, dosya okuma güvenliği (proje klasörü dışı yol, "..", olmayan dosya, bozuk dosya, sıkıştırma bombası, boyut
/// sınırı), okuma sonucu, akışla okumanın ClosedXML tam yüklemesiyle aynı adı vermesi, doğrulayıcı sınırları, handler'ın
/// aktör/varsayılan sınır aktarımı, önizlemede önbellek ve hız sınırı sırası, süreç genelindeki tek çalışma sınırı. Çalışma kitapları ClosedXML
/// ile geçici klasörde üretilir; adlar sentetiktir. Veritabanı davranışı <see cref="ProjeMuduruGecmisDoldurmaPostgresTests"/>'te,
/// izinler <see cref="ServerAuthorizationRegressionTests"/>'te.
/// </summary>
public sealed class ProjeMuduruGecmisDoldurmaTests : IDisposable
{
    private readonly string kok = Path.Combine(Path.GetTempPath(), $"3k-gecmis-doldurma-{Guid.NewGuid():N}");
    private string Uploads => Path.Combine(kok, "Uploads");

    public void Dispose()
    {
        if (Directory.Exists(kok))
            Directory.Delete(kok, recursive: true);
    }

    // ===== Core kuralı =====

    [Fact]
    public void PlanOzeti_SiraBagimsiz_KullaniciVeyaProjeDegisinceDegisir()
    {
        var ozet = ProjeMuduruGecmisDoldurmaKurali.PlanOzeti([(2, 20), (1, 10)]);

        Assert.Equal(ProjeMuduruGecmisDoldurmaKurali.PlanOzetiUzunlugu, ozet.Length);
        Assert.Matches("^[0-9a-f]{64}$", ozet);
        Assert.Equal(ozet, ProjeMuduruGecmisDoldurmaKurali.PlanOzeti([(1, 10), (2, 20)]));
        Assert.NotEqual(ozet, ProjeMuduruGecmisDoldurmaKurali.PlanOzeti([(1, 10), (2, 21)]));
        Assert.NotEqual(ozet, ProjeMuduruGecmisDoldurmaKurali.PlanOzeti([(1, 10), (3, 20)]));
        Assert.NotEqual(ozet, ProjeMuduruGecmisDoldurmaKurali.PlanOzeti([(1, 10)]));
        // Kimlikler ayrı alanlardır: (1, 12) ile (11, 2) birleşip aynı metne inmez.
        Assert.NotEqual(ProjeMuduruGecmisDoldurmaKurali.PlanOzeti([(1, 12)]), ProjeMuduruGecmisDoldurmaKurali.PlanOzeti([(11, 2)]));
        // Boş plan da kararlı bir özettir (atanacak yokken uygulama 0 günceller).
        Assert.Equal(ProjeMuduruGecmisDoldurmaKurali.PlanOzeti([]), ProjeMuduruGecmisDoldurmaKurali.PlanOzeti([]));
    }

    [Fact]
    public void BasarisizDurum_OkunamayanOnce_SonraSatirYok_SonraDosyaYok()
    {
        Assert.Equal(ProjeMuduruDoldurmaDurumu.Okunamadi, ProjeMuduruGecmisDoldurmaKurali.BasarisizDurum(
            [ProjeMuduruDoldurmaDurumu.SatirYok, ProjeMuduruDoldurmaDurumu.Okunamadi, ProjeMuduruDoldurmaDurumu.DosyaYok]));
        Assert.Equal(ProjeMuduruDoldurmaDurumu.SatirYok, ProjeMuduruGecmisDoldurmaKurali.BasarisizDurum(
            [ProjeMuduruDoldurmaDurumu.DosyaYok, ProjeMuduruDoldurmaDurumu.SatirYok]));
        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok, ProjeMuduruGecmisDoldurmaKurali.BasarisizDurum(
            [ProjeMuduruDoldurmaDurumu.DosyaYok]));
        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok, ProjeMuduruGecmisDoldurmaKurali.BasarisizDurum([]));
    }

    // ===== Dosya okuma =====

    [Fact]
    public async Task DosyadanOku_GecerliCeki_AdOkunur()
    {
        var yol = CekiYaz(5, "ceki.xlsx", ": Deneme  Müdür");

        var okuma = await OkuAsync(5, yol);

        Assert.Equal((ProjeMuduruDoldurmaDurumu.Atanacak, ": Deneme  Müdür"), (okuma.Durum, okuma.HamAd));
        Assert.Null(okuma.Hata);
    }

    [Fact]
    public async Task DosyadanOku_ProjeKlasoruDisindakiYol_DosyaYok()
    {
        var baskaProje = CekiYaz(6, "ceki.xlsx", "Deneme Müdür");
        var kokDisi = Path.Combine(kok, "disari.xlsx");
        File.Copy(baskaProje, kokDisi);
        var uploadsKokunde = Path.Combine(Uploads, "kok.xlsx");
        File.Copy(baskaProje, uploadsKokunde);

        // Başka projenin klasörü, Uploads kökünün kendisi, kök dışı ve ".." ile kaçan yol okunmaz (dosyalar var olsa da).
        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok, (await OkuAsync(5, baskaProje)).Durum);
        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok, (await OkuAsync(5, uploadsKokunde)).Durum);
        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok, (await OkuAsync(5, kokDisi)).Durum);
        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok,
            (await OkuAsync(5, Path.Combine(Uploads, "5", "..", "6", "ceki.xlsx"))).Durum);
        // Aynı dosya kendi projesinden okununca ad gelir (dosya geçerlidir).
        Assert.Equal(ProjeMuduruDoldurmaDurumu.Atanacak, (await OkuAsync(6, baskaProje)).Durum);
    }

    [Fact]
    public async Task DosyadanOku_KayitYokVeyaDosyaYok_DosyaYok()
    {
        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok, (await OkuAsync(5, null)).Durum);
        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok, (await OkuAsync(5, "   ")).Durum);
        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok, (await OkuAsync(5, Path.Combine(Uploads, "5", "olmayan.xlsx"))).Durum);
    }

    [Fact]
    public async Task DosyadanOku_RevizyonAltKlasoruDisindakiDosya_DosyaYok()
    {
        var ana = CekiYaz(5, "ceki.xlsx", "Deneme Müdür");
        var revizyon = CekiYaz(5, Path.Combine("Revizyonlar", "rev.xlsx"), "Revizyon Müdür");

        Assert.Equal(ProjeMuduruDoldurmaDurumu.DosyaYok, (await OkuAsync(5, ana, "Revizyonlar")).Durum);
        var okuma = await OkuAsync(5, revizyon, "Revizyonlar");
        Assert.Equal((ProjeMuduruDoldurmaDurumu.Atanacak, "Revizyon Müdür"), (okuma.Durum, okuma.HamAd));
    }

    [Fact]
    public async Task DosyadanOku_BozukDosya_Okunamadi()
    {
        var klasor = Directory.CreateDirectory(Path.Combine(Uploads, "5")).FullName;
        var rastgele = Path.Combine(klasor, "bozuk.xlsx");
        await File.WriteAllBytesAsync(rastgele, [1, 2, 3, 4, 5, 6, 7, 8]);
        var bos = Path.Combine(klasor, "bos.xlsx");
        await File.WriteAllBytesAsync(bos, []);
        var parcasiz = Path.Combine(klasor, "parcasiz.xlsx");
        ZipYaz(parcasiz, ("baska.txt", 10));
        // İmzası zip olan ama ortası kesilmiş dosya.
        var kesik = Path.Combine(klasor, "kesik.xlsx");
        var gecerli = await File.ReadAllBytesAsync(CekiYaz(5, "tam.xlsx", "Deneme Müdür"));
        await File.WriteAllBytesAsync(kesik, gecerli[..(gecerli.Length / 2)]);

        foreach (var yol in new[] { rastgele, bos, parcasiz, kesik })
        {
            var okuma = await OkuAsync(5, yol);
            Assert.Equal(ProjeMuduruDoldurmaDurumu.Okunamadi, okuma.Durum);
            Assert.Null(okuma.HamAd);
        }
    }

    [Fact]
    public async Task DosyadanOku_SikistirmaBombasi_ClosedXmlAcmadanOkunamadi()
    {
        // 65 MB sıfır, birkaç KB'a sıkışır; tek girdi sınırı (64 MB) ClosedXML'e verilmeden yakalanır.
        var yol = Path.Combine(Directory.CreateDirectory(Path.Combine(Uploads, "5")).FullName, "bomba.xlsx");
        ZipYaz(yol, ("[Content_Types].xml", 10), ("xl/workbook.xml", 10), ("xl/worksheets/sheet1.xml", 65L * 1024 * 1024));
        Assert.True(new FileInfo(yol).Length < 1024 * 1024);

        var okuma = await OkuAsync(5, yol);

        Assert.Equal(ProjeMuduruDoldurmaDurumu.Okunamadi, okuma.Durum);
        Assert.IsType<_3K.Core.Exceptions.CekiImportValidationException>(okuma.Hata);
    }

    [Fact]
    public async Task DosyadanOku_BoyutSiniriniAsanDosya_AcilmadanOkunamadi()
    {
        var yol = Path.Combine(Directory.CreateDirectory(Path.Combine(Uploads, "5")).FullName, "buyuk.xlsx");
        await using (var akis = File.Create(yol))
            akis.SetLength(ProjeMuduruGecmisDoldurmaService.EnFazlaDosyaBoyutu + 1);

        Assert.Equal(ProjeMuduruDoldurmaDurumu.Okunamadi, (await OkuAsync(5, yol)).Durum);
    }

    [Fact]
    public async Task DosyadanOku_SayfaEtiketYaDaGecerliAdYok_SatirYok()
    {
        var sayfasiz = Path.Combine(Directory.CreateDirectory(Path.Combine(Uploads, "5")).FullName, "sayfasiz.xlsx");
        using (var kitap = new XLWorkbook())
        {
            kitap.AddWorksheet("ÇIKTI SAYFASI").Cell(1, 1).Value = "FB NO";
            kitap.SaveAs(sayfasiz);
        }

        Assert.Equal(ProjeMuduruDoldurmaDurumu.SatirYok, (await OkuAsync(5, sayfasiz)).Durum);
        Assert.Equal(ProjeMuduruDoldurmaDurumu.SatirYok, (await OkuAsync(5, CekiYaz(5, "adsiz.xlsx", null))).Durum);
        // Harfsiz değer geçerli ad değildir (K-065 ile aynı).
        Assert.Equal(ProjeMuduruDoldurmaDurumu.SatirYok, (await OkuAsync(5, CekiYaz(5, "harfsiz.xlsx", "12345"))).Durum);
    }

    // ===== Doğrulayıcı ve handler =====

    [Theory]
    [InlineData(null, true)]
    [InlineData(1, true)]
    [InlineData(200, true)]
    [InlineData(0, false)]
    [InlineData(201, false)]
    public void Uygula_EnFazlaProje_1ile200Arasinda(int? enFazla, bool gecerli)
    {
        var sonuc = new ProjeMuduruGecmisDoldurCommandValidator().Validate(
            new ProjeMuduruGecmisDoldurCommand { PlanOzeti = new string('a', 64), EnFazlaProje = enFazla });

        Assert.Equal(gecerli, sonuc.IsValid);
        if (!gecerli)
            Assert.Equal(ProjeMuduruGecmisDoldurmaKurali.EnFazlaProjeMesaji, Assert.Single(sonuc.Errors).ErrorMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData(null)]
    public void Uygula_PlanOzetiEksikVeyaBicimsiz_400(string? ozet)
    {
        var sonuc = new ProjeMuduruGecmisDoldurCommandValidator().Validate(
            new ProjeMuduruGecmisDoldurCommand { PlanOzeti = ozet! });

        Assert.Equal(ProjeMuduruGecmisDoldurmaKurali.PlanOzetiEksikMesaji, Assert.Single(sonuc.Errors).ErrorMessage);
    }

    [Fact]
    public void Onizle_TanimsizDurumSuzgeci_400()
    {
        var dogrulayici = new ProjeMuduruGecmisDoldurmaOnizleQueryValidator();
        Assert.True(dogrulayici.Validate(new ProjeMuduruGecmisDoldurmaOnizleQuery { Durum = ProjeMuduruDoldurmaDurumu.Okunamadi }).IsValid);
        Assert.True(dogrulayici.Validate(new ProjeMuduruGecmisDoldurmaOnizleQuery()).IsValid);
        Assert.Equal(ProjeMuduruGecmisDoldurmaKurali.DurumMesaji, Assert.Single(dogrulayici.Validate(
            new ProjeMuduruGecmisDoldurmaOnizleQuery { Durum = (ProjeMuduruDoldurmaDurumu)99 }).Errors).ErrorMessage);
    }

    [Fact]
    public async Task UygulaHandler_VarsayilanSinir200_AktorServiseGider_OturumsuzIstek401()
    {
        var servis = new KayitliServis();
        var ozet = new string('b', 64);

        var sonuc = await new ProjeMuduruGecmisDoldurCommandHandler(servis, new OrtakUser(7))
            .Handle(new ProjeMuduruGecmisDoldurCommand { PlanOzeti = ozet }, CancellationToken.None);
        Assert.True(sonuc.IsSuccess);
        await new ProjeMuduruGecmisDoldurCommandHandler(servis, new OrtakUser(7))
            .Handle(new ProjeMuduruGecmisDoldurCommand { PlanOzeti = ozet, EnFazlaProje = 3 }, CancellationToken.None);
        Assert.Equal([$"uygula:{ozet}:200:7", $"uygula:{ozet}:3:7"], servis.Cagrilar);

        var oturumsuz = await new ProjeMuduruGecmisDoldurCommandHandler(servis, new OrtakUser(null, false))
            .Handle(new ProjeMuduruGecmisDoldurCommand { PlanOzeti = ozet }, CancellationToken.None);
        Assert.Equal(401, oturumsuz.StatusCode);
        Assert.Equal(2, servis.Cagrilar.Count);
    }

    [Fact]
    public async Task OnizleHandler_OnbellekVarsa_DosyaAcilmaz_KotadanDusulmez()
    {
        var servis = new KayitliServis { Onbellek = new ProjeMuduruDoldurmaOnizlemesi { PlanOzeti = "onbellek" } };
        var kota = new SayanKota(izinVer: false);

        var sonuc = await new ProjeMuduruGecmisDoldurmaQueryHandler(servis, new OrtakUser(7), kota).Handle(
            new ProjeMuduruGecmisDoldurmaOnizleQuery { Sayfa = 2, Boyut = 10, Durum = ProjeMuduruDoldurmaDurumu.DosyaYok },
            CancellationToken.None);

        Assert.Equal("onbellek", sonuc.Value!.PlanOzeti);
        Assert.Equal(["onbellek:7:2:10:DosyaYok"], servis.Cagrilar);
        Assert.Equal(0, kota.Sayac);
    }

    [Fact]
    public async Task OnizleHandler_OnbellekYoksaVeyaYenileIstenirse_KotadanDuserekTarar_KotaBitinceTaramaYok429()
    {
        var servis = new KayitliServis();
        var kota = new SayanKota(izinVer: true);
        var handler = new ProjeMuduruGecmisDoldurmaQueryHandler(servis, new OrtakUser(7), kota);

        Assert.True((await handler.Handle(new ProjeMuduruGecmisDoldurmaOnizleQuery { Sayfa = 1 }, CancellationToken.None)).IsSuccess);
        servis.Onbellek = new ProjeMuduruDoldurmaOnizlemesi();
        Assert.True((await handler.Handle(new ProjeMuduruGecmisDoldurmaOnizleQuery { Yenile = true }, CancellationToken.None)).IsSuccess);
        // Yenile önbelleğe bakmaz.
        Assert.Equal(["onbellek:7:1::", "onizle:7:1::", "onizle:7:::"], servis.Cagrilar);
        Assert.Equal(2, kota.Sayac);

        var dolu = new KayitliServis();
        var ret = await new ProjeMuduruGecmisDoldurmaQueryHandler(dolu, new OrtakUser(7), new SayanKota(izinVer: false))
            .Handle(new ProjeMuduruGecmisDoldurmaOnizleQuery(), CancellationToken.None);
        Assert.Equal((429, DisaAktarimHizSiniriBehavior<object, object>.Mesaj), (ret.StatusCode, ret.Error!.Message));
        Assert.Equal(["onbellek:7:::"], dolu.Cagrilar);

        var oturumsuz = await new ProjeMuduruGecmisDoldurmaQueryHandler(dolu, new OrtakUser(null, false), kota)
            .Handle(new ProjeMuduruGecmisDoldurmaOnizleQuery(), CancellationToken.None);
        Assert.Equal(401, oturumsuz.StatusCode);
        Assert.Single(dolu.Cagrilar);
    }

    [Fact]
    public async Task TaramaVeUygulama_SurecGenelindeTekCalisir_IkinciIstekBeklemeden409()
    {
        var kilit = new ProjeMuduruGecmisDoldurmaKilidi();
        Assert.True(await kilit.AlAsync());

        // Bağlantısız bağlam: kilit dolu olduğu için veritabanına hiç gidilmemelidir.
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=yok;Timeout=1").Options);
        using var onbellek = new MemoryCache(new MemoryCacheOptions());
        var servis = new ProjeMuduruGecmisDoldurmaService(
            db, new UnitOfWork(db, NullLogger<UnitOfWork>.Instance), new ProjeMuduruService(db, new UnitOfWork(db, NullLogger<UnitOfWork>.Instance)), onbellek, kilit,
            NullLogger<ProjeMuduruGecmisDoldurmaService>.Instance, Uploads);

        var onizle = await Assert.ThrowsAsync<IsKuraliException>(() => servis.OnizleAsync(7, null, null, null, CancellationToken.None));
        var uygula = await Assert.ThrowsAsync<IsKuraliException>(() =>
            servis.UygulaAsync(new string('a', 64), 200, 7, CancellationToken.None));
        Assert.All([onizle, uygula], h => Assert.Equal((409, ProjeMuduruGecmisDoldurmaKurali.CalisiyorMesaji), (h.StatusCode, h.Message)));
        // Önbellekten sayfalama kilitsizdir (önbellek boş: null döner, beklemez).
        Assert.Null(servis.OnbellektenOnizle(7, null, null, null));

        kilit.Birak();
        Assert.True(await kilit.AlAsync());
        kilit.Birak();
    }

    // ===== Akışla okuma (K-065 eşdeğerliği) =====

    public static TheoryData<string> AkisDuzenleri => new()
    {
        "gercek", "kayma", "alanDisiSatir", "sinirSutun", "sayfaYok", "ciktiOnce", "tarih", "sayi", "zengin", "mantiksal",
        "birlesik", "uzunSayfa", "gizliSayfa", "ikiNoktaAyniHucre", "etiketDeger"
    };

    [Theory]
    [MemberData(nameof(AkisDuzenleri))]
    public void AkislaOkuma_ClosedXmlTamYuklemeyleAyniAdiVerir(string duzen)
    {
        using var kaynak = new XLWorkbook();
        var cikti = kaynak.AddWorksheet("ÇIKTI SAYFASI");
        var liste = duzen == "sayfaYok" ? kaynak.AddWorksheet("Sheet1") : kaynak.AddWorksheet("ÇEKİ LİSTESİ (1)");
        if (duzen != "alanDisiSatir")
            liste.Cell(9, 2).Value = "Project Manager";
        switch (duzen)
        {
            case "gercek" or "sayfaYok" or "uzunSayfa" or "gizliSayfa":
                liste.Cell(9, 6).Value = ":";
                liste.Cell(9, 7).Value = "Deneme Müdür";
                break;
            case "kayma":
                liste.Cell(9, 6).Value = ":";
                liste.Cell(9, 8).Value = "Deneme Kayma";
                break;
            case "alanDisiSatir":
                liste.Cell(21, 2).Value = "Project Manager";
                liste.Cell(21, 7).Value = "Deneme Müdür";
                break;
            case "sinirSutun":
                liste.Cell(9, 20).Value = ":";
                liste.Cell(9, 22).Value = "Deneme Sınır";
                break;
            case "ciktiOnce":
                cikti.Cell(9, 2).Value = "Project Manager";
                cikti.Cell(9, 7).Value = "Çıktı Adı";
                liste.Cell(9, 7).Value = "Deneme Liste";
                break;
            case "tarih":
                liste.Cell(9, 6).Value = ":";
                liste.Cell(9, 7).Value = new DateTime(2026, 1, 1);
                break;
            case "sayi":
                liste.Cell(9, 7).Value = 12345;
                break;
            case "zengin":
                liste.Cell(9, 6).Value = ":";
                liste.Cell(9, 7).CreateRichText().AddText("Deneme ").AddText("Zengin").SetBold();
                break;
            case "mantiksal":
                liste.Cell(9, 7).Value = true;
                break;
            case "birlesik":
                liste.Range(9, 2, 9, 5).Merge();
                liste.Cell(9, 6).Value = ":";
                liste.Cell(9, 7).Value = "Deneme Birleşik";
                break;
            case "ikiNoktaAyniHucre":
                liste.Cell(9, 6).Value = ": Deneme Bitişik";
                break;
            case "etiketDeger":
                liste.Cell(9, 6).Value = ":";
                liste.Cell(9, 7).Value = "Date:";
                break;
        }

        if (duzen == "uzunSayfa")
        {
            for (var satir = 21; satir <= 600; satir++)
                for (var sutun = 1; sutun <= 12; sutun++)
                    liste.Cell(satir, sutun).Value = $"Ürün {satir}-{sutun}";
        }

        if (duzen == "gizliSayfa")
            liste.Hide();

        using var akis = new MemoryStream();
        kaynak.SaveAs(akis);
        akis.Position = 0;
        string? tam;
        using (var yuklenen = new XLWorkbook(akis))
            tam = CekiExcelOkuyucu.OkuProjeMuduru(yuklenen);
        akis.Position = 0;
        var hizli = CekiProjeMuduruAkisOkuyucu.OkuProjeMuduru(akis, CancellationToken.None);

        // Karar anahtar üzerinden verilir; metin dönen düzenlerde ham ad da aynıdır.
        Assert.Equal(ProjeMuduruAdKurali.Anahtar(tam), ProjeMuduruAdKurali.Anahtar(hizli));
        if (duzen is not ("tarih" or "sayi" or "mantiksal"))
            Assert.Equal(tam, hizli);
    }

    [Fact]
    public void AkislaOkuma_BeklenenAdlar()
    {
        string? Oku(Action<IXLWorksheet> yaz)
        {
            using var kaynak = new XLWorkbook();
            yaz(kaynak.AddWorksheet("ÇEKİ LİSTESİ"));
            using var akis = new MemoryStream();
            kaynak.SaveAs(akis);
            akis.Position = 0;
            return CekiProjeMuduruAkisOkuyucu.OkuProjeMuduru(akis, CancellationToken.None);
        }

        Assert.Equal("Deneme Müdür", Oku(s => { s.Cell(9, 2).Value = "Project Manager"; s.Cell(9, 6).Value = ":"; s.Cell(9, 7).Value = "Deneme Müdür"; }));
        Assert.Equal("Deneme Zengin", Oku(s => { s.Cell(5, 1).Value = "PROJE MÜDÜRÜ:"; s.Cell(5, 3).CreateRichText().AddText("Deneme ").AddText("Zengin"); }));
        Assert.Null(Oku(s => { s.Cell(21, 2).Value = "Project Manager"; s.Cell(21, 7).Value = "Deneme Müdür"; }));
    }

    // ===== Yardımcılar =====

    private Task<ProjeMuduruGecmisDoldurmaService.DosyaOkumasi> OkuAsync(int projeId, string? yol, string? altKlasor = null) =>
        ProjeMuduruGecmisDoldurmaService.DosyadanOkuAsync(Uploads, projeId, yol, altKlasor, CancellationToken.None);

    /// <summary>Gerçek çeki düzeniyle (B9 etiket, F9 ':', G9 ad) sentetik çalışma kitabı yazar.</summary>
    private string CekiYaz(int projeId, string goreliAd, string? mudur)
    {
        var yol = Path.Combine(Uploads, projeId.ToString(System.Globalization.CultureInfo.InvariantCulture), goreliAd);
        Directory.CreateDirectory(Path.GetDirectoryName(yol)!);
        ProjeMuduruGecmisDoldurmaPostgresTests.CekiKitabiYaz(yol, mudur);
        return yol;
    }

    private static void ZipYaz(string yol, params (string Ad, long Boyut)[] girdiler)
    {
        using var arsiv = ZipFile.Open(yol, ZipArchiveMode.Create);
        var tampon = new byte[1024 * 1024];
        foreach (var (ad, boyut) in girdiler)
        {
            using var akis = arsiv.CreateEntry(ad, CompressionLevel.SmallestSize).Open();
            for (var kalan = boyut; kalan > 0; kalan -= tampon.Length)
                akis.Write(tampon, 0, (int)Math.Min(kalan, tampon.Length));
        }
    }

    private sealed class SayanKota(bool izinVer) : IDisaAktarimHizSiniri
    {
        public int Sayac { get; private set; }

        public bool IzinVer(int kullaniciId)
        {
            Sayac++;
            return izinVer;
        }
    }

    private sealed class KayitliServis : IProjeMuduruGecmisDoldurmaService
    {
        public List<string> Cagrilar { get; } = [];
        public ProjeMuduruDoldurmaOnizlemesi? Onbellek { get; set; }

        public ProjeMuduruDoldurmaOnizlemesi? OnbellektenOnizle(
            int kullaniciId, int? sayfa, int? boyut, ProjeMuduruDoldurmaDurumu? durum)
        {
            Cagrilar.Add($"onbellek:{kullaniciId}:{sayfa}:{boyut}:{durum}");
            return Onbellek;
        }

        public Task<ProjeMuduruDoldurmaOnizlemesi> OnizleAsync(
            int kullaniciId, int? sayfa, int? boyut, ProjeMuduruDoldurmaDurumu? durum, CancellationToken cancellationToken)
        {
            Cagrilar.Add($"onizle:{kullaniciId}:{sayfa}:{boyut}:{durum}");
            return Task.FromResult(new ProjeMuduruDoldurmaOnizlemesi());
        }

        public Task<ProjeMuduruDoldurmaSonucu> UygulaAsync(
            string planOzeti, int enFazlaProje, int aktorKullaniciId, CancellationToken cancellationToken)
        {
            Cagrilar.Add($"uygula:{planOzeti}:{enFazlaProje}:{aktorKullaniciId}");
            return Task.FromResult(new ProjeMuduruDoldurmaSonucu());
        }
    }
}
