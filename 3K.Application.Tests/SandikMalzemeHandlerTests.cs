using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Validators;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık malzeme kullanımı handler'ları (C-19, bellek): bütün listenin kaydı (ekle/güncelle/sil ve hareket), kalite
/// onaylı, sevk edilmiş, kilitli projedeki ve sahaya aktarım kaynağı sandıkta ret ve verinin değişmemesi, sürüm çakışması, kilidin okumadan önce alınması, okuma
/// yanıtı, malzeme adı önerisinin tip süzgeci ve kalite onayı hareketindeki malzeme sayısı. Eşzamanlı onay ile malzeme
/// yazımının yarışı ve gerçek kısıtlar PostgreSQL ile <see cref="SandikMalzemePostgresTests"/>'te sınanır.
/// </summary>
public sealed class SandikMalzemeHandlerTests
{
    private const int ProjeId = 3;
    private const int Kg = (int)Birim.Kg;
    private const int Metre = (int)Birim.Metre;
    private const int Adet = (int)Birim.Adet;
    private static readonly DateTime Kapanis = new(2026, 12, 1, 9, 0, 0);

    [Fact]
    public async Task Kaydet_EkleGuncelleSil_TekKayitVeHareket()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        k.Malzeme(10, 1, "Çivi", 2m, Kg, sira: 1);
        k.Malzeme(11, 1, "Bant", 3m, Metre, sira: 2);
        var surum = await k.Surum(1);

        var sonuc = await k.Kaydet(1, surum,
            Satir("Bant", 5m, Metre, id: 11),
            Satir("  Vida ", 10m, Adet, aciklama: "  M6 "));

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(
            [(11, "Bant", Metre, 5m, (string?)null, 1), (12, "Vida", Adet, 10m, "M6", 2)],
            k.Malzemeler.OrderBy(m => m.Sira).Select(m => (m.Id, m.MalzemeAdi, m.BirimId, m.Miktar, m.Aciklama, m.Sira)));
        Assert.Equal(1, k.Uow.SaveCount);
        var hareket = Assert.Single(k.Hareketler);
        Assert.Equal((ProjeId, "Sandik", "1", "No: 7", "Sandık Malzemesi Güncellendi", 7, (int?)null),
            (hareket.ProjeId, hareket.ReferansTipi, hareket.ReferansId, hareket.ReferansMetni, hareket.Islem, hareket.KullaniciId,
                hareket.IslemTipiId));
        Assert.Equal(("Çivi: 2 Kg; Bant: 3 Metre", "Bant: 5 Metre; Vida: 10 Adet"), (hareket.EskiDeger, hareket.YeniDeger));
        Assert.Equal("Sandık 7 malzeme listesi güncellendi: 1 eklendi, 1 değişti, 1 silindi.", hareket.Aciklama);

        // Yanıt yeni listedir; sürümü bir sonraki kaydetmede kullanılır.
        var dto = sonuc.Value!;
        Assert.Equal(["Bant", "Vida"], dto.Satirlar.Select(s => s.MalzemeAdi));
        Assert.Equal(["Metre", "Adet"], dto.Satirlar.Select(s => s.BirimAdi));
        Assert.Equal(SandikMalzemeKurali.Surum(k.Malzemeler), dto.Surum);
        Assert.Equal(dto.Surum, await k.Surum(1));
        Assert.True(dto.Duzenlenebilir);
    }

    [Fact]
    public async Task Kaydet_BosListe_HepsiniSiler()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Malzeme(10, 1, "Çivi", 2m, Kg, sira: 1);

        var sonuc = await k.Kaydet(1, await k.Surum(1));

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Empty(k.Malzemeler);
        Assert.Equal(("Çivi: 2 Kg", "-"), (k.Hareketler.Single().EskiDeger, k.Hareketler.Single().YeniDeger));
    }

    [Fact]
    public async Task Kaydet_DegisiklikYoksa_KayitVeHareketYok()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Malzeme(10, 1, "Çivi", 2m, Kg, sira: 1);

        var sonuc = await k.Kaydet(1, await k.Surum(1), Satir(" Çivi ", 2.000m, Kg, id: 10));

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(0, k.Uow.SaveCount);
        Assert.Empty(k.Hareketler);
        Assert.Equal(await k.Surum(1), sonuc.Value!.Surum);
    }

    [Fact]
    public async Task Kaydet_GecerliKaliteOnayliSandik_400VeVeriDegismez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Onay(1, Kapanis);
        k.Malzeme(10, 1, "Çivi", 2m, Kg, sira: 1);
        var surum = await k.Surum(1);

        var sonuc = await k.Kaydet(1, surum, Satir("Çivi", 9m, Kg, id: 10), Satir("Bant", 1m, Metre));

        Assert.Equal((400, SandikMalzemeKurali.KaliteOnayliMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Equal([(10, "Çivi", 2m)], k.Malzemeler.Select(m => (m.Id, m.MalzemeAdi, m.Miktar)));
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Kaydet_KaldirilmisYaDaBayatOnay_Engellemez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        // Sandık önceki onaydan sonra açılıp yeniden kapandı: açık kayıt eski kapanışı taşır, geçersizdir.
        k.Onay(1, Kapanis.AddDays(-1));
        k.Sandik(2, "8", SandikDurum.Kapandi);
        k.Onay(2, Kapanis).KaldirmaTarihi = Kapanis.AddHours(1);

        Assert.True((await k.Kaydet(1, await k.Surum(1), Satir("Çivi", 1m, Kg))).IsSuccess);
        Assert.True((await k.Kaydet(2, await k.Surum(2), Satir("Çivi", 1m, Kg))).IsSuccess);
        Assert.Equal(2, k.Malzemeler.Count);
    }

    [Fact]
    public async Task Kaydet_SevkEdilmisSandik_400DuzeltmeAciksaKaydeder()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "7", SandikDurum.Sevkedildi);

        var ret = await k.Kaydet(1, await k.Surum(1), Satir("Çivi", 1m, Kg));

        Assert.Equal((400, SandikMalzemeKurali.SevkEdilmisMesaji), (ret.StatusCode, ret.Error!.Message));
        Assert.Empty(k.Malzemeler);
        Assert.Equal(0, k.Uow.SaveCount);

        sandik.SevkiyatDuzeltmeAcikMi = true;
        var sonuc = await k.Kaydet(1, await k.Surum(1), Satir("Çivi", 1m, Kg));
        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Single(k.Malzemeler);
    }

    [Fact]
    public async Task Kaydet_KilitliProjedeSevkEdilmemisSandik_400VeVeriDegismez()
    {
        var k = new Kurgu();
        k.ProjeDurumu(ProjeDurum.SevkEdildi);
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Malzeme(10, 1, "Çivi", 2m, Kg, sira: 1);
        var liste = (await k.Getir(1)).Value!;

        var sonuc = await k.Kaydet(1, liste.Surum, Satir("Çivi", 9m, Kg, id: 10), Satir("Bant", 1m, Metre));

        // Okuma ve kaydetme aynı denetim: ekran düzenlenemez der, kaydetme aynı nedenle reddeder.
        Assert.Equal((false, (string?)SandikMalzemeKurali.ProjeKilitliMesaji), (liste.Duzenlenebilir, liste.DuzenlenemezNedeni));
        Assert.Equal((400, SandikMalzemeKurali.ProjeKilitliMesaji), Durum(sonuc));
        Assert.Equal([(10, "Çivi", 2m)], k.Malzemeler.Select(m => (m.Id, m.MalzemeAdi, m.Miktar)));
        Assert.Empty(k.Hareketler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Kaydet_KilitliProjedeDuzeltmeyeAcikSandik_KaydederSahaKaynagiReddedilir()
    {
        var k = new Kurgu();
        k.ProjeDurumu(ProjeDurum.SevkEdildi);
        k.Sandik(1, "1", SandikDurum.Sevkedildi).SevkiyatDuzeltmeAcikMi = true;
        // Aktif aktarımın kaynak sandığı.
        k.Sandik(2, "2", SandikDurum.Sevkedildi).SevkiyatDuzeltmeAcikMi = true;
        k.Kalem(kaynakSatirId: 900, kaynakSandikId: 2, SahaAktarimDurum.SevkEdildi);
        // Aktif aktarımın kaynak satırı sandıkta (kalemde sandık yok).
        k.Sandik(3, "3", SandikDurum.Sevkedildi).SevkiyatDuzeltmeAcikMi = true;
        k.Icerik(3, cekiSatiriId: 50);
        k.Kalem(kaynakSatirId: 50, kaynakSandikId: null, SahaAktarimDurum.Planlandi);
        // Geri alınmış ve iptal edilmiş aktarım engel değildir.
        k.Sandik(4, "4", SandikDurum.Sevkedildi).SevkiyatDuzeltmeAcikMi = true;
        k.Kalem(kaynakSatirId: 901, kaynakSandikId: 4, SahaAktarimDurum.GeriAlindi);
        k.Kalem(kaynakSatirId: 901, kaynakSandikId: 4, SahaAktarimDurum.Iptal);

        Assert.True((await k.Kaydet(1, await k.Surum(1), Satir("Çivi", 1m, Kg))).IsSuccess);
        Assert.True((await k.Kaydet(4, await k.Surum(4), Satir("Çivi", 1m, Kg))).IsSuccess);
        var kayit = k.Uow.SaveCount;
        foreach (var sandikId in new[] { 2, 3 })
        {
            var liste = (await k.Getir(sandikId)).Value!;
            Assert.Equal((false, (string?)SandikMalzemeKurali.SahaKaynagiMesaji), (liste.Duzenlenebilir, liste.DuzenlenemezNedeni));
            Assert.Equal((400, SandikMalzemeKurali.SahaKaynagiMesaji), Durum(await k.Kaydet(sandikId, liste.Surum, Satir("Çivi", 1m, Kg))));
        }
        Assert.Equal([1, 4], k.Malzemeler.Select(m => m.SandikId).Order());
        Assert.Equal(2, k.Hareketler.Count);
        Assert.Equal(kayit, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Kaydet_KilitsizProjedeSahaKaynagiVeEksikSevk_Engellemez()
    {
        // Kilitsiz projede sandık ve içerik yazımı sahaya aktarım kaynağında da serbesttir; malzeme de.
        var k = new Kurgu();
        k.Sandik(1, "1", SandikDurum.Kapandi);
        k.Kalem(kaynakSatirId: 900, kaynakSandikId: 1, SahaAktarimDurum.SevkEdildi);
        Assert.True((await k.Kaydet(1, await k.Surum(1), Satir("Çivi", 1m, Kg))).IsSuccess);

        // Eksik sevk edilmiş proje kilitli değildir (interceptor yalnız Sevk Edildi'yi kilitler).
        k.ProjeDurumu(ProjeDurum.EksikSevkEdildi);
        k.Sandik(2, "2", SandikDurum.Kapandi);
        Assert.True((await k.Getir(2)).Value!.Duzenlenebilir);
        Assert.True((await k.Kaydet(2, await k.Surum(2), Satir("Çivi", 1m, Kg))).IsSuccess);
        Assert.Equal(2, k.Malzemeler.Count);
    }

    [Fact]
    public async Task Kaydet_EskiSurum_409VeAradakiKayitEzilmez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Malzeme(10, 1, "Çivi", 2m, Kg, sira: 1);
        var eskiSurum = await k.Surum(1);
        // Başka kullanıcı araya girdi.
        Assert.True((await k.Kaydet(1, eskiSurum, Satir("Çivi", 3m, Kg, id: 10))).IsSuccess);
        var kayit = k.Uow.SaveCount;

        var sonuc = await k.Kaydet(1, eskiSurum, Satir("Çivi", 4m, Kg, id: 10));

        Assert.Equal((409, SandikMalzemeKurali.EszamanliDegisiklikMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        Assert.Equal(3m, k.Malzemeler.Single().Miktar);
        Assert.Equal(kayit, k.Uow.SaveCount);
        Assert.Single(k.Hareketler);
    }

    [Fact]
    public async Task Kaydet_BaskaSandiginSatiri_400VeOSatirDegismez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Sandik(2, "8", SandikDurum.Kapandi);
        k.Malzeme(20, 2, "Çivi", 2m, Kg, sira: 1);

        var sonuc = await k.Kaydet(1, await k.Surum(1), Satir("Çivi", 9m, Kg, id: 20));

        Assert.Equal((400, SandikMalzemeKurali.SatirBulunamadiMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
        var satir = k.Malzemeler.Single();
        Assert.Equal((2, 2m), (satir.SandikId, satir.Miktar));
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Kaydet_SandikYoksa404OturumYoksa401GecersizListe400()
    {
        var k = new Kurgu();
        Assert.Equal((404, "Sandık bulunamadı."), Durum(await k.Kaydet(99, SandikMalzemeKurali.Surum([]))));

        k.Sandik(1, "7", SandikDurum.Kapandi);
        var oturumsuz = await k.Handler(new OrtakUser(UserId: null))
            .Handle(new SandikMalzemeleriKaydetCommand { SandikId = 1, Surum = await k.Surum(1), Satirlar = [Satir("Çivi", 1m, Kg)] }, default);
        Assert.Equal(401, oturumsuz.StatusCode);

        Assert.Equal((400, SandikMalzemeKurali.SurumBosMesaji), Durum(await k.Kaydet(1, " ", Satir("Çivi", 1m, Kg))));
        Assert.Equal((400, $"{SandikMalzemeKurali.TekrarMesaji} (Çivi)"),
            Durum(await k.Kaydet(1, await k.Surum(1), Satir("Çivi", 1m, Kg), Satir("çivi", 2m, Kg))));
        var nullSatir = await k.Handler().Handle(
            new SandikMalzemeleriKaydetCommand { SandikId = 1, Surum = await k.Surum(1), Satirlar = [null!] }, default);
        Assert.Equal((400, SandikMalzemeKurali.SatirKimligiGecersizMesaji), Durum(nullSatir));
        Assert.Empty(k.Malzemeler);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Kaydet_SerilestirmeCakismasi_409()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var cakisma = new ConcurrencyConflictException("Kayıtlar eşzamanlı başka bir işlem tarafından değiştirildi.", new InvalidOperationException());

        var sonuc = await new SandikMalzemeleriKaydetCommandHandler(new KaydetmedeHata(k.Uow, cakisma), new BellekOkuma(),
                new OrtakUser(), new BirimLookup())
            .Handle(new SandikMalzemeleriKaydetCommand { SandikId = 1, Surum = await k.Surum(1), Satirlar = [Satir("Çivi", 1m, Kg)] }, default);

        Assert.Equal((409, SandikMalzemeKurali.EszamanliDegisiklikMesaji), Durum(sonuc));
    }

    [Fact]
    public async Task Kaydet_KaliteOnayKilidiOkumadanOnceAlinir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        var surum = await k.Surum(1);
        var kilit = new KayitliKilit(k.Uow);
        var once = (k.Uow.Repo<Sandik>().FindCount, k.Uow.Repo<SandikKaliteOnayi>().FindCount);

        var sonuc = await k.Handler(kilit: kilit)
            .Handle(new SandikMalzemeleriKaydetCommand { SandikId = 1, Surum = surum, Satirlar = [Satir("Çivi", 1m, Kg)] }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        // Kilit sandık ve onay okunmadan önce alınır (kilit anında komutun okuması yoktur).
        var cagri = Assert.Single(kilit.Cagrilar);
        Assert.Equal([1], cagri.Idler);
        Assert.Equal(once, (cagri.SandikOkuma, cagri.OnayOkuma));
        Assert.True(k.Uow.Repo<Sandik>().FindCount > once.Item1);
    }

    [Fact]
    public async Task Getir_SiraliSatirlarOnayVeDuzenlenebilirlik()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Malzeme(11, 1, "Bant", 3m, Metre, sira: 2, aciklama: "Koli");
        k.Malzeme(10, 1, "Çivi", 2m, Kg, sira: 1);
        k.Malzeme(30, 2, "Başka", 1m, Kg, sira: 1);

        var acik = (await k.Getir(1)).Value!;

        Assert.Equal((1, ProjeId, "7", true, (string?)null, false), (acik.SandikId, acik.ProjeId, acik.SandikNo, acik.Duzenlenebilir,
            acik.DuzenlenemezNedeni, acik.KaliteOnayli));
        Assert.Equal([(10, "Çivi", Kg, "Kg", 2m, (string?)null, 1), (11, "Bant", Metre, "Metre", 3m, "Koli", 2)],
            acik.Satirlar.Select(s => (s.Id, s.MalzemeAdi, s.BirimId, s.BirimAdi, s.Miktar, s.Aciklama, s.Sira)));
        Assert.Equal(SandikMalzemeKurali.Surum(k.Malzemeler.Where(m => m.SandikId == 1)), acik.Surum);

        k.Onay(1, Kapanis);
        var onayli = (await k.Getir(1)).Value!;
        Assert.Equal((false, (string?)SandikMalzemeKurali.KaliteOnayliMesaji, true),
            (onayli.Duzenlenebilir, onayli.DuzenlenemezNedeni, onayli.KaliteOnayli));
        Assert.Equal(acik.Surum, onayli.Surum);

        Assert.Equal((404, "Sandık bulunamadı."), Durum(await k.Getir(99)));
        // Okuma durum değiştirmez.
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Getir_BosSandik_BosListeVeSabitSurum()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Bos);

        var dto = (await k.Getir(1)).Value!;

        Assert.Empty(dto.Satirlar);
        Assert.Equal(SandikMalzemeKurali.Surum([]), dto.Surum);
        Assert.True(dto.Duzenlenebilir);
    }

    [Fact]
    public async Task Adlar_YalnizGorulebilenTiplerdenEnSikOnce()
    {
        var k = new Kurgu();
        var normal = k.Proje(1, ProjeTipi.Normal);
        var saha = k.Proje(2, ProjeTipi.Saha);
        k.Bagla(normal, 1, "Çivi", "Bant", "Bant", "Vida");
        k.Bagla(normal, 2, "Bant", "Çivi");
        k.Bagla(saha, 3, "Gizli Saha Malzemesi", "Gizli Saha Malzemesi", "Gizli Saha Malzemesi", "Bant");

        // Saha tipinin 3K/sandık okuması yok: saha sandıklarının adları ve sayıları öneriye girmez.
        var roller = OrtakRoller.Haric(YetkiKodlari.Saha.Sandiklar, YetkiKodlari.Saha.UcKModulu);
        var adlar = await k.Adlar(roller, null);

        Assert.Equal(["Bant", "Çivi", "Vida"], adlar.Value);

        Assert.Equal(["Bant"], (await k.Adlar(roller, " ban ")).Value);
        // Bütün tiplerde: Bant 4, Gizli 3, Çivi 2, Vida 1.
        Assert.Equal(["Bant", "Gizli Saha Malzemesi", "Çivi", "Vida"], (await k.Adlar(OrtakRoller.TumIzinler(), null)).Value);
        // Hiçbir tipte okuma yoksa boş.
        Assert.Empty((await k.Adlar(OrtakRoller.Yalniz(YetkiKodlari.Sandik.MalzemeKullanimi), null)).Value!);
        Assert.Equal(0, k.Uow.SaveCount);
    }

    [Fact]
    public async Task Adlar_AyniMalzemeninYazimlariTekOneriEnSikYazim()
    {
        var k = new Kurgu();
        var normal = k.Proje(1, ProjeTipi.Normal);
        k.Bagla(normal, 1, "Çivi", "çivi", "ÇİVİ", "çivi", "Bant", "Bant");
        k.Bagla(normal, 2, "çivi", "BANT");

        var adlar = await k.Adlar(OrtakRoller.TumIzinler(), null);

        // Çivi yazımları 5 (en sık "çivi" 3), Bant 3 (en sık "Bant" 2): tek öneri, en sık yazımla.
        Assert.Equal(["çivi", "Bant"], adlar.Value);
        // Aramada da yazımlar birleşir.
        Assert.Equal(["Bant"], (await k.Adlar(OrtakRoller.TumIzinler(), "ant")).Value);
    }

    [Fact]
    public async Task Adlar_EnFazlaYirmiOturumYoksa401()
    {
        var k = new Kurgu();
        var normal = k.Proje(1, ProjeTipi.Normal);
        k.Bagla(normal, 1, [.. Enumerable.Range(1, 25).Select(i => $"Malzeme {i:00}")]);

        var adlar = await k.Adlar(OrtakRoller.TumIzinler(), null);

        Assert.Equal(SandikMalzemeKurali.OneriEnFazla, adlar.Value!.Count);
        Assert.Equal("Malzeme 01", adlar.Value[0]);
        var oturumsuz = await new GetSandikMalzemeAdlariQueryHandler(k.Uow, new BellekOkuma(), OrtakRoller.TumIzinler(),
            new OrtakUser(UserId: null)).Handle(new GetSandikMalzemeAdlariQuery(), default);
        Assert.Equal(401, oturumsuz.StatusCode);
    }

    [Fact]
    public void Adlar_YazmaIzniIster()
    {
        var sorgu = new GetSandikMalzemeAdlariQuery();
        Assert.Equal((YetkiKodlari.Sandik.MalzemeKullanimi, YetkiTipi.W), (sorgu.RequiredMenuKod, sorgu.RequiredYetkiTipi));
    }

    [Fact]
    public void Dogrulayici_CoreKuraliylaAyniMesajlar()
    {
        var dogrulayici = new SandikMalzemeleriKaydetCommandValidator();

        Assert.True(dogrulayici.Validate(new SandikMalzemeleriKaydetCommand { SandikId = 1, Surum = "ABC", Satirlar = [] }).IsValid);
        Assert.Equal([SandikMalzemeKurali.MiktarPozitifMesaji], Mesajlar(new SandikMalzemeleriKaydetCommand
        {
            SandikId = 1, Surum = "ABC", Satirlar = [Satir("Çivi", 0m, Kg)]
        }));
        Assert.Equal([SandikMalzemeKurali.SurumBosMesaji], Mesajlar(new SandikMalzemeleriKaydetCommand
        {
            SandikId = 1, Surum = null, Satirlar = [Satir("Çivi", 1m, Kg)]
        }));
        Assert.Equal([SandikMalzemeKurali.SatirKimligiGecersizMesaji], Mesajlar(new SandikMalzemeleriKaydetCommand
        {
            SandikId = 1, Surum = "ABC", Satirlar = [null!]
        }));
        Assert.Equal([SandikMalzemeKurali.AramaUzunMesaji],
            new GetSandikMalzemeAdlariQueryValidator().Validate(new GetSandikMalzemeAdlariQuery { Arama = new string('a', 101) })
                .Errors.Select(e => e.ErrorMessage));
        Assert.Equal([SandikMalzemeKurali.KontrolKarakteriMesaji], Mesajlar(new SandikMalzemeleriKaydetCommand
        {
            SandikId = 1, Surum = "ABC", Satirlar = [Satir("Çivi\nSahte satır", 1m, Kg)]
        }));

        List<string> Mesajlar(SandikMalzemeleriKaydetCommand komut) =>
            dogrulayici.Validate(komut).Errors.Select(e => e.ErrorMessage).ToList();
    }

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\u0000b")]
    [InlineData("a\u001fb")]
    public void AramaDogrulayici_KontrolKarakteriReddedilir(string arama)
    {
        var dogrulayici = new GetSandikMalzemeAdlariQueryValidator();

        Assert.Equal([SandikMalzemeKurali.KontrolKarakteriMesaji],
            dogrulayici.Validate(new GetSandikMalzemeAdlariQuery { Arama = arama }).Errors.Select(e => e.ErrorMessage));
        Assert.True(dogrulayici.Validate(new GetSandikMalzemeAdlariQuery { Arama = " çivi " }).IsValid);
        Assert.True(dogrulayici.Validate(new GetSandikMalzemeAdlariQuery { Arama = null }).IsValid);
    }

    [Fact]
    public async Task KaliteOnayi_HareketeMalzemeSayisiniYazar()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Sandik(2, "8", SandikDurum.Kapandi);
        k.Malzeme(10, 1, "Çivi", 2m, Kg, sira: 1);
        k.Malzeme(11, 1, "Bant", 3m, Metre, sira: 2);

        var sonuc = await new TopluSandikKaliteOnaylaCommandHandler(k.Uow, new OrtakUser(), new OrtakSaha())
            .Handle(new TopluSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikIds = [1, 2] }, default);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal(
            [("1", "Sandık 7 kalite kontrolden onaylandı. Malzeme: 2 kalem."), ("2", "Sandık 8 kalite kontrolden onaylandı.")],
            k.Hareketler.OrderBy(h => h.ReferansId).Select(h => (h.ReferansId, h.Aciklama)));
        // Malzeme onayı düşürmez; onaydan sonra malzeme değiştirilemez.
        Assert.Equal((400, SandikMalzemeKurali.KaliteOnayliMesaji), Durum(await k.Kaydet(1, await k.Surum(1))));
        Assert.Equal(2, k.Malzemeler.Count(m => m.SandikId == 1));
    }

    private static (int, string) Durum(Result sonuc) => (sonuc.StatusCode, sonuc.Error!.Message);

    private static SandikMalzemeKaydetSatiriDto Satir(string ad, decimal miktar, int birimId, int? id = null, string? aciklama = null) =>
        new() { Id = id, MalzemeAdi = ad, BirimId = birimId, Miktar = miktar, Aciklama = aciklama };

    private sealed class Kurgu
    {
        public OrtakMemoryUow Uow { get; } = new();
        public List<HareketGecmisi> Hareketler => Uow.Repo<HareketGecmisi>().Rows;
        public List<SandikMalzemeKullanimi> Malzemeler => Uow.Repo<SandikMalzemeKullanimi>().Rows;

        public Kurgu() => Uow.Repo<Proje>().Rows.Add(new Proje { Id = ProjeId, ProjeNo = "PA-1", ProjeTipiId = (int)ProjeTipi.Normal });

        public void ProjeDurumu(ProjeDurum durum) => Uow.Repo<Proje>().Rows.Single(p => p.Id == ProjeId).DurumId = (int)durum;

        public void Icerik(int sandikId, int cekiSatiriId) => Uow.Repo<SandikIcerik>().Rows.Add(new SandikIcerik
        {
            Id = Uow.Repo<SandikIcerik>().Rows.Count + 1, SandikId = sandikId, CekiSatiriId = cekiSatiriId
        });

        public void Kalem(int kaynakSatirId, int? kaynakSandikId, SahaAktarimDurum durum) =>
            Uow.Repo<SahaAktarimKalemi>().Rows.Add(new SahaAktarimKalemi
            {
                Id = Uow.Repo<SahaAktarimKalemi>().Rows.Count + 1, KaynakProjeId = ProjeId, KaynakCekiSatiriId = kaynakSatirId,
                KaynakSandikId = kaynakSandikId, Miktar = 1m, DurumId = (int)durum
            });

        public Sandik Sandik(int id, string no, SandikDurum durum)
        {
            var sandik = new Sandik
            {
                Id = id, ProjeId = ProjeId, SandikNo = no, DurumId = (int)durum,
                KapanmaTarihi = durum is SandikDurum.Kapandi or SandikDurum.Sevkedildi ? Kapanis : null
            };
            Uow.Repo<Sandik>().Rows.Add(sandik);
            return sandik;
        }

        public SandikKaliteOnayi Onay(int sandikId, DateTime? kapanma)
        {
            var onay = new SandikKaliteOnayi
            {
                Id = Uow.Repo<SandikKaliteOnayi>().Rows.Count + 100, ProjeId = ProjeId, SandikId = sandikId, SandikNo = "?",
                KapanmaTarihi = kapanma, OnaylayanKullaniciId = 5, OnayTarihi = Kapanis
            };
            Uow.Repo<SandikKaliteOnayi>().Rows.Add(onay);
            return onay;
        }

        public void Malzeme(int id, int sandikId, string ad, decimal miktar, int birimId, int sira, string? aciklama = null) =>
            Malzemeler.Add(new SandikMalzemeKullanimi
            {
                Id = id, SandikId = sandikId, MalzemeAdi = ad, Miktar = miktar, BirimId = birimId, Sira = sira, Aciklama = aciklama
            });

        public Proje Proje(int id, ProjeTipi tip) => new() { Id = id, ProjeNo = $"P-{id}", ProjeTipiId = (int)tip };

        /// <summary>Öneri sorgusu için gezinme özellikleri dolu satırlar (sandık → proje → tip).</summary>
        public void Bagla(Proje proje, int sandikId, params string[] adlar)
        {
            var sandik = new Sandik { Id = sandikId, ProjeId = proje.Id, Proje = proje, SandikNo = sandikId.ToString() };
            foreach (var ad in adlar)
                Malzemeler.Add(new SandikMalzemeKullanimi
                {
                    Id = Malzemeler.Count + 1, SandikId = sandikId, Sandik = sandik, MalzemeAdi = ad, BirimId = Kg, Miktar = 1m
                });
        }

        public async Task<string> Surum(int sandikId) =>
            (await Getir(sandikId)).Value?.Surum ?? SandikMalzemeKurali.Surum([]);

        public Task<Result<SandikMalzemeListesiDto>> Getir(int sandikId) =>
            new GetSandikMalzemeleriQueryHandler(Uow, new BellekOkuma(), new BirimLookup())
                .Handle(new GetSandikMalzemeleriQuery { SandikId = sandikId }, default);

        public SandikMalzemeleriKaydetCommandHandler Handler(OrtakUser? user = null, ISandikKaliteOnayKilidi? kilit = null) =>
            new(Uow, new BellekOkuma(), user ?? new OrtakUser(), new BirimLookup(), kilit);

        public Task<Result<SandikMalzemeListesiDto>> Kaydet(int sandikId, string surum, params SandikMalzemeKaydetSatiriDto[] satirlar) =>
            Handler().Handle(new SandikMalzemeleriKaydetCommand { SandikId = sandikId, Surum = surum, Satirlar = [.. satirlar] }, default);

        public Task<Result<List<string>>> Adlar(IRolService roller, string? arama) =>
            new GetSandikMalzemeAdlariQueryHandler(Uow, new BellekOkuma(), roller, new OrtakUser())
                .Handle(new GetSandikMalzemeAdlariQuery { Arama = arama }, default);
    }

    /// <summary>Birim adı enum adıdır (Kg, Metre, Adet); başka lookup istenmez.</summary>
    private sealed class BirimLookup : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase =>
            typeof(TLookup) == typeof(LookupBirim) ? ((Birim)id).ToString() : throw new NotSupportedException();
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }

    /// <summary>Kilit çağrısını ve o andaki sandık/onay okuma sayısını kaydeder.</summary>
    private sealed class KayitliKilit(OrtakMemoryUow uow) : ISandikKaliteOnayKilidi
    {
        public List<(int[] Idler, int SandikOkuma, int OnayOkuma)> Cagrilar { get; } = [];
        public Task KilitleAsync(IEnumerable<int> sandikIdleri, CancellationToken cancellationToken)
        {
            Cagrilar.Add(([.. sandikIdleri], uow.Repo<Sandik>().FindCount, uow.Repo<SandikKaliteOnayi>().FindCount));
            return Task.CompletedTask;
        }
    }

    /// <summary>Kaydetmede serileştirme hatasını taklit eder.</summary>
    private sealed class KaydetmedeHata(OrtakMemoryUow ic, Exception hata) : IUnitOfWork
    {
        public bool HasActiveTransaction => ic.HasActiveTransaction;
        public IGenericRepository<T> GetRepository<T>() where T : BaseEntity => ic.GetRepository<T>();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => throw hata;
        public Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation,
            CancellationToken cancellationToken = default) => ic.ExecuteInTransactionAsync(operation, cancellationToken);
        public void RegisterAfterCommit(Func<CancellationToken, Task> callback) => ic.RegisterAfterCommit(callback);
        public void RegisterAfterRollback(Func<CancellationToken, Task> callback) => ic.RegisterAfterRollback(callback);
        public void Dispose() { }
    }

    private sealed class BellekOkuma : IReadQueryExecutor
    {
        public IQueryable<T> AsNoTracking<T>(IQueryable<T> query) where T : class => query;
        public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.Count());
        public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.ToList());
    }
}
