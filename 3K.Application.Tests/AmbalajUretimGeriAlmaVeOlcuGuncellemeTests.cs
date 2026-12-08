using _3K.Application.Common;
using _3K.Application.Features.AmbalajIslemleri;
using _3K.Application.Features.AmbalajIslemleri.Commands;
using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// A7 "Üretimi geri al" (Üretimde → Planlandı; tekil ve proje bazında aynı kural) ve A8 "Tamamlanan ölçüleri sandıktan
/// güncelle". Geri alma finans kalemini pasifleştirir, kaynak kilidini açar, plan seçimini ve form geçmişini korur;
/// tamamlanmış ya da PO/fatura geçmişli kayıtta hiçbir şey değişmez. Ölçü güncellemesi yalnız açık kritik işlemle
/// tamamlanmış kaydı sandıktan tazeler, gerçekleşmeye yeni sürüm yazar ve finansa yeni m³'ü aktarır.
/// </summary>
public sealed class AmbalajUretimGeriAlmaVeOlcuGuncellemeTests
{
    private const string Gerekce = "Sentetik düzeltme";

    // ---------------------------------------------------------------- Core kuralı ve varlık

    [Fact]
    public void A7_GeriAlmaKurali_UretimdekiKaydiKritikSayar_TamamlanmisVePoGecmisliyiEngeller()
    {
        var uretimde = new AmbalajUretimKaydi { SandikNo = "3", UretimDurumu = AmbalajUretimDurumu.Uretimde };
        var temiz = Degerlendir(new AmbalajKayitDegisikligi(uretimde, true, false) { HedefDurum = AmbalajUretimDurumu.Planlandi });
        Assert.True(temiz.Kritik);
        Assert.Equal([YetkiKodlari.Ambalaj.KritikIslem], temiz.Yetkiler);
        Assert.Null(temiz.Engel);

        // İptal edilmiş PO dahil herhangi bir PO geçmişi (aktif bağ olmasa da) geri almayı engeller.
        var poGecmisli = Degerlendir(new AmbalajKayitDegisikligi(uretimde, true, false)
        {
            HedefDurum = AmbalajUretimDurumu.Planlandi, PoGecmisiVar = true
        });
        Assert.Equal(AmbalajUretimGeriAlmaKurali.Mesaj(uretimde, AmbalajUretimGeriAlmaKurali.PoGecmisi), poGecmisli.Engel);
        Assert.Contains("Finans'ta", poGecmisli.Engel);

        var tamamlandi = new AmbalajUretimKaydi { SandikNo = "4", UretimDurumu = AmbalajUretimDurumu.Tamamlandi };
        var dogrudan = Degerlendir(new AmbalajKayitDegisikligi(tamamlandi, true, false) { HedefDurum = AmbalajUretimDurumu.Planlandi });
        Assert.Contains("Tamamlanmayı geri al", dogrudan.Engel);

        // A3 (Tamamlandı → Üretimde) bu kuraldan etkilenmez; yalnız aktif PO bağı engeldir.
        var a3 = Degerlendir(new AmbalajKayitDegisikligi(tamamlandi, true, false)
        {
            HedefDurum = AmbalajUretimDurumu.Uretimde, PoGecmisiVar = true
        });
        Assert.Null(a3.Engel);
    }

    [Fact]
    public void A7_UretimiPlanaGeriAl_TarihleriTemizler_SecimiKorur_KilidiAcar_FinansKalemiPasiflesir()
    {
        var kayit = new AmbalajUretimKaydi
        {
            IsAkisKimligi = Guid.NewGuid(), SandikNo = "3", KaynakKayitId = 101, KaynakModul = AmbalajKaynakModulu.Sandik,
            SandikCinsi = AmbalajSandikCinsi.AhsapKapali, Adet = 1, Boy = 1400, En = 1000, Yukseklik = 1375,
            AmbalajaDahil = true, UretimeAlindi = true, UretimDurumu = AmbalajUretimDurumu.Uretimde,
            KaynakSenkronizasyonuKilitliMi = true, UretimTarihi = new DateTime(2026, 11, 2), FinansTarihi = new DateTime(2026, 11, 30)
        };
        AmbalajUretimYardimcilari.M3DegerleriniHesapla(kayit);
        Assert.True(AmbalajFinansSenkronizasyonu.ModelOlustur(kayit, null).KaynakAktif);

        kayit.UretimiPlanaGeriAl();

        Assert.Equal(AmbalajUretimDurumu.Planlandi, kayit.UretimDurumu);
        Assert.True(kayit.UretimeAlindi);
        Assert.False(kayit.KaynakSenkronizasyonuKilitliMi);
        Assert.Equal((null, null, null), (kayit.UretimTarihi, kayit.TamamlanmaTarihi, kayit.FinansTarihi));
        Assert.False(AmbalajFinansSenkronizasyonu.ModelOlustur(kayit, null).KaynakAktif);

        // Özel sandıkta üretime alınma finansa aktarılmadır: seçim de kalkar ("Finanstan geri al" ile aynı).
        var ozel = new AmbalajUretimKaydi { BagimsizKayitMi = true, UretimeAlindi = true, UretimDurumu = AmbalajUretimDurumu.Uretimde };
        ozel.UretimiPlanaGeriAl();
        Assert.False(ozel.UretimeAlindi);
    }

    // ---------------------------------------------------------------- A7 tekil

    [Fact]
    public async Task A7_Tekil_UretimdekiKaydiPlanaAlir_FinansPasif_KilitAcik_FormGecmisiDurur()
    {
        var o = await Ortam.UretimdeAsync();
        var formSayisi = o.FormSurumleri.Count;

        var sonuc = await o.DurumAsync(AmbalajUretimDurumu.Planlandi, Gerekce);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        var kayit = o.Kayit;
        Assert.Equal(AmbalajUretimDurumu.Planlandi, kayit.UretimDurumu);
        Assert.True(kayit.UretimeAlindi);
        Assert.False(kayit.KaynakSenkronizasyonuKilitliMi);
        Assert.Null(kayit.UretimTarihi);
        Assert.False(o.Finans.Modeller.Last().KaynakAktif);
        Assert.Equal(formSayisi, o.FormSurumleri.Count);
        Assert.NotEmpty(o.Uow.Repo<AmbalajUretimFormuKaydi>().Rows);
        Assert.Contains(o.Hareketler, h => h.Islem == AmbalajProjeUretimDurumuCommandHandler.GeriAlmaIslemi &&
                                          h.AlanAdi == nameof(AmbalajUretimKaydi.UretimDurumu) && h.Aciklama == Gerekce);
        Assert.Contains(o.Hareketler, h => h.AlanAdi == "YetkiliRevizyon" && h.YeniDeger == nameof(AmbalajUretimDurumuGuncelleCommand));
    }

    [Fact]
    public async Task A7_Tekil_GerekceVeKritikIzinIster_KayitDegismez()
    {
        var o = await Ortam.UretimdeAsync();
        var oncesi = AmbalajUretimYardimcilari.Snapshot(o.Kayit);
        var sayilar = o.Sayilar();

        Assert.Equal(400, (await o.DurumAsync(AmbalajUretimDurumu.Planlandi, null)).StatusCode);
        Assert.Equal(403, (await o.DurumAsync(AmbalajUretimDurumu.Planlandi, Gerekce,
            OrtakRoller.Haric(YetkiKodlari.Ambalaj.KritikIslem))).StatusCode);

        Assert.Equal(oncesi, AmbalajUretimYardimcilari.Snapshot(o.Kayit));
        Assert.Equal(sayilar, o.Sayilar());
    }

    [Fact]
    public async Task A7_Tekil_TamamlanmisKayitDogrudanPlanaAlinmaz409()
    {
        var o = await Ortam.TamamlanmisAsync();
        var oncesi = AmbalajUretimYardimcilari.Snapshot(o.Kayit);
        var sayilar = o.Sayilar();

        var sonuc = await o.DurumAsync(AmbalajUretimDurumu.Planlandi, Gerekce);

        Assert.Equal(409, sonuc.StatusCode);
        Assert.Contains("Tamamlanmayı geri al", sonuc.Error!.Message);
        Assert.Equal(oncesi, AmbalajUretimYardimcilari.Snapshot(o.Kayit));
        Assert.Equal(sayilar, o.Sayilar());
    }

    [Fact]
    public async Task A7_Tekil_IptalEdilmisPoGecmisiVarsa409_HicbirSeyDegismez()
    {
        var o = await Ortam.UretimdeAsync();
        o.PoGecmisiEkle(o.Kayit, iptal: true);
        var oncesi = AmbalajUretimYardimcilari.Snapshot(o.Kayit);
        var sayilar = o.Sayilar();

        var sonuc = await o.DurumAsync(AmbalajUretimDurumu.Planlandi, Gerekce);

        Assert.Equal(409, sonuc.StatusCode);
        Assert.Contains("PO/fatura geçmişi", sonuc.Error!.Message);
        Assert.Equal(oncesi, AmbalajUretimYardimcilari.Snapshot(o.Kayit));
        Assert.Equal(sayilar, o.Sayilar());
    }

    /// <summary>
    /// Geri alınan kaydın kilidi açıktır: sandık ölçüsü değişince senkron kaydı günceller (finans kalemi pasif kalır).
    /// Kayıt yeniden forma alınınca üretime girer, yeni form sürümü yazılır (eskisi durur) ve finans kalemi yeniden
    /// aktifleşir.
    /// </summary>
    [Fact]
    public async Task A7_GeriAlinanKayit_SenkronlaGuncellenir_YenidenFormlaUretimeGirer_FinansYenidenAktif()
    {
        var o = await Ortam.UretimdeAsync();
        Assert.True((await o.DurumAsync(AmbalajUretimDurumu.Planlandi, Gerekce)).IsSuccess);

        Assert.True((await o.OlcuGuncelleAsync(en: 1200)).IsSuccess);
        Assert.True((await o.SenkronAsync()).IsSuccess);
        Assert.Equal(1200, o.Kayit.En);
        Assert.False(o.Finans.Modeller.Last().KaynakAktif);

        var form = await o.FormAsync(yenidenOlustur: true);

        Assert.True(form.IsSuccess, form.Error?.Message);
        Assert.Equal(2, form.Value!.Surum);
        Assert.Equal(2, o.FormSurumleri.Count);
        var kayit = o.Kayit;
        Assert.Equal(AmbalajUretimDurumu.Uretimde, kayit.UretimDurumu);
        Assert.NotNull(kayit.UretimTarihi);
        Assert.True(kayit.KaynakSenkronizasyonuKilitliMi);
        var model = o.Finans.Modeller.Last();
        Assert.True(model.KaynakAktif);
        Assert.Equal(1200, model.En);
    }

    /// <summary>Plana geri alınıp tekil durum değişikliğiyle yeniden üretime alınan kaydın üretim tarihi yazılır.</summary>
    [Fact]
    public async Task A7_GeriAlinanKayit_TekilUretimeAlinincaFinansYenidenAktif()
    {
        var o = await Ortam.UretimdeAsync();
        Assert.True((await o.DurumAsync(AmbalajUretimDurumu.Planlandi, Gerekce)).IsSuccess);

        var sonuc = await o.DurumAsync(AmbalajUretimDurumu.Uretimde, null);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.NotNull(o.Kayit.UretimTarihi);
        Assert.True(o.Finans.Modeller.Last().KaynakAktif);
    }

    // ---------------------------------------------------------------- A7 proje bazında

    [Fact]
    public async Task A7_Proje_UretimdekiPlanSandiklariniTekPakettePlanaAlir_OzelSandikDokunulmaz()
    {
        var o = await Ortam.UretimdeAsync();
        var ikinci = o.ManuelUretimdeKayit(2, "4");
        var ozel = o.OzelSandik(3, "İ-1");
        var aktarimSayisi = o.Finans.Modeller.Count;

        var sonuc = await o.ProjeGeriAlAsync(Gerekce);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(2, sonuc.Value!.DegisenKayit);
        Assert.All(new[] { o.Kayit, ikinci }, k =>
        {
            Assert.Equal(AmbalajUretimDurumu.Planlandi, k.UretimDurumu);
            Assert.Null(k.UretimTarihi);
            Assert.True(k.UretimeAlindi);
        });
        Assert.False(o.Kayit.KaynakSenkronizasyonuKilitliMi);
        Assert.Equal((AmbalajUretimDurumu.Uretimde, true), (ozel.UretimDurumu, ozel.UretimeAlindi));
        var paket = o.Finans.Modeller.Skip(aktarimSayisi).ToList();
        Assert.Equal(2, paket.Count);
        Assert.All(paket, m => Assert.False(m.KaynakAktif));
        Assert.Equal(2, o.Hareketler.Count(h => h.AlanAdi == "YetkiliRevizyon" && h.YeniDeger == nameof(AmbalajProjeUretimiGeriAlCommand)));
    }

    /// <summary>Bir sandık engelliyse hiçbir sandık değişmez; engeller tek 409'da numarası ve nedeniyle döner.</summary>
    [Fact]
    public async Task A7_Proje_TamamlanmisVePoGecmisliSandiklarTek409daListelenir_HicbirSeyDegismez()
    {
        var o = await Ortam.UretimdeAsync();
        var tamam = o.ManuelUretimdeKayit(2, "4");
        tamam.UretimDurumu = AmbalajUretimDurumu.Tamamlandi;
        var polu = o.ManuelUretimdeKayit(5, "7");
        o.PoGecmisiEkle(polu, iptal: false);
        var oncesi = o.Kayitlar.Select(AmbalajUretimYardimcilari.Snapshot).ToList();
        var sayilar = o.Sayilar();

        var sonuc = await o.ProjeGeriAlAsync(Gerekce);

        Assert.Equal(409, sonuc.StatusCode);
        Assert.StartsWith("Üretim geri alınamıyor.", sonuc.Error!.Message);
        var engeller = Assert.IsAssignableFrom<IReadOnlyList<AmbalajTamamlamaEngeliDto>>(sonuc.Error.Issues);
        Assert.Equal([(2, AmbalajUretimGeriAlmaKurali.Tamamlandi), (5, AmbalajUretimGeriAlmaKurali.PoGecmisi)],
            engeller.Select(e => (e.KayitId, e.Neden)));
        Assert.Equal(oncesi, o.Kayitlar.Select(AmbalajUretimYardimcilari.Snapshot).ToList());
        Assert.Equal(sayilar, o.Sayilar());
    }

    [Fact]
    public async Task A7_Proje_UretimdeSandikYoksa409_GerekceYoksa400()
    {
        var o = await Ortam.UretimdeAsync();
        Assert.Equal(400, (await o.ProjeGeriAlAsync(null)).StatusCode);
        Assert.True((await o.ProjeGeriAlAsync(Gerekce)).IsSuccess);

        var tekrar = await o.ProjeGeriAlAsync(Gerekce);

        Assert.Equal(409, tekrar.StatusCode);
        Assert.Equal("Projede plana geri alınacak üretimdeki sandık yok.", tekrar.Error!.Message);
    }

    // ---------------------------------------------------------------- A8 tamamlanan ölçü güncellemesi

    /// <summary>
    /// Arka plan senkronu tamamlanmış kaydı ezmez; açık işlem güncel sandıktan tazeler: kayıt Tamamlandı ve kilitli kalır,
    /// gerçekleşmeye yeni sürüm yazılır (eski sürüm durur), finansa yeni ölçü ve m³ aktarılır, kritik işlem kaydedilir.
    /// </summary>
    [Fact]
    public async Task A8_TamamlananOlcu_SandiktanGuncellenir_GerceklesmeYeniSurum_FinansYeniM3()
    {
        var o = await Ortam.TamamlanmisAsync();
        var eskiM3 = o.Kayit.HesaplananToplamM3;
        var ilkSurum = Assert.Single(o.Gerceklesmeler);
        Assert.True((await o.OlcuGuncelleAsync(en: 1200)).IsSuccess);
        Assert.True((await o.SenkronAsync()).IsSuccess);
        Assert.Equal(1000, o.Kayit.En);

        var sonuc = await o.OlcuGuncelleKomutuAsync(Gerekce);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal((1, 1), (sonuc.Value!.IncelenenKayit, sonuc.Value.GuncellenenKayit));
        Assert.Equal(["3"], sonuc.Value.GuncellenenSandikNolari);
        var kayit = o.Kayit;
        Assert.Equal(1200, kayit.En);
        Assert.NotEqual(eskiM3, kayit.HesaplananToplamM3);
        Assert.Equal(AmbalajUretimDurumu.Tamamlandi, kayit.UretimDurumu);
        Assert.True(kayit.KaynakSenkronizasyonuKilitliMi);

        Assert.Equal(2, o.Gerceklesmeler.Count);
        var yeni = o.Gerceklesmeler.Single(g => g.Surum == 2);
        Assert.Equal((ilkSurum.Id, ilkSurum.GerceklesmeKimligi, ilkSurum.GerceklesmeTarihi),
            (yeni.OncekiSurumId!.Value, yeni.GerceklesmeKimligi, yeni.GerceklesmeTarihi));
        Assert.Equal((1200m, kayit.HesaplananToplamM3, Gerekce), (yeni.En, yeni.NetM3!.Value, yeni.Gerekce));
        Assert.Equal(1000, ilkSurum.En);
        Assert.Equal(eskiM3, ilkSurum.NetM3);

        var model = o.Finans.Modeller.Last();
        Assert.True(model.KaynakAktif);
        Assert.Equal((1200m, kayit.HesaplananToplamM3), (model.En, model.BirimM3 * model.Adet));
        Assert.Contains(o.Hareketler, h => h.Islem == AmbalajTamamlananOlculeriGuncelleCommandHandler.Islem && h.AlanAdi == nameof(AmbalajUretimKaydi.En));
        Assert.Contains(o.Hareketler, h => h.Islem == "Gerçekleşme ölçüden güncellendi");
        Assert.Contains(o.Hareketler, h => h.AlanAdi == "YetkiliRevizyon" && h.YeniDeger == nameof(AmbalajTamamlananOlculeriGuncelleCommand));
    }

    [Fact]
    public async Task A8_DegisiklikYoksa_HicbirSeyYazilmaz()
    {
        var o = await Ortam.TamamlanmisAsync();
        var oncesi = AmbalajUretimYardimcilari.Snapshot(o.Kayit);
        var sayilar = o.Sayilar();

        var sonuc = await o.OlcuGuncelleKomutuAsync(Gerekce);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(0, sonuc.Value!.GuncellenenKayit);
        Assert.StartsWith("Değişiklik yok", sonuc.Value.Mesaj);
        Assert.Equal(oncesi, AmbalajUretimYardimcilari.Snapshot(o.Kayit));
        Assert.Equal(sayilar, o.Sayilar());
        Assert.Single(o.Gerceklesmeler);
    }

    [Fact]
    public async Task A8_PoGecmisliKalem409_EksikOlcu409_HicbirSeyDegismez()
    {
        var o = await Ortam.TamamlanmisAsync();
        Assert.True((await o.OlcuGuncelleAsync(en: 1200)).IsSuccess);
        o.PoGecmisiEkle(o.Kayit, iptal: true);
        var oncesi = AmbalajUretimYardimcilari.Snapshot(o.Kayit);
        var sayilar = o.Sayilar();

        var polu = await o.OlcuGuncelleKomutuAsync(Gerekce);

        Assert.Equal(409, polu.StatusCode);
        Assert.Contains("Finans'ta", polu.Error!.Message);
        Assert.Equal(oncesi, AmbalajUretimYardimcilari.Snapshot(o.Kayit));
        Assert.Equal(sayilar, o.Sayilar());

        var eksik = await Ortam.TamamlanmisAsync();
        Assert.True((await eksik.OlcuGuncelleAsync(en: null)).IsSuccess);
        var eksikOncesi = AmbalajUretimYardimcilari.Snapshot(eksik.Kayit);
        var eksikSayilar = eksik.Sayilar();
        var olcusuz = await eksik.OlcuGuncelleKomutuAsync(Gerekce);
        Assert.Equal(409, olcusuz.StatusCode);
        Assert.Contains("ölçüleri eksik", olcusuz.Error!.Message);
        Assert.Equal(eksikOncesi, AmbalajUretimYardimcilari.Snapshot(eksik.Kayit));
        Assert.Equal(eksikSayilar, eksik.Sayilar());
    }

    [Fact]
    public async Task A8_GerekceKritikIzinVeSecimDenetlenir()
    {
        var o = await Ortam.TamamlanmisAsync();
        Assert.True((await o.OlcuGuncelleAsync(en: 1200)).IsSuccess);
        var sayilar = o.Sayilar();

        Assert.Equal(400, (await o.OlcuGuncelleKomutuAsync(null)).StatusCode);
        Assert.Equal(403, (await o.OlcuGuncelleKomutuAsync(Gerekce, roller: OrtakRoller.Haric(YetkiKodlari.Ambalaj.KritikIslem))).StatusCode);
        var uretimde = o.ManuelUretimdeKayit(9, "9");
        Assert.Equal(409, (await o.OlcuGuncelleKomutuAsync(Gerekce, [uretimde.Id])).StatusCode);
        Assert.Equal(1000, o.Kayit.En);
        Assert.Equal(sayilar, o.Sayilar());
    }

    /// <summary>
    /// Finans kalemi Finans'ta elle miktarlı ya da elle hacimli olan sandığın ölçüsü Ambalaj'da güncellenir ama aktarım elle
    /// değeri koruduğu için m³'ü Finans'a yansımaz: yanıt bu sandığı ayrı listeler ve mesaj "finansa aktarıldı" demez.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A8_FinanstaElleMiktarliKalem_YanittaAyriBildirilir(bool finansMiktariManuel, bool hacimManuel)
    {
        var o = await Ortam.TamamlanmisAsync();
        Assert.True((await o.OlcuGuncelleAsync(en: 1200)).IsSuccess);
        o.Uow.Repo<FinansIsKaydi>().Rows.Add(new FinansIsKaydi
        {
            Id = 77, KaynakTuru = FinansKaynakTurleri.AmbalajUretim, KaynakKayitId = o.Kayit.IsAkisKimligi.ToString("D"),
            FinansMiktariManuel = finansMiktariManuel, HacimManuel = hacimManuel
        });

        var sonuc = await o.OlcuGuncelleKomutuAsync(Gerekce);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(["3"], sonuc.Value!.GuncellenenSandikNolari);
        Assert.Equal(["3"], sonuc.Value.FinanstaElleMiktarliSandikNolari);
        Assert.Contains("elle girildiği için m³ Finans'ta güncellenmedi", sonuc.Value.Mesaj);
        Assert.DoesNotContain("finansa aktarıldı", sonuc.Value.Mesaj);
        Assert.Equal(1200, o.Kayit.En);
    }

    [Fact]
    public async Task A8_FinanstaElleMiktarYoksa_ListeBos_MesajFinansaAktarildi()
    {
        var o = await Ortam.TamamlanmisAsync();
        Assert.True((await o.OlcuGuncelleAsync(en: 1200)).IsSuccess);
        o.Uow.Repo<FinansIsKaydi>().Rows.Add(new FinansIsKaydi
        {
            Id = 77, KaynakTuru = FinansKaynakTurleri.AmbalajUretim, KaynakKayitId = o.Kayit.IsAkisKimligi.ToString("D")
        });

        var sonuc = await o.OlcuGuncelleKomutuAsync(Gerekce);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Empty(sonuc.Value!.FinanstaElleMiktarliSandikNolari);
        Assert.Contains("finansa aktarıldı", sonuc.Value.Mesaj);
    }

    /// <summary>
    /// Seçim alanı açıkça null gelirse doğrulayıcı reddeder (500 yerine 400); boş liste ve alanın hiç gönderilmemesi
    /// geçerlidir. Handler pipeline dışında null'ı boş seçim sayar.
    /// </summary>
    [Fact]
    public async Task A8_KayitIdleriNull_Dogrulamada400_HandlerBosSecimSayar()
    {
        var dogrulayici = new _3K.Application.Features.AmbalajIslemleri.Validators.AmbalajTamamlananOlculeriGuncelleCommandValidator();
        var nullSecim = dogrulayici.Validate(new AmbalajTamamlananOlculeriGuncelleCommand { ProjeId = 10, KayitIdleri = null!, Gerekce = Gerekce });
        Assert.False(nullSecim.IsValid);
        Assert.Contains(nullSecim.Errors, e => e.PropertyName == nameof(AmbalajTamamlananOlculeriGuncelleCommand.KayitIdleri));
        Assert.True(dogrulayici.Validate(new AmbalajTamamlananOlculeriGuncelleCommand { ProjeId = 10, Gerekce = Gerekce }).IsValid);

        var o = await Ortam.TamamlanmisAsync();
        Assert.True((await o.OlcuGuncelleAsync(en: 1200)).IsSuccess);
        var roller = OrtakRoller.TumIzinler();
        var sonuc = await new AmbalajTamamlananOlculeriGuncelleCommandHandler(
                o.Uow, o.User, o.Finans, roller, new AmbalajKritikIslemDenetimi(o.Uow, roller, o.User))
            .Handle(new AmbalajTamamlananOlculeriGuncelleCommand { ProjeId = 10, KayitIdleri = null!, Gerekce = Gerekce }, default);
        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(["3"], sonuc.Value!.GuncellenenSandikNolari);
    }

    private static AmbalajIslemGereksinimi Degerlendir(AmbalajKayitDegisikligi degisiklik)
    {
        var gereksinim = new AmbalajIslemGereksinimi();
        AmbalajIslemKurallari.Degerlendir(degisiklik, gereksinim);
        return gereksinim;
    }

    /// <summary>Proje 10, kaynak sandık 101 (No 3, 1400×1000×1375), gerçek senkron, form ve durum işleyicileri.</summary>
    private sealed class Ortam
    {
        private Ortam()
        {
            Uow.Repo<Proje>().Rows.Add(new Proje { Id = 10, ProjeNo = "PA-10", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Normal });
            Sandik = new Sandik
            {
                Id = 101, ProjeId = 10, SandikNo = "3", Ad = "Radyatör", TipId = (int)SandikTipi.AhsapKapali,
                Boy = 1400, En = 1000, Yukseklik = 1375, NetKg = 260, GrossKg = 410, CreatedDate = new DateTime(2026, 10, 1)
            };
            Uow.Repo<Sandik>().Rows.Add(Sandik);
        }

        public OrtakMemoryUow Uow { get; } = new();
        public OrtakUser User { get; } = new();
        public FinansKaydedici Finans { get; } = new();
        public Sandik Sandik { get; }
        public List<AmbalajUretimKaydi> Kayitlar => Uow.Repo<AmbalajUretimKaydi>().Rows;
        public AmbalajUretimKaydi Kayit => Kayitlar.Single(k => k.KaynakKayitId == Sandik.Id);
        public List<AmbalajUretimHareketi> Hareketler => Uow.Repo<AmbalajUretimHareketi>().Rows;
        public List<AmbalajUretimFormuSurumu> FormSurumleri => Uow.Repo<AmbalajUretimFormuSurumu>().Rows;
        public List<AmbalajUretimGerceklesmesi> Gerceklesmeler => Uow.Repo<AmbalajUretimGerceklesmesi>().Rows;

        /// <summary>Kaynak senkronu ve ilk formla üretime alınmış, otomatik senkrona kilitlenmiş kayıt.</summary>
        public static async Task<Ortam> UretimdeAsync()
        {
            var ortam = new Ortam();
            Assert.True((await ortam.SenkronAsync()).IsSuccess);
            var ilk = await ortam.FormAsync(yenidenOlustur: false);
            Assert.True(ilk.IsSuccess, ilk.Error?.Message);
            Assert.Equal(AmbalajUretimDurumu.Uretimde, ortam.Kayit.UretimDurumu);
            Assert.True(ortam.Finans.Modeller.Last().KaynakAktif);
            return ortam;
        }

        /// <summary>Üretimi tamamlanmış (ilk gerçekleşme sürümü yazılmış) kaynaklı kayıt.</summary>
        public static async Task<Ortam> TamamlanmisAsync()
        {
            var ortam = await UretimdeAsync();
            var tamamla = await ortam.DurumAsync(AmbalajUretimDurumu.Tamamlandi, null);
            Assert.True(tamamla.IsSuccess, tamamla.Error?.Message);
            Assert.Single(ortam.Gerceklesmeler);
            return ortam;
        }

        /// <summary>Arka plan kuyruğunun çalıştırdığı kaynak senkronu (kilitli ve ilerlemiş kaydı ezmez).</summary>
        public Task<Result<AmbalajSenkronizasyonSonucu>> SenkronAsync() =>
            new AmbalajKaynakSenkronizasyonService(Uow, Finans).SenkronizeEtAsync(10, User, default);

        public Task<Result<AmbalajUretimKaydiDto>> DurumAsync(AmbalajUretimDurumu durum, string? aciklama, OrtakRoller? roller = null)
        {
            roller ??= OrtakRoller.TumIzinler();
            return new AmbalajUretimDurumuGuncelleCommandHandler(Uow, User, Finans, roller, new AmbalajKritikIslemDenetimi(Uow, roller, User))
                .Handle(new AmbalajUretimDurumuGuncelleCommand { Id = Kayit.Id, Durum = durum, Aciklama = aciklama }, default);
        }

        public Task<Result<AmbalajProjeUretimDurumuSonucDto>> ProjeGeriAlAsync(string? aciklama)
        {
            var roller = OrtakRoller.TumIzinler();
            MediatR.IRequestHandler<AmbalajProjeUretimiGeriAlCommand, Result<AmbalajProjeUretimDurumuSonucDto>> handler =
                new AmbalajProjeUretimDurumuCommandHandler(Uow, User, Finans, roller, new AmbalajKritikIslemDenetimi(Uow, roller, User));
            return handler.Handle(new AmbalajProjeUretimiGeriAlCommand { ProjeId = 10, Aciklama = aciklama }, default);
        }

        public Task<Result<AmbalajTamamlananOlcuGuncellemeSonucDto>> OlcuGuncelleKomutuAsync(
            string? gerekce, List<int>? kayitIdleri = null, OrtakRoller? roller = null)
        {
            roller ??= OrtakRoller.TumIzinler();
            return new AmbalajTamamlananOlculeriGuncelleCommandHandler(Uow, User, Finans, roller, new AmbalajKritikIslemDenetimi(Uow, roller, User))
                .Handle(new AmbalajTamamlananOlculeriGuncelleCommand { ProjeId = 10, KayitIdleri = kayitIdleri ?? [], Gerekce = gerekce }, default);
        }

        public Task<Result> OlcuGuncelleAsync(decimal? en) =>
            new SandikOzellikGuncelleCommandHandler(Uow, new OrtakHareket(), new AmbalajKaynakSenkronizasyonService(Uow, Finans), User).Handle(new SandikOzellikGuncelleCommand
            {
                SandikId = Sandik.Id, SandikIsmi = Sandik.Ad, TipId = Sandik.TipId, Boy = Sandik.Boy, En = en,
                Yukseklik = Sandik.Yukseklik, NetKg = Sandik.NetKg, GrossKg = Sandik.GrossKg
            }, default);

        public async Task<Result<AmbalajFormSurumuDto>> FormAsync(bool yenidenOlustur)
        {
            var sonuc = await new AmbalajFormOlusturCommandHandler(Uow, User, Finans).Handle(new AmbalajFormOlusturCommand
            {
                ProjeId = 10, KayitIdleri = [Kayit.Id], YenidenOlustur = yenidenOlustur, IdempotencyAnahtari = Guid.NewGuid()
            }, default);
            // EF'te sürümün Kayitlar koleksiyonu AmbalajUretimFormuKayitlari tablosudur; bellek içi depoya da yansıtılır
            // ki durum kapısı (ilk form şartı) gerçek veritabanındaki gibi formu görsün.
            if (sonuc.IsSuccess)
                Uow.Repo<AmbalajUretimFormuKaydi>().Rows.AddRange(FormSurumleri.Single(f => f.Id == sonuc.Value!.Id).Kayitlar);
            return sonuc;
        }

        /// <summary>Formu olan, üretimdeki manuel plan kalemi (kaynaksız).</summary>
        public AmbalajUretimKaydi ManuelUretimdeKayit(int id, string sandikNo)
        {
            var kayit = new AmbalajUretimKaydi
            {
                Id = id, ProjeId = 10, IsAkisKimligi = Guid.NewGuid(), Tur = AmbalajSandikTuru.Normal, KaynakModul = AmbalajKaynakModulu.Manuel,
                SandikNo = sandikNo, Ad = "Sandık", Adet = 1, SandikCinsi = AmbalajSandikCinsi.AhsapKapali, Boy = 1200, En = 1000, Yukseklik = 900,
                AmbalajaDahil = true, UretimeAlindi = true, UretimDurumu = AmbalajUretimDurumu.Uretimde, UretimTarihi = new DateTime(2026, 11, 2)
            };
            AmbalajUretimYardimcilari.M3DegerleriniHesapla(kayit);
            Kayitlar.Add(kayit);
            Uow.Repo<AmbalajUretimFormuKaydi>().Rows.Add(new AmbalajUretimFormuKaydi { FormSurumuId = 1, AmbalajUretimKaydiId = id });
            return kayit;
        }

        /// <summary>Finansa aktarılmış (üretimde) özel İç sandık.</summary>
        public AmbalajUretimKaydi OzelSandik(int id, string sandikNo)
        {
            var kayit = new AmbalajUretimKaydi
            {
                Id = id, ProjeId = 10, IsAkisKimligi = Guid.NewGuid(), BagimsizKayitMi = true, Tur = AmbalajSandikTuru.Ic,
                SandikNo = sandikNo, Adet = 1, SandikCinsi = AmbalajSandikCinsi.AhsapKapali, Boy = 800, En = 400, Yukseklik = 350,
                AmbalajaDahil = true, UretimeAlindi = true, UretimDurumu = AmbalajUretimDurumu.Uretimde, UretimTarihi = new DateTime(2026, 11, 2)
            };
            Kayitlar.Add(kayit);
            return kayit;
        }

        public void PoGecmisiEkle(AmbalajUretimKaydi kayit, bool iptal)
        {
            var isKaydi = new FinansIsKaydi
            {
                Id = kayit.Id, KaynakTuru = FinansKaynakTurleri.AmbalajUretim, KaynakKayitId = kayit.IsAkisKimligi.ToString("D")
            };
            isKaydi.SiparisKalemleri.Add(new FinansSiparisKalemi
            {
                FinansSiparis = new FinansSiparis { PoNumarasi = "4500123456", IptalEdildi = iptal }
            });
            Uow.Repo<FinansIsKaydi>().Rows.Add(isKaydi);
        }

        public (int Kaydetme, int Hareket, int Form, int Gerceklesme, int Finans) Sayilar() =>
            (Uow.SaveCount, Hareketler.Count, FormSurumleri.Count, Gerceklesmeler.Count, Finans.Modeller.Count);
    }

    private sealed class FinansKaydedici : IFinansUretimAktarimService
    {
        public List<FinansUretimAktarimModel> Modeller { get; } = [];

        public Task<FinansSenkronizasyonSonucModel> UretimKayitlariniAktarAsync(
            IReadOnlyList<FinansUretimAktarimModel> modeller,
            CancellationToken cancellationToken)
        {
            Modeller.AddRange(modeller);
            return Task.FromResult(new FinansSenkronizasyonSonucModel(0, modeller.Count, 0));
        }
    }
}
