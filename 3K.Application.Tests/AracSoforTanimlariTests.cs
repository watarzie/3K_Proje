using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using _3K.Application.Common;
using _3K.Application.Features.GridNakliyeIslemleri.Commands;
using _3K.Application.Features.GridNakliyeIslemleri.Queries;
using _3K.Application.Features.GridNakliyeIslemleri.Validators;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K_API.Extensions;

namespace _3K.Application.Tests;

/// <summary>
/// Araç ve şoför tanımlarının veritabanısız kuralları: plaka, araç tipi, azami yük, ad soyad; isteklerin izni
/// (arac-sofor-tanimlari R/W, onaysız), doğrulaması ve yanıt/istek sözleşmesi. Veritabanı davranışı (şifreli saklama, aynı
/// plaka/TC 409, sürüm çakışması, kimlik silme) <see cref="AracSoforTanimlariPostgresTests"/> içindedir.
/// </summary>
public sealed class AracSoforTanimlariTests
{
    private const string GecerliTc = "10000000146";

    /// <summary>Araç tipi sayıları sözleşmedir (ön yüz ve veritabanı kısıtı aynı sayıları kullanır).</summary>
    [Fact]
    public void AracTipi_SayilariSozlesmedir()
    {
        Assert.Equal([1, 2, 3, 4], Enum.GetValues<AracTipi>().Select(t => (int)t));
        Assert.Equal((1, 2, 3, 4), ((int)AracTipi.Kamyon, (int)AracTipi.Kamyonet, (int)AracTipi.Cekici, (int)AracTipi.Diger));
        Assert.True(AracKurali.AracTipiGecerli(AracTipi.Diger));
        Assert.False(AracKurali.AracTipiGecerli(0));
        Assert.False(AracKurali.AracTipiGecerli((AracTipi)5));
    }

    /// <summary>
    /// Plaka normalize edilebilmeli, sınırı aşmamalı ve normalize hâli yalnız ASCII A–Z ile 0–9 içermelidir (boşluk ve tire
    /// serbest; Türkçe ı, İ ve i I sayılır). Başka Türkçe harf, başka alfabenin benzer harfi ve Arap-Hint rakamı reddedilir.
    /// </summary>
    [Theory]
    [InlineData("34 abc 123", true)]
    [InlineData("34-ABC-123", true)]
    [InlineData("34ABC123", true)]
    [InlineData("34 abı 123", true)]
    [InlineData("34 ABİ 123", true)]
    [InlineData("34 abi 123", true)]
    [InlineData("  06 ç 4 ", false)]
    [InlineData("34 ŞÖ 123", false)]
    // Kiril А, В, С Latin harflere benzer ama ayrı karakterlerdir.
    [InlineData("34 АВС 123", false)]
    // Arap-Hint rakamları.
    [InlineData("٣٤ ABC ١٢٣", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(" - - ", false)]
    [InlineData("34ABC123.", false)]
    [InlineData("34/ABC/123", false)]
    [InlineData("34ABC123;DROP", false)]
    public void Plaka_Kurali(string? plaka, bool gecerli) => Assert.Equal(gecerli, AracKurali.PlakaGecerli(plaka));

    /// <summary>Sınırı aşan plaka reddedilir: normalize sessizce kesip başka bir aracın plakasıyla çakıştırmaz.</summary>
    [Fact]
    public void Plaka_UzunlukSiniri()
    {
        Assert.True(AracKurali.PlakaGecerli(new string('A', AracPlakaKurali.EnFazlaUzunluk)));
        Assert.False(AracKurali.PlakaGecerli(new string('A', AracPlakaKurali.EnFazlaUzunluk + 1)));
    }

    /// <summary>
    /// Türkçe klavyeyle yazılan ı, İ ve i aynı I harfidir: üç yazım da aynı normalize plakayı verir (aynı araç, 409).
    /// Sevkiyatın kullandığı <see cref="AracPlakaKurali"/> değişmemiştir; fark yalnız araç kartı kuralındadır.
    /// </summary>
    [Fact]
    public void Plaka_TurkceIHarfleriAyniArac()
    {
        Assert.All(new[] { "34 abı 123", "34 ABİ 123", "34 abi 123", "34-ABI-123" },
            yazim => Assert.Equal("34ABI123", AracKurali.PlakaNormalize(yazim)));
        Assert.Equal("34 ABI 123", AracPlakaKurali.Bicimle(AracKurali.PlakaNormalize("34 abı 123")));
        Assert.Null(AracKurali.PlakaNormalize(null));
        Assert.Null(AracKurali.PlakaNormalize(" - "));
        // Sevkiyat kuralı eski davranışında: ı ve İ kültürden bağımsız büyük harfe çevirmede I olmaz.
        Assert.NotEqual("34ABI123", AracPlakaKurali.Normalize("34 abı 123"));
        Assert.NotEqual("34ABI123", AracPlakaKurali.Normalize("34 ABİ 123"));
        Assert.Contains("A–Z", AracKurali.PlakaMesaji);
    }

    /// <summary>Aynı aracın farklı yazımları aynı normalize plakadır; gösterim Türk plakası biçimindedir.</summary>
    [Fact]
    public void Plaka_FarkliYazimlarAyniArac()
    {
        Assert.Equal("34ABC123", AracPlakaKurali.Normalize("34 abc 123"));
        Assert.Equal(AracPlakaKurali.Normalize("34 abc 123"), AracPlakaKurali.Normalize("34-ABC-123"));
        Assert.Equal("34 ABC 123", AracPlakaKurali.Bicimle("34-abc-123"));
    }

    [Fact]
    public void AzamiYuk_MarkaModel_Aciklama_Sinirlari()
    {
        Assert.True(AracKurali.AzamiYukGecerli(null));
        Assert.True(AracKurali.AzamiYukGecerli(0.0001m));
        Assert.True(AracKurali.AzamiYukGecerli(AracKurali.AzamiYukEnFazlaKg));
        Assert.False(AracKurali.AzamiYukGecerli(0m));
        Assert.False(AracKurali.AzamiYukGecerli(-1m));
        // Kolonun ölçeğini (4) aşan değer veritabanında sessizce yuvarlanırdı.
        Assert.False(AracKurali.AzamiYukGecerli(0.00001m));
        Assert.False(AracKurali.AzamiYukGecerli(AracKurali.AzamiYukEnFazlaKg + 0.0001m));

        Assert.True(AracKurali.MarkaModelGecerli(null));
        Assert.True(AracKurali.MarkaModelGecerli("  " + new string('m', AracKurali.MarkaModelEnFazla) + "  "));
        Assert.False(AracKurali.MarkaModelGecerli(new string('m', AracKurali.MarkaModelEnFazla + 1)));

        Assert.True(NakliyeTanimKurali.IstegeBagliMetinGecerli(new string('a', NakliyeTanimKurali.AciklamaEnFazla), NakliyeTanimKurali.AciklamaEnFazla));
        Assert.False(NakliyeTanimKurali.IstegeBagliMetinGecerli(new string('a', NakliyeTanimKurali.AciklamaEnFazla + 1), NakliyeTanimKurali.AciklamaEnFazla));
        Assert.Null(NakliyeTanimKurali.MetinNormalize("   "));
        Assert.Equal("not", NakliyeTanimKurali.MetinNormalize("  not "));
    }

    /// <summary>Ad soyad kırpılmış hâliyle 3–150 karakterdir.</summary>
    [Theory]
    [InlineData("Ali", true)]
    [InlineData("  Ali Veli  ", true)]
    [InlineData("Al", false)]
    [InlineData("  Al  ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AdSoyad_Kurali(string? adSoyad, bool gecerli) => Assert.Equal(gecerli, SoforKurali.AdSoyadGecerli(adSoyad));

    [Fact]
    public void AdSoyad_UzunlukSiniri()
    {
        Assert.True(SoforKurali.AdSoyadGecerli(new string('a', SoforKurali.AdSoyadEnFazla)));
        Assert.False(SoforKurali.AdSoyadGecerli(new string('a', SoforKurali.AdSoyadEnFazla + 1)));
    }

    /// <summary>Listeler R, yazan uçlar W ister; hepsi arac-sofor-tanimlari koduyla ve sunucu yetki kataloğunda tanımlıdır.</summary>
    [Fact]
    public void Istekler_AracSoforTanimlariIzniyleKorunur_OnayaBaglanmaz()
    {
        (object Istek, YetkiTipi Tip)[] beklenen =
        [
            (new AraclarQuery(), YetkiTipi.R),
            (new SoforlerQuery(), YetkiTipi.R),
            (new AracEkleCommand(), YetkiTipi.W),
            (new AracGuncelleCommand(), YetkiTipi.W),
            (new SoforEkleCommand(), YetkiTipi.W),
            (new SoforGuncelleCommand(), YetkiTipi.W),
            (new SoforKimlikSilCommand(), YetkiTipi.W)
        ];
        Assert.Equal("arac-sofor-tanimlari", YetkiKodlari.GridNakliye.AracSoforTanimlari);
        Assert.Equal("grid-nakliye", YetkiKodlari.GridNakliye.Modul);
        Assert.All(beklenen, b =>
        {
            Assert.IsAssignableFrom<ISecuredRequest>(b.Istek);
            var izin = Assert.IsAssignableFrom<IRequiresMenuPermission>(b.Istek);
            Assert.Equal((YetkiKodlari.GridNakliye.AracSoforTanimlari, b.Tip), (izin.RequiredMenuKod, izin.RequiredYetkiTipi));
            Assert.True(RequestMenuPermissionResolver.HasServerDefinition(b.Istek));
            // Onaya bağlanan komutun gövdesi onay kuyruğunda saklanır; TC kimlik numarası taşıyan istek oraya yazılmaz.
            Assert.False(b.Istek is IRequireApproval or IAlwaysRequireApproval or IApprovalOperation);
        });

        // Modüldeki bütün istekler listededir: yeni eklenen istek izni ve onaysızlığı sınanmadan kalmaz.
        var moduldekiler = typeof(AraclarQuery).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(MediatR.IBaseRequest).IsAssignableFrom(t) &&
                        t.Namespace!.StartsWith("_3K.Application.Features.GridNakliyeIslemleri", StringComparison.Ordinal))
            .Select(t => t.Name).Order(StringComparer.Ordinal);
        Assert.Equal(beklenen.Select(b => b.Istek.GetType().Name).Order(StringComparer.Ordinal), moduldekiler);
    }

    [Fact]
    public void AracIstekleri_Dogrulanir()
    {
        var ekle = new AracEkleCommandValidator();
        Assert.True(ekle.Validate(new AracEkleCommand { Plaka = "34 abc 123", AracTipi = AracTipi.Kamyon }).IsValid);
        Assert.True(ekle.Validate(new AracEkleCommand
        {
            Plaka = "34-ABC-123", AracTipi = AracTipi.Cekici, MarkaModel = "Marka Model", AzamiYukKg = 12_500.5m, Aciklama = "Dorseli"
        }).IsValid);
        Assert.Equal(AracKurali.PlakaMesaji, Assert.Single(ekle.Validate(new AracEkleCommand { Plaka = null!, AracTipi = AracTipi.Kamyon }).Errors).ErrorMessage);
        Assert.Equal(AracKurali.AracTipiMesaji, Assert.Single(ekle.Validate(new AracEkleCommand { Plaka = "34ABC123" }).Errors).ErrorMessage);
        Assert.Equal(AracKurali.AzamiYukMesaji,
            Assert.Single(ekle.Validate(new AracEkleCommand { Plaka = "34ABC123", AracTipi = AracTipi.Kamyon, AzamiYukKg = 0 }).Errors).ErrorMessage);
        Assert.False(ekle.Validate(new AracEkleCommand { Plaka = "34ABC123", AracTipi = AracTipi.Kamyon, MarkaModel = new string('m', 101) }).IsValid);
        Assert.False(ekle.Validate(new AracEkleCommand { Plaka = "34ABC123", AracTipi = AracTipi.Kamyon, Aciklama = new string('a', 501) }).IsValid);

        var guncelle = new AracGuncelleCommandValidator();
        Assert.True(guncelle.Validate(new AracGuncelleCommand { Aktif = true, Id = 3, Version = 812, Plaka = "34ABC123", AracTipi = AracTipi.Diger }).IsValid);
        Assert.False(guncelle.Validate(new AracGuncelleCommand { Aktif = true, Id = 0, Version = 812, Plaka = "34ABC123", AracTipi = AracTipi.Diger }).IsValid);
        // Sürüm gönderilmezse (0) kayıt yazılmaz: xmin hiçbir satırda 0 değildir.
        Assert.Equal(NakliyeTanimKurali.SurumEksikMesaji,
            Assert.Single(guncelle.Validate(new AracGuncelleCommand { Aktif = true, Id = 3, Plaka = "34ABC123", AracTipi = AracTipi.Diger }).Errors).ErrorMessage);
        Assert.False(guncelle.Validate(new AracGuncelleCommand { Aktif = true, Id = 3, Version = 812, Plaka = "34ABC123.", AracTipi = AracTipi.Diger }).IsValid);
        // Aktif gövdede yoksa kayıt sessizce pasife alınmaz: 400.
        Assert.Equal(NakliyeTanimKurali.AktifZorunluMesaji,
            Assert.Single(guncelle.Validate(new AracGuncelleCommand { Id = 3, Version = 812, Plaka = "34ABC123", AracTipi = AracTipi.Diger }).Errors).ErrorMessage);
        Assert.True(guncelle.Validate(new AracGuncelleCommand { Aktif = false, Id = 3, Version = 812, Plaka = "34ABC123", AracTipi = AracTipi.Diger }).IsValid);
        // Mesajdaki sınırlar sabitlerden üretilir.
        Assert.Equal("Azami yük boş bırakılabilir; girilirse 0'dan büyük, en fazla 1.000.000 kg ve en çok 4 ondalık basamaklı olmalıdır.", AracKurali.AzamiYukMesaji);

        Assert.True(new AraclarQueryValidator().Validate(new AraclarQuery { Arama = new string('a', 100) }).IsValid);
        Assert.False(new AraclarQueryValidator().Validate(new AraclarQuery { Arama = new string('a', 101) }).IsValid);
    }

    /// <summary>
    /// Eklemede TC kimlik numarası zorunludur; güncellemede boş bırakılabilir (kimlik değişmez), doluysa geçerli olmalıdır.
    /// Doğrulama mesajı sabittir: girilen numara hata gövdesine ve loga (mesaj üzerinden) yazılmaz.
    /// </summary>
    [Fact]
    public void SoforIstekleri_Dogrulanir_MesajNumarayiTasimaz()
    {
        var ekle = new SoforEkleCommandValidator();
        Assert.True(ekle.Validate(new SoforEkleCommand { AdSoyad = "Deneme Şoför", TcKimlikNo = GecerliTc }).IsValid);
        Assert.Equal(TcKimlikNoKurali.ZorunluMesaji,
            Assert.Single(ekle.Validate(new SoforEkleCommand { AdSoyad = "Deneme Şoför", TcKimlikNo = "  " }).Errors).ErrorMessage);
        Assert.Equal(TcKimlikNoKurali.ZorunluMesaji,
            Assert.Single(ekle.Validate(new SoforEkleCommand { AdSoyad = "Deneme Şoför", TcKimlikNo = null! }).Errors).ErrorMessage);
        const string gecersizTc = "10000000147";
        var gecersiz = ekle.Validate(new SoforEkleCommand { AdSoyad = "Al", TcKimlikNo = gecersizTc, Aciklama = new string('a', 501) });
        Assert.Equal([SoforKurali.AdSoyadMesaji, TcKimlikNoKurali.GecersizMesaji, NakliyeTanimKurali.AciklamaMesaji], gecersiz.Errors.Select(e => e.ErrorMessage));
        Assert.All(gecersiz.Errors, e => Assert.DoesNotContain(gecersizTc, e.ErrorMessage));
        Assert.DoesNotContain(gecersizTc, gecersiz.ToString());

        var guncelle = new SoforGuncelleCommandValidator();
        Assert.True(guncelle.Validate(new SoforGuncelleCommand { Aktif = false, Id = 4, Version = 9, AdSoyad = "Deneme Şoför", TcKimlikNo = null }).IsValid);
        Assert.True(guncelle.Validate(new SoforGuncelleCommand { Aktif = false, Id = 4, Version = 9, AdSoyad = "Deneme Şoför", TcKimlikNo = "   " }).IsValid);
        Assert.True(guncelle.Validate(new SoforGuncelleCommand { Aktif = false, Id = 4, Version = 9, AdSoyad = "Deneme Şoför", TcKimlikNo = GecerliTc }).IsValid);
        var gecersizGuncelleme = guncelle.Validate(new SoforGuncelleCommand { Aktif = false, Id = 4, Version = 9, AdSoyad = "Deneme Şoför", TcKimlikNo = gecersizTc });
        Assert.Equal(TcKimlikNoKurali.GecersizMesaji, Assert.Single(gecersizGuncelleme.Errors).ErrorMessage);
        Assert.DoesNotContain(gecersizTc, gecersizGuncelleme.ToString());
        Assert.False(guncelle.Validate(new SoforGuncelleCommand { Aktif = false, Id = 0, Version = 9, AdSoyad = "Deneme Şoför" }).IsValid);
        Assert.Equal(NakliyeTanimKurali.SurumEksikMesaji,
            Assert.Single(guncelle.Validate(new SoforGuncelleCommand { Aktif = false, Id = 4, AdSoyad = "Deneme Şoför" }).Errors).ErrorMessage);
        // Aktif gövdede yoksa şoför sessizce pasife alınmaz: 400.
        Assert.Equal(NakliyeTanimKurali.AktifZorunluMesaji,
            Assert.Single(guncelle.Validate(new SoforGuncelleCommand { Id = 4, Version = 9, AdSoyad = "Deneme Şoför" }).Errors).ErrorMessage);

        var sil = new SoforKimlikSilCommandValidator();
        Assert.True(sil.Validate(new SoforKimlikSilCommand { Id = 4, Version = 9 }).IsValid);
        Assert.False(sil.Validate(new SoforKimlikSilCommand { Id = 0, Version = 9 }).IsValid);
        Assert.False(sil.Validate(new SoforKimlikSilCommand { Id = 4, Version = 0 }).IsValid);

        Assert.False(new SoforlerQueryValidator().Validate(new SoforlerQuery { Arama = new string('a', 101) }).IsValid);
    }

    /// <summary>Kullanıcıya dönen sabit mesajların hiçbiri numara taşıyacak yer tutucu içermez.</summary>
    [Fact]
    public void KimlikMesajlari_SabitMetindir()
    {
        string[] mesajlar =
        [
            TcKimlikNoKurali.GecersizMesaji, TcKimlikNoKurali.ZorunluMesaji, SoforKurali.KimlikZatenVarMesaji, SoforKurali.KimlikSilAktifMesaji
        ];
        Assert.All(mesajlar, m => Assert.DoesNotContain('{', m));
    }

    /// <summary>Yanıt gövdesi (ön yüz sözleşmesi): alan adları camelCase, araç tipi sayı, sürüm sayı.</summary>
    [Fact]
    public void Yanitlar_SozlesmedekiAlanlarlaYazilir()
    {
        var arac = Result<AracModeli>.Success(new AracModeli
        {
            Id = 7, Plaka = "34ABC123", PlakaGosterim = "34 ABC 123", AracTipi = AracTipi.Cekici, MarkaModel = "Marka", AzamiYukKg = 24000m,
            Aciklama = null, Aktif = true, Version = 812
        }).ToActionResult();
        Assert.Equal(
            """{"id":7,"plaka":"34ABC123","plakaGosterim":"34 ABC 123","aracTipi":3,"markaModel":"Marka","azamiYukKg":24000,"aciklama":null,"aktif":true,"version":812}""",
            JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(arac).Value, JsonSerializerOptions.Web));

        var sofor = Result<SoforModeli>.Success(new SoforModeli
        {
            Id = 4, AdSoyad = "Ali Veli", TcKimlikNoMaskeli = TcKimlikNoKurali.Maske("46"), KimlikVar = true, Aciklama = "not", Aktif = false, Version = 9
        }).ToActionResult();
        var soforJson = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(sofor).Value, JsonSerializerOptions.Web);
        Assert.Equal(
            """{"id":4,"adSoyad":"Ali Veli","tcKimlikNoMaskeli":"*********46","kimlikVar":true,"aciklama":"not","aktif":false,"version":9}""",
            soforJson);
        // Yanıt modelinde numaranın kendisini ya da şifreli değerini taşıyacak alan yoktur.
        Assert.Equal(
            ["Id", "AdSoyad", "TcKimlikNoMaskeli", "KimlikVar", "Aciklama", "Aktif", "Version"],
            typeof(SoforModeli).GetProperties().Select(p => p.Name));
    }

    /// <summary>İstek gövdesi (ön yüz sözleşmesi) komuta bağlanır; kayıt kimliği gövdeden değil rotadan gelir.</summary>
    [Fact]
    public void IstekGovdeleri_KomutaBaglanir_KimlikGovdedenOkunmaz()
    {
        var arac = JsonSerializer.Deserialize<AracGuncelleCommand>(
            """{"id":99,"plaka":"34 abc 123","aracTipi":2,"markaModel":"Marka","azamiYukKg":3500.5,"aciklama":null,"aktif":false,"version":4294967295}""",
            JsonSerializerOptions.Web)!;
        Assert.Equal((0, "34 abc 123", AracTipi.Kamyonet, "Marka", (decimal?)3500.5m, (bool?)false, uint.MaxValue),
            (arac.Id, arac.Plaka, arac.AracTipi, arac.MarkaModel, arac.AzamiYukKg, arac.Aktif, arac.Version));

        var sofor = JsonSerializer.Deserialize<SoforGuncelleCommand>(
            """{"id":99,"adSoyad":"Deneme","tcKimlikNo":null,"aciklama":"not","aktif":true,"version":812}""", JsonSerializerOptions.Web)!;
        Assert.Equal((0, "Deneme", (string?)null, "not", (bool?)true, 812u), (sofor.Id, sofor.AdSoyad, sofor.TcKimlikNo, sofor.Aciklama, sofor.Aktif, sofor.Version));

        // "aktif" gövdede yoksa false sayılmaz, boş kalır; doğrulama 400 döner ve servis çağrılmaz.
        var aktifsizArac = JsonSerializer.Deserialize<AracGuncelleCommand>(
            """{"plaka":"34 abc 123","aracTipi":2,"version":812}""", JsonSerializerOptions.Web)!;
        Assert.Null(aktifsizArac.Aktif);
        var aktifsizSofor = JsonSerializer.Deserialize<SoforGuncelleCommand>("""{"adSoyad":"Deneme","version":812}""", JsonSerializerOptions.Web)!;
        Assert.Null(aktifsizSofor.Aktif);

        var sil = JsonSerializer.Deserialize<SoforKimlikSilCommand>("""{"id":99,"version":812}""", JsonSerializerOptions.Web)!;
        Assert.Equal((0, 812u), (sil.Id, sil.Version));
    }

    /// <summary>
    /// Doğrulama atlanıp komut doğrudan handler'a gelse de (ör. başka bir akıştan) aktif bilgisi olmayan güncelleme servise
    /// ulaşmaz: handler 400 döner, kayıt pasife alınmaz.
    /// </summary>
    [Fact]
    public async Task AktifsizGuncelleme_HandlerServisiCagirmaz()
    {
        var servis = new CagrilmayanServis();
        var arac = await new AracCommandHandlers(servis).Handle(
            new AracGuncelleCommand { Id = 3, Version = 812, Plaka = "34ABC123", AracTipi = AracTipi.Diger }, CancellationToken.None);
        Assert.Equal((400, NakliyeTanimKurali.AktifZorunluMesaji), (arac.StatusCode, arac.Error!.Message));
        var sofor = await new SoforCommandHandlers(servis).Handle(
            new SoforGuncelleCommand { Id = 4, Version = 9, AdSoyad = "Deneme Şoför" }, CancellationToken.None);
        Assert.Equal((400, NakliyeTanimKurali.AktifZorunluMesaji), (sofor.StatusCode, sofor.Error!.Message));
    }

    /// <summary>Hiçbir metodu çağrılmaması gereken servis: çağrılırsa test düşer.</summary>
    private sealed class CagrilmayanServis : IAracService, ISoforService
    {
        private static Exception Cagrildi() => new Xunit.Sdk.XunitException("Servis çağrılmamalıydı.");

        Task<SayfaliSonuc<AracModeli>> IAracService.ListeleAsync(string? arama, bool pasifleriGoster, int? sayfa, int? boyut, CancellationToken cancellationToken) => throw Cagrildi();
        public Task<AracModeli> EkleAsync(AracKaydi kayit, CancellationToken cancellationToken) => throw Cagrildi();
        public Task<AracModeli> GuncelleAsync(int id, AracKaydi kayit, bool aktif, uint version, CancellationToken cancellationToken) => throw Cagrildi();
        Task<SayfaliSonuc<SoforModeli>> ISoforService.ListeleAsync(string? arama, bool pasifleriGoster, int? sayfa, int? boyut, CancellationToken cancellationToken) => throw Cagrildi();
        public Task<SoforModeli> EkleAsync(string adSoyad, string tcKimlikNo, string? aciklama, CancellationToken cancellationToken) => throw Cagrildi();
        public Task<SoforModeli> GuncelleAsync(int id, string adSoyad, string? tcKimlikNo, string? aciklama, bool aktif, uint version, CancellationToken cancellationToken) => throw Cagrildi();
        public Task<SoforModeli> KimlikSilAsync(int id, uint version, CancellationToken cancellationToken) => throw Cagrildi();
    }
}
