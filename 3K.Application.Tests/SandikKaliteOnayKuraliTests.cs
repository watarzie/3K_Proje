using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Validators;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık kalite onayının saf kuralı (<see cref="SandikKaliteOnayKurali"/>): geçerlilik matrisi, sandığın açılış/kapanış
/// yaşam döngüsüyle birlikte (kapanma tarihi <see cref="SandikDurumOlayKurali.KapanmaTarihi"/>'nden), verilebilirlik,
/// kaldırma gerekçesi, kapatma ve onayı düşüren içerik alanları; doğrulayıcılar aynı kuralı kullanır.
/// </summary>
public sealed class SandikKaliteOnayKuraliTests
{
    private static readonly DateTime Kapanis = new(2026, 11, 28, 10, 15, 30);

    [Theory]
    [InlineData((int)SandikDurum.Kapandi, true)]
    [InlineData((int)SandikDurum.Sevkedildi, true)]
    [InlineData((int)SandikDurum.Hazirlaniyor, false)]
    [InlineData((int)SandikDurum.Bos, false)]
    public void GecerliMi_YalnizKapaliVeSevkliSandiktaAyniKapanistaGecerlidir(int durumId, bool beklenen)
    {
        var onay = new SandikKaliteOnayi { KapanmaTarihi = Kapanis };
        Assert.Equal(beklenen, SandikKaliteOnayKurali.GecerliMi(onay, durumId, Kapanis));
    }

    [Fact]
    public void GecerliMi_FarkliKapanisVeKapatilmisKayitGecersizdir()
    {
        var onay = new SandikKaliteOnayi { KapanmaTarihi = Kapanis };
        // Sandık açılıp yeniden kapandı: yeni kapanma tarihi onayın taşıdığıyla aynı değil.
        Assert.False(SandikKaliteOnayKurali.GecerliMi(onay, (int)SandikDurum.Kapandi, Kapanis.AddMinutes(5)));
        Assert.False(SandikKaliteOnayKurali.GecerliMi(onay, (int)SandikDurum.Kapandi, null));

        SandikKaliteOnayKurali.Kapat(onay, SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, 7, Kapanis.AddHours(1), "Kapak hasarlı");
        Assert.False(SandikKaliteOnayKurali.GecerliMi(onay, (int)SandikDurum.Kapandi, Kapanis));
    }

    [Fact]
    public void GecerliMi_EskiKayittaIkiKapanmaTarihiDeBossaGecerlidir()
    {
        var onay = new SandikKaliteOnayi { KapanmaTarihi = null };
        Assert.True(SandikKaliteOnayKurali.GecerliMi(onay, (int)SandikDurum.Kapandi, null));
        Assert.True(SandikKaliteOnayKurali.GecerliMi(onay, (int)SandikDurum.Sevkedildi, null));
        Assert.False(SandikKaliteOnayKurali.GecerliMi(onay, (int)SandikDurum.Kapandi, Kapanis));
        Assert.False(SandikKaliteOnayKurali.GecerliMi(onay, (int)SandikDurum.Hazirlaniyor, null));
    }

    /// <summary>
    /// Geçmiş durumu: kapatılmış kayıt sandık ne olursa olsun Kaldırıldı; açık kayıt geçerlilik kuralına göre Geçerli ya da
    /// (sandık geri açıldı/yeniden kapandı) Düştü. Sözleşme sayıları sabittir.
    /// </summary>
    [Fact]
    public void GecmisDurumu_KaldirilmisGecerliVeDusmusAyrilir()
    {
        Assert.Equal((1, 2, 3), ((int)SandikKaliteOnayGecmisDurumu.Gecerli, (int)SandikKaliteOnayGecmisDurumu.Kaldirildi,
            (int)SandikKaliteOnayGecmisDurumu.Dustu));
        var acik = new SandikKaliteOnayi { KapanmaTarihi = Kapanis };
        Assert.Equal(SandikKaliteOnayGecmisDurumu.Gecerli,
            SandikKaliteOnayKurali.GecmisDurumu(acik, (int)SandikDurum.Sevkedildi, Kapanis));
        Assert.Equal(SandikKaliteOnayGecmisDurumu.Dustu,
            SandikKaliteOnayKurali.GecmisDurumu(acik, (int)SandikDurum.Hazirlaniyor, null));
        Assert.Equal(SandikKaliteOnayGecmisDurumu.Dustu,
            SandikKaliteOnayKurali.GecmisDurumu(acik, (int)SandikDurum.Kapandi, Kapanis.AddMinutes(5)));

        var kapali = new SandikKaliteOnayi { KapanmaTarihi = Kapanis };
        SandikKaliteOnayKurali.Kapat(kapali, SandikKaliteOnayKaldirmaTuru.IcerikDegisti, null, Kapanis.AddHours(1));
        Assert.Equal(SandikKaliteOnayGecmisDurumu.Kaldirildi,
            SandikKaliteOnayKurali.GecmisDurumu(kapali, (int)SandikDurum.Kapandi, Kapanis));
        Assert.Equal(SandikKaliteOnayGecmisDurumu.Kaldirildi,
            SandikKaliteOnayKurali.GecmisDurumu(kapali, (int)SandikDurum.Hazirlaniyor, null));
    }

    /// <summary>
    /// Sandığın gerçek durum geçişleri kapanma tarihini <see cref="SandikDurumOlayKurali"/> ile yürütür: sevk ve sevkiyat
    /// geri alınarak kilit açma onayı korur; geri açma düşürür; yeniden kapanma onayı geri getirmez.
    /// </summary>
    [Fact]
    public void YasamDongusu_SevkteVeKilitAcmadaKorunurGeriAcmadaDuserYenidenKapanmadaDonmez()
    {
        var sandik = new Sandik { DurumId = (int)SandikDurum.Kapandi, KapanmaTarihi = Kapanis };
        var onay = new SandikKaliteOnayi { KapanmaTarihi = sandik.KapanmaTarihi };
        Assert.True(SandikKaliteOnayKurali.GecerliMi(onay, sandik));

        Gec(sandik, (int)SandikDurum.Sevkedildi, Kapanis.AddDays(1));
        Assert.True(SandikKaliteOnayKurali.GecerliMi(onay, sandik));
        Gec(sandik, (int)SandikDurum.Kapandi, Kapanis.AddDays(2));
        Assert.True(SandikKaliteOnayKurali.GecerliMi(onay, sandik));

        Gec(sandik, (int)SandikDurum.Hazirlaniyor, Kapanis.AddDays(3));
        Assert.False(SandikKaliteOnayKurali.GecerliMi(onay, sandik));
        Gec(sandik, (int)SandikDurum.Kapandi, Kapanis.AddDays(4));
        Assert.False(SandikKaliteOnayKurali.GecerliMi(onay, sandik));

        static void Gec(Sandik s, int yeni, DateTime simdi)
        {
            s.KapanmaTarihi = SandikDurumOlayKurali.KapanmaTarihi(s.KapanmaTarihi, s.DurumId, yeni, simdi);
            s.DurumId = yeni;
        }
    }

    [Theory]
    [InlineData((int)SandikDurum.Kapandi, null)]
    [InlineData((int)SandikDurum.Bos, SandikKaliteOnayKurali.YalnizKapaliMesaji)]
    [InlineData((int)SandikDurum.Hazirlaniyor, SandikKaliteOnayKurali.YalnizKapaliMesaji)]
    [InlineData((int)SandikDurum.Sevkedildi, SandikKaliteOnayKurali.YalnizKapaliMesaji)]
    public void VerilebilirlikHatasi_YalnizKapandiSandigaVerilir(int durumId, string? beklenen) =>
        Assert.Equal(beklenen, SandikKaliteOnayKurali.VerilebilirlikHatasi(durumId));

    [Theory]
    [InlineData(null, SandikKaliteOnayKurali.GerekceBosMesaji)]
    [InlineData("", SandikKaliteOnayKurali.GerekceBosMesaji)]
    [InlineData("   ", SandikKaliteOnayKurali.GerekceBosMesaji)]
    [InlineData("Kapak hasarlı", null)]
    public void KaldirmaGerekcesiHatasi_GerekceZorunlu(string? gerekce, string? beklenen) =>
        Assert.Equal(beklenen, SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(gerekce));

    [Fact]
    public void KaldirmaGerekcesiHatasi_SinirKirpildiktanSonraSayilir()
    {
        var sinir = new string('a', SandikKaliteOnayKurali.GerekceEnFazlaUzunluk);
        Assert.Null(SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(sinir));
        Assert.Null(SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi($"  {sinir}  "));
        Assert.Equal(SandikKaliteOnayKurali.GerekceUzunMesaji, SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(sinir + "a"));
    }

    [Fact]
    public void Kapat_KaldiraniTarihiTuruYazarGerekceyiYalnizElleKaldirmadaSaklar()
    {
        var tarih = Kapanis.AddHours(2);
        var elle = new SandikKaliteOnayi();
        SandikKaliteOnayKurali.Kapat(elle, SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, 7, tarih, "  Kapak hasarlı  ");
        Assert.Equal((tarih, (int?)1, (int?)7, "Kapak hasarlı"),
            (elle.KaldirmaTarihi!.Value, elle.KaldirmaTuruId, elle.KaldiranKullaniciId, elle.KaldirmaGerekcesi));

        var icerik = new SandikKaliteOnayi();
        SandikKaliteOnayKurali.Kapat(icerik, SandikKaliteOnayKaldirmaTuru.IcerikDegisti, null, tarih, "yok sayılır");
        Assert.Equal(((int?)3, (int?)null, (string?)null), (icerik.KaldirmaTuruId, icerik.KaldiranKullaniciId, icerik.KaldirmaGerekcesi));
    }

    [Fact]
    public void IcerikOzeti_UrunVeMiktarDegisirseFarkliUrunBilgisiVeKirilimlarDegisirseAyni()
    {
        SandikIcerik Satir() => new()
        {
            Id = 5, SandikId = 1, CekiSatiriId = 9, TahsisMiktari = 5, KonulanAdet = 5, Miktar = 0, BarkodNo = "B", Isim = "Ürün"
        };
        var ozet = SandikKaliteOnayKurali.IcerikOzeti(Satir());

        var bilgi = Satir();
        bilgi.UrunBilgisi = "SN-123";
        bilgi.Aciklama = "not";
        bilgi.KaynakProjeNo = "PA-1";
        bilgi.StokKarsilanan = 2;
        bilgi.AktifGridSevkKarsilananMiktari = 1;
        bilgi.KonulanAdet = 5.000m;
        // Planlama miktarı ve ondan türeyen eksik fiziksel içeriği değiştirmez; onay düşmez.
        bilgi.TahsisMiktari = 6;
        bilgi.EksikAdet = 1;
        Assert.Equal(ozet, SandikKaliteOnayKurali.IcerikOzeti(bilgi));

        foreach (var degistir in new Action<SandikIcerik>[]
                 {
                     i => i.KonulanAdet = 4, i => i.Miktar = 2, i => i.SandikId = 2, i => i.CekiSatiriId = 10,
                     i => i.BarkodNo = "C", i => i.Isim = "Başka", i => i.BirimId = 2
                 })
        {
            var satir = Satir();
            degistir(satir);
            Assert.NotEqual(ozet, SandikKaliteOnayKurali.IcerikOzeti(satir));
        }
        Assert.Equal(7, SandikKaliteOnayKurali.IcerikAlanlari.Count);
        Assert.DoesNotContain(nameof(SandikIcerik.TahsisMiktari), SandikKaliteOnayKurali.IcerikAlanlari);
        Assert.DoesNotContain(nameof(SandikIcerik.EksikAdet), SandikKaliteOnayKurali.IcerikAlanlari);
    }

    [Fact]
    public void Validatorler_AyniKuraliKullanir()
    {
        var kaldir = new SandikKaliteOnayiKaldirCommandValidator();
        Assert.Equal(SandikKaliteOnayKurali.GerekceBosMesaji,
            Assert.Single(kaldir.Validate(new SandikKaliteOnayiKaldirCommand { SandikId = 1, Gerekce = "  " }).Errors).ErrorMessage);
        Assert.Equal(SandikKaliteOnayKurali.GerekceUzunMesaji, Assert.Single(kaldir.Validate(new SandikKaliteOnayiKaldirCommand
            { SandikId = 1, Gerekce = new string('a', SandikKaliteOnayKurali.GerekceEnFazlaUzunluk + 1) }).Errors).ErrorMessage);
        Assert.True(kaldir.Validate(new SandikKaliteOnayiKaldirCommand { SandikId = 1, Gerekce = "Kapak hasarlı" }).IsValid);
        Assert.False(kaldir.Validate(new SandikKaliteOnayiKaldirCommand { SandikId = 0, Gerekce = "Kapak hasarlı" }).IsValid);

        var tekil = new SandikKaliteOnaylaCommandValidator();
        Assert.True(tekil.Validate(new SandikKaliteOnaylaCommand { SandikId = 1 }).IsValid);
        Assert.False(tekil.Validate(new SandikKaliteOnaylaCommand { SandikId = 0 }).IsValid);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(250, false)]
    [InlineData(251, true)]
    public void TopluValidator_BirIle250ArasiSandik(int adet, bool hatali)
    {
        var sonuc = new TopluSandikKaliteOnaylaCommandValidator().Validate(new TopluSandikKaliteOnaylaCommand
        {
            ProjeId = 3, SandikIds = Enumerable.Range(1, adet).ToList()
        });
        Assert.Equal(hatali, !sonuc.IsValid);
    }

    [Fact]
    public void TopluValidator_TekrarVeGecersizKimlikReddedilir()
    {
        var validator = new TopluSandikKaliteOnaylaCommandValidator();
        Assert.Equal("Aynı sandık birden fazla seçilmiş.",
            Assert.Single(validator.Validate(new TopluSandikKaliteOnaylaCommand { ProjeId = 3, SandikIds = [1, 1] }).Errors).ErrorMessage);
        Assert.Equal("Geçersiz sandık seçimi.",
            Assert.Single(validator.Validate(new TopluSandikKaliteOnaylaCommand { ProjeId = 3, SandikIds = [1, 0] }).Errors).ErrorMessage);
        Assert.False(validator.Validate(new TopluSandikKaliteOnaylaCommand { ProjeId = 0, SandikIds = [1] }).IsValid);
        Assert.False(validator.Validate(new TopluSandikKaliteOnaylaCommand { ProjeId = 3, SandikIds = null! }).IsValid);
    }
}
