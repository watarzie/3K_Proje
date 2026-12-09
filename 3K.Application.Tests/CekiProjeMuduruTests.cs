using ClosedXML.Excel;
using MediatR;
using _3K.Application.Features.CekiIslemleri.Commands;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Services.Cekiler;

namespace _3K.Application.Tests;

/// <summary>
/// Çekiden proje müdürü okuma ve ana çeki yüklemesinde atama (Madde 2, K-065), revizyonun müdürü yalnız bilgi olarak
/// göstermesi (K-066). Çalışma kitapları testte ClosedXML ile üretilir; adlar sentetiktir. Eşleşme kuralının ayrıntısı
/// <see cref="ProjeMuduruEslesmeKuraliTests"/>'te, veritabanı davranışı (yazılış hatırlama, eşzamanlı atama, uçtan uca
/// yükleme) <see cref="ProjeMuduruPostgresTests"/>'tedir.
/// </summary>
public sealed class CekiProjeMuduruTests
{
    private const string CekiListesi = "ÇEKİ LİSTESİ (1)";

    [Fact]
    public void OkuProjeMuduru_GercekDuzen_B9EtiketF9IkiNoktaG9Ad()
    {
        using var kitap = Kitap(CekiListesi, (9, 2, "Project Manager"), (9, 6, ":"), (9, 7, "Deneme Müdür"));
        Assert.Equal("Deneme Müdür", CekiExcelOkuyucu.OkuProjeMuduru(kitap));
    }

    [Theory]
    [InlineData("Proje Müdürü")]
    [InlineData("PROJE MÜDÜRÜ:")]
    [InlineData("proje mudurU")]
    [InlineData("PROJECT  MANAGER :")]
    public void OkuProjeMuduru_TurkceVeYazimFarkliEtiketiTanir(string etiket)
    {
        using var kitap = Kitap(CekiListesi, (5, 1, etiket), (5, 3, "Deneme Müdür"));
        Assert.Equal("Deneme Müdür", CekiExcelOkuyucu.OkuProjeMuduru(kitap));
    }

    [Fact]
    public void OkuProjeMuduru_IkiNoktaHucresiBosVeyaYok_SagdakiIlkDoluHucre()
    {
        using var kitap = Kitap(CekiListesi, (9, 2, "Project Manager"), (9, 7, "Deneme Müdür"));
        Assert.Equal("Deneme Müdür", CekiExcelOkuyucu.OkuProjeMuduru(kitap));
    }

    [Fact]
    public void OkuProjeMuduru_IkiNoktaVeAdAyniHucrede_GorunenAdTemizler()
    {
        using var kitap = Kitap(CekiListesi, (9, 2, "Project Manager"), (9, 6, ": Deneme Müdür"));
        var ham = CekiExcelOkuyucu.OkuProjeMuduru(kitap);
        Assert.Equal(": Deneme Müdür", ham);
        Assert.Equal("Deneme Müdür", ProjeMuduruAdKurali.GorunenAd(ham));
    }

    [Fact]
    public void OkuProjeMuduru_EtiketVarDegerYok_Bos()
    {
        using var kitap = Kitap(CekiListesi, (9, 2, "Project Manager"), (9, 6, ":"));
        Assert.Null(CekiExcelOkuyucu.OkuProjeMuduru(kitap));
    }

    [Fact]
    public void OkuProjeMuduru_IkiNoktadanSonraAdBos_UzaktakiEtiketAdSayilmaz()
    {
        // G9 boş, J9 "Date:": değer yalnız ':' hücresinin hemen sağındaki iki hücrede aranır; tarih etiketi ad sanılmaz.
        using var kitap = Kitap(CekiListesi, (9, 2, "Project Manager"), (9, 6, ":"), (9, 10, "Date:"), (9, 11, "01.12.2026"));
        Assert.Null(CekiExcelOkuyucu.OkuProjeMuduru(kitap));
    }

    [Fact]
    public void OkuProjeMuduru_IkiNoktadanSonraBirHucreKayma_AdOkunur()
    {
        // G9 boş, H9 ad: bir sütun kayması (birleştirilmiş ya da kaydırılmış hücre) tolere edilir.
        using var kitap = Kitap(CekiListesi, (9, 2, "Project Manager"), (9, 6, ":"), (9, 8, "Deneme Müdür"));
        Assert.Equal("Deneme Müdür", CekiExcelOkuyucu.OkuProjeMuduru(kitap));
    }

    [Theory]
    [InlineData("Date:")]
    [InlineData("Tarih: 01.12.2026")]
    [InlineData("Customer")]
    [InlineData("MÜŞTERİ")]
    public void OkuProjeMuduru_DegerYerineEtiketVar_Bos(string etiket)
    {
        // ':' hücresinin sağında ya da ':' hücresi yokken ilk dolu hücrede etiket görünen metin ad değildir.
        using var ikiNoktali = Kitap(CekiListesi, (9, 2, "Project Manager"), (9, 6, ":"), (9, 7, etiket));
        Assert.Null(CekiExcelOkuyucu.OkuProjeMuduru(ikiNoktali));
        using var ikiNoktasiz = Kitap(CekiListesi, (9, 2, "Project Manager"), (9, 9, etiket), (9, 10, "Deneme Müdür"));
        Assert.Null(CekiExcelOkuyucu.OkuProjeMuduru(ikiNoktasiz));
    }

    [Fact]
    public void OkuProjeMuduru_EtiketAramaAlaniDisinda_Bos()
    {
        // Etiket ilk 20 satırın 1–6. sütunlarında aranır; aşağıdaki ya da sağdaki metin müdür sayılmaz.
        using var kitap = Kitap(CekiListesi, (21, 2, "Project Manager"), (21, 7, "Deneme Müdür"), (9, 7, "Project Manager"), (9, 9, "Başka Ad"));
        Assert.Null(CekiExcelOkuyucu.OkuProjeMuduru(kitap));
    }

    [Fact]
    public void OkuProjeMuduru_CekiListesiSayfasiYok_Bos()
    {
        using var kitap = Kitap("ÇIKTI SAYFASI", (9, 2, "Project Manager"), (9, 7, "Deneme Müdür"));
        Assert.Null(CekiExcelOkuyucu.OkuProjeMuduru(kitap));
    }

    [Fact]
    public void OkuProjeMuduru_YedekCekiSheet1Bicimi_OkunmazBos()
    {
        // Yedek çeki (Sheet1) biçiminde müdür yoktur; etiket bulunsa da yalnız "ÇEKİ LİSTESİ" sayfası okunur.
        using var kitap = Kitap("Sheet1", (9, 2, "Project Manager"), (9, 7, "Deneme Müdür"));
        Assert.Null(CekiExcelOkuyucu.OkuProjeMuduru(kitap));
    }

    [Fact]
    public void OkuCiktiImportBilgisi_RevizyonDosyasindakiMuduruTasir()
    {
        using var kitap = Kitap("ÇIKTI SAYFASI", (1, 1, "FB NO"), (1, 2, "PA-DENEME"), (5, 11, "CHECK"),
            (6, 1, "1"), (6, 3, "B-1"), (6, 4, "Ürün"), (6, 5, "1"), (6, 6, "2"), (6, 7, "Adet"), (6, 11, "U"));
        var liste = kitap.AddWorksheet(CekiListesi);
        liste.Cell(9, 2).Value = "Project Manager";
        liste.Cell(9, 6).Value = ":";
        liste.Cell(9, 7).Value = "Deneme Müdür";

        Assert.Equal("Deneme Müdür", CekiExcelOkuyucu.OkuCiktiImportBilgisi(kitap).ProjeMuduru);
    }

    [Fact]
    public void Atama_AdTekKullaniciyaIner_AtanirHamAdIzeYazilir()
    {
        var proje = new Proje { ProjeNo = "PA-DENEME" };

        var sonuc = CekiYuklemeService.ProjeMuduruAta(proje, Kural().Eslestir(" : deneme  MUDUR"));

        Assert.Equal(("deneme MUDUR", "Deneme Müdür", ProjeMuduruDurumu.Atandi, (int?)4),
            (sonuc.CekidekiAd, sonuc.KullaniciAdSoyad, sonuc.Durum, sonuc.KullaniciId));
        // Proje kullanıcıya bağlanır; iz alanı çekide yazıldığı (görünen) biçimi tutar.
        Assert.Equal((4, "deneme MUDUR"), (proje.ProjeMuduruKullaniciId!.Value, proje.ProjeMuduru));
    }

    [Fact]
    public void Atama_HatirlananYazilis_AdSoyaddanOnceGelir()
    {
        // "Deneme Müdür" yazılışı elle 9 numaralı kullanıcıya hatırlatılmış: AdSoyad'ı aynı olan 4 değil, 9 atanır.
        var proje = new Proje { ProjeNo = "PA-DENEME" };

        var sonuc = CekiYuklemeService.ProjeMuduruAta(proje, Kural(("DENEME MUDUR", 9)).Eslestir("Deneme Müdür"));

        Assert.Equal((ProjeMuduruDurumu.Atandi, "Kısaltma Sahibi"), (sonuc.Durum, sonuc.KullaniciAdSoyad));
        Assert.Equal(9, proje.ProjeMuduruKullaniciId);
    }

    [Fact]
    public void Atama_AdHicbirKullaniciyaInmez_AtanmazHamAdIzeYazilir()
    {
        var proje = new Proje { ProjeNo = "PA-DENEME" };

        var sonuc = CekiYuklemeService.ProjeMuduruAta(proje, Kural().Eslestir("Eşleşmeyen Ad"));

        Assert.Equal(("Eşleşmeyen Ad", (string?)null, ProjeMuduruDurumu.KullaniciBulunamadi),
            (sonuc.CekidekiAd, sonuc.KullaniciAdSoyad, sonuc.Durum));
        // Kullanıcı oluşturulmaz; ham ad, elle atamada yazılışın hatırlanması için ize yazılır.
        Assert.Equal(((int?)null, "Eşleşmeyen Ad"), (proje.ProjeMuduruKullaniciId, proje.ProjeMuduru));
    }

    [Fact]
    public void Atama_AdBirdenCokKullaniciyaIner_Atanmaz()
    {
        var proje = new Proje { ProjeNo = "PA-DENEME" };

        var sonuc = CekiYuklemeService.ProjeMuduruAta(proje, Kural().Eslestir("ortak ad"));

        Assert.Equal(ProjeMuduruDurumu.BirdenCokKullanici, sonuc.Durum);
        Assert.Equal(((int?)null, "ortak ad"), (proje.ProjeMuduruKullaniciId, proje.ProjeMuduru));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData(":")]
    [InlineData("Denеme Müdür")]
    public void Atama_CekideMudurYok_ProjeMudursuzKalir(string? hamAd)
    {
        var proje = new Proje { ProjeNo = "PA-DENEME" };

        var sonuc = CekiYuklemeService.ProjeMuduruAta(proje, Kural().Eslestir(hamAd));

        Assert.Equal(((string?)null, ProjeMuduruDurumu.CekideYok), (sonuc.CekidekiAd, sonuc.Durum));
        Assert.Null(proje.ProjeMuduruKullaniciId);
        Assert.Null(proje.ProjeMuduru);
    }

    [Fact]
    public void Atama_ProjeninMuduruVarsa_KorunurIzDegismez()
    {
        // Bağlanılan projenin müdürü (elle atanmış olabilir) çekideki eşleşen başka adla değişmez.
        var proje = new Proje { ProjeNo = "PA-DENEME", ProjeMuduruKullaniciId = 9, ProjeMuduru = "Kayıtlı Ad" };

        var sonuc = CekiYuklemeService.ProjeMuduruAta(proje, Kural().Eslestir("Deneme Müdür"));

        Assert.Equal(ProjeMuduruDurumu.MevcutKorundu, sonuc.Durum);
        Assert.Equal((9, "Kayıtlı Ad"), (proje.ProjeMuduruKullaniciId!.Value, proje.ProjeMuduru));
    }

    [Fact]
    public void ProjeMuduruHareketi_MetinKullaniciVeKaynagiTasir()
    {
        var proje = new Proje { Id = 3, ProjeNo = "PA-DENEME" };
        var ilk = ProjeMuduruHareketi.Atandi(proje, 12, "Deneme Müdür", eskiAdSoyad: null, aktorKullaniciId: 7, "çeki yüklemesi");
        var degisen = ProjeMuduruHareketi.Atandi(proje, 12, "Deneme Müdür", eskiAdSoyad: "Eski Müdür", aktorKullaniciId: 7, "elle");
        var kaldirilan = ProjeMuduruHareketi.Kaldirildi(proje, "Deneme Müdür", aktorKullaniciId: 7);

        Assert.Equal((3, "Proje", "3", "PA-DENEME", 7, (int?)null), (ilk.ProjeId, ilk.ReferansTipi, ilk.ReferansId, ilk.ReferansMetni, ilk.KullaniciId, ilk.IslemTipiId));
        Assert.Equal(("Proje Müdürü Atandı", "Yok", "Deneme Müdür"), (ilk.Islem, ilk.EskiDeger, ilk.YeniDeger));
        Assert.Equal("Proje müdürü atandı: kullanıcı #12; çeki yüklemesi.", ilk.Aciklama);
        Assert.Equal(("Eski Müdür", "Proje müdürü atandı: kullanıcı #12; elle."), (degisen.EskiDeger, degisen.Aciklama));
        Assert.Equal(("Proje Müdürü Kaldırıldı", "Deneme Müdür", "Yok", "Proje müdürü kaldırıldı; elle."),
            (kaldirilan.Islem, kaldirilan.EskiDeger, kaldirilan.YeniDeger, kaldirilan.Aciklama));
    }

    [Theory]
    [InlineData(ProjeMuduruDurumu.Atandi, "Deneme Müdür", "Deneme Müdür", null)]
    [InlineData(ProjeMuduruDurumu.KullaniciBulunamadi, "Eşleşmeyen Ad", null, CekiYuklemeSonucu.KullaniciBulunamadiMesaji)]
    [InlineData(ProjeMuduruDurumu.CekideYok, null, null, CekiYuklemeSonucu.CekideMudurYokMesaji)]
    [InlineData(ProjeMuduruDurumu.MevcutKorundu, "Başka Ad", "Kayıtlı Müdür", null)]
    [InlineData(ProjeMuduruDurumu.BirdenCokKullanici, "Ortak Ad", null, CekiYuklemeSonucu.BirdenCokKullaniciMesaji)]
    public async Task Handler_SonucMuduruTasir_AtanmayanYuklemeyiBildirir(
        ProjeMuduruDurumu durum, string? ad, string? adSoyad, string? uyari)
    {
        var uow = new OrtakMemoryUow();
        uow.Repo<Proje>().Rows.Add(new Proje { Id = 3, ProjeNo = "PA-DENEME" });
        var yukleme = new SabitYukleme(new CekiYuklemeSonucu
        {
            Ceki = new Ceki { Id = 5, ProjeId = 3 },
            ProjeMuduruAdi = ad,
            ProjeMuduruKullaniciAdSoyad = adSoyad,
            ProjeMuduruDurumu = durum
        });

        var sonuc = await new CekiYukleCommandHandler(yukleme, new BosSorgu(), uow, new BosYayinci())
            .Handle(new CekiYukleCommand { DosyaAdi = "ceki.xlsx", ExcelDosya = Stream.Null, KullaniciId = 7 }, CancellationToken.None);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((ad, adSoyad, durum),
            (sonuc.Value!.ProjeMuduruAdi, sonuc.Value.ProjeMuduruKullaniciAdSoyad, sonuc.Value.ProjeMuduruDurumu));
        Assert.Equal(uyari, CekiYuklemeSonucu.DurumMesaji(durum));
        if (uyari is not null)
            Assert.Contains(uyari, sonuc.Value.Mesaj, StringComparison.Ordinal);
        foreach (var mesaj in new[] { CekiYuklemeSonucu.KullaniciBulunamadiMesaji, CekiYuklemeSonucu.CekideMudurYokMesaji,
                     CekiYuklemeSonucu.BirdenCokKullaniciMesaji }.Where(m => m != uyari))
            Assert.DoesNotContain(mesaj, sonuc.Value.Mesaj, StringComparison.Ordinal);
    }

    [Fact]
    public void RevizyonOnizlemeButunlugu_MudurBilgisiOzeteGirmez()
    {
        // Müdür bilgisi revizyonun uyguladığı değişiklik değildir (K-066): ön izleme ile onay arasında müdür elle
        // değişse de onaylanan satır değişiklikleri geçerli kalır.
        var onizleme = new CekiRevizyonOnizlemeSonuc { ProjeId = 3, AnaCekiId = 5, UygulanabilirMi = true };
        var ozet = CekiRevizyonOnizlemeButunlugu.HashOlustur(onizleme);

        onizleme.CekidekiProjeMuduru = "Deneme Müdür";
        onizleme.KayitliProjeMuduru = "Kayıtlı Müdür";
        onizleme.ProjeMuduruFarkli = true;

        Assert.True(CekiRevizyonOnizlemeButunlugu.HashDogrula(onizleme, ozet));
    }

    private static XLWorkbook Kitap(string sayfa, params (int Satir, int Sutun, string Deger)[] hucreler)
    {
        var kitap = new XLWorkbook();
        var ws = kitap.AddWorksheet(sayfa);
        foreach (var (satir, sutun, deger) in hucreler)
            ws.Cell(satir, sutun).Value = deger;
        return kitap;
    }

    /// <summary>
    /// Sentetik kullanıcılar: 4 "Deneme Müdür", 9 "Kısaltma Sahibi", 11 ve 12 aynı adı taşıyan "Ortak Ad"; isteğe bağlı
    /// hatırlanan yazılışlarla.
    /// </summary>
    private static ProjeMuduruEslesmeKurali Kural(params (string Anahtar, int KullaniciId)[] yazilislar) => new(
        yazilislar.Select(y => new KeyValuePair<string, int>(y.Anahtar, y.KullaniciId)),
        [new(4, "Deneme Müdür"), new(9, "Kısaltma Sahibi"), new(11, "Ortak Ad"), new(12, "ORTAK  AD")]);

    private sealed class SabitYukleme(CekiYuklemeSonucu sonuc) : ICekiYuklemeService
    {
        public Task<CekiYuklemeSonucu> CekiYukleAsync(Stream excelDosya, string dosyaAdi, CancellationToken cancellationToken = default) =>
            Task.FromResult(sonuc);
    }

    private sealed class BosSorgu : ICekiSorguService
    {
        public Task<IEnumerable<CekiSatiri>> GetCekiSatirlariAsync(int cekiId) => Task.FromResult<IEnumerable<CekiSatiri>>([]);
    }

    private sealed class BosYayinci : IPublisher
    {
        public Task Publish(object notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification => Task.CompletedTask;
    }
}
