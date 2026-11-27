using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application;
using _3K.Application.Behaviors;
using _3K.Application.Common;
using _3K.Application.Features.GridNakliyeIslemleri.Commands;
using _3K.Application.Features.GridNakliyeIslemleri.Queries;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;

namespace _3K.Application.Tests;

/// <summary>
/// İş hatası logu: başarısız her istek tek satır Warning olur ve maskeli girdiyi taşır (parola, token,
/// doğrulama kodu, TC kimlik numarası "***"; dosya içeriği okunmaz). Başarı loglanmaz; 500 Error satırında girdisiyle yazılır.
/// </summary>
public sealed class IsHatasiLoglamaBehaviorTests
{
    [Fact]
    public async Task BasarisizIstek_KullaniciHataVeGirdiyiTekSatirdaYazar()
    {
        var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<GuvenliKomut, Result>>();
        var behavior = new IsHatasiLoglamaBehavior<GuvenliKomut, Result>(logger, new Kullanici());
        var komut = new GuvenliKomut { ProjeId = 55901, SandikIcerikId = 5591, CekiSatiriIdler = [559, 560], Aciklama = "Kira ekim açıklaması" };

        await behavior.Handle(komut, () => Task.FromResult(Result.Failure("Geri gönderilen adet büyük olamaz.", 409)), default);

        var kayit = Assert.Single(logger.Kayitlar);
        Assert.Equal(LogLevel.Warning, kayit.Seviye);
        Assert.DoesNotContain('\n', kayit.Mesaj);
        Assert.Contains("İş hatası 409", kayit.Mesaj);
        Assert.Contains(nameof(GuvenliKomut), kayit.Mesaj);
        Assert.Contains("Kullanıcı 7 (Ömer Yılmaz)", kayit.Mesaj);
        Assert.Contains("\"Geri gönderilen adet büyük olamaz.\"", kayit.Mesaj);
        Assert.Contains("Girdi: {\"projeId\":55901,\"sandikIcerikId\":5591,\"bosId\":null,\"cekiSatiriIdler\":[559,560],\"aciklama\":\"Kira ekim açıklaması\"}", kayit.Mesaj);
    }

    [Fact]
    public async Task BasariVe500_LoglanmazGenericResultBasarisizligiLoglanir()
    {
        var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<GuvenliKomut, Result<int>>>();
        var behavior = new IsHatasiLoglamaBehavior<GuvenliKomut, Result<int>>(logger, new Kullanici());

        await behavior.Handle(new GuvenliKomut(), () => Task.FromResult(Result<int>.Success(1)), default);
        await behavior.Handle(new GuvenliKomut(), () => Task.FromResult(Result<int>.Failure("Beklenmeyen", 500)), default);
        Assert.Empty(logger.Kayitlar);

        await behavior.Handle(new GuvenliKomut(), () => Task.FromResult(Result<int>.Failure("Bulunamadı.", 404)), default);
        Assert.Contains("İş hatası 404", Assert.Single(logger.Kayitlar).Mesaj);
    }

    [Fact]
    public async Task GirisHatasi_EpostaKismenParolaTamamenMaskelenir()
    {
        var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<GirisKomutu, Result>>();
        var behavior = new IsHatasiLoglamaBehavior<GirisKomutu, Result>(logger, new Kullanici(oturumYok: true));

        await behavior.Handle(new GirisKomutu { Email = "deneme@gmail.com", Sifre = "Parola123!" },
            () => Task.FromResult(Result.Failure("E-posta veya şifre hatalı.", 401)), default);

        var mesaj = Assert.Single(logger.Kayitlar).Mesaj;
        Assert.Contains("İş hatası 401", mesaj);
        Assert.Contains("Kullanıcı - (-)", mesaj);
        Assert.Contains("\"email\":\"de***@gmail.com\"", mesaj);
        Assert.Contains("\"sifre\":\"***\"", mesaj);
        Assert.DoesNotContain("deneme@", mesaj);
        Assert.DoesNotContain("Parola123", mesaj);
    }

    /// <summary>
    /// E-posta biçiminde değilse tamamen gizlenir: kullanıcı şifresini yanlışlıkla e-posta kutusuna yazarsa şifre loga
    /// düşmez. Biçimliyse yerel kısmın en fazla ilk iki harfi görünür, hiçbir zaman tamamı görünmez.
    /// </summary>
    [Theory]
    [InlineData("deneme@gmail.com", "de***@gmail.com")]
    [InlineData("  ali.veli@3kambalaj.com ", "al***@3kambalaj.com")]
    [InlineData("ab@x.co", "a***@x.co")]
    [InlineData("a@b.c", "***@b.c")]
    [InlineData("GercekParolam!2026", "***")]
    [InlineData("kullanici@sunucu", "***")]
    [InlineData("iki@at@ornek.com", "***")]
    [InlineData("bosluk li@ornek.com", "***")]
    public async Task Eposta_alani_bicimine_gore_maskelenir(string girilen, string yazilan)
    {
        var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<GirisKomutu, Result>>();
        var behavior = new IsHatasiLoglamaBehavior<GirisKomutu, Result>(logger, new Kullanici(oturumYok: true));

        await behavior.Handle(new GirisKomutu { Email = girilen, Sifre = "x" },
            () => Task.FromResult(Result.Failure("E-posta veya şifre hatalı.", 401)), default);

        var mesaj = Assert.Single(logger.Kayitlar).Mesaj;
        Assert.Contains($"\"email\":\"{yazilan}\"", mesaj);
        if (yazilan == "***") Assert.DoesNotContain(girilen.Trim(), mesaj);
    }

    [Fact]
    public async Task Girdi_GizliAlanlarIcIceDahilMaskelenir_DosyaOkunmaz_UzunDegerlerKisaltilir()
    {
        var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<HassasKomut, Result>>();
        var behavior = new IsHatasiLoglamaBehavior<HassasKomut, Result>(logger, new Kullanici());
        var dosya = new MemoryStream([1, 2, 3, 4, 5]);
        var komut = new HassasKomut
        {
            ChallengeToken = "challenge-gizli",
            Kod = "123456",
            KurtarmaKodu = "KURTAR-GIZLI",
            YeniSifre = "YeniParola!",
            ApiAnahtari = "anahtar-gizli",
            TcKimlikNo = "10000000146",
            Tckn = "10000000214",
            FormKimligi = "form-7f3a",
            Barkod = "3K048214",
            Model = new IcModel { Sifre = "IcParola!", Not = "görünür not", KisiEposta = "ayse.kaya@3kambalaj.com", SoforTcKimlikNo = "20000000046" },
            ExcelDosya = dosya,
            Icerik = [9, 9, 9],
            Uzun = new string('x', 500),
            Liste = Enumerable.Range(1, 30).ToList(),
        };

        await behavior.Handle(komut, () => Task.FromResult(Result.Failure("Doğrulama hatası.", 400)), default);

        var mesaj = Assert.Single(logger.Kayitlar).Mesaj;
        foreach (var gizli in new[] { "challenge-gizli", "123456", "KURTAR-GIZLI", "YeniParola", "IcParola", "anahtar-gizli", "ayse.kaya",
                     "10000000146", "10000000214", "20000000046" })
            Assert.DoesNotContain(gizli, mesaj);
        Assert.Contains("\"challengeToken\":\"***\"", mesaj);
        Assert.Contains("\"kod\":\"***\"", mesaj);
        Assert.Contains("\"kurtarmaKodu\":\"***\"", mesaj);
        Assert.Contains("\"yeniSifre\":\"***\"", mesaj);
        Assert.Contains("\"apiAnahtari\":\"***\"", mesaj);
        // TC kimlik numarası kişisel veridir: adında "kimlik" ya da "tckn" geçen alan (iç içe de) gizlenir.
        Assert.Contains("\"tcKimlikNo\":\"***\"", mesaj);
        Assert.Contains("\"tckn\":\"***\"", mesaj);
        // "…Kimligi" adlı teknik alan (form kimliği) kişisel veri değildir; görünür kalır.
        Assert.Contains("\"formKimligi\":\"form-7f3a\"", mesaj);
        Assert.Contains("\"model\":{\"sifre\":\"***\",\"not\":\"görünür not\",\"kisiEposta\":\"ay***@3kambalaj.com\",\"soforTcKimlikNo\":\"***\"}", mesaj);
        // "Kod" tam adla gizlenir; barkod gibi alanlar görünür kalır.
        Assert.Contains("\"barkod\":\"3K048214\"", mesaj);
        Assert.Contains("\"excelDosya\":\"<dosya akışı, 5 bayt>\"", mesaj);
        Assert.Equal(0, dosya.Position);
        Assert.Contains("\"icerik\":\"<3 bayt>\"", mesaj);
        Assert.Contains(new string('x', 200) + "…", mesaj);
        Assert.DoesNotContain(new string('x', 201), mesaj);
        Assert.Contains("\"liste\":[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,\"…(+10)\"]", mesaj);
        Assert.DoesNotContain("requiredMenuKod", mesaj);
    }

    /// <summary>
    /// Şoför isteklerinin taşıdığı TC kimlik numarası hata logunda (Warning) ve beklenmeyen hata logunda (Error) görünmez;
    /// satırın geri kalanı (ad soyad, sürüm) hata ayıklamak için kalır.
    /// </summary>
    [Fact]
    public async Task SoforIstegi_TcKimlikNoHataLogundaMaskelenir()
    {
        const string tc = "10000000146";
        var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<SoforEkleCommand, Result>>();
        var behavior = new IsHatasiLoglamaBehavior<SoforEkleCommand, Result>(logger, new Kullanici());

        await behavior.Handle(new SoforEkleCommand { AdSoyad = "Deneme Şoför", TcKimlikNo = tc, Aciklama = "not" },
            () => Task.FromResult(Result.Failure("Bu TC kimlik numarasıyla kayıtlı bir şoför var.", 409)), default);

        var mesaj = Assert.Single(logger.Kayitlar).Mesaj;
        Assert.Contains("İş hatası 409", mesaj);
        Assert.Contains("Girdi: {\"adSoyad\":\"Deneme Şoför\",\"tcKimlikNo\":\"***\",\"aciklama\":\"not\"}", mesaj);
        Assert.DoesNotContain(tc, mesaj);

        var guncelleLogger = new ToplayanLogger<IsHatasiLoglamaBehavior<SoforGuncelleCommand, Result>>();
        await new IsHatasiLoglamaBehavior<SoforGuncelleCommand, Result>(guncelleLogger, new Kullanici()).Handle(
            new SoforGuncelleCommand { Id = 12, AdSoyad = "Deneme Şoför", TcKimlikNo = tc, Aktif = true, Version = 771 },
            () => Task.FromResult(Result.Failure("TC kimlik numarası geçersiz.", 400)), default);
        var guncelleMesaji = Assert.Single(guncelleLogger.Kayitlar).Mesaj;
        Assert.Contains("\"id\":12", guncelleMesaji);
        Assert.Contains("\"tcKimlikNo\":\"***\"", guncelleMesaji);
        Assert.Contains("\"version\":771", guncelleMesaji);
        Assert.DoesNotContain(tc, guncelleMesaji);

        var hataLogger = new ToplayanLogger<UnhandledExceptionBehavior<SoforEkleCommand, Result>>();
        var sonuc = await new UnhandledExceptionBehavior<SoforEkleCommand, Result>(hataLogger).Handle(
            new SoforEkleCommand { AdSoyad = "Deneme Şoför", TcKimlikNo = tc },
            () => throw new InvalidOperationException("veritabanı bağlantısı koptu"), default);
        Assert.Equal(500, sonuc.StatusCode);
        var hata = Assert.Single(hataLogger.Kayitlar);
        Assert.Equal(LogLevel.Error, hata.Seviye);
        Assert.Contains("\"tcKimlikNo\":\"***\"", hata.Mesaj);
        Assert.DoesNotContain(tc, hata.Mesaj);
    }

    /// <summary>
    /// Şoför arama kutusuna yazılan TC kimlik numarası (tamamı ya da 9–10 haneli bir kısmı) başarısız isteğin logunda
    /// görünmez: alan <c>[LogdaRakamGizle]</c> ile işaretlidir, bütün rakamları yıldız olur. Harfler kalır.
    /// </summary>
    [Theory]
    [InlineData("10000000146", "***********")]
    [InlineData("100000001", "*********")]
    [InlineData("1000000014", "**********")]
    [InlineData("ali 1000000", "ali *******")]
    [InlineData("١٠٠٠٠٠٠٠١٤٦", "***********")]
    public async Task SoforArama_YetkiReddiLogunda_RakamlarGizlenir(string arama, string yazilan)
    {
        var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<SoforlerQuery, Result>>();
        var behavior = new IsHatasiLoglamaBehavior<SoforlerQuery, Result>(logger, new Kullanici());

        await behavior.Handle(new SoforlerQuery { Arama = arama, Sayfa = 2 },
            () => Task.FromResult(Result.Failure("Bu işlem için yetkiniz yok.", 403)), default);

        var mesaj = Assert.Single(logger.Kayitlar).Mesaj;
        Assert.Contains("İş hatası 403", mesaj);
        Assert.Contains($"\"arama\":\"{yazilan}\"", mesaj);
        Assert.Contains("\"sayfa\":2", mesaj);
        Assert.DoesNotContain(arama, mesaj);
    }

    /// <summary>
    /// İstek iptal edilince (istemci bağlantıyı kesti) <see cref="UnhandledExceptionBehavior{TRequest,TResponse}"/> satırı
    /// Error olarak girdiyle yazar; şoför aramasındaki numara o satırda da görünmez. İptal davranışının kendisi (500 ve
    /// Error) bu testin konusu değildir ve değiştirilmemiştir.
    /// </summary>
    [Theory]
    [InlineData("10000000146")]
    [InlineData("100000001")]
    public async Task SoforArama_IptalEdilenIstekte_UnhandledExceptionSatirindaRakamlarGizlenir(string arama)
    {
        var logger = new ToplayanLogger<UnhandledExceptionBehavior<SoforlerQuery, Result>>();
        var behavior = new UnhandledExceptionBehavior<SoforlerQuery, Result>(logger);

        await behavior.Handle(new SoforlerQuery { Arama = arama }, () => throw new OperationCanceledException(), default);

        var kayit = Assert.Single(logger.Kayitlar);
        Assert.Contains("Girdi: {\"arama\":\"" + new string('*', arama.Length) + "\"", kayit.Mesaj);
        Assert.DoesNotContain(arama, kayit.Mesaj);
    }

    /// <summary>
    /// Alan adından bağımsız değer maskesi: herhangi bir metin değerinde (açıklama, araç araması, iç içe model, liste)
    /// geçen geçerli TC kimlik numarası "***" olur. Denetim haneleri tutmayan 11 haneli sayı ve harf/rakamla bitişik dizi
    /// numara sayılmaz, görünür kalır.
    /// </summary>
    [Fact]
    public async Task MetinDegerindekiGecerliTcKimlikNo_AlanAdindanBagimsizMaskelenir()
    {
        const string tc = "10000000146";
        var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<SoforEkleCommand, Result>>();
        await new IsHatasiLoglamaBehavior<SoforEkleCommand, Result>(logger, new Kullanici()).Handle(
            new SoforEkleCommand { AdSoyad = "Deneme Şoför", TcKimlikNo = tc, Aciklama = $"Eski TC {tc}, ehliyet B; sipariş 10000000147" },
            () => Task.FromResult(Result.Failure("Doğrulama hatası.", 400)), default);
        var mesaj = Assert.Single(logger.Kayitlar).Mesaj;
        Assert.Contains("\"aciklama\":\"Eski TC ***, ehliyet B; sipariş 10000000147\"", mesaj);
        Assert.DoesNotContain(tc, mesaj);

        // Araç araması işaretli değildir (plaka rakamları hata ayıklamak için kalır); geçerli numara yine gizlenir.
        var aracLogger = new ToplayanLogger<UnhandledExceptionBehavior<AraclarQuery, Result>>();
        await new UnhandledExceptionBehavior<AraclarQuery, Result>(aracLogger).Handle(
            new AraclarQuery { Arama = tc }, () => throw new OperationCanceledException(), default);
        Assert.Contains("\"arama\":\"***\"", Assert.Single(aracLogger.Kayitlar).Mesaj);
        Assert.DoesNotContain(tc, aracLogger.Kayitlar[0].Mesaj);
        var plakaLogger = new ToplayanLogger<IsHatasiLoglamaBehavior<AraclarQuery, Result>>();
        await new IsHatasiLoglamaBehavior<AraclarQuery, Result>(plakaLogger, new Kullanici()).Handle(
            new AraclarQuery { Arama = "34 ABC 123" }, () => Task.FromResult(Result.Failure("Bu işlem için yetkiniz yok.", 403)), default);
        Assert.Contains("\"arama\":\"34 ABC 123\"", Assert.Single(plakaLogger.Kayitlar).Mesaj);

        // İç içe model, liste, uzun metin; bitişik ve geçersiz diziler.
        var hassasLogger = new ToplayanLogger<IsHatasiLoglamaBehavior<HassasKomut, Result>>();
        await new IsHatasiLoglamaBehavior<HassasKomut, Result>(hassasLogger, new Kullanici()).Handle(
            new HassasKomut
            {
                Barkod = $"A{tc}",
                Model = new IcModel { Not = $"TC:{tc}." },
                Metinler = [tc, $"no {tc} / {tc}", "00000FCT00967433", "10000000147"],
                // Numara kısaltma sınırının (200) üstüne taşar: önce gizlenir, sonra kısaltılır; yarım numara kalmaz.
                Uzun = new string('x', 195) + " " + tc,
            },
            () => Task.FromResult(Result.Failure("Doğrulama hatası.", 400)), default);
        var hassas = Assert.Single(hassasLogger.Kayitlar).Mesaj;
        Assert.Contains("\"not\":\"TC:***.\"", hassas);
        Assert.Contains("\"metinler\":[\"***\",\"no *** / ***\",\"00000FCT00967433\",\"10000000147\"]", hassas);
        // Harfle bitişik dizi (barkod) numara sayılmaz.
        Assert.Contains($"\"barkod\":\"A{tc}\"", hassas);
        Assert.Contains(new string('x', 195) + " ***\"", hassas);
        Assert.DoesNotContain("1000…", hassas);
    }

    [Fact]
    public async Task BeklenmeyenHata_ErrorSatiriMaskeliGirdiyiTasir()
    {
        var logger = new ToplayanLogger<UnhandledExceptionBehavior<GirisKomutu, Result>>();
        var behavior = new UnhandledExceptionBehavior<GirisKomutu, Result>(logger);

        var sonuc = await behavior.Handle(new GirisKomutu { Email = "deneme@gmail.com", Sifre = "Parola123!" },
            () => throw new InvalidOperationException("veritabanı bağlantısı koptu"), default);

        Assert.Equal(500, sonuc.StatusCode);
        var kayit = Assert.Single(logger.Kayitlar);
        Assert.Equal(LogLevel.Error, kayit.Seviye);
        Assert.Contains("Girdi: {\"email\":\"de***@gmail.com\",\"sifre\":\"***\"}", kayit.Mesaj);
        Assert.DoesNotContain("Parola123", kayit.Mesaj);
    }

    /// <summary>
    /// 500 yanıtında sunucu kendi takip kodunu üretmez: mesajda kod yoktur (ön yüz X-Correlation-ID'yi "Takip: …" olarak
    /// ekler) ve Error satırı CorrelationId özelliği taşımaz; böylece LogContext'teki istek kodu ezilmez.
    /// </summary>
    [Fact]
    public async Task BeklenmeyenHata_KendiTakipKodunuUretmez_IstekKodunuEzmez()
    {
        var logger = new ToplayanLogger<UnhandledExceptionBehavior<GirisKomutu, Result>>();
        var behavior = new UnhandledExceptionBehavior<GirisKomutu, Result>(logger);

        var sonuc = await behavior.Handle(new GirisKomutu { Email = "deneme@gmail.com", Sifre = "x" },
            () => throw new InvalidOperationException("veritabanı bağlantısı koptu"), default);

        Assert.Equal(("Beklenmeyen bir hata oluştu.", 500), (sonuc.Error!.Message, sonuc.StatusCode));
        Assert.DoesNotContain("CorrelationId", Assert.Single(logger.OzellikAdlari));
        Assert.StartsWith("Beklenmeyen hata oluştu. İstek: GirisKomutu", Assert.Single(logger.Kayitlar).Mesaj);
    }

    [Fact]
    public async Task IstisnadanCevrilenIsKurali_DisKatmandaLoglanir()
    {
        var logger = new ToplayanLogger<IsHatasiLoglamaBehavior<GuvenliKomut, Result>>();
        var dis = new IsHatasiLoglamaBehavior<GuvenliKomut, Result>(logger, new Kullanici());
        var ic = new UnhandledExceptionBehavior<GuvenliKomut, Result>(NullLogger<UnhandledExceptionBehavior<GuvenliKomut, Result>>.Instance);

        var sonuc = await dis.Handle(new GuvenliKomut { ProjeId = 1 },
            () => ic.Handle(new GuvenliKomut { ProjeId = 1 }, () => throw IsKuraliException.Cakisma("Sandık kilitli."), default),
            default);

        Assert.Equal(409, sonuc.StatusCode);
        Assert.Contains("\"Sandık kilitli.\"", Assert.Single(logger.Kayitlar).Mesaj);
    }

    [Fact]
    public void Pipeline_IsHatasiLogu_EnDistaKayitlidir()
    {
        var services = new ServiceCollection();
        services.AddApplication();

        var davranislar = services
            .Where(d => d.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(d => d.ImplementationType)
            .ToList();

        Assert.Equal(typeof(IsHatasiLoglamaBehavior<,>), davranislar[0]);
        Assert.Equal(typeof(UnhandledExceptionBehavior<,>), davranislar[1]);
    }

    public sealed class GuvenliKomut : IRequest<Result>, ISecuredRequest
    {
        public int ProjeId { get; set; }
        public int? SandikIcerikId { get; set; }
        public int? BosId { get; set; }
        public List<int> CekiSatiriIdler { get; set; } = [];
        public string? Aciklama { get; set; }
    }

    public sealed class GirisKomutu : IRequest<Result>
    {
        public string Email { get; set; } = "";
        public string Sifre { get; set; } = "";
    }

    public sealed class HassasKomut : IRequest<Result>, ISecuredRequest
    {
        public string RequiredMenuKod => "gizli-menu";
        public string ChallengeToken { get; set; } = "";
        public string Kod { get; set; } = "";
        public string KurtarmaKodu { get; set; } = "";
        public string YeniSifre { get; set; } = "";
        public string ApiAnahtari { get; set; } = "";
        public string TcKimlikNo { get; set; } = "";
        public string Tckn { get; set; } = "";
        public string FormKimligi { get; set; } = "";
        public string Barkod { get; set; } = "";
        public IcModel? Model { get; set; }
        public Stream? ExcelDosya { get; set; }
        public byte[]? Icerik { get; set; }
        public string Uzun { get; set; } = "";
        public List<int> Liste { get; set; } = [];
        public List<string> Metinler { get; set; } = [];
    }

    public sealed class IcModel
    {
        public string Sifre { get; set; } = "";
        public string Not { get; set; } = "";
        public string KisiEposta { get; set; } = "";
        public string SoforTcKimlikNo { get; set; } = "";
    }

    private sealed class Kullanici(bool oturumYok = false) : ICurrentUserService
    {
        public int? UserId => oturumYok ? null : 7;
        public bool IsAuthenticated => !oturumYok;
        public string? KullaniciAdi => oturumYok ? null : "Ömer Yılmaz";
    }

    private sealed class ToplayanLogger<T> : ILogger<T>
    {
        public List<(LogLevel Seviye, string Mesaj)> Kayitlar { get; } = [];
        /// <summary>Her kaydın yapılandırılmış özellik adları (şablon yer tutucuları).</summary>
        public List<List<string>> OzellikAdlari { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Kayitlar.Add((logLevel, formatter(state, exception)));
            OzellikAdlari.Add(state is IEnumerable<KeyValuePair<string, object?>> ozellikler ? ozellikler.Select(x => x.Key).ToList() : []);
        }
    }
}
