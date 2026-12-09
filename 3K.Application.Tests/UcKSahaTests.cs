using Microsoft.EntityFrameworkCore;
using _3K.Application.Common;
using _3K.Application.Features.UcKIslemleri.DTOs;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K.Application.Features.UcKIslemleri.Validators;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Services;

namespace _3K.Application.Tests;

/// <summary>
/// 3K Sahası görünümü (bellek içi; SQL kanıtı <c>UcKSahaPostgresTests</c>'tedir): karşılama durumları ve sandık dışı
/// kuralı, SQL ikizlerinin <see cref="CekiSatiri.KumulatifToplam"/> (K-001) ile eşdeğerliği ve PostgreSQL'e bağlantısız
/// çevirisi, "Karşılanan" eki, istek izinleri ve doğrulayıcıları, ürünler ve karşılama kayıtları handler'larının ekran
/// eşlemesi. Sorgular durum değiştirmez.
/// </summary>
public sealed class UcKSahaTests
{
    private static readonly DateTime Gun = new(2026, 12, 1, 10, 0, 0);

    [Fact]
    public void Kural_KarsilamaVeListeDurumlari_SandikDisiEnAzSifir()
    {
        Assert.Equal(
            [UcKDurum.TamGeldi, UcKDurum.EksikGeldi, UcKDurum.ProjedenKarsilandi, UcKDurum.StoktanKarsilandi, UcKDurum.TedarikcidenGeldi, UcKDurum.FazlaGeldi],
            Enum.GetValues<UcKDurum>().Where(x => UcKSahaKurali.KarsilamaDurumu((int)x)));
        // Gelmedi ve Geri Gönderildi karşılama değildir; Geri Gönderildi yalnız ürün listesinin süzgecinde vardır.
        Assert.False(UcKSahaKurali.KarsilamaDurumu((int)UcKDurum.Gelmedi));
        Assert.False(UcKSahaKurali.KarsilamaDurumu((int)UcKDurum.GeriGonderildi));
        Assert.True(UcKSahaKurali.ListeDurumu((int)UcKDurum.GeriGonderildi));
        Assert.False(UcKSahaKurali.ListeDurumu((int)UcKDurum.Bekliyor));
        // 3K Sahası'ndaki (10.12.2026): 3K'daki − Kapandı sandıktaki − açık sandıktaki, en az 0; yalnız sandığa konmamış miktar.
        Assert.Equal((2m, 2m, 0m, 0m, 1m, 0m), (
            UcKSahaKurali.SahadakiMiktar(5, 3, 0), // Kapandı sandıkta 3
            UcKSahaKurali.SahadakiMiktar(5, 0, 3), // açık sandıkta 3
            UcKSahaKurali.SahadakiMiktar(5, 0, 5), // tamamı açık sandıkta
            UcKSahaKurali.SahadakiMiktar(3, 3, 0), // tamamı Kapandı sandıkta
            UcKSahaKurali.SahadakiMiktar(10, 6, 3), // karışık
            UcKSahaKurali.SahadakiMiktar(1, 4, 2)));
        // Görünürlük: pozitif miktar ve tahsissiz Kapandı eşleşmesi yok.
        Assert.Equal((true, false, false), (UcKSahaKurali.Gorunur(0.5m, false), UcKSahaKurali.Gorunur(0m, false), UcKSahaKurali.Gorunur(5m, true)));
    }

    /// <summary>
    /// SQL ifadeleri saf kuralla aynı: 3K'daki (K-001), Kapandı sandıktaki, sandığa konan (açık ya da düzeltmesi açık sandık;
    /// Kapandı ve sevkli sandık girmez), 3K Sahası'ndaki (U-257; sandığa konmamış miktar) ve görünürlük (U-258; tahsissiz
    /// satırın sandık numarası Kapandı sandığa eşleşirse görünmez). Sandık durumları, düzeltme bayrağı, fiili/çekideki numara ve tahsis
    /// rastgeledir.
    /// </summary>
    [Fact]
    public void SqlIfadeleri_RastgeleSatirlardaSafKuralaEsittir()
    {
        var mevcut = UcKSorgulari.UcKMevcutIfadesi.Compile();
        var kapali = UcKSorgulari.KapaliSandiktakiIfadesi.Compile();
        var sahadaki = UcKSorgulari.SahadakiIfadesi.Compile();
        var konan = UcKSorgulari.SandigaKonanIfadesi.Compile();
        var gorunur = UcKSorgulari.SahadaGorunurIfadesi.Compile();
        var projeksiyon = UcKSorgulari.MiktarlarIle((cs, m, k, kapaliSandikta) => new { m, k, kapaliSandikta }).Compile();
        var rastgele = new Random(20261204);
        var sandikDurumlari = Enum.GetValues<SandikDurum>();
        decimal Miktar() => rastgele.Next(0, 6) + (rastgele.Next(2) == 0 ? 0m : 0.5m);
        string No() => rastgele.Next(1, 4).ToString();
        Sandik RastgeleSandik() => new()
        {
            SandikNo = No(),
            DurumId = (int)sandikDurumlari[rastgele.Next(sandikDurumlari.Length)],
            SevkiyatDuzeltmeAcikMi = rastgele.Next(3) == 0
        };

        var gorunurSayisi = 0;
        var tahsissizGizli = 0;
        var sandiktaGizli = 0;
        for (var i = 0; i < 3000; i++)
        {
            var proje = new Proje();
            for (var j = rastgele.Next(0, 3); j > 0; j--)
                proje.Sandiklar.Add(RastgeleSandik());
            var satir = new CekiSatiri
            {
                GelenMiktar = Miktar(),
                StokKarsilanan = Miktar(),
                ProjeKarsilanan = Miktar(),
                TedarikciKarsilanan = Miktar(),
                ProjeGonderilen = Miktar() * 2,
                CekideGecenSandikNo = No(),
                FiiliSandikNo = rastgele.Next(3) switch { 0 => null, 1 => " ", _ => No() },
                Ceki = new Ceki { Proje = proje }
            };
            for (var j = rastgele.Next(0, 4); j > 0; j--)
                satir.SandikIcerikleri.Add(new SandikIcerik { KonulanAdet = Miktar(), Sandik = RastgeleSandik() });

            // Saf tanımlar: Kapandı sandıktaki; sandığa konan = Kapandı dışındaki sevk edilmemiş ya da düzeltmesi açık sandıklar.
            var beklenenKapali = satir.SandikIcerikleri.Where(si => si.Sandik.DurumId == (int)SandikDurum.Kapandi).Sum(si => si.KonulanAdet);
            var beklenenKonan = satir.SandikIcerikleri
                .Where(si => si.Sandik.DurumId != (int)SandikDurum.Kapandi &&
                             (si.Sandik.DurumId != (int)SandikDurum.Sevkedildi || si.Sandik.SevkiyatDuzeltmeAcikMi))
                .Sum(si => si.KonulanAdet);
            var sandikNo = string.IsNullOrWhiteSpace(satir.FiiliSandikNo) ? satir.CekideGecenSandikNo : satir.FiiliSandikNo;
            var tahsissizKapali = satir.SandikIcerikleri.Count == 0 &&
                                  proje.Sandiklar.Any(s => s.SandikNo == sandikNo && s.DurumId == (int)SandikDurum.Kapandi);
            var beklenenSahadaki = UcKSahaKurali.SahadakiMiktar(satir.KumulatifToplam, beklenenKapali, beklenenKonan);
            var aciklama = $"gelen {satir.GelenMiktar} stok {satir.StokKarsilanan} proje {satir.ProjeKarsilanan} ted {satir.TedarikciKarsilanan} " +
                           $"gonderilen {satir.ProjeGonderilen} kapali {beklenenKapali} konan {beklenenKonan} tahsissizKapali {tahsissizKapali}";

            Assert.True(satir.KumulatifToplam == mevcut(satir), "mevcut: " + aciklama);
            Assert.True(beklenenKapali == kapali(satir), "kapalı: " + aciklama);
            Assert.True(beklenenSahadaki == sahadaki(satir), "sahadaki: " + aciklama);
            Assert.True(beklenenKonan == konan(satir), "konan: " + aciklama);
            // Yeni sahadaki, 09.12.2026'daki "sandık dışı" değeriyle aynıdır: max(max(3K'daki − Kapandı, 0) − açık, 0).
            Assert.True(Math.Max(Math.Max(satir.KumulatifToplam - beklenenKapali, 0m) - beklenenKonan, 0m) == sahadaki(satir), "eski sandık dışı: " + aciklama);
            Assert.True(UcKSahaKurali.Gorunur(beklenenSahadaki, tahsissizKapali) == gorunur(satir), "görünür: " + aciklama);
            // Projeksiyon (ekrandaki üç miktar) aynı ifadeleri kullanır; Kapandı sandıktaki de saf tanıma eşittir.
            Assert.True(new { m = beklenenSahadaki, k = beklenenKonan, kapaliSandikta = beklenenKapali }.Equals(projeksiyon(satir)), "projeksiyon: " + aciklama);
            gorunurSayisi += gorunur(satir) ? 1 : 0;
            tahsissizGizli += tahsissizKapali && beklenenSahadaki > 0 ? 1 : 0;
            // 3K'da miktarı olup tamamı (açık ya da Kapandı) sandıklarda olduğu için gizlenen satır.
            sandiktaGizli += satir.KumulatifToplam > 0 && beklenenSahadaki == 0 && beklenenKonan > 0 ? 1 : 0;
        }
        // Rastgele küme bütün yönleri içerir (görünen, tahsissiz Kapandı eşleşmesiyle ve sandıkta olduğu için gizlenen satırlar).
        Assert.InRange(gorunurSayisi, 1, 2999);
        Assert.True(tahsissizGizli > 0);
        Assert.True(sandiktaGizli > 0);
    }

    /// <summary>
    /// Sandığa konan (U-257, U-258; 10.12.2026): 3K Sahası yalnız sandığa konmamış miktarı gösterir. Bölünmüş satırın Kapandı ve
    /// açık sandıktaki kısmı düşer, yalnız sandık dışındaki kısmı görünür; bütün miktarı açık ya da Kapandı sandıklardaysa satır
    /// görünmez. Tahsissiz satır numarasıyla Kapandı sandığa eşleşirse görünmez, Hazırlanıyor sandığa eşleşirse görünür. Sevk
    /// edilmiş sandığın düzeltmesi açıksa konan sayılır.
    /// </summary>
    [Fact]
    public void SandigaKonan_YalnizSandikDisiKismiKalir_TahsissizKapaliEslesmeGizlenir()
    {
        var sahadaki = UcKSorgulari.SahadakiIfadesi.Compile();
        var konan = UcKSorgulari.SandigaKonanIfadesi.Compile();
        var kapaliSandikta = UcKSorgulari.KapaliSandiktakiIfadesi.Compile();
        var gorunur = UcKSorgulari.SahadaGorunurIfadesi.Compile();
        Sandik S(SandikDurum durum, string no = "9", bool duzeltme = false) => new() { SandikNo = no, DurumId = (int)durum, SevkiyatDuzeltmeAcikMi = duzeltme };
        CekiSatiri Satir(decimal gelen, Proje? proje = null, string cekideki = "7", params (decimal Konulan, Sandik Sandik)[] icerikler)
        {
            var satir = new CekiSatiri { GelenMiktar = gelen, CekideGecenSandikNo = cekideki, Ceki = new Ceki { Proje = proje ?? new Proje() } };
            foreach (var (k, s) in icerikler)
                satir.SandikIcerikleri.Add(new SandikIcerik { KonulanAdet = k, Sandik = s });
            return satir;
        }

        // 3K'da 10: Kapandı sandıkta 6, Hazırlanıyor sandıkta 3 → sahada yalnız sandık dışındaki 1.
        var bolunmus = Satir(10, icerikler: [(6, S(SandikDurum.Kapandi)), (3, S(SandikDurum.Hazirlaniyor))]);
        Assert.Equal((1m, 3m, 6m, true), (sahadaki(bolunmus), konan(bolunmus), kapaliSandikta(bolunmus), gorunur(bolunmus)));
        // 5 geldi, 3'ü açık sandıkta → sahada 2, sandığa konan 3.
        var kismen = Satir(5, icerikler: [(3, S(SandikDurum.Hazirlaniyor))]);
        Assert.Equal((2m, 3m, 0m, true), (sahadaki(kismen), konan(kismen), kapaliSandikta(kismen), gorunur(kismen)));
        // Bütün miktar açık sandıkta (ikiye bölünmüş): görünmez.
        var acik = Satir(5, icerikler: [(3, S(SandikDurum.Hazirlaniyor)), (2, S(SandikDurum.Bos))]);
        Assert.Equal((0m, 5m, false), (sahadaki(acik), konan(acik), gorunur(acik)));
        // Bütün miktar Kapandı sandıkta: görünmez.
        var kapali = Satir(5, icerikler: [(5, S(SandikDurum.Kapandi))]);
        Assert.Equal((0m, false), (sahadaki(kapali), gorunur(kapali)));
        // Kapandı + açık sandıkta bütün miktar: görünmez.
        var karisik = Satir(5, icerikler: [(2, S(SandikDurum.Kapandi)), (3, S(SandikDurum.Hazirlaniyor))]);
        Assert.Equal((0m, 3m, 2m, false), (sahadaki(karisik), konan(karisik), kapaliSandikta(karisik), gorunur(karisik)));
        // Düzeltmesi açık sevkli sandık konan sayılır; Boş sandık da.
        var duzeltme = Satir(5, icerikler: [(2, S(SandikDurum.Sevkedildi, duzeltme: true)), (1, S(SandikDurum.Bos))]);
        Assert.Equal((2m, 3m, true), (sahadaki(duzeltme), konan(duzeltme), gorunur(duzeltme)));
        // Tahsissiz: çekideki numara Kapandı sandığa eşleşirse görünmez; fiili numara önce gelir.
        var proje = new Proje { Sandiklar = [S(SandikDurum.Kapandi, "7"), S(SandikDurum.Hazirlaniyor, "8")] };
        Assert.False(gorunur(Satir(3, proje, "7")));
        Assert.True(gorunur(Satir(3, proje, "8")));
        var fiili = Satir(3, proje, "7");
        fiili.FiiliSandikNo = "8";
        Assert.True(gorunur(fiili));
        Assert.Equal(3m, sahadaki(Satir(3, proje, "7")));
    }

    [Fact]
    public void MiktarlarIle_ProjeksiyonaMiktarlariEkler_PostgreSqlCevirisiBaglantisizUretilir()
    {
        var satir = new CekiSatiri { Id = 42, GelenMiktar = 4, StokKarsilanan = 1, ProjeGonderilen = 0.5m };
        satir.SandikIcerikleri.Add(new SandikIcerik { KonulanAdet = 2, Sandik = new Sandik { DurumId = (int)SandikDurum.Hazirlaniyor } });
        satir.SandikIcerikleri.Add(new SandikIcerik { KonulanAdet = 9, Sandik = new Sandik { DurumId = (int)SandikDurum.Sevkedildi } });
        // 3K'da 4,5; açık sandıkta 2 (sevkli sandıktaki 9 girmez) → sahadaki 2,5.
        var sonuc = UcKSorgulari.MiktarlarIle((cs, m, k, kp) => new { cs.Id, m, k, kp }).Compile()(satir);
        Assert.Equal((42, 2.5m, 2m, 0m), (sonuc.Id, sonuc.m, sonuc.k, sonuc.kp));
        // Kapandı sandığa konan 1: sahadaki 1,5, konan 2 (Kapandı girmez), Kapandı sandıkta 1.
        satir.SandikIcerikleri.Add(new SandikIcerik { KonulanAdet = 1, Sandik = new Sandik { DurumId = (int)SandikDurum.Kapandi } });
        sonuc = UcKSorgulari.MiktarlarIle((cs, m, k, kp) => new { cs.Id, m, k, kp }).Compile()(satir);
        Assert.Equal((42, 1.5m, 2m, 1m), (sonuc.Id, sonuc.m, sonuc.k, sonuc.kp));

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Database=uck_saha_ceviri;Username=kullanilmaz;Password=kullanilmaz")
            .Options;
        using var db = new AppDbContext(options);
        var urunSql = GridSorgulari.SevkKilidiDisinda(db.CekiSatirlari.AsNoTracking())
            .Where(UcKSorgulari.SahadaGorunurIfadesi)
            .OrderBy(UcKSorgulari.SahadakiIfadesi)
            .Select(UcKSorgulari.MiktarlarIle((cs, m, k, kp) => new { cs.Id, m, k, kp }))
            .ToQueryString();
        Assert.Contains("CASE", urunSql);
        Assert.Contains("\"KonulanAdet\"", urunSql);
        Assert.Contains("\"ProjeGonderilen\"", urunSql);
        Assert.Contains("\"SevkiyatDuzeltmeAcikMi\"", urunSql);
        // Tahsissiz satırın Kapandı sandık eşlemesi numarayla (fiili, boşsa çekideki) SQL'e çevrilir.
        Assert.Contains("\"FiiliSandikNo\"", urunSql);
        Assert.Contains("\"CekideGecenSandikNo\"", urunSql);

        // Son karşılama tarihi: canlı ∪ arşiv, referans kimliğine göre gruplu; satıra metin kimlikle sol birleşir.
        var tarihSql = (
            from cs in db.CekiSatirlari.AsNoTracking()
            join son in new UcKHareketOkuyucu(db).SonKarsilamaTarihleri() on cs.Id.ToString() equals son.ReferansId into eslesen
            from son in eslesen.DefaultIfEmpty()
            select new { cs.Id, Tarih = son != null ? son.Tarih : (DateTime?)null }).ToQueryString();
        Assert.Contains("UNION ALL", tarihSql);
        Assert.Contains("\"HareketGecmisleriArsiv\"", tarihSql);
        Assert.Contains("max(", tarihSql);
    }

    [Theory]
    [InlineData(5, "3K Durum: Bekliyor → TamGeldi | Karşılanan: 5")]
    [InlineData(2.25, "Toplu TamGeldi — Açıklama yok | Karşılanan: 2.25")]
    public void KarsilananEki_YazilirVeOkunur_EskiKayittaBos(decimal miktar, string beklenen)
    {
        var onEk = beklenen[..beklenen.IndexOf(" | Karşılanan:", StringComparison.Ordinal)];
        Assert.Equal(beklenen, onEk + UcKKarsilamaAciklamaKurali.KarsilananEki(miktar));
        Assert.Equal(miktar, UcKKarsilamaAciklamaKurali.KarsilananMiktariniAyristir(beklenen));
        Assert.Equal(3.5m, UcKKarsilamaAciklamaKurali.KarsilananMiktariniAyristir("x | Karşılanan: 3,5"));
        Assert.Null(UcKKarsilamaAciklamaKurali.KarsilananMiktariniAyristir("3K Durum: Bekliyor → TamGeldi"));
        Assert.Null(UcKKarsilamaAciklamaKurali.KarsilananMiktariniAyristir(null));
        // Ek her zaman sondadır: kullanıcının notundaki aynı kalıp miktar sanılmaz.
        Assert.Equal(miktar, UcKKarsilamaAciklamaKurali.KarsilananMiktariniAyristir("Not: | Karşılanan: 999 yazıldı" + UcKKarsilamaAciklamaKurali.KarsilananEki(miktar)));
        Assert.Null(UcKKarsilamaAciklamaKurali.KarsilananMiktariniAyristir("Not: | Karşılanan: 999 yazıldı"));
        // Gelmedi ve Geri Gönderildi ek almaz; Fazla Geldi'de normal teslim yoksa ek yazılmaz.
        Assert.Equal(string.Empty, UcKKarsilamaAciklamaKurali.KarsilamaEki((int)UcKDurum.Gelmedi, miktar));
        Assert.Equal(string.Empty, UcKKarsilamaAciklamaKurali.KarsilamaEki((int)UcKDurum.GeriGonderildi, miktar));
        Assert.Equal(string.Empty, UcKKarsilamaAciklamaKurali.KarsilamaEki((int)UcKDurum.FazlaGeldi, 0m));
        Assert.Equal(UcKKarsilamaAciklamaKurali.KarsilananEki(miktar), UcKKarsilamaAciklamaKurali.KarsilamaEki((int)UcKDurum.FazlaGeldi, miktar));
        Assert.Equal(UcKKarsilamaAciklamaKurali.KarsilananEki(miktar), UcKKarsilamaAciklamaKurali.KarsilamaEki((int)UcKDurum.StoktanKarsilandi, miktar));
    }

    [Fact]
    public void Sorgular_UcKSahaGorunumuOkumaIzniIster_ProjeTipindenBagimsizdir()
    {
        IRequiresMenuPermission urunler = new GetUcKSahaUrunleriQuery();
        IRequiresMenuPermission karsilama = new GetUcKKarsilamaGecmisiQuery();
        foreach (var istek in new[] { urunler, karsilama })
        {
            Assert.IsAssignableFrom<ISecuredRequest>(istek);
            Assert.Equal(YetkiKodlari.Sandik.UcKSahaGorunumu, istek.RequiredMenuKod);
            Assert.Equal("uck-saha-gorunumu", istek.RequiredMenuKod);
            Assert.Equal(YetkiTipi.R, istek.RequiredYetkiTipi);
            // Proje/sandık bağlamlı izin yoktur: satırın 3K modülü izni ekranda ayrıca sorulur.
            Assert.IsNotAssignableFrom<IRequiresProjectMenuPermission>(istek);
        }
    }

    [Fact]
    public void Dogrulayicilar_GecersizKapsamDurumTurVeAraligiReddeder()
    {
        var urunler = new GetUcKSahaUrunleriQueryValidator();
        Assert.True(urunler.Validate(new GetUcKSahaUrunleriQuery { Kapsam = UcKSahaKapsami.SandikDisi, UcKDurumuId = (int)UcKDurum.EksikGeldi }).IsValid);
        Assert.True(urunler.Validate(new GetUcKSahaUrunleriQuery { Kapsam = UcKSahaKapsami.Tumu }).IsValid);
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { Kapsam = "bekleyen" }).IsValid);
        foreach (var durum in new[] { 2, 3, 8, 9, 10, 14, 12 })
            Assert.True(urunler.Validate(new GetUcKSahaUrunleriQuery { UcKDurumuId = durum }).IsValid);
        var gelmedi = urunler.Validate(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.Gelmedi });
        Assert.Equal(["3K Sahası yalnız karşılama ve geri gönderilme durumlarını listeler."], gelmedi.Errors.Select(e => e.ErrorMessage));
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.Bekliyor }).IsValid);
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { ProjeTipiId = 99 }).IsValid);
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { Siralama = "bekleyen" }).IsValid);
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { PageSize = 101 }).IsValid);
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { PageNumber = 0 }).IsValid);
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { Arama = new string('a', 101) }).IsValid);
        foreach (var siralama in UcKSahaSiralama.Hepsi)
            Assert.True(urunler.Validate(new GetUcKSahaUrunleriQuery { Siralama = siralama, Azalan = true }).IsValid);
        // Son karşılama tarihi süzgeci: tek uç yeterli, aynı gün geçerli, ters aralık ve taşan tarih doğrulama hatası.
        Assert.True(urunler.Validate(new GetUcKSahaUrunleriQuery { KarsilamaBaslangic = new(2026, 12, 1) }).IsValid);
        Assert.True(urunler.Validate(new GetUcKSahaUrunleriQuery { KarsilamaBaslangic = new(2026, 12, 1), KarsilamaBitis = new(2026, 12, 1) }).IsValid);
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { KarsilamaBaslangic = new(2026, 12, 2), KarsilamaBitis = new(2026, 12, 1) }).IsValid);
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { KarsilamaBitis = DateTime.MaxValue }).IsValid);
        Assert.False(urunler.Validate(new GetUcKSahaUrunleriQuery { KarsilamaBaslangic = DateTime.MinValue }).IsValid);

        var karsilama = new GetUcKKarsilamaGecmisiQueryValidator();
        Assert.True(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Tur = UcKKarsilamaTuru.Hepsi }).IsValid);
        Assert.True(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Tur = UcKKarsilamaTuru.Toplu }).IsValid);
        Assert.False(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Tur = "mal-kabul" }).IsValid);
        Assert.False(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Baslangic = new(2026, 10, 2), Bitis = new(2026, 10, 1) }).IsValid);
        Assert.True(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Baslangic = new(2025, 10, 1), Bitis = new(2026, 10, 2) }).IsValid); // 366 gün
        Assert.False(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Baslangic = new(2025, 10, 1), Bitis = new(2026, 10, 3) }).IsValid); // 367 gün
        // Tek uç verilince öteki uç varsayılandır (bitiş bugün): sınır delinmez.
        Assert.False(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Baslangic = new(2000, 1, 1) }).IsValid);
        Assert.True(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Baslangic = TurkeyTime.Now.Date.AddDays(-10) }).IsValid);
        Assert.True(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Bitis = new(2026, 1, 15) }).IsValid);
        // Taşan tarih 500 değil doğrulama hatasıdır.
        Assert.False(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Bitis = DateTime.MaxValue }).IsValid);
        Assert.False(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { Bitis = DateTime.MinValue }).IsValid);
        Assert.False(karsilama.Validate(new GetUcKKarsilamaGecmisiQuery { PageSize = 0 }).IsValid);
        Assert.Equal((new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)),
            new GetUcKKarsilamaGecmisiQuery().EtkinAralik(new DateTime(2026, 12, 1, 14, 30, 0)));
        Assert.Equal(UcKHareketTuru.Karsilama, UcKKarsilamaTuru.Cevir(null));
        Assert.Equal(UcKHareketTuru.Toplu, UcKKarsilamaTuru.Cevir(UcKKarsilamaTuru.Toplu));
        Assert.Equal(UcKHareketTuru.Karsilama | UcKHareketTuru.Toplu, UcKKarsilamaTuru.Cevir(UcKKarsilamaTuru.Hepsi));
    }

    [Fact]
    public async Task UrunlerHandler_KapsamSuzgecSiralamaVeEsleme_SevkKilidiDisinda_VeriDegismez()
    {
        var uow = new OrtakMemoryUow();
        var proje = new Proje { Id = 500, ProjeNo = "PA-500", Musteri = "Güney Trafo", ProjeTipiId = (int)ProjeTipi.Normal };
        var ceki = new Ceki { Id = 600, ProjeId = 500, Proje = proje };
        var acik = new Sandik { Id = 700, ProjeId = 500, SandikNo = "1", DurumId = (int)SandikDurum.Hazirlaniyor };
        var sevkli = new Sandik { Id = 701, ProjeId = 500, SandikNo = "2", DurumId = (int)SandikDurum.Sevkedildi };
        var duzeltmede = new Sandik { Id = 702, ProjeId = 500, SandikNo = "3", DurumId = (int)SandikDurum.Sevkedildi, SevkiyatDuzeltmeAcikMi = true };
        foreach (var sandik in new[] { acik, sevkli, duzeltmede })
            proje.Sandiklar.Add(sandik);
        CekiSatiri Satir(int id, string sandikNo, decimal gelen, UcKDurum ucK = UcKDurum.TamGeldi, UcKDurum tip = UcKDurum.TamGeldi,
            GridDurum grid = GridDurum.TamGeldi)
        {
            var satir = new CekiSatiri
            {
                Id = id, CekiId = 600, Ceki = ceki, SiraNo = id - 1000, BarkodNo = "B-" + id, Aciklama = "Ürün", CekideGecenSandikNo = sandikNo,
                IstenenAdet = 10, BirimId = (int)Birim.Adet, GelenMiktar = gelen, UcKDurumuId = (int)ucK, UcKKarsilamaTipiId = (int)tip,
                GridDurumuId = (int)grid
            };
            uow.Repo<CekiSatiri>().Rows.Add(satir);
            return satir;
        }
        void Icerik(CekiSatiri satir, Sandik sandik, decimal konulan) =>
            satir.SandikIcerikleri.Add(new SandikIcerik { CekiSatiriId = satir.Id, SandikId = sandik.Id, Sandik = sandik, KonulanAdet = konulan });

        // 3K'da 4 + stoktan 1 = 5, açık sandığa 2 kondu: sahada (sandık dışında) 3; normal kök satır, sahaya aktarıldı.
        var plaka = Satir(1001, "1", 4);
        plaka.StokKarsilanan = 1;
        plaka.UcKAciklama = "raf A";
        Icerik(plaka, acik, 2);
        // Başka projeye verildi: 3K'daki miktarı 0, listede yok.
        Satir(1002, "1", 3).ProjeGonderilen = 3;
        // Sevk edilmiş (düzeltmesi kapalı) sandıkta: sevk kilidi, listede yok.
        Icerik(Satir(1003, "2", 2), sevkli, 2);
        // Düzeltmesi açık sevkli sandıkta 2, sandık dışında 1: listede, sahada 1.
        Icerik(Satir(1004, "3", 3), duzeltmede, 2);
        // Tamamı açık sandıkta (10.12.2026): sahada 0, listede ve özette yok.
        Icerik(Satir(1008, "1", 2), acik, 2);
        // Grid İptal ama 3K'da miktar var: listede, kalan 0; tedarikçiden 1.
        var iptal = Satir(1005, "1", 1, UcKDurum.TedarikcidenGeldi, UcKDurum.TedarikcidenGeldi, GridDurum.Iptal);
        iptal.TedarikciKarsilanan = 1;
        // Geri gönderimden sonra 3K'da 1 kaldı; karşılama tipi Bekliyor (boş).
        Satir(1006, "1", 1, UcKDurum.GeriGonderildi, UcKDurum.Bekliyor);
        // Hiç gelmemiş: listede yok.
        Satir(1007, "1", 0, UcKDurum.Bekliyor, UcKDurum.Bekliyor);

        var okuyucu = new SahteOkuyucu([])
        {
            SonTarihler = { [1001] = (Gun, "Ali 3K"), [1004] = (Gun.AddDays(1), "Veli 3K") },
            BugunSayisi = 7
        };
        var saha = new OrtakSaha();
        saha.AktifKaynaklar.Add(1001);
        var handler = new GetUcKSahaUrunleriQueryHandler(uow, SynchronousReadQueryExecutor.Instance, new Lookup(), saha, okuyucu, SabitGorunurluk.Tumu);
        async Task<UcKSahaUrunleriDto> Getir(GetUcKSahaUrunleriQuery q) => (await handler.Handle(q, CancellationToken.None)).Value!;
        async Task<List<int>> Kimlikler(GetUcKSahaUrunleriQuery q) => (await Getir(q)).Liste.Items.Select(x => x.CekiSatiriId).ToList();
        var once = Goruntu(uow);

        var tumu = await Getir(new GetUcKSahaUrunleriQuery { PageSize = 50 });
        Assert.Equal([1001, 1005, 1006, 1004], tumu.Liste.Items.Select(x => x.CekiSatiriId)); // proje, sandık, sıra
        // Özet sahadaki (sandık dışı) miktarla: 3 + 2 + 1 + 1; eski sandık dışı satır sayısı satır sayısına eşittir.
        Assert.Equal((4, 7m, 1, 4, 7), (tumu.Ozet.SatirSayisi, tumu.Ozet.ToplamMiktar, tumu.Ozet.ProjeSayisi, tumu.Ozet.SandikDisiSatir, tumu.Ozet.BugunKarsilama));
        var p = tumu.Liste.Items[0];
        Assert.Equal((3m, 2m, 3m, 5m, 1m, 0m), (p.UcKMevcutMiktar, p.SandigaKonanMiktar, p.SandikDisiMiktar, p.KalanMiktar, p.StokKarsilanan, p.KapaliSandiktakiMiktar));
        Assert.Equal(("Tam Geldi", (int?)2, "Tam Geldi", "Adet", "Tam Geldi"), (p.UcKDurumuMetni, p.UcKKarsilamaTipiId, p.UcKKarsilamaTipiMetni, p.Birim, p.GridDurumuMetni));
        Assert.Equal((Gun, "Ali 3K", true, "raf A", "1", "Güney Trafo"), (p.SonKarsilamaTarihi!.Value, p.SonKarsilamaPersoneli, p.SahayaAktarildiMi, p.UcKAciklama, p.SandikNo, p.Musteri));
        var iptalDto = tumu.Liste.Items[1];
        Assert.Equal((2m, 0m, "Grid İptal", false), (iptalDto.UcKMevcutMiktar, iptalDto.KalanMiktar, iptalDto.GridDurumuMetni, iptalDto.SahayaAktarildiMi));
        var geri = tumu.Liste.Items[2];
        Assert.Equal(((int?)null, (string?)null, "Geri Gönderildi", (DateTime?)null), (geri.UcKKarsilamaTipiId, geri.UcKKarsilamaTipiMetni, geri.UcKDurumuMetni, geri.SonKarsilamaTarihi));
        var duzeltme = tumu.Liste.Items[3];
        Assert.Equal((1m, 2m, 1m), (duzeltme.UcKMevcutMiktar, duzeltme.SandigaKonanMiktar, duzeltme.SandikDisiMiktar));

        // Eski "sandik-disi" kapsamı kabul edilir ve "tumu" ile aynı sonucu verir.
        var disi = await Getir(new GetUcKSahaUrunleriQuery { Kapsam = UcKSahaKapsami.SandikDisi, PageSize = 50 });
        Assert.Equal([1001, 1005, 1006, 1004], disi.Liste.Items.Select(x => x.CekiSatiriId));
        Assert.Equal(4, disi.Liste.TotalCount);
        Assert.Equal([1006], await Kimlikler(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.GeriGonderildi }));
        Assert.Equal([1004], await Kimlikler(new GetUcKSahaUrunleriQuery { Arama = "3" })); // sandık no
        Assert.Equal(4, (await Getir(new GetUcKSahaUrunleriQuery { Arama = "güney" })).Liste.TotalCount);
        Assert.Empty(await Kimlikler(new GetUcKSahaUrunleriQuery { ProjeTipiId = (int)ProjeTipi.Saha }));
        // Miktar sıralaması sahadaki (sandık dışı) miktarla: 3, 2, 1, 1 (eşitlikte proje, sandık, sıra).
        Assert.Equal([1001, 1005, 1006, 1004], await Kimlikler(new GetUcKSahaUrunleriQuery { Siralama = UcKSahaSiralama.Miktar, Azalan = true }));
        // Son karşılama: tarihi olmayan satırlar iki yönde de sondadır.
        Assert.Equal([1004, 1001, 1005, 1006], await Kimlikler(new GetUcKSahaUrunleriQuery { Siralama = UcKSahaSiralama.SonKarsilama, Azalan = true }));
        Assert.Equal([1001, 1004, 1005, 1006], await Kimlikler(new GetUcKSahaUrunleriQuery { Siralama = UcKSahaSiralama.SonKarsilama }));
        Assert.Equal([1004], await Kimlikler(new GetUcKSahaUrunleriQuery { KarsilamaBaslangic = Gun.Date.AddDays(1) }));
        var sayfa2 = await Getir(new GetUcKSahaUrunleriQuery { PageSize = 3, PageNumber = 2 });
        Assert.Equal([1004], sayfa2.Liste.Items.Select(x => x.CekiSatiriId));
        Assert.Equal((4, 2), (sayfa2.Liste.TotalCount, sayfa2.Liste.TotalPages));

        Assert.Equal(once, Goruntu(uow));
    }

    [Fact]
    public async Task UrunlerHandler_FazlaGeldiSuzgeciKarsilamaTipiniEsler_BosKapsamdaOzetSifir()
    {
        var uow = new OrtakMemoryUow();
        var okuyucu = new SahteOkuyucu([]);
        var handler = new GetUcKSahaUrunleriQueryHandler(uow, SynchronousReadQueryExecutor.Instance, new Lookup(), new OrtakSaha(), okuyucu, SabitGorunurluk.Tumu);
        async Task<UcKSahaUrunleriDto> Getir(GetUcKSahaUrunleriQuery q) => (await handler.Handle(q, CancellationToken.None)).Value!;

        // 3K'da ürün yokken özet sıfırdır (toplama grubu oluşmaz).
        var bos = await Getir(new GetUcKSahaUrunleriQuery());
        Assert.Equal((0, 0m, 0, 0, 0), (bos.Ozet.SatirSayisi, bos.Ozet.ToplamMiktar, bos.Ozet.ProjeSayisi, bos.Ozet.SandikDisiSatir, bos.Ozet.BugunKarsilama));
        Assert.Empty(bos.Liste.Items);

        var proje = new Proje { Id = 500, ProjeNo = "PA-500", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal };
        var ceki = new Ceki { Id = 600, ProjeId = 500, Proje = proje };
        void Satir(int id, UcKDurum ucK, UcKDurum tip) => uow.Repo<CekiSatiri>().Rows.Add(new CekiSatiri
        {
            Id = id, CekiId = 600, Ceki = ceki, SiraNo = id, BarkodNo = "B-" + id, Aciklama = "Ürün", CekideGecenSandikNo = "1",
            IstenenAdet = 10, BirimId = (int)Birim.Adet, GelenMiktar = 2, UcKDurumuId = (int)ucK, UcKKarsilamaTipiId = (int)tip,
            GridDurumuId = (int)GridDurum.TamGeldi
        });
        // Fazla Geldi işlemi güncel durumu Tam Geldi yazar, Fazla Geldi karşılama tipinde kalır.
        Satir(1001, UcKDurum.TamGeldi, UcKDurum.FazlaGeldi);
        Satir(1002, UcKDurum.TamGeldi, UcKDurum.TamGeldi);
        // Güncel durumu Fazla Geldi olan eski kayıt da eşleşir.
        Satir(1003, UcKDurum.FazlaGeldi, UcKDurum.FazlaGeldi);
        Satir(1004, UcKDurum.EksikGeldi, UcKDurum.EksikGeldi);
        var once = Goruntu(uow);

        Assert.Equal([1001, 1003], (await Getir(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.FazlaGeldi })).Liste.Items.Select(x => x.CekiSatiriId));
        // Öteki durumlar yalnız güncel durumla eşleşir: Tam Geldi, Fazla Geldi ile karşılanmış satırı da gösterir.
        Assert.Equal([1001, 1002], (await Getir(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.TamGeldi })).Liste.Items.Select(x => x.CekiSatiriId));
        Assert.Equal([1004], (await Getir(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.EksikGeldi })).Liste.Items.Select(x => x.CekiSatiriId));
        var ozet = (await Getir(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.FazlaGeldi })).Ozet;
        Assert.Equal((4, 8m, 1, 4), (ozet.SatirSayisi, ozet.ToplamMiktar, ozet.ProjeSayisi, ozet.SandikDisiSatir)); // özet süzgeçten bağımsız
        Assert.Equal(once, Goruntu(uow));
    }

    [Fact]
    public async Task KarsilamaKayitlari_UrunDurumEkVeEskiTopluEslenir_VarsayilanSon30GunKarsilama()
    {
        var uow = new OrtakMemoryUow();
        uow.Repo<CekiSatiri>().Rows.Add(new CekiSatiri
        {
            Id = 1001, SiraNo = 3, BarkodNo = "B-1001", Aciklama = "Bağlantı Plakası", CekideGecenSandikNo = "2", FiiliSandikNo = "4", GelenMiktar = 7
        });
        uow.Repo<Proje>().Rows.Add(new Proje { Id = 500, ProjeNo = "PA-500", ProjeTipiId = (int)ProjeTipi.Saha });
        var okuyucu = new SahteOkuyucu(
        [
            Kayit(1, "CekiSatiri", "1001", "3K Durum Göncellendi", "1", "3", "3K Durum: Bekliyor → EksikGeldi | Karşılanan: 2.5"),
            Kayit(2, "CekiSatiri", "1001", "Toplu Sevk Adeti Tam Geldi", "3", "2", "Toplu TamGeldi — x"),
            Kayit(3, UcKHareketSabitleri.TopluReferansi, "1001,1002", "3K Toplu Tam Geldi", null, "2", "toplu", arsiv: true),
            Kayit(4, "CekiSatiri", "9999", "3K Durum Göncellendi", "1", "14", "Fazla | Karşılanan: 1")
        ]);
        var handler = new GetUcKKarsilamaGecmisiQueryHandler(okuyucu, uow, SynchronousReadQueryExecutor.Instance, new Lookup(), SabitGorunurluk.Tumu);
        var once = Goruntu(uow);

        var sonuc = (await handler.Handle(new GetUcKKarsilamaGecmisiQuery { PageSize = 10, KullaniciId = 70, ProjeId = 500, Arama = " pa " }, CancellationToken.None)).Value!;

        Assert.Equal(UcKHareketTuru.Karsilama, okuyucu.SonFiltre!.Turler);
        Assert.Equal((sonuc.Bitis.AddDays(-30), sonuc.Bitis.AddDays(1)), (okuyucu.SonFiltre.BaslangicDahil, okuyucu.SonFiltre.BitisHaric));
        Assert.Equal(((int?)70, (int?)500, "pa", 1, 10), (okuyucu.SonFiltre.KullaniciId, okuyucu.SonFiltre.ProjeId, okuyucu.SonFiltre.Arama, okuyucu.SonFiltre.SayfaNo, okuyucu.SonFiltre.SayfaBoyutu));
        var s = sonuc.Liste.Items;
        Assert.Equal(("Eksik Geldi", "Bekliyor", (decimal?)2.5m, "4", false, (int?)3), (s[0].IslemMetni, s[0].OncekiDurumMetni, s[0].KarsilananAdet, s[0].SandikNo, s[0].TopluMu, s[0].UcKDurumuId));
        Assert.Equal(("B-1001 - Bağlantı Plakası", (int?)(int)ProjeTipi.Saha, "C-1", (int?)1001), (s[0].UrunMetni, s[0].ProjeTipiId, s[0].Anahtar, s[0].CekiSatiriId));
        Assert.Equal(("Tam Geldi", true, (decimal?)null), (s[1].IslemMetni, s[1].TopluMu, s[1].KarsilananAdet));
        Assert.Equal(("Toplu Tam Geldi", "Toplu Tam Geldi (2 ürün)", (int?)2, (int?)null, (int?)null, true, "A-3"),
            (s[2].IslemMetni, s[2].UrunMetni, s[2].TopluUrunSayisi, s[2].CekiSatiriId, s[2].UcKDurumuId, s[2].TopluMu, s[2].Anahtar));
        Assert.Equal(((string?)null, (decimal?)null), (s[2].OncekiDurumMetni, s[2].KarsilananAdet));
        // Silinmiş çeki satırı (9999): ürün metni yedekten, satır kimliği DTO sözleşmesine göre boş.
        Assert.Equal(("Fazla Geldi", "Silinmiş ürün", (string?)null, (decimal?)1m, (int?)null),
            (s[3].IslemMetni, s[3].UrunMetni, s[3].SandikNo, s[3].KarsilananAdet, s[3].CekiSatiriId));
        Assert.Equal([(70, "Ali 3K", 4, (decimal?)3.5m)], sonuc.PersonelOzeti.Select(x => (x.KullaniciId, x.KullaniciAdi, x.KayitSayisi, x.KarsilananAdet)));

        await handler.Handle(new GetUcKKarsilamaGecmisiQuery { Tur = UcKKarsilamaTuru.Toplu }, CancellationToken.None);
        Assert.Equal(UcKHareketTuru.Toplu, okuyucu.SonFiltre!.Turler);
        await handler.Handle(new GetUcKKarsilamaGecmisiQuery { Tur = UcKKarsilamaTuru.Hepsi, Baslangic = new(2026, 11, 1), Bitis = new(2026, 11, 30) }, CancellationToken.None);
        Assert.Equal((UcKHareketTuru.Karsilama | UcKHareketTuru.Toplu, new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)),
            (okuyucu.SonFiltre!.Turler, okuyucu.SonFiltre.BaslangicDahil, okuyucu.SonFiltre.BitisHaric));
        Assert.Equal(once, Goruntu(uow));
    }

    /// <summary>Bellek deposundaki çeki satırlarının miktar ve durum alanları: sorgu öncesi/sonrası aynı kalmalıdır.</summary>
    private static string Goruntu(OrtakMemoryUow uow) => string.Join(";", uow.Repo<CekiSatiri>().Rows.OrderBy(x => x.Id).Select(x =>
        $"{x.Id}:{x.GelenMiktar}/{x.StokKarsilanan}/{x.ProjeKarsilanan}/{x.TedarikciKarsilanan}/{x.ProjeGonderilen}/{x.UcKDurumuId}/" +
        $"{x.UcKKarsilamaTipiId}/{x.GridDurumuId}/{x.UcKAciklama}/{string.Join(",", x.SandikIcerikleri.Select(si => si.KonulanAdet))}"));

    private static UcKHareketKaydi Kayit(int id, string referansTipi, string referansId, string islem, string? eski, string? yeni, string aciklama, bool arsiv = false) => new()
    {
        Id = id, ArsivdenMi = arsiv, ProjeId = 500, ProjeNo = "PA-500", ReferansTipi = referansTipi, ReferansId = referansId,
        Islem = islem, KullaniciId = 70, KullaniciAdi = "Ali 3K", Tarih = Gun.AddMinutes(-id), EskiDeger = eski, YeniDeger = yeni, Aciklama = aciklama
    };

    private sealed class SahteOkuyucu(IReadOnlyList<UcKHareketKaydi> kayitlar) : IUcKHareketOkuyucu
    {
        public UcKHareketFiltresi? SonFiltre { get; private set; }
        public Dictionary<int, (DateTime Tarih, string Personel)> SonTarihler { get; } = [];
        public int BugunSayisi { get; init; }

        public ProjeGorunurlukKapsami? SonKapsam { get; private set; }

        public Task<UcKHareketSayfasi> KarsilamaHareketleriAsync(
            UcKHareketFiltresi filtre, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default)
        {
            SonFiltre = filtre;
            SonKapsam = kapsam;
            var ekli = kayitlar.Select(k => UcKKarsilamaAciklamaKurali.KarsilananMiktariniAyristir(k.Aciklama)).Where(x => x.HasValue).ToList();
            return Task.FromResult(new UcKHareketSayfasi
            {
                Kayitlar = kayitlar,
                ToplamKayit = kayitlar.Count,
                PersonelOzeti = [new UcKHareketPersonelOzeti(70, "Ali 3K", kayitlar.Count, ekli.Count == 0 ? null : ekli.Sum(x => x!.Value))]
            });
        }

        public Task<IReadOnlyDictionary<int, UcKSonKarsilama>> SonKarsilamalariAsync(IReadOnlyCollection<int> cekiSatiriIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<int, UcKSonKarsilama>>(SonTarihler
                .Where(x => cekiSatiriIds.Contains(x.Key))
                .ToDictionary(x => x.Key, x => new UcKSonKarsilama(x.Key, x.Value.Tarih, 70, x.Value.Personel)));

        public IQueryable<UcKSonKarsilamaTarihi> SonKarsilamaTarihleri() =>
            SonTarihler.Select(x => new UcKSonKarsilamaTarihi { ReferansId = x.Key.ToString(), Tarih = x.Value.Tarih }).ToList().AsQueryable();

        public Task<int> KarsilamaSayisiAsync(
            DateTime baslangicDahil, DateTime bitisHaric, ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default)
        {
            SonKapsam = kapsam;
            return Task.FromResult(BugunSayisi);
        }
    }

    private sealed class Lookup : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase =>
            typeof(TLookup) == typeof(LookupUcKDurum)
                ? id switch { 1 => "Bekliyor", 2 => "Tam Geldi", 3 => "Eksik Geldi", 10 => "Tedarikçiden Geldi", 12 => "Geri Gönderildi", 14 => "Fazla Geldi", _ => "?" }
                : typeof(TLookup) == typeof(LookupGridDurum)
                    ? id switch { 8 => "Tam Geldi", 12 => "Grid İptal", _ => "?" }
                    : typeof(TLookup) == typeof(LookupBirim) && id == (int)Birim.Adet ? "Adet" : "?";
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }
}
