using System.Text;
using ClosedXML.Excel;
using _3K.Application.Common;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K.Application.Features.GridSeferIslemleri.Validators;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Models;
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// Grid Nakliye Faz 3, veritabanısız: irsaliye numarası, 30 günlük ek süresi, revizyon artışı, bağlama seçimi, etiketler,
/// belge metinleri (PDF'e olduğu gibi basılan hücreler), irsaliye izni (iki R birlikte), doğrulayıcılar ve dönem Excel'inin
/// sayfa/sütunları. Veritabanı davranışı <see cref="GridSeferleriPostgresTests"/> (Irsaliye bölümü).
/// </summary>
public sealed class GridIrsaliyeTests
{
    private static readonly DateTime Cikis = new(2026, 11, 1, 9, 30, 0);

    [Fact]
    public void IrsaliyeNo_YilVeSiraIle_YilDegisinceBirdenBaslar_SeferNoSirasiniEtkilemez()
    {
        Assert.Equal("IRS-2026-000001", GridIrsaliyeKurali.SonrakiIrsaliyeNo(2026, null));
        Assert.Equal("IRS-2026-000042", GridIrsaliyeKurali.SonrakiIrsaliyeNo(2026, "IRS-2026-000041"));
        Assert.Equal("IRS-2027-000001", GridIrsaliyeKurali.SonrakiIrsaliyeNo(2027, "IRS-2026-000041"));
        // Sefer numarası ya da bozuk değer sırayı etkilemez.
        Assert.Equal("IRS-2026-000001", GridIrsaliyeKurali.SonrakiIrsaliyeNo(2026, "GS-2026-000041"));
        Assert.Equal("IRS-2026-000001", GridIrsaliyeKurali.SonrakiIrsaliyeNo(2026, "IRS-2026-+00041"));
        Assert.Equal(15, GridIrsaliyeKurali.IrsaliyeNo(2026, 1).Length);
        Assert.True(GridIrsaliyeKurali.IrsaliyeNo(2026, 999_999).Length <= GridIrsaliyeKurali.IrsaliyeNoEnFazla);
    }

    [Fact]
    public void EkDurumu_YukleniyorHerZaman_YoldaOtuzGunIcinde_SinirDahil_IptalVeEskiReddedilir()
    {
        Assert.Equal(GridSeferEkDurumu.Yukleniyor, GridIrsaliyeKurali.EkDurumu(GridSeferDurum.Yukleniyor, null, Cikis.AddYears(1)));
        Assert.Equal(GridSeferEkDurumu.IrsaliyeyeEk, GridIrsaliyeKurali.EkDurumu(GridSeferDurum.Yolda, Cikis, Cikis));
        Assert.Equal(GridSeferEkDurumu.IrsaliyeyeEk, GridIrsaliyeKurali.EkDurumu(GridSeferDurum.Yolda, Cikis, Cikis.AddDays(30)));
        Assert.Equal(GridSeferEkDurumu.IrsaliyeEski, GridIrsaliyeKurali.EkDurumu(GridSeferDurum.Yolda, Cikis, Cikis.AddDays(30).AddMinutes(1)));
        // Çıkış tarihi olmayan Yolda (olmaması gereken) sefer eklemeye kapalıdır.
        Assert.Equal(GridSeferEkDurumu.IrsaliyeEski, GridIrsaliyeKurali.EkDurumu(GridSeferDurum.Yolda, null, Cikis));
        Assert.Equal(GridSeferEkDurumu.Iptal, GridIrsaliyeKurali.EkDurumu(GridSeferDurum.Iptal, Cikis, Cikis));

        Assert.Null(GridIrsaliyeKurali.EkRetMesaji(GridSeferEkDurumu.Yukleniyor));
        Assert.Null(GridIrsaliyeKurali.EkRetMesaji(GridSeferEkDurumu.IrsaliyeyeEk));
        Assert.Equal("İrsaliye 30 günden eski; yeni sefer açın.", GridIrsaliyeKurali.EkRetMesaji(GridSeferEkDurumu.IrsaliyeEski));
        Assert.Equal("Sefer iptal edilmiş; sevk eklenemez.", GridIrsaliyeKurali.EkRetMesaji(GridSeferEkDurumu.Iptal));

        // Sorgu süzgecinin sınırı kuralla aynıdır: sınırdaki çıkış eklenebilir, bir dakika öncesi eklenemez.
        var simdi = new DateTime(2026, 11, 28, 12, 0, 0);
        var sinir = GridIrsaliyeKurali.EkSuresiBaslangici(simdi);
        Assert.Equal(GridSeferEkDurumu.IrsaliyeyeEk, GridIrsaliyeKurali.EkDurumu(GridSeferDurum.Yolda, sinir, simdi));
        Assert.Equal(GridSeferEkDurumu.IrsaliyeEski, GridIrsaliyeKurali.EkDurumu(GridSeferDurum.Yolda, sinir.AddMinutes(-1), simdi));
    }

    [Fact]
    public void Revizyon_EkVarsaBirArtar_KacKalemOlursaOlsun_EkYoksaDegismez()
    {
        Assert.Equal(0, GridIrsaliyeKurali.YeniRevizyonNo(0, 0));
        Assert.Equal(1, GridIrsaliyeKurali.YeniRevizyonNo(0, 1));
        Assert.Equal(1, GridIrsaliyeKurali.YeniRevizyonNo(0, 7));
        Assert.Equal(3, GridIrsaliyeKurali.YeniRevizyonNo(2, 3));
        Assert.Equal(2, GridIrsaliyeKurali.YeniRevizyonNo(2, 0));
    }

    [Fact]
    public void BaglamaSecimi_BirIle200Arasi_TekrarsizPozitif()
    {
        Assert.False(GridIrsaliyeKurali.BaglamaSecimiGecerli(null));
        Assert.False(GridIrsaliyeKurali.BaglamaSecimiGecerli([]));
        Assert.True(GridIrsaliyeKurali.BaglamaSecimiGecerli([5]));
        Assert.True(GridIrsaliyeKurali.BaglamaSecimiGecerli(Enumerable.Range(1, 200).ToList()));
        Assert.False(GridIrsaliyeKurali.BaglamaSecimiGecerli(Enumerable.Range(1, 201).ToList()));
        Assert.False(GridIrsaliyeKurali.BaglamaSecimiGecerli([3, 3]));
        Assert.False(GridIrsaliyeKurali.BaglamaSecimiGecerli([0, 1]));
    }

    [Fact]
    public void Etiketler_HerEnumDegerineTurkceMetin_EnumAdiYazilmaz()
    {
        Assert.Equal(["Yükleniyor", "Yolda", "İptal"], Enum.GetValues<GridSeferDurum>().Select(GridSeferEtiketleri.Durum));
        Assert.Equal(["Yolda", "Teslim Alındı", "Eksik Teslim", "Teslim Alınmadı", "Geri Alındı"],
            Enum.GetValues<GridSevkKaydiDurum>().Select(GridSeferEtiketleri.KayitDurumu));
        Assert.All(Enum.GetValues<GridSevkPartiTuru>(), t => Assert.NotEqual("-", GridSeferEtiketleri.PartiTuru(t)));
        Assert.Equal("Transfer Telafisi", GridSeferEtiketleri.PartiTuru(GridSevkPartiTuru.TransferTelafi));
    }

    [Fact]
    public void BelgeKalemi_HucrelerTrSatiri_EkIsareti_BirimToplamlari()
    {
        var eklendi = new DateTime(2026, 11, 28, 14, 5, 0);
        var ilk = Kalem(1, 10, "1", 6m, "Adet", ek: false);
        var ek = Kalem(2, 10, "1", 4m, "Adet", ek: true, eklenme: eklendi);
        var metre = Kalem(3, 11, "12", 2.5m, "Metre", ek: false);
        var silinmis = Kalem(4, null, "2", 1m, "Adet", ek: false);

        Assert.Equal(["1", "B-10", "Buchholz Rölesi", "1", "6", "Adet"], ilk.IrsaliyeHucreleri(1));
        Assert.Equal(["3", "B-11", "Buchholz Rölesi", "12", "2,5", "Metre", "0", "Yolda", "Test Kullanıcısı", "27.11.2026 08:00"],
            metre.RaporHucreleri(3));
        Assert.Null(ilk.EkIsareti);
        Assert.Equal("Sonradan eklendi 28.11.2026 14:05", ek.EkIsareti);

        // Aynı satırın iki kaydı tek kalemdir; satırı silinmiş kayıt ayrı kalemdir. Birim başına toplam.
        var toplamlar = GridSeferBelgeKurali.BirimToplamlari([ilk, ek, metre, silinmis]);
        Assert.Equal([("Adet", 2, 11m), ("Metre", 1, 2.5m)], toplamlar.Select(t => (t.Birim, t.KalemSayisi, t.Miktar)));
        Assert.Equal("3 kalem · 11 Adet, 2,5 Metre", GridSeferBelgeKurali.ToplamMetni(toplamlar));
        Assert.Equal("0 kalem", GridSeferBelgeKurali.ToplamMetni([]));
        Assert.Equal(("Rev. 2", ""), (GridSeferBelgeKurali.RevizyonMetni(2), GridSeferBelgeKurali.RevizyonMetni(0)));
        Assert.Equal("01.11.2026 – 28.11.2026 · Durum: Yolda · Arama: PA-500",
            GridSeferBelgeKurali.SuzgecAciklamasi(new(GridSeferDurum.Yolda, new(2026, 11, 1), new(2026, 11, 28), " PA-500 ", null, null)));
        Assert.Equal("Tüm tarihler", GridSeferBelgeKurali.SuzgecAciklamasi(new(null, null, null, null, null, null)));
    }

    [Fact]
    public void IrsaliyeVeRaporIstekleri_IzinleriVeOnaysizlik()
    {
        // İrsaliye şoförün tam TC kimlik numarasını içerir: irsaliye izni ve sefer ekranı R'si birlikte (AND).
        var irsaliye = new GridSeferIrsaliyeQuery();
        Assert.Equal("grid-sefer-irsaliye", YetkiKodlari.GridNakliye.GridSeferIrsaliye);
        Assert.Equal(MenuPermissionMatch.All, ((IRequiresMenuPermissions)irsaliye).PermissionMatch);
        Assert.Equal([(YetkiKodlari.GridNakliye.GridSeferIrsaliye, YetkiTipi.R), (YetkiKodlari.GridNakliye.GridSeferleri, YetkiTipi.R)],
            irsaliye.RequiredMenuPermissions.Select(x => (x.MenuKod, x.YetkiTipi)));
        Assert.True(RequestMenuPermissionResolver.HasServerDefinition(irsaliye));
        Assert.False((object)irsaliye is IRequireApproval or IAlwaysRequireApproval or IApprovalOperation);
        // Dosya uçları dışa aktarım hız sınırına kendiliğinden girer (yanıtı Result<DosyaIcerigi>).
        Assert.True(typeof(MediatR.IRequest<Result<DosyaIcerigi>>).IsAssignableFrom(typeof(GridSeferIrsaliyeQuery)));
        Assert.True(typeof(MediatR.IRequest<Result<DosyaIcerigi>>).IsAssignableFrom(typeof(GridSeferRaporuQuery)));
        Assert.True(typeof(MediatR.IRequest<Result<DosyaIcerigi>>).IsAssignableFrom(typeof(GridSeferDonemRaporuQuery)));
    }

    [Fact]
    public void YeniIstekler_Dogrulanir()
    {
        var bagla = new GridSeferKayitBaglaCommandValidator();
        Assert.True(bagla.Validate(new GridSeferKayitBaglaCommand { Id = 1, Version = 3, KayitIdler = [4, 5] }).IsValid);
        Assert.Equal(GridIrsaliyeKurali.BaglamaSayisiMesaji,
            Assert.Single(bagla.Validate(new GridSeferKayitBaglaCommand { Id = 1, Version = 3, KayitIdler = [] }).Errors).ErrorMessage);
        Assert.False(bagla.Validate(new GridSeferKayitBaglaCommand { Id = 1, Version = 3, KayitIdler = [.. Enumerable.Range(1, 201)] }).IsValid);
        Assert.Contains(bagla.Validate(new GridSeferKayitBaglaCommand { Id = 1, KayitIdler = [4] }).Errors,
            e => e.ErrorMessage == NakliyeTanimKurali.SurumEksikMesaji);

        var baglanabilir = new GridSeferBaglanabilirKayitlarQueryValidator();
        Assert.True(baglanabilir.Validate(new GridSeferBaglanabilirKayitlarQuery { Id = 1, Arama = "PA-500" }).IsValid);
        Assert.False(baglanabilir.Validate(new GridSeferBaglanabilirKayitlarQuery { Id = 1, Arama = new string('a', 101) }).IsValid);
        Assert.False(baglanabilir.Validate(new GridSeferBaglanabilirKayitlarQuery()).IsValid);

        Assert.False(new GridSeferIrsaliyeQueryValidator().Validate(new GridSeferIrsaliyeQuery()).IsValid);
        Assert.False(new GridSeferRaporuQueryValidator().Validate(new GridSeferRaporuQuery()).IsValid);

        var donem = new GridSeferDonemRaporuQueryValidator();
        Assert.True(donem.Validate(new GridSeferDonemRaporuQuery { Format = "excel", Durum = GridSeferDurum.Yolda }).IsValid);
        Assert.Equal(GridIrsaliyeKurali.RaporBicimiMesaji,
            Assert.Single(donem.Validate(new GridSeferDonemRaporuQuery { Format = "csv" }).Errors).ErrorMessage);
        Assert.False(donem.Validate(new GridSeferDonemRaporuQuery { Baslangic = new(2026, 11, 2), Bitis = new(2026, 11, 1) }).IsValid);
        Assert.False(donem.Validate(new GridSeferDonemRaporuQuery { Durum = (GridSeferDurum)9 }).IsValid);
    }

    [Fact]
    public void DonemExcel_SayfalarSutunlarVeSatirlarModeldenYazilir_PdflerUretilir()
    {
        var rapor = DonemRaporu();
        var dosyalar = new GridSeferRaporDosyaService();
        using var kitap = new XLWorkbook(new MemoryStream(dosyalar.DonemExcel(rapor)));
        Assert.Equal(["Seferler", "Araçlar", "Şoförler", "Kalemler"], kitap.Worksheets.Select(w => w.Name));

        void Basliklar(string sayfa, string[] beklenen) =>
            Assert.Equal(beklenen, Enumerable.Range(1, beklenen.Length).Select(c => kitap.Worksheet(sayfa).Cell(5, c).GetString()));
        Basliklar("Seferler", GridSeferRaporDosyaService.SeferlerBasliklari);
        Basliklar("Araçlar", GridSeferRaporDosyaService.AraclarBasliklari);
        Basliklar("Şoförler", GridSeferRaporDosyaService.SoforlerBasliklari);
        Basliklar("Kalemler", GridSeferRaporDosyaService.KalemlerBasliklari);
        Assert.Equal(["Sefer no", "İrsaliye no", "Rev.", "Durum", "Plaka", "Şoför", "Oluşturma", "Çıkış", "Proje sayısı",
                      "Kalem sayısı", "Toplam miktar", "Teslim alınan", "Yolda kalem"], GridSeferRaporDosyaService.SeferlerBasliklari);

        var seferler = kitap.Worksheet("Seferler");
        Assert.Equal(("GS-2026-000002", "IRS-2026-000001", 1, "Yolda", "34 ABC 123", "Deneme Şoför"),
            (seferler.Cell(6, 1).GetString(), seferler.Cell(6, 2).GetString(), seferler.Cell(6, 3).GetValue<int>(),
             seferler.Cell(6, 4).GetString(), seferler.Cell(6, 5).GetString(), seferler.Cell(6, 6).GetString()));
        Assert.Equal(("GS-2026-000001", "", "Yükleniyor"), (seferler.Cell(7, 1).GetString(), seferler.Cell(7, 2).GetString(), seferler.Cell(7, 4).GetString()));
        var kalemler = kitap.Worksheet("Kalemler");
        Assert.Equal(("PA-500", "Buchholz Rölesi", "Yolda", "Evet", "Hayır"),
            (kalemler.Cell(7, 3).GetString(), kalemler.Cell(6, 5).GetString(), kalemler.Cell(6, 11).GetString(),
             kalemler.Cell(7, 12).GetString(), kalemler.Cell(6, 12).GetString()));
        Assert.True(kalemler.Row(9).IsEmpty());
        Assert.Equal(("34 ABC 123", 2), (kitap.Worksheet("Araçlar").Cell(6, 1).GetString(), kitap.Worksheet("Araçlar").Cell(6, 2).GetValue<int>()));
        Assert.Contains("1 kalem toplamlara dahildir", seferler.Cell(3, 1).GetString());

        // PDF'ler aynı modelden üretilir (içerik hücre metinleriyle yukarıda sınanır).
        var belge = Belge();
        foreach (var pdf in new[] { dosyalar.IrsaliyePdf(belge, Cikis), dosyalar.SeferRaporuPdf(belge, Cikis), dosyalar.DonemPdf(rapor) })
            Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void DenetimSonrasiKurallar_BaglamaTarihi_IcerikDegisimi_KesimSonrasiGeriAlma()
    {
        var acilis = new DateTime(2026, 11, 20, 9, 0, 0);
        Assert.Equal(acilis.AddDays(-1), GridIrsaliyeKurali.BaglamaTarihSiniri(acilis));
        Assert.True(GridIrsaliyeKurali.BaglamaTarihiGecerli(acilis.AddDays(-1), acilis));
        Assert.True(GridIrsaliyeKurali.BaglamaTarihiGecerli(acilis.AddDays(5), acilis));
        Assert.False(GridIrsaliyeKurali.BaglamaTarihiGecerli(acilis.AddDays(-1).AddMinutes(-1), acilis));
        Assert.Equal("Bu sevk kaydı seferin açılışından önce yapılmış; bu araçla gitmiş olamaz.", GridIrsaliyeKurali.BaglamaTarihMesaji);

        // İçerik: miktar değişimi ya da geri alma; teslim dağıtımı (durum Yolda → Teslim Alındı) içerik değildir.
        Assert.True(GridIrsaliyeKurali.IcerikDegisti(10m, GridSevkKaydiDurum.Yolda, 6m, GridSevkKaydiDurum.Yolda));
        Assert.True(GridIrsaliyeKurali.IcerikDegisti(5m, GridSevkKaydiDurum.Yolda, 5m, GridSevkKaydiDurum.GeriAlindi));
        Assert.False(GridIrsaliyeKurali.IcerikDegisti(5m, GridSevkKaydiDurum.Yolda, 5m, GridSevkKaydiDurum.TeslimAlindi));
        Assert.False(GridIrsaliyeKurali.IcerikDegisti(5m, GridSevkKaydiDurum.Yolda, 5m, GridSevkKaydiDurum.TeslimAlinmadi));

        // Kesimden sonra geri alınan: kesimde vardı (ya da sonradan eklendi) ve geri alma kesimden sonra.
        var kesim = new DateTime(2026, 11, 21, 12, 0, 0);
        Assert.True(GridIrsaliyeKurali.KesimSonrasiGeriAlindi(GridSevkKaydiDurum.GeriAlindi, kesim.AddHours(-2), kesim.AddHours(1), false, kesim));
        Assert.True(GridIrsaliyeKurali.KesimSonrasiGeriAlindi(GridSevkKaydiDurum.GeriAlindi, kesim.AddHours(2), kesim.AddHours(3), true, kesim));
        // Kesimden önce geri alınmış kayıt irsaliyede hiç yer almadı (sonradan başka alanı yazılsa da).
        Assert.False(GridIrsaliyeKurali.KesimSonrasiGeriAlindi(GridSevkKaydiDurum.GeriAlindi, kesim.AddHours(-2), kesim.AddHours(-1), false, kesim));
        Assert.False(GridIrsaliyeKurali.KesimSonrasiGeriAlindi(GridSevkKaydiDurum.GeriAlindi, kesim.AddHours(-2), null, false, kesim));
        // Geri alma anı: geçişte yazılır, çıkışta boşalır, değişmeyen durumda korunur.
        var simdi = kesim.AddDays(1);
        Assert.Equal(simdi, GridIrsaliyeKurali.GeriAlinmaTarihi(GridSevkKaydiDurum.Yolda, GridSevkKaydiDurum.GeriAlindi, null, simdi));
        Assert.Null(GridIrsaliyeKurali.GeriAlinmaTarihi(GridSevkKaydiDurum.GeriAlindi, GridSevkKaydiDurum.Yolda, kesim, simdi));
        Assert.Equal(kesim, GridIrsaliyeKurali.GeriAlinmaTarihi(GridSevkKaydiDurum.GeriAlindi, GridSevkKaydiDurum.GeriAlindi, kesim, simdi));
        Assert.Null(GridIrsaliyeKurali.GeriAlinmaTarihi(GridSevkKaydiDurum.Yolda, GridSevkKaydiDurum.TeslimAlindi, null, simdi));
        Assert.False(GridIrsaliyeKurali.KesimSonrasiGeriAlindi(GridSevkKaydiDurum.Yolda, kesim.AddHours(-2), kesim.AddHours(1), false, kesim));
        Assert.Equal("İlk 50.000 kalem", GridIrsaliyeKurali.KalemSiniriMetni);
    }

    [Fact]
    public void DonemExcel_KisaltilmisKalemDokumu_IlkSatirdaBelirtilir()
    {
        using var kitap = new XLWorkbook(new MemoryStream(new GridSeferRaporDosyaService().DonemExcel(DonemRaporu() with { KalemlerKisaltildi = true })));
        Assert.Contains(GridIrsaliyeKurali.KalemSiniriMetni, kitap.Worksheet("Kalemler").Cell(1, 1).GetString());
        Assert.DoesNotContain(GridIrsaliyeKurali.KalemSiniriMetni, kitap.Worksheet("Seferler").Cell(1, 1).GetString());
    }

    /// <summary>İrsaliye yanıtı (tam TC) saklanmaz: yalnız bu uçta Cache-Control: no-store; sefer raporunda yok.</summary>
    [Fact]
    public async Task IrsaliyeUcu_CacheControlNoStore_YalnizBuUcta()
    {
        var dosya = Result<DosyaIcerigi>.Success(DosyaIcerigi.Pdf([0x25, 0x50, 0x44, 0x46], "Irsaliye_IRS-2026-000001.pdf"));
        Microsoft.AspNetCore.Mvc.ControllerContext Baglam() => new() { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };

        var irsaliye = new _3K_API.Controllers.GridSeferleriController(new SabitMediator(dosya)) { ControllerContext = Baglam() };
        var sonuc = await irsaliye.Irsaliye(1, CancellationToken.None);
        Assert.IsType<Microsoft.AspNetCore.Mvc.FileContentResult>(sonuc);
        Assert.Equal("no-store", irsaliye.Response.Headers.CacheControl.ToString());

        var rapor = new _3K_API.Controllers.GridSeferleriController(new SabitMediator(dosya)) { ControllerContext = Baglam() };
        await rapor.Rapor(1, CancellationToken.None);
        Assert.Equal(string.Empty, rapor.Response.Headers.CacheControl.ToString());
    }

    /// <summary>Her isteğe aynı dosya sonucunu döndüren MediatR (controller testi için).</summary>
    private sealed class SabitMediator(Result<DosyaIcerigi> sonuc) : MediatR.IMediator
    {
        public Task<TResponse> Send<TResponse>(MediatR.IRequest<TResponse> request, CancellationToken cancellationToken = default) =>
            Task.FromResult((TResponse)(object)sonuc);
        public Task Send<TRequest>(TRequest request, CancellationToken cancellationToken = default) where TRequest : MediatR.IRequest =>
            Task.CompletedTask;
        public Task<object?> Send(object request, CancellationToken cancellationToken = default) => Task.FromResult<object?>(sonuc);
        public IAsyncEnumerable<TResponse> CreateStream<TResponse>(MediatR.IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task Publish(object notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : MediatR.INotification => Task.CompletedTask;
    }

    // ===================== Örnek veri (uydurma) =====================

    private static GridSeferBelgeKalemi Kalem(int id, int? satir, string sandik, decimal miktar, string birim, bool ek, DateTime? eklenme = null,
        GridSevkKaydiDurum durum = GridSevkKaydiDurum.Yolda, string projeNo = "PA-500") =>
        new(id, satir, projeNo, $"B-{satir ?? id}", "Buchholz Rölesi\n\\Buchholz Relay", sandik, 1, miktar, birim, 0m, durum, ek,
            ek ? eklenme : null, new DateTime(2026, 11, 27, 8, 0, 0), "Test Kullanıcısı");

    internal static GridSeferBelgesi Belge() => new()
    {
        SeferId = 2,
        SeferNo = "GS-2026-000002",
        Durum = GridSeferDurum.Yolda,
        IrsaliyeNo = "IRS-2026-000001",
        IrsaliyeTarihi = Cikis,
        IrsaliyeRevizyonNo = 1,
        AracPlaka = "34 ABC 123",
        SoforAdSoyad = "Deneme Şoför",
        SoforTcKimlikNo = GridIrsaliyeKurali.KimlikKayitliDegil,
        OlusturmaTarihi = Cikis.AddHours(-2),
        CikisTarihi = Cikis,
        Projeler =
        [
            new("PA-500", "Örnek Müşteri", [Kalem(1, 10, "1", 6m, "Adet", false), Kalem(2, 10, "1", 4m, "Adet", true, Cikis.AddDays(1))]),
            new("PA-501", "-", [Kalem(3, 11, "12", 2.5m, "Metre", false, projeNo: "PA-501")])
        ]
    };

    private static GridSeferDonemRaporu DonemRaporu() => new("Tüm tarihler", Cikis.AddDays(2),
    [
        new(2, "GS-2026-000002", "IRS-2026-000001", 1, GridSeferDurum.Yolda, "34 ABC 123", "Deneme Şoför", Cikis.AddHours(-2), Cikis,
            1, 2, 10m, 0m, 2, 1,
            [Kalem(1, 10, "1", 6m, "Adet", false), Kalem(2, 10, "1", 4m, "Adet", true, Cikis.AddDays(1))]),
        new(1, "GS-2026-000001", null, 0, GridSeferDurum.Yukleniyor, "34 ABC 123", "Deneme Şoför", Cikis.AddHours(-3), null,
            1, 1, 2m, 0m, 1, 0, [Kalem(3, 11, "2", 2m, "Adet", false)])
    ]);
}
