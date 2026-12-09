using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit.Abstractions;
using _3K.Application.Common;
using _3K.Application.Features.PdfIslemleri.Queries;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.GridNakliye;
using _3K.Infrastructure.Services.Raporlar;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık malzeme kullanımı (C-19) ve proje malzeme raporu (R-09) gerçek PostgreSQL'de, üretimdeki interceptor zinciriyle:
/// bütün listenin kaydı (numeric(18,4) ölçeğinde sürüm aynı kalır), CHECK/FK kısıtları ve sandık silinince satırların
/// silinmesi, kalite onaylı sandıkta ret, eşzamanlı kalite onayı ile malzeme yazımının iki yöndeki yarışı (sonra commit
/// eden Serializable denetimiyle 409 alır, veri değişmez), aynı sürümle eşzamanlı iki kayıt, farklı sandıklarda eşzamanlı
/// malzeme ve onay (ölçüm), proje kilidi ve sahaya aktarım kaynağı (sandık yazımıyla aynı karar) ve raporun doğal sıra,
/// toplamlar ve PDF/Excel içeriği.
/// </summary>
public sealed class SandikMalzemePostgresTests(ITestOutputHelper cikti)
{
    private const int Kg = (int)Birim.Kg;
    private const int Metre = (int)Birim.Metre;
    private const int Adet = (int)Birim.Adet;

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Kaydet_EkleGuncelleSilSurumVeOnayliRet()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);

            var ilk = await k.KaydetAsync(await k.SurumAsync(),
                Satir("Çivi", 2m, Kg), Satir("Bant", 1.5m, Metre, aciklama: "Koli bandı"));
            Assert.True(ilk.IsSuccess, ilk.Error?.Message);
            // Veritabanı miktarı 2.0000 döner; sürüm ölçekten bağımsız olduğu için okunan liste aynı sürümü taşır.
            var okunan = await k.GetirAsync();
            Assert.Equal(ilk.Value!.Surum, okunan.Surum);
            Assert.Equal([("Çivi", Kg, "Kg", 2m, (string?)null, 1), ("Bant", Metre, "Metre", 1.5m, "Koli bandı", 2)],
                okunan.Satirlar.Select(s => (s.MalzemeAdi, s.BirimId, s.BirimAdi, s.Miktar, s.Aciklama, s.Sira)));

            var civi = okunan.Satirlar[0].Id;
            var ikinci = await k.KaydetAsync(okunan.Surum, Satir("Vida", 10m, Adet), Satir("Çivi", 2.5m, Kg, id: civi));
            Assert.True(ikinci.IsSuccess, ikinci.Error?.Message);
            var satirlar = await k.SatirlarAsync();
            Assert.Equal([("Vida", 10m, 1), ("Çivi", 2.5m, 2)], satirlar.Select(s => (s.MalzemeAdi, s.Miktar, s.Sira)));
            Assert.Equal(civi, satirlar.Single(s => s.MalzemeAdi == "Çivi").Id);
            Assert.NotNull(satirlar.Single(s => s.MalzemeAdi == "Çivi").UpdatedDate);
            Assert.Equal(2, await k.MalzemeHareketiSayisiAsync());

            // Eski sürümle kaydetme 409; veri değişmez.
            var eski = await k.KaydetAsync(okunan.Surum, Satir("Çivi", 9m, Kg, id: civi));
            Assert.Equal((409, SandikMalzemeKurali.EszamanliDegisiklikMesaji), (eski.StatusCode, eski.Error!.Message));

            // Kalite onayı malzemeyi düşürmez; onaylı sandığın malzemesi değiştirilemez, kayıt ve hareket yazılmaz.
            Assert.True((await k.OnaylaAsync()).IsSuccess);
            var onayli = await k.KaydetAsync(await k.SurumAsync(), Satir("Çivi", 9m, Kg, id: civi));
            Assert.Equal((400, SandikMalzemeKurali.KaliteOnayliMesaji), (onayli.StatusCode, onayli.Error!.Message));
            Assert.Equal(satirlar.Select(s => (s.Id, s.Miktar)), (await k.SatirlarAsync()).Select(s => (s.Id, s.Miktar)));
            Assert.Equal(2, await k.MalzemeHareketiSayisiAsync());
            var getir = await k.GetirAsync();
            Assert.Equal((false, true, (string?)SandikMalzemeKurali.KaliteOnayliMesaji),
                (getir.Duzenlenebilir, getir.KaliteOnayli, getir.DuzenlenemezNedeni));
            await using var db = k.Db();
            Assert.EndsWith(" Malzeme: 2 kalem.", (await db.HareketGecmisleri.SingleAsync(h => h.Islem == "Sandık Kalite Onayı")).Aciklama);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KisitlarVeSandikSilinceSatirlarSilinir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            await using var baglanti = new NpgsqlConnection(k.BaglantiCumlesi);
            await baglanti.OpenAsync();

            async Task<string> HataKodu(string ad, decimal miktar, int birimId, int? sandikId = null)
            {
                await using var komut = new NpgsqlCommand("""
                    INSERT INTO "SandikMalzemeKullanimlari" ("SandikId", "MalzemeAdi", "BirimId", "Miktar", "Sira", "CreatedDate")
                    VALUES (@s, @a, @b, @m, 1, now())
                    """, baglanti);
                komut.Parameters.AddWithValue("s", sandikId ?? k.SandikId);
                komut.Parameters.AddWithValue("a", ad);
                komut.Parameters.AddWithValue("b", birimId);
                komut.Parameters.AddWithValue("m", miktar);
                var hata = await Assert.ThrowsAsync<PostgresException>(() => komut.ExecuteNonQueryAsync());
                return $"{hata.SqlState} {hata.ConstraintName}";
            }

            Assert.Equal("23514 CK_SandikMalzemeKullanimlari_Miktar", await HataKodu("Çivi", 0m, Kg));
            Assert.Equal("23514 CK_SandikMalzemeKullanimlari_Miktar", await HataKodu("Çivi", -1m, Kg));
            Assert.Equal("23514 CK_SandikMalzemeKullanimlari_MalzemeAdi", await HataKodu("   ", 1m, Kg));
            Assert.Equal("23503 FK_SandikMalzemeKullanimlari_LookupBirimler_BirimId", await HataKodu("Çivi", 1m, 99));
            Assert.Equal("23503 FK_SandikMalzemeKullanimlari_Sandiklar_SandikId", await HataKodu("Çivi", 1m, Kg, sandikId: 999_999));

            // Sandığın kendi alt satırlarıdır: sandık silinince satırları da silinir (olay kaydı olmayan ayrı sandık).
            int silinecek;
            await using (var duz = new AppDbContext(temel))
            {
                var sandik = new Sandik { ProjeId = k.ProjeId, SandikNo = "99", DurumId = (int)SandikDurum.Bos };
                duz.Sandiklar.Add(sandik);
                await duz.SaveChangesAsync();
                silinecek = sandik.Id;
                duz.SandikMalzemeKullanimlari.Add(new SandikMalzemeKullanimi
                {
                    SandikId = silinecek, MalzemeAdi = "Çivi", BirimId = Kg, Miktar = 1m, Sira = 1
                });
                await duz.SaveChangesAsync();
            }
            await using (var sil = new NpgsqlCommand("""DELETE FROM "Sandiklar" WHERE "Id" = @s""", baglanti))
            {
                sil.Parameters.AddWithValue("s", silinecek);
                Assert.Equal(1, await sil.ExecuteNonQueryAsync());
            }
            await using var kontrol = new AppDbContext(temel);
            Assert.False(await kontrol.SandikMalzemeKullanimlari.AnyAsync());
        });
    }

    /// <summary>
    /// Malzeme kaydı kalite onayı kilidini bekliyorken (Serializable anlık görüntüsü kilitten önce alınmıştır) aynı sandık
    /// onaylanıp commit edilir: malzeme kaydı onayı görmez ama sonra commit ettiği için serileştirme denetimiyle 409 alır;
    /// onaylı sandığın malzemesi değişmez, hareket yazılmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_MalzemeBeklerkenOnayCommitEdilirse_Malzeme409VeriDegismez()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            var surum = await k.SurumAsync();
            await using var tutucuDb = new AppDbContext(temel);
            await using var tutucu = await tutucuDb.Database.BeginTransactionAsync();
            await new SandikKaliteOnayKilidi(tutucuDb).KilitleAsync([k.SandikId], default);

            var malzeme = Task.Run(() => k.KaydetAsync(surum, Satir("Çivi", 2m, Kg)));
            await Task.Delay(500);
            Assert.False(malzeme.IsCompleted);
            // Onay kilidi beklemeden (araya giren işlem kilidi hiç almamış gibi) onaylar ve commit eder.
            Assert.True((await k.OnaylaAsync(kilitli: false)).IsSuccess);
            await tutucu.RollbackAsync();
            var sonuc = await malzeme;

            Assert.Equal((409, SandikMalzemeKurali.EszamanliDegisiklikMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
            Assert.Empty(await k.SatirlarAsync());
            Assert.Equal(0, await k.MalzemeHareketiSayisiAsync());
            Assert.True((await k.GetirAsync()).KaliteOnayli);
        });
    }

    /// <summary>
    /// Ters yön: onay kilidi bekliyorken malzeme listesi değişip commit edilir. Onay o malzemeyi görmeden onaylayamaz:
    /// sonra commit ettiği için 409 alır, onay ve hareketi yazılmaz; malzeme kaydı kalır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OnayBeklerkenMalzemeCommitEdilirse_Onay409MalzemeKalir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            var surum = await k.SurumAsync();
            await using var tutucuDb = new AppDbContext(temel);
            await using var tutucu = await tutucuDb.Database.BeginTransactionAsync();
            await new SandikKaliteOnayKilidi(tutucuDb).KilitleAsync([k.SandikId], default);

            var onay = Task.Run(() => k.OnaylaAsync());
            await Task.Delay(500);
            Assert.False(onay.IsCompleted);
            var malzeme = await k.KaydetAsync(surum, kilitli: false, Satir("Çivi", 2m, Kg));
            Assert.True(malzeme.IsSuccess, malzeme.Error?.Message);
            await tutucu.RollbackAsync();
            var sonuc = await onay;

            // Sandık onaylı değil: "başkası onayladı" denmez, genel değişiklik mesajı verilir.
            Assert.Equal((409, SandikKaliteOnayKurali.EszamanliDegisiklikMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
            await using var db = k.Db();
            Assert.False(await db.SandikKaliteOnaylari.AnyAsync());
            Assert.False(await db.HareketGecmisleri.AnyAsync(h => h.Islem == "Sandık Kalite Onayı"));
            Assert.Single(await k.SatirlarAsync());
        });
    }

    /// <summary>
    /// Ölçüm, farklı sandıklar: A'nın malzeme kaydı ile B'nin kalite onayı (tekil ve toplu) tam eşzamanlı yürür (kilitler
    /// tutulurken ikisi de başlar; iki Serializable anlık görüntü de öbürünün commit'inden öncedir). Planlayıcının sıralı
    /// taraması açık (küçük test tablosu) ve kapalı (indeks taraması) iki koşu, her biri 3 tur.
    /// <para>
    /// Bulgu (04.12.2026, kabul edildi): bu tam örtüşmede işlemlerden biri çoğunlukla sahte 409 alır. Neden PostgreSQL
    /// SSI'nin sayfa/tablo düzeyindeki okuma kilitleridir: malzeme kaydı onay tablosunu okur, onay malzeme tablosunu okur
    /// ve ikisi de öbürünün okuduğu tabloya (küçük tabloda aynı indeks yaprağına) yazar; farklı sandıkta da döngü oluşur.
    /// Aynı desen iki farklı sandığa eşzamanlı iki malzeme kaydında ve iki kalite onayında da (C-17, öncesinden) 409
    /// üretir. Kabul edildi: veri bozulmaz, kullanıcı tekrar dener; çözüm (danışma kilidi + kilitten sonra taze okuma için
    /// READ COMMITTED) ayrı iştir.
    /// </para>
    /// Test bu yüzden ikisinin de başarılı olmasını değil değişmezleri sınar: ret yalnız 409'dur ve doğru mesajı taşır
    /// (onay için genel değişiklik mesajı; sandık onaylı değilken "başkası onayladı" denmez), reddedilen işlem hiçbir şey
    /// yazmaz, başarılı olan kalıcıdır. Sayılar test çıktısına yazılır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Olcum_FarkliSandiklardaEszamanliMalzemeVeOnay_RetYalniz409VeriyiBozmaz()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var ana = await Kurgu.KurAsync(temel);
            var planlar = new[]
            {
                ("sıralı tarama açık", ana.BaglantiCumlesi),
                ("sıralı tarama kapalı",
                    new NpgsqlConnectionStringBuilder(ana.BaglantiCumlesi) { Options = "-c enable_seqscan=off" }.ConnectionString)
            };
            var no = 100;
            foreach (var (planAdi, baglanti) in planlar)
            {
                foreach (var toplu in new[] { false, true })
                {
                    var (ikisi, malzeme409, onay409) = (0, 0, 0);
                    for (var tur = 0; tur < 3; tur++)
                    {
                        var k = ana.Baglantiyla(baglanti);
                        var a = await k.SandikEkleAsync($"{no++}", SandikDurum.Kapandi);
                        var b = await k.SandikEkleAsync($"{no++}", SandikDurum.Kapandi);
                        // B'nin de malzemesi var: onay komutunun malzeme okuması boş küme değildir.
                        Assert.True((await k.KaydetAsync(b, (await k.GetirAsync(b)).Surum, kilitli: true, Satir("Bant", 1m, Metre))).IsSuccess);
                        var surum = (await k.GetirAsync(a)).Surum;
                        var hareketOnce = await k.MalzemeHareketiSayisiAsync();

                        await using var tutucuDb = new AppDbContext(temel);
                        await using var tutucu = await tutucuDb.Database.BeginTransactionAsync();
                        await new SandikKaliteOnayKilidi(tutucuDb).KilitleAsync([a, b], default);
                        var malzemeIsi = Task.Run(() => k.KaydetAsync(a, surum, kilitli: true, Satir("Çivi", 2m, Kg)));
                        var onayIsi = Task.Run(() => toplu ? k.TopluOnaylaAsync(b) : k.OnaylaAsync(b));
                        await Task.Delay(300);
                        Assert.False(malzemeIsi.IsCompleted || onayIsi.IsCompleted);
                        await tutucu.RollbackAsync();
                        var (m, o) = (await malzemeIsi, await onayIsi);

                        if (m.IsSuccess)
                            Assert.Equal(["Çivi"], (await k.SatirlarAsync(a)).Select(x => x.MalzemeAdi));
                        else
                        {
                            malzeme409++;
                            Assert.Equal((409, SandikMalzemeKurali.EszamanliDegisiklikMesaji), (m.StatusCode, m.Error!.Message));
                            Assert.Empty(await k.SatirlarAsync(a));
                        }
                        Assert.Equal(hareketOnce + (m.IsSuccess ? 1 : 0), await k.MalzemeHareketiSayisiAsync());
                        if (o.IsSuccess)
                            Assert.True((await k.GetirAsync(b)).KaliteOnayli);
                        else
                        {
                            onay409++;
                            Assert.Equal((409, SandikKaliteOnayKurali.EszamanliDegisiklikMesaji), (o.StatusCode, o.Error!.Message));
                            Assert.False((await k.GetirAsync(b)).KaliteOnayli);
                        }
                        // A onaylanmadı, B'nin malzemesi değişmedi.
                        Assert.False((await k.GetirAsync(a)).KaliteOnayli);
                        Assert.Equal(["Bant"], (await k.SatirlarAsync(b)).Select(x => x.MalzemeAdi));
                        // En az biri commit edilir (SSI döngüde yalnız birini geri alır).
                        Assert.True(m.IsSuccess || o.IsSuccess);
                        if (m.IsSuccess && o.IsSuccess)
                            ikisi++;
                    }
                    cikti.WriteLine($"{planAdi}, {(toplu ? "toplu" : "tekil")} onay: 3 tur, ikisi de başarılı {ikisi}, " +
                        $"malzeme 409 {malzeme409}, onay 409 {onay409}");
                }
            }
        });
    }

    /// <summary>
    /// Aynı sandık, aynı sürümle iki eşzamanlı kayıt: ikincisi kilidi beklerken (anlık görüntüsü kilitten öncedir) birincisi
    /// commit eder. İkincisi eski sürümü görse de serileştirme denetimiyle 409 alır; ilk kayıt ezilmez, tek hareket yazılır.
    /// Güncelleme (aynı satır) ve yalnız ekleme (boş liste) durumları.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_AyniSurumleEszamanliIkiKayit_IkincisiBeklerkenIlkiCommitEdilirse409()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);

            // Güncelleme: iki kayıt da aynı satırı değiştirir.
            var ilk = await k.KaydetAsync(await k.SurumAsync(), Satir("Çivi", 1m, Kg));
            Assert.True(ilk.IsSuccess, ilk.Error?.Message);
            var civi = ilk.Value!.Satirlar.Single().Id;
            await YarisAsync(k.SandikId, ilk.Value.Surum,
                oncu: Satir("Çivi", 3m, Kg, id: civi), bekleyen: Satir("Çivi", 5m, Kg, id: civi));
            Assert.Equal([(civi, "Çivi", 3m)], (await k.SatirlarAsync()).Select(x => (x.Id, x.MalzemeAdi, x.Miktar)));
            Assert.Equal(2, await k.MalzemeHareketiSayisiAsync());

            // Yalnız ekleme: boş sandığa iki kayıt da yeni satır ekler.
            var bos = await k.SandikEkleAsync("8", SandikDurum.Kapandi);
            await YarisAsync(bos, (await k.GetirAsync(bos)).Surum,
                oncu: Satir("Bant", 2m, Metre), bekleyen: Satir("Vida", 4m, Adet));
            Assert.Equal([("Bant", 2m)], (await k.SatirlarAsync(bos)).Select(x => (x.MalzemeAdi, x.Miktar)));
            Assert.Equal(3, await k.MalzemeHareketiSayisiAsync());

            async Task YarisAsync(int sandikId, string surum, SandikMalzemeKaydetSatiriDto oncu, SandikMalzemeKaydetSatiriDto bekleyen)
            {
                await using var tutucuDb = new AppDbContext(temel);
                await using var tutucu = await tutucuDb.Database.BeginTransactionAsync();
                await new SandikKaliteOnayKilidi(tutucuDb).KilitleAsync([sandikId], default);

                var ikinci = Task.Run(() => k.KaydetAsync(sandikId, surum, kilitli: true, bekleyen));
                await Task.Delay(500);
                Assert.False(ikinci.IsCompleted);
                // Öncü kilidi beklemeden (araya giren işlem kilidi hiç almamış gibi) kaydeder ve commit eder.
                var birinci = await k.KaydetAsync(sandikId, surum, kilitli: false, oncu);
                Assert.True(birinci.IsSuccess, birinci.Error?.Message);
                await tutucu.RollbackAsync();
                var sonuc = await ikinci;

                Assert.Equal((409, SandikMalzemeKurali.EszamanliDegisiklikMesaji), (sonuc.StatusCode, sonuc.Error!.Message));
            }
        });
    }

    /// <summary>
    /// Proje kilidi: malzeme listesi, sandığın kendisine yazımın proje kilidi interceptor'ından geçtiği her durumda değişir,
    /// reddedildiği her durumda değişmez (karar sandık adı yazımıyla aynı; reddedilen kayıtta satır ve hareket yazılmaz,
    /// okuma aynı nedeni verir). Sevk edilmiş projede: kapalı sandık ret; düzeltmeye açık sevkli sandık serbest; düzeltmeye
    /// kapalı sevkli sandık ret; düzeltmeye açık ama aktif sahaya aktarımın kaynağı olan sandık (sandık kaynağı, içerik
    /// satırı kaynağı, defter kaydı olmayan eski saha satırı) ret; geri alınmış aktarım engel değil. Eksik sevk edilmiş
    /// proje kilitli değildir.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KilitliProje_MalzemeSandikYazimiylaAyniKarariVerir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            var vakalar = new List<(string Ad, int SandikId, string? Hata)>();
            await using (var db = new AppDbContext(temel))
            {
                var kilitli = new Proje { ProjeNo = "PA-KILITLI", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Normal, DurumId = (int)ProjeDurum.SevkEdildi };
                var eksik = new Proje { ProjeNo = "PA-EKSIK", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Normal, DurumId = (int)ProjeDurum.EksikSevkEdildi };
                var saha = new Proje { ProjeNo = "PA-SAHA", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Saha };
                var ceki = new Ceki { Proje = kilitli, OrijinalDosyaYolu = "ceki.xlsx", YuklemeTarihi = new DateTime(2026, 10, 1, 9, 0, 0) };
                var sahaCeki = new Ceki { Proje = saha, OrijinalDosyaYolu = "saha.xlsx", YuklemeTarihi = new DateTime(2026, 10, 2, 9, 0, 0) };
                var aktarim = new SahaAktarim { SahaProje = saha, KaynakProje = kilitli };
                var sira = 0;
                Sandik YeniSandik(Proje proje, SandikDurum durum, bool duzeltmeAcik = false)
                {
                    var sandik = new Sandik
                    {
                        Proje = proje, SandikNo = $"{++sira}", Ad = $"Sandık {sira}", DurumId = (int)durum, SevkiyatDuzeltmeAcikMi = duzeltmeAcik,
                        SevkOncesiDurumId = durum == SandikDurum.Sevkedildi ? (int)SandikDurum.Kapandi : null
                    };
                    db.Sandiklar.Add(sandik);
                    return sandik;
                }
                CekiSatiri Satiri(Ceki c, CekiSatiri? kaynak = null) => new()
                {
                    Ceki = c, SiraNo = ++sira, BarkodNo = $"B-{sira}", Aciklama = $"Ürün {sira}", IstenenAdet = 1, KaynakCekiSatiri = kaynak
                };
                CekiSatiri Icerik(Sandik sandik)
                {
                    var satir = Satiri(ceki);
                    db.SandikIcerikleri.Add(new SandikIcerik { Sandik = sandik, CekiSatiri = satir, TahsisMiktari = 1, KonulanAdet = 1 });
                    return satir;
                }
                SahaAktarimKalemi Kalem(CekiSatiri kaynakSatir, Sandik? kaynakSandik, SahaAktarimDurum durum) => new()
                {
                    SahaAktarim = aktarim, KaynakProje = kilitli, SahaProje = saha, KaynakCekiSatiri = kaynakSatir, KaynakSandik = kaynakSandik,
                    Miktar = 1, DurumId = (int)durum
                };

                var kapali = YeniSandik(kilitli, SandikDurum.Kapandi);
                var duzeltme = YeniSandik(kilitli, SandikDurum.Sevkedildi, duzeltmeAcik: true);
                var duzeltmeKapali = YeniSandik(kilitli, SandikDurum.Sevkedildi);
                var sandikKaynagi = YeniSandik(kilitli, SandikDurum.Sevkedildi, duzeltmeAcik: true);
                db.SahaAktarimKalemleri.Add(Kalem(Icerik(sandikKaynagi), sandikKaynagi, SahaAktarimDurum.SevkEdildi));
                var satirKaynagi = YeniSandik(kilitli, SandikDurum.Sevkedildi, duzeltmeAcik: true);
                db.SahaAktarimKalemleri.Add(Kalem(Icerik(satirKaynagi), null, SahaAktarimDurum.Planlandi));
                var eskiKaynak = YeniSandik(kilitli, SandikDurum.Sevkedildi, duzeltmeAcik: true);
                db.CekiSatirlari.Add(Satiri(sahaCeki, kaynak: Icerik(eskiKaynak)));
                var geriAlinmis = YeniSandik(kilitli, SandikDurum.Sevkedildi, duzeltmeAcik: true);
                db.SahaAktarimKalemleri.Add(Kalem(Icerik(geriAlinmis), geriAlinmis, SahaAktarimDurum.GeriAlindi));
                var eksikKapali = YeniSandik(eksik, SandikDurum.Kapandi);
                await db.SaveChangesAsync();

                vakalar.AddRange(
                [
                    ("kilitli projede kapalı", kapali.Id, SandikMalzemeKurali.ProjeKilitliMesaji),
                    ("düzeltmeye açık sevkli", duzeltme.Id, null),
                    ("düzeltmeye kapalı sevkli", duzeltmeKapali.Id, SandikMalzemeKurali.SevkEdilmisMesaji),
                    ("aktif aktarımın kaynak sandığı", sandikKaynagi.Id, SandikMalzemeKurali.SahaKaynagiMesaji),
                    ("aktif aktarımın kaynak satırı", satirKaynagi.Id, SandikMalzemeKurali.SahaKaynagiMesaji),
                    ("defter kaydı olmayan eski saha satırı", eskiKaynak.Id, SandikMalzemeKurali.SahaKaynagiMesaji),
                    ("geri alınmış aktarım", geriAlinmis.Id, null),
                    ("eksik sevk edilmiş projede kapalı", eksikKapali.Id, null)
                ]);
            }

            var basarili = 0;
            foreach (var (ad, sandikId, hata) in vakalar)
            {
                var liste = await k.GetirAsync(sandikId);
                Assert.True((hata is null, hata) == (liste.Duzenlenebilir, liste.DuzenlenemezNedeni), ad);
                var sonuc = await k.KaydetAsync(sandikId, liste.Surum, kilitli: true, Satir("Çivi", 1m, Kg));
                if (hata is null)
                {
                    Assert.True(sonuc.IsSuccess, $"{ad}: {sonuc.Error?.Message}");
                    basarili++;
                }
                else
                {
                    Assert.True((400, hata) == (sonuc.StatusCode, sonuc.Error!.Message), $"{ad}: {sonuc.Error?.Message}");
                }
                Assert.Equal(hata is null ? 1 : 0, (await k.SatirlarAsync(sandikId)).Count);
                // Aynı karar: sandığın kendisine yazım da interceptor'dan aynı sonuçla geçer ya da reddedilir.
                Assert.True((hata is null) == await k.SandikYazilabilirMiAsync(sandikId), ad);
            }
            Assert.Equal(basarili, await k.MalzemeHareketiSayisiAsync());
        });
    }

    /// <summary>
    /// Rapor: sandıklar doğal numara sırasıyla (2, 10), sandık içinde ekrandaki sırayla; proje toplamı ad + birim bazında
    /// (yazım farkı tek malzeme); başka projenin malzemesi girmez. Excel iki sayfası modeli birebir yazar; PDF ve Excel aynı
    /// modelden üretilir. Sandıksız ve malzemesiz proje boş ama düzgün rapor verir; olmayan proje 404.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Rapor_DogalSiraToplamlarVePdfExcelAyniIcerik()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            int projeId, baskaProjeId, bosProjeId, malzemesizProjeId;
            await using (var db = new AppDbContext(temel))
            {
                var proje = new Proje { ProjeNo = "PA-MALZEME", Musteri = "Sentetik Müşteri", ProjeTipiId = (int)ProjeTipi.Normal };
                var baska = new Proje { ProjeNo = "PA-BASKA", Musteri = "Başka", ProjeTipiId = (int)ProjeTipi.Normal };
                var bos = new Proje { ProjeNo = "PA-BOS", Musteri = "Boş", ProjeTipiId = (int)ProjeTipi.Saha };
                var malzemesiz = new Proje { ProjeNo = "PA-MALZEMESIZ", Musteri = "Malzemesiz", ProjeTipiId = (int)ProjeTipi.Yedek };
                Sandik SandikEkle(Proje p, string no, params (string Ad, decimal Miktar, int Birim, string? Aciklama)[] malzemeler)
                {
                    var sandik = new Sandik { Proje = p, SandikNo = no, Ad = $"Sandık {no}", DurumId = (int)SandikDurum.Kapandi };
                    db.Sandiklar.Add(sandik);
                    // Sıra kimlikten farklı: ekrandaki sıra raporun sandık içi sırasıdır.
                    for (var i = malzemeler.Length - 1; i >= 0; i--)
                    {
                        var m = malzemeler[i];
                        db.SandikMalzemeKullanimlari.Add(new SandikMalzemeKullanimi
                        {
                            Sandik = sandik, MalzemeAdi = m.Ad, Miktar = m.Miktar, BirimId = m.Birim, Aciklama = m.Aciklama, Sira = i + 1
                        });
                    }
                    return sandik;
                }
                SandikEkle(proje, "10", ("çivi", 1.5m, Kg, null), ("Takoz", 4m, Adet, "Ahşap"));
                SandikEkle(proje, "1");
                SandikEkle(proje, "2", ("Çivi", 2m, Kg, null), ("Bant", 3m, Metre, null));
                SandikEkle(baska, "1", ("Gizli", 7m, Kg, null));
                SandikEkle(malzemesiz, "1");
                db.Projeler.Add(bos);
                await db.SaveChangesAsync();
                (projeId, baskaProjeId, bosProjeId, malzemesizProjeId) = (proje.Id, baska.Id, bos.Id, malzemesiz.Id);
            }

            await using var context = new AppDbContext(temel);
            var servis = new SandikMalzemeRaporService(context);
            var model = await servis.ModelAsync(projeId, default);

            Assert.Equal(("PA-MALZEME", "Sentetik Müşteri", 3, 2), (model.ProjeNo, model.Musteri, model.ToplamSandik, model.MalzemeliSandik));
            Assert.Equal("3 sandıktan 2 sandıkta malzeme girildi. Malzeme girilmemiş sandıklar: 1.", model.Not);
            Assert.Equal(
                [(1, "2", "Sandık 2 / -", "Çivi", 2m, "Kg", "-"), (2, "2", "Sandık 2 / -", "Bant", 3m, "Metre", "-"),
                 (3, "10", "Sandık 10 / -", "çivi", 1.5m, "Kg", "-"), (4, "10", "Sandık 10 / -", "Takoz", 4m, "Adet", "Ahşap")],
                model.Satirlar.Select(s => (s.Sira, s.SandikNo, s.SandikAdi, s.MalzemeAdi, s.Miktar, s.Birim, s.Aciklama)));
            Assert.Equal(
                [(1, "Bant", "Metre", 3m, 1), (2, "Çivi", "Kg", 3.5m, 2), (3, "Takoz", "Adet", 4m, 1)],
                model.Toplamlar.Select(t => (t.Sira, t.MalzemeAdi, t.Birim, t.ToplamMiktar, t.SandikSayisi)));
            Assert.All(model.Satirlar, s => Assert.False(string.IsNullOrWhiteSpace(s.Durum)));

            var excel = await servis.ExcelOlusturAsync(projeId, default);
            var pdf = await servis.PdfOlusturAsync(projeId, default);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
            using (var workbook = new XLWorkbook(new MemoryStream(excel)))
            {
                Assert.Equal([SandikMalzemeRaporService.SandikSayfasi, SandikMalzemeRaporService.ToplamSayfasi],
                    workbook.Worksheets.Select(w => w.Name));
                foreach (var sheet in workbook.Worksheets)
                {
                    Assert.Equal(SandikMalzemeRaporService.Baslik, sheet.Cell(1, 1).GetString());
                    Assert.Equal(("PA-MALZEME", "Sentetik Müşteri", "2 / 3"),
                        (sheet.Cell(2, 2).GetString(), sheet.Cell(2, 4).GetString(), sheet.Cell(3, 2).GetString()));
                    Assert.Equal(model.Not, sheet.Cell(4, 1).GetString());
                }
                var sandikSayfasi = workbook.Worksheet(SandikMalzemeRaporService.SandikSayfasi);
                Assert.Equal(SandikMalzemeRaporService.SandikBasliklari,
                    Enumerable.Range(1, SandikMalzemeRaporService.SandikBasliklari.Length).Select(c => sandikSayfasi.Cell(6, c).GetString()));
                Assert.Equal(model.Satirlar.Select(s => (s.SandikNo, s.SandikAdi, s.Durum, s.MalzemeAdi, s.Miktar, s.Birim, s.Aciklama)),
                    Enumerable.Range(7, model.Satirlar.Count).Select(r => (sandikSayfasi.Cell(r, 2).GetString(),
                        sandikSayfasi.Cell(r, 3).GetString(), sandikSayfasi.Cell(r, 4).GetString(), sandikSayfasi.Cell(r, 5).GetString(),
                        sandikSayfasi.Cell(r, 6).GetValue<decimal>(), sandikSayfasi.Cell(r, 7).GetString(), sandikSayfasi.Cell(r, 8).GetString())));
                var toplamSayfasi = workbook.Worksheet(SandikMalzemeRaporService.ToplamSayfasi);
                Assert.Equal(model.Toplamlar.Select(t => (t.MalzemeAdi, t.Birim, t.ToplamMiktar, t.SandikSayisi)),
                    Enumerable.Range(7, model.Toplamlar.Count).Select(r => (toplamSayfasi.Cell(r, 2).GetString(),
                        toplamSayfasi.Cell(r, 3).GetString(), toplamSayfasi.Cell(r, 4).GetValue<decimal>(),
                        toplamSayfasi.Cell(r, 5).GetValue<int>())));
                Assert.DoesNotContain(workbook.Worksheets.SelectMany(w => w.CellsUsed()), c => c.GetString() == "Gizli");
            }

            // Boş ama düzgün rapor: sandıksız proje ve malzemesiz proje.
            var bosModel = await servis.ModelAsync(bosProjeId, default);
            Assert.Equal(("Projede sandık yok.", 0, 0), (bosModel.Not, bosModel.Satirlar.Count, bosModel.Toplamlar.Count));
            var malzemesizModel = await servis.ModelAsync(malzemesizProjeId, default);
            Assert.Equal(("Projede malzeme girilmiş sandık yok.", 1, 0), (malzemesizModel.Not, malzemesizModel.ToplamSandik,
                malzemesizModel.MalzemeliSandik));
            using (var bosExcel = new XLWorkbook(new MemoryStream(await servis.ExcelOlusturAsync(malzemesizProjeId, default))))
                Assert.All(bosExcel.Worksheets, w => Assert.Equal(6, w.LastRowUsed()!.RowNumber()));
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(await servis.PdfOlusturAsync(bosProjeId, default), 0, 4));
            await Assert.ThrowsAsync<KayitBulunamadiException>(() => servis.ModelAsync(999_999, default));

            // Uç: dosya adı proje numarasıyla; geçersiz biçim 400, olmayan proje 404.
            using var uow = new UnitOfWork(context, NullLogger<UnitOfWork>.Instance);
            var handler = new GetSandikMalzemeRaporuQueryHandler(uow, servis);
            var dosya = await handler.Handle(new GetSandikMalzemeRaporuQuery { ProjeId = projeId, Format = "excel" }, default);
            Assert.Equal(("PA-MALZEME_SandikMalzemeRaporu.xlsx", DosyaIcerigi.ExcelTuru), (dosya.Value!.DosyaAdi, dosya.Value.IcerikTuru));
            var pdfDosya = await handler.Handle(new GetSandikMalzemeRaporuQuery { ProjeId = projeId, Format = "pdf" }, default);
            Assert.Equal("PA-MALZEME_SandikMalzemeRaporu.pdf", pdfDosya.Value!.DosyaAdi);
            Assert.Equal(400, (await handler.Handle(new GetSandikMalzemeRaporuQuery { ProjeId = projeId, Format = "csv" }, default)).StatusCode);
            Assert.Equal(404, (await handler.Handle(new GetSandikMalzemeRaporuQuery { ProjeId = 999_999, Format = "pdf" }, default)).StatusCode);
            Assert.NotEqual(projeId, baskaProjeId);
        });
    }

    private static SandikMalzemeKaydetSatiriDto Satir(string ad, decimal miktar, int birimId, int? id = null, string? aciklama = null) =>
        new() { Id = id, MalzemeAdi = ad, BirimId = birimId, Miktar = miktar, Aciklama = aciklama };

    private sealed class Kurgu
    {
        private DbContextOptions<AppDbContext> _temel = null!;
        public string BaglantiCumlesi { get; private set; } = string.Empty;
        public int ProjeId { get; private set; }
        public int SandikId { get; private set; }
        public int KullaniciId { get; private set; }
        public OrtakUser Kullanici => new(KullaniciId);

        public static async Task<Kurgu> KurAsync(DbContextOptions<AppDbContext> temel)
        {
            var kurgu = new Kurgu { _temel = temel };
            await using (var db = new AppDbContext(temel))
            {
                kurgu.BaglantiCumlesi = db.Database.GetConnectionString()!;
                var kullanici = new Kullanici { AdSoyad = "Kalite Sorumlusu", BasHarf = "KS", Email = "ks@ornek.invalid", RolId = 1 };
                db.Kullanicilar.Add(kullanici);
                await db.SaveChangesAsync();
                kurgu.KullaniciId = kullanici.Id;
            }
            await using (var db = kurgu.Db())
            {
                var proje = new Proje { ProjeNo = "PA-MALZEME", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Normal };
                var sandik = new Sandik { Proje = proje, SandikNo = "7", DurumId = (int)SandikDurum.Kapandi };
                db.Sandiklar.Add(sandik);
                await db.SaveChangesAsync();
                (kurgu.ProjeId, kurgu.SandikId) = (proje.Id, sandik.Id);
            }
            return kurgu;
        }

        /// <summary>Üretimdeki DI sırasıyla interceptor zinciri (olay → kalite onayı → Grid sevk kaydı → denetim → proje kilidi).</summary>
        public AppDbContext Db() =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(BaglantiCumlesi)
                .AddInterceptors(
                [
                    new SandikDurumOlayInterceptor(Kullanici),
                    new SandikKaliteOnayInterceptor(Kullanici, NullLogger<SandikKaliteOnayInterceptor>.Instance),
                    new GridSevkKaydiInterceptor(new GridSevkBaglamDurumu(), Kullanici, NullLogger<GridSevkKaydiInterceptor>.Instance),
                    new AuditInterceptor(Kullanici),
                    new ProjectLockInterceptor()
                ]).Options);

        private async Task<T> CalistirAsync<T>(Func<UnitOfWork, AppDbContext, Task<T>> islem)
        {
            await using var db = Db();
            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
            return await islem(uow, db);
        }

        public Task<Result<SandikMalzemeListesiDto>> KaydetAsync(string surum, params SandikMalzemeKaydetSatiriDto[] satirlar) =>
            KaydetAsync(surum, kilitli: true, satirlar);

        public Task<Result<SandikMalzemeListesiDto>> KaydetAsync(string surum, bool kilitli, params SandikMalzemeKaydetSatiriDto[] satirlar) =>
            KaydetAsync(SandikId, surum, kilitli, satirlar);

        public Task<Result<SandikMalzemeListesiDto>> KaydetAsync(
            int sandikId, string surum, bool kilitli, params SandikMalzemeKaydetSatiriDto[] satirlar) =>
            CalistirAsync((uow, db) => new SandikMalzemeleriKaydetCommandHandler(uow, new EntityFrameworkReadQueryExecutor(), Kullanici,
                    new BirimLookup(), kilitli ? new SandikKaliteOnayKilidi(db) : null)
                .Handle(new SandikMalzemeleriKaydetCommand { SandikId = sandikId, Surum = surum, Satirlar = [.. satirlar] }, default));

        public Task<SandikMalzemeListesiDto> GetirAsync() => GetirAsync(SandikId);

        public async Task<SandikMalzemeListesiDto> GetirAsync(int sandikId)
        {
            var sonuc = await CalistirAsync((uow, _) => new GetSandikMalzemeleriQueryHandler(uow, new EntityFrameworkReadQueryExecutor(),
                    new BirimLookup())
                .Handle(new GetSandikMalzemeleriQuery { SandikId = sandikId }, default));
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return sonuc.Value!;
        }

        public async Task<string> SurumAsync() => (await GetirAsync()).Surum;

        public Task<Result<SandikKaliteOnaySonucDto>> OnaylaAsync(bool kilitli = true) => OnaylaAsync(SandikId, kilitli);

        public Task<Result<SandikKaliteOnaySonucDto>> OnaylaAsync(int sandikId, bool kilitli = true) =>
            CalistirAsync((uow, db) => new SandikKaliteOnaylaCommandHandler(uow, Kullanici, new SahaTamamlamaService(db), kilitli ? new SandikKaliteOnayKilidi(db) : null)
                .Handle(new SandikKaliteOnaylaCommand { SandikId = sandikId }, default));

        public Task<Result<SandikKaliteOnaySonucDto>> TopluOnaylaAsync(params int[] sandikIdleri) =>
            CalistirAsync((uow, db) => new TopluSandikKaliteOnaylaCommandHandler(uow, Kullanici, new SahaTamamlamaService(db), new SandikKaliteOnayKilidi(db))
                .Handle(new TopluSandikKaliteOnaylaCommand { ProjeId = ProjeId, SandikIds = [.. sandikIdleri] }, default));

        public Task<List<SandikMalzemeKullanimi>> SatirlarAsync() => SatirlarAsync(SandikId);

        public async Task<List<SandikMalzemeKullanimi>> SatirlarAsync(int sandikId)
        {
            await using var db = new AppDbContext(_temel);
            return await db.SandikMalzemeKullanimlari.AsNoTracking().Where(m => m.SandikId == sandikId)
                .OrderBy(m => m.Sira).ThenBy(m => m.Id).ToListAsync();
        }

        public async Task<int> MalzemeHareketiSayisiAsync()
        {
            await using var db = new AppDbContext(_temel);
            return await db.HareketGecmisleri.CountAsync(h => h.Islem == "Sandık Malzemesi Güncellendi");
        }

        /// <summary>Kurgunun projesine interceptor'sız (tohum) yeni sandık ekler.</summary>
        public async Task<int> SandikEkleAsync(string no, SandikDurum durum, int? projeId = null)
        {
            await using var db = new AppDbContext(_temel);
            var sandik = new Sandik
            {
                ProjeId = projeId ?? ProjeId, SandikNo = no, DurumId = (int)durum,
                SevkOncesiDurumId = durum == SandikDurum.Sevkedildi ? (int)SandikDurum.Kapandi : null
            };
            db.Sandiklar.Add(sandik);
            await db.SaveChangesAsync();
            return sandik.Id;
        }

        /// <summary>
        /// Sandığın kendisine yazım (adı) proje kilidi interceptor'ından geçer mi: üretim bağlamında kaydedilir, transaction
        /// geri alınır (veri değişmez).
        /// </summary>
        public async Task<bool> SandikYazilabilirMiAsync(int sandikId)
        {
            await using var db = Db();
            await using var tx = await db.Database.BeginTransactionAsync();
            var sandik = await db.Sandiklar.SingleAsync(s => s.Id == sandikId);
            sandik.Ad = $"{sandik.Ad} deneme";
            try
            {
                await db.SaveChangesAsync();
                return true;
            }
            catch (ProjectLockedException)
            {
                return false;
            }
            finally
            {
                await tx.RollbackAsync();
            }
        }

        /// <summary>Aynı kurgu, başka bağlantı ayarıyla (ör. planlayıcının sıralı taraması kapalı).</summary>
        public Kurgu Baglantiyla(string baglantiCumlesi) => new()
        {
            _temel = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(baglantiCumlesi).Options,
            BaglantiCumlesi = baglantiCumlesi, ProjeId = ProjeId, SandikId = SandikId, KullaniciId = KullaniciId
        };
    }

    /// <summary>Birim adı veritabanı tohumuyla aynı (Adet, Metre, Kg).</summary>
    private sealed class BirimLookup : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase =>
            typeof(TLookup) == typeof(LookupBirim) ? ((Birim)id).ToString() : throw new NotSupportedException();
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }
}
