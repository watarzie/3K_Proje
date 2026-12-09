using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using _3K.Application.Features.UcKIslemleri.DTOs;
using _3K.Application.Features.UcKIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;

namespace _3K.Application.Tests;

/// <summary>
/// 3K Sahası görünümünün PostgreSQL sınırı (izole yerel sunucu, 127.0.0.1:55439): hareket okuyucusu canlı ve arşiv
/// tablolarını UNION ALL ile birleştirip yalnız karşılama hareketlerini (işlem tipi 5, karşılama durumu; aynı durumun
/// tekrarı dahil) ya da istenince eski toplu kaydı seçer, projeyi çeki satırından tamamlar, tarihe göre sayfalar ve
/// personel özetini "Karşılanan" eklerinden toplar; ürünler sorgusunun sahadaki (sandığa konmamış), açık ve Kapandı
/// sandıklara konan miktar ifadeleri, sevk kilidi, kapsamı, araması, sıralaması ve son karşılama bilgisi gerçek SQL'de
/// doğru çalışır. Sorgular
/// veriyi değiştirmez. Uygulama veritabanı kullanılmaz.
/// </summary>
public sealed class UcKSahaPostgresTests
{
    private static readonly DateTime Gun = new(2026, 12, 1, 10, 0, 0);

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KarsilamaKayitlari_CanliVeArsiviBirlestirir_ProjeSatirdan_TurSuzgeci()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            db.Kullanicilar.AddRange(Kullanici(70, "Ali 3K"), Kullanici(71, "Veli 3K"));
            db.Projeler.AddRange(
                new Proje { Id = 500, ProjeNo = "PA-500", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal },
                new Proje { Id = 501, ProjeNo = "PA-501", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Saha });
            db.Cekiler.AddRange(new Ceki { Id = 600, ProjeId = 500 }, new Ceki { Id = 601, ProjeId = 501 });
            db.CekiSatirlari.AddRange(Satir(1001, "1", "Plaka", gelen: 0), Satir(1002, "1", "Röle", gelen: 0, cekiId: 601));
            db.HareketGecmisleri.AddRange(
                // Bekliyor → Tam Geldi: karşılama.
                Canli(500, IslemTipi.UcKDurumGuncellendi, 70, Gun, "CekiSatiri", "1001", "1", "2", "3K Durum Göncellendi", "x | Karşılanan: 2"),
                // Tam Geldi'nin tekrarı (2 → 2): karşılamadır (eski değer şartı yok).
                Canli(500, IslemTipi.UcKDurumGuncellendi, 70, Gun.AddHours(1), "CekiSatiri", "1001", "2", "2", "Toplu Sevk Adeti Tam Geldi", "parti | Karşılanan: 1.5"),
                // Gelmedi ve Geri Gönderildi karşılama değildir.
                Canli(500, IslemTipi.UcKDurumGuncellendi, 70, Gun.AddHours(2), "CekiSatiri", "1001", "2", "4", "3K Durum Göncellendi", "gelmedi"),
                Canli(500, IslemTipi.UcKDurumGuncellendi, 70, Gun.AddHours(3), "CekiSatiri", "1001", "2", "12", "3K Durum Göncellendi", "geri | Karşılanan: 9"),
                // Hareketin projesi yanlış yazılmış (500): proje satırdan (501) tamamlanır.
                Canli(500, IslemTipi.UcKDurumGuncellendi, 71, Gun.AddHours(4), "CekiSatiri", "1002", "1", "10", "3K Durum Göncellendi", "ted | Karşılanan: 3"),
                // Eski toplu durum güncellemesi: yalnız istenince.
                Canli(500, IslemTipi.TopluDurumGuncellendi, 71, Gun.AddHours(5), "TopluDurumGuncelleme", "1001,1002", null, "2", "3K Toplu Tam Geldi", "toplu"),
                // Grid hareketi (aynı değer) 3K karşılaması değildir.
                Canli(500, IslemTipi.GridDurumGuncellendi, 70, Gun.AddHours(6), "CekiSatiri", "1001", "10", "2", "Grid Durum Güncellendi", "grid"),
                // Aralık dışı karşılama.
                Canli(500, IslemTipi.UcKDurumGuncellendi, 70, new DateTime(2026, 10, 1), "CekiSatiri", "1001", "1", "2", "3K Durum Göncellendi", "eski"));
            db.HareketGecmisleriArsiv.Add(new HareketGecmisiArsiv
            {
                ProjeId = 500, ProjeNo = "PA-500", ReferansTipi = "CekiSatiri", ReferansId = "1001", Islem = "3K Durum Göncellendi",
                IslemTipiId = (int)IslemTipi.UcKDurumGuncellendi, KullaniciId = 71, KullaniciAdi = "Veli 3K", Tarih = Gun.AddMinutes(-30),
                EskiDeger = "1", YeniDeger = "14", Aciklama = "eski kayıt, ek yok"
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var once = await GoruntuAsync(db);

            IUcKHareketOkuyucu okuyucu = new UcKHareketOkuyucu(db);
            UcKHareketFiltresi Filtre(UcKHareketTuru tur = UcKHareketTuru.Karsilama, int boyut = 10, int? kullanici = null, int? proje = null, string? arama = null) =>
                new(new DateTime(2026, 11, 25), new DateTime(2026, 12, 3), tur, kullanici, proje, arama, 1, boyut);

            var karsilama = await okuyucu.KarsilamaHareketleriAsync(Filtre(), ProjeGorunurlukKapsami.Tumu);
            Assert.Equal(4, karsilama.ToplamKayit);
            Assert.Equal([(false, "1002"), (false, "1001"), (false, "1001"), (true, "1001")],
                karsilama.Kayitlar.Select(k => (k.ArsivdenMi, k.ReferansId!)));
            Assert.Equal((501, "PA-501", "Veli 3K"), (karsilama.Kayitlar[0].ProjeId, karsilama.Kayitlar[0].ProjeNo, karsilama.Kayitlar[0].KullaniciAdi));
            Assert.Equal((500, "PA-500", "Veli 3K"), (karsilama.Kayitlar[3].ProjeId, karsilama.Kayitlar[3].ProjeNo, karsilama.Kayitlar[3].KullaniciAdi));
            // Personel özeti: kayıt sayısı ve "Karşılanan" eklerinin toplamı (eksiz arşiv kaydı toplamı değiştirmez).
            Assert.Equal([(70, "Ali 3K", 2, (decimal?)3.5m), (71, "Veli 3K", 2, (decimal?)3m)],
                karsilama.PersonelOzeti.OrderBy(p => p.KullaniciId).Select(p => (p.KullaniciId, p.KullaniciAdi, p.KayitSayisi, p.KarsilananAdet)));

            var sayfa2 = await okuyucu.KarsilamaHareketleriAsync(Filtre(boyut: 3) with { SayfaNo = 2 }, ProjeGorunurlukKapsami.Tumu);
            Assert.Equal([(true, "1001")], sayfa2.Kayitlar.Select(k => (k.ArsivdenMi, k.ReferansId!)));

            var toplu = await okuyucu.KarsilamaHareketleriAsync(Filtre(UcKHareketTuru.Toplu), ProjeGorunurlukKapsami.Tumu);
            Assert.Equal([("TopluDurumGuncelleme", 500)], toplu.Kayitlar.Select(k => (k.ReferansTipi, k.ProjeId)));
            Assert.Equal([(71, (decimal?)null)], toplu.PersonelOzeti.Select(p => (p.KullaniciId, p.KarsilananAdet)));
            Assert.Equal(5, (await okuyucu.KarsilamaHareketleriAsync(Filtre(UcKHareketTuru.Karsilama | UcKHareketTuru.Toplu), ProjeGorunurlukKapsami.Tumu)).ToplamKayit);

            var personelSuzulu = await okuyucu.KarsilamaHareketleriAsync(Filtre(kullanici: 71), ProjeGorunurlukKapsami.Tumu);
            Assert.Equal(2, personelSuzulu.ToplamKayit);
            Assert.All(personelSuzulu.Kayitlar, k => Assert.Equal(71, k.KullaniciId));
            // Personel süzgeci özeti daraltmaz.
            Assert.Equal([70, 71], personelSuzulu.PersonelOzeti.Select(p => p.KullaniciId).Order());
            // Proje süzgeci satırın projesine göredir: hareketin yanlış projesi (500) eşleşmez.
            Assert.Equal(["1002"], (await okuyucu.KarsilamaHareketleriAsync(Filtre(proje: 501), ProjeGorunurlukKapsami.Tumu)).Kayitlar.Select(k => k.ReferansId!));
            Assert.Equal(3, (await okuyucu.KarsilamaHareketleriAsync(Filtre(proje: 500), ProjeGorunurlukKapsami.Tumu)).ToplamKayit);
            Assert.Equal(1, (await okuyucu.KarsilamaHareketleriAsync(Filtre(arama: "pa-501"), ProjeGorunurlukKapsami.Tumu)).ToplamKayit);
            Assert.Equal(2, (await okuyucu.KarsilamaHareketleriAsync(Filtre(arama: "veli"), ProjeGorunurlukKapsami.Tumu)).ToplamKayit);

            // Satırın son karşılaması (canlı ve arşiv; Gelmedi/Geri Gönderildi ve Grid hareketi sayılmaz) ve günlük sayı.
            var son = await okuyucu.SonKarsilamalariAsync([1001, 1002, 9999]);
            Assert.Equal([1001, 1002], son.Keys.Order());
            Assert.Equal((Gun.AddHours(1), "Ali 3K"), (son[1001].Tarih, son[1001].KullaniciAdi));
            Assert.Equal((Gun.AddHours(4), "Veli 3K"), (son[1002].Tarih, son[1002].KullaniciAdi));
            Assert.Equal(4, await okuyucu.KarsilamaSayisiAsync(Gun.Date, Gun.Date.AddDays(1), ProjeGorunurlukKapsami.Tumu));
            Assert.Equal([("1001", Gun.AddHours(1)), ("1002", Gun.AddHours(4))],
                (await okuyucu.SonKarsilamaTarihleri().ToListAsync()).OrderBy(x => x.ReferansId).Select(x => (x.ReferansId, x.Tarih)));

            // Handler: proje tipi satırın projesinden, ek ayrıştırılır.
            var handler = new GetUcKKarsilamaGecmisiQueryHandler(
                okuyucu, new UnitOfWork(db, NullLogger<UnitOfWork>.Instance), new EntityFrameworkReadQueryExecutor(), new Lookup(), SabitGorunurluk.Tumu);
            var ekran = (await handler.Handle(
                new GetUcKKarsilamaGecmisiQuery { Baslangic = new(2026, 11, 25), Bitis = new(2026, 12, 2), Tur = UcKKarsilamaTuru.Hepsi, PageSize = 10 },
                CancellationToken.None)).Value!;
            Assert.Equal(5, ekran.Liste.TotalCount);
            var ted = ekran.Liste.Items.Single(x => x.CekiSatiriId == 1002);
            Assert.Equal(((int?)(int)ProjeTipi.Saha, "PA-501", (decimal?)3m, "Tedarikçiden Geldi"), (ted.ProjeTipiId, ted.ProjeNo, ted.KarsilananAdet, ted.IslemMetni));
            var topluDto = ekran.Liste.Items.Single(x => x.TopluUrunSayisi.HasValue);
            Assert.Equal(("Toplu Tam Geldi (2 ürün)", true, (int?)null), (topluDto.UrunMetni, topluDto.TopluMu, topluDto.CekiSatiriId));

            Assert.Equal(once, await GoruntuAsync(db));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UrunlerSorgusu_KapsamSevkKilidiAramaSiralamaSayfalamaVeSonKarsilama_VeriDegismez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            db.Kullanicilar.Add(Kullanici(70, "Ali 3K"));
            db.Projeler.AddRange(
                new Proje { Id = 500, ProjeNo = "PA-500", Musteri = "Güney Trafo", ProjeTipiId = (int)ProjeTipi.Normal },
                new Proje { Id = 501, ProjeNo = "PA-501", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal, DurumId = (int)ProjeDurum.SevkEdildi },
                new Proje { Id = 502, ProjeNo = "PA-502", Musteri = "Kuzey", ProjeTipiId = (int)ProjeTipi.Saha });
            db.Cekiler.AddRange(new Ceki { Id = 600, ProjeId = 500 }, new Ceki { Id = 601, ProjeId = 501 }, new Ceki { Id = 602, ProjeId = 502 });
            db.Sandiklar.AddRange(
                new Sandik { Id = 700, ProjeId = 500, SandikNo = "1", DurumId = (int)SandikDurum.Hazirlaniyor },
                new Sandik { Id = 701, ProjeId = 500, SandikNo = "2", DurumId = (int)SandikDurum.Sevkedildi },
                new Sandik { Id = 702, ProjeId = 500, SandikNo = "3", DurumId = (int)SandikDurum.Sevkedildi, SevkiyatDuzeltmeAcikMi = true });
            var plaka = Satir(1001, "1", "Bağlantı Plakası", gelen: 4);
            plaka.StokKarsilanan = 1;
            var gonderilen = Satir(1002, "1", "Başka projeye verildi", gelen: 3);
            gonderilen.ProjeGonderilen = 3;
            var iptal = Satir(1005, "1", "Grid iptal", gelen: 1, ucK: UcKDurum.TedarikcidenGeldi, grid: GridDurum.Iptal);
            iptal.TedarikciKarsilanan = 1;
            var projeden = Satir(1008, "1", "Projeden", gelen: 0, ucK: UcKDurum.ProjedenKarsilandi, cekiId: 602);
            projeden.ProjeKarsilanan = 2;
            db.CekiSatirlari.AddRange(
                plaka,
                gonderilen,
                // Sevk edilmiş (düzeltmesi kapalı) sandıkta: dışarıda.
                Satir(1003, "2", "Sevkli sandık", gelen: 2),
                // Düzeltmesi açık sevkli sandıkta 2, sandık dışında 1: içeride, sahada 1.
                Satir(1004, "3", "Düzeltmede", gelen: 3),
                // Tamamı açık sandıkta (10.12.2026): dışarıda.
                Satir(1009, "1", "Tamamı açık sandıkta", gelen: 2),
                iptal,
                // Sevk edilmiş projede: dışarıda.
                Satir(1006, "1", "Sevkli proje", gelen: 2, cekiId: 601),
                // 3K'da miktarı yok: dışarıda.
                Satir(1007, "1", "Gelmedi", gelen: 0, ucK: UcKDurum.Bekliyor, cekiId: 602),
                projeden);
            db.SandikIcerikleri.AddRange(
                new SandikIcerik { SandikId = 700, CekiSatiriId = 1001, TahsisMiktari = 2, KonulanAdet = 2 },
                new SandikIcerik { SandikId = 701, CekiSatiriId = 1003, TahsisMiktari = 2, KonulanAdet = 2 },
                new SandikIcerik { SandikId = 702, CekiSatiriId = 1004, TahsisMiktari = 2, KonulanAdet = 2 },
                new SandikIcerik { SandikId = 700, CekiSatiriId = 1009, TahsisMiktari = 2, KonulanAdet = 2 });
            db.HareketGecmisleri.AddRange(
                Canli(500, IslemTipi.UcKDurumGuncellendi, 70, Gun, "CekiSatiri", "1001", "1", "2", "3K Durum Göncellendi", "x | Karşılanan: 4"),
                Canli(502, IslemTipi.UcKDurumGuncellendi, 70, Gun.AddDays(-2), "CekiSatiri", "1008", "1", "8", "3K Durum Göncellendi", "x | Karşılanan: 2"),
                // 1005'in Gelmedi hareketi karşılama değildir: 1005'in son karşılaması yoktur.
                Canli(500, IslemTipi.UcKDurumGuncellendi, 70, Gun.AddDays(2), "CekiSatiri", "1005", "1", "4", "3K Durum Göncellendi", "gelmedi"),
                // Bugünkü karşılama (listede olmayan satır): özet bugünü sayar.
                Canli(500, IslemTipi.UcKDurumGuncellendi, 70, TurkeyTime.Now.Date, "CekiSatiri", "1002", "1", "2", "3K Durum Göncellendi", "bugün"));
            db.HareketGecmisleriArsiv.Add(new HareketGecmisiArsiv
            {
                ProjeId = 500, ProjeNo = "PA-500", ReferansTipi = "CekiSatiri", ReferansId = "1004", Islem = "3K Durum Göncellendi",
                IslemTipiId = (int)IslemTipi.UcKDurumGuncellendi, KullaniciId = 70, KullaniciAdi = "Ali 3K", Tarih = Gun.AddDays(1),
                EskiDeger = "1", YeniDeger = "2", Aciklama = "arşiv"
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var once = await GoruntuAsync(db);

            var saha = new OrtakSaha();
            saha.AktifKaynaklar.Add(1001);
            var handler = new GetUcKSahaUrunleriQueryHandler(
                new UnitOfWork(db, NullLogger<UnitOfWork>.Instance),
                new EntityFrameworkReadQueryExecutor(),
                new Lookup(),
                saha,
                new UcKHareketOkuyucu(db), SabitGorunurluk.Tumu);
            async Task<UcKSahaUrunleriDto> Getir(GetUcKSahaUrunleriQuery q) => (await handler.Handle(q, CancellationToken.None)).Value!;
            async Task<List<int>> Kimlikler(GetUcKSahaUrunleriQuery q) => (await Getir(q)).Liste.Items.Select(x => x.CekiSatiriId).ToList();

            var tumu = await Getir(new GetUcKSahaUrunleriQuery { PageSize = 50 });
            Assert.Equal([1001, 1005, 1004, 1008], tumu.Liste.Items.Select(x => x.CekiSatiriId)); // proje, sandık, sıra
            // Özet sahadaki (sandık dışı) miktarla: 3 + 2 + 1 + 2; eski sandık dışı satır sayısı satır sayısına eşittir.
            Assert.Equal((4, 8m, 2, 4, 1), (tumu.Ozet.SatirSayisi, tumu.Ozet.ToplamMiktar, tumu.Ozet.ProjeSayisi, tumu.Ozet.SandikDisiSatir, tumu.Ozet.BugunKarsilama));
            var p = tumu.Liste.Items[0];
            Assert.Equal((3m, 2m, 3m, 5m, 0m), (p.UcKMevcutMiktar, p.SandigaKonanMiktar, p.SandikDisiMiktar, p.KalanMiktar, p.KapaliSandiktakiMiktar));
            Assert.Equal((Gun, "Ali 3K", true, "Tam Geldi", "Adet"), (p.SonKarsilamaTarihi!.Value, p.SonKarsilamaPersoneli, p.SahayaAktarildiMi, p.UcKDurumuMetni, p.Birim));
            Assert.Equal((2m, 0m, (DateTime?)null), (tumu.Liste.Items[1].UcKMevcutMiktar, tumu.Liste.Items[1].KalanMiktar, tumu.Liste.Items[1].SonKarsilamaTarihi));
            Assert.Equal((1m, 2m, 1m), (tumu.Liste.Items[2].UcKMevcutMiktar, tumu.Liste.Items[2].SandigaKonanMiktar, tumu.Liste.Items[2].SandikDisiMiktar));
            Assert.Equal(((int)ProjeTipi.Saha, 2m, false), (tumu.Liste.Items[3].ProjeTipiId, tumu.Liste.Items[3].ProjeKarsilanan, tumu.Liste.Items[3].SahayaAktarildiMi));

            // Eski "sandik-disi" kapsamı "tumu" ile aynı sonucu verir.
            Assert.Equal([1001, 1005, 1004, 1008], await Kimlikler(new GetUcKSahaUrunleriQuery { Kapsam = UcKSahaKapsami.SandikDisi }));
            Assert.Equal(4, (await Getir(new GetUcKSahaUrunleriQuery { Kapsam = UcKSahaKapsami.SandikDisi })).Ozet.SatirSayisi); // özet kapsamdan bağımsız
            Assert.Equal([1008], await Kimlikler(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.ProjedenKarsilandi }));
            Assert.Equal([1008], await Kimlikler(new GetUcKSahaUrunleriQuery { ProjeTipiId = (int)ProjeTipi.Saha }));
            Assert.Equal([1008], await Kimlikler(new GetUcKSahaUrunleriQuery { ProjeId = 502 }));
            Assert.Equal(3, (await Getir(new GetUcKSahaUrunleriQuery { Arama = "güney" })).Liste.TotalCount);
            Assert.Equal([1001], await Kimlikler(new GetUcKSahaUrunleriQuery { Arama = "bağlantı" }));
            Assert.Equal([1004], await Kimlikler(new GetUcKSahaUrunleriQuery { Arama = "B-1004" }));

            // Miktar sıralaması sahadaki miktarla: 3, 2, 2, 1 (eşitlikte proje no).
            Assert.Equal([1001, 1005, 1008, 1004], await Kimlikler(new GetUcKSahaUrunleriQuery { Siralama = UcKSahaSiralama.Miktar, Azalan = true }));
            Assert.Equal([1008, 1001, 1005, 1004], await Kimlikler(new GetUcKSahaUrunleriQuery { Siralama = UcKSahaSiralama.Proje, Azalan = true }));
            // Son karşılamaya göre: canlı ∪ arşivdeki en yeni; tarihi olmayan satır iki yönde de sondadır.
            Assert.Equal([1004, 1001, 1008, 1005], await Kimlikler(new GetUcKSahaUrunleriQuery { Siralama = UcKSahaSiralama.SonKarsilama, Azalan = true }));
            Assert.Equal([1008, 1001, 1004, 1005], await Kimlikler(new GetUcKSahaUrunleriQuery { Siralama = UcKSahaSiralama.SonKarsilama }));
            Assert.Equal([1001, 1004], await Kimlikler(new GetUcKSahaUrunleriQuery { KarsilamaBaslangic = Gun.Date, KarsilamaBitis = Gun.Date.AddDays(1) }));
            Assert.Equal([1008], await Kimlikler(new GetUcKSahaUrunleriQuery { KarsilamaBitis = Gun.Date.AddDays(-1), Siralama = UcKSahaSiralama.SonKarsilama }));

            var sayfa2 = await Getir(new GetUcKSahaUrunleriQuery { PageSize = 3, PageNumber = 2 });
            Assert.Equal([1008], sayfa2.Liste.Items.Select(x => x.CekiSatiriId));
            Assert.Equal((4, 2), (sayfa2.Liste.TotalCount, sayfa2.Liste.TotalPages));
            var tarihSayfa = await Getir(new GetUcKSahaUrunleriQuery { Siralama = UcKSahaSiralama.SonKarsilama, Azalan = true, PageSize = 2, PageNumber = 2 });
            Assert.Equal([1008, 1005], tarihSayfa.Liste.Items.Select(x => x.CekiSatiriId));
            Assert.Equal(4, tarihSayfa.Liste.TotalCount);

            Assert.Equal(once, await GoruntuAsync(db));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UrunlerSorgusu_BosKapsamdaOzetSifir_FazlaGeldiSuzgeciKarsilamaTipiniEsler()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            var handler = new GetUcKSahaUrunleriQueryHandler(
                new UnitOfWork(db, NullLogger<UnitOfWork>.Instance),
                new EntityFrameworkReadQueryExecutor(),
                new Lookup(),
                new OrtakSaha(),
                new UcKHareketOkuyucu(db), SabitGorunurluk.Tumu);
            async Task<UcKSahaUrunleriDto> Getir(GetUcKSahaUrunleriQuery q) => (await handler.Handle(q, CancellationToken.None)).Value!;

            // Boş kapsam: özetin toplama sorgusu satır döndürmez, özet sıfırdır.
            var bos = await Getir(new GetUcKSahaUrunleriQuery());
            Assert.Equal((0, 0m, 0, 0, 0), (bos.Ozet.SatirSayisi, bos.Ozet.ToplamMiktar, bos.Ozet.ProjeSayisi, bos.Ozet.SandikDisiSatir, bos.Ozet.BugunKarsilama));
            Assert.Equal(0, bos.Liste.TotalCount);

            db.Projeler.Add(new Proje { Id = 500, ProjeNo = "PA-500", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal });
            db.Cekiler.Add(new Ceki { Id = 600, ProjeId = 500 });
            db.Sandiklar.Add(new Sandik { Id = 700, ProjeId = 500, SandikNo = "1", DurumId = (int)SandikDurum.Hazirlaniyor });
            // Fazla Geldi işlemi güncel durumu Tam Geldi yazar, Fazla Geldi karşılama tipinde kalır.
            var fazla = Satir(1001, "1", "Fazla", gelen: 3);
            fazla.UcKKarsilamaTipiId = (int)UcKDurum.FazlaGeldi;
            db.CekiSatirlari.AddRange(
                fazla,
                Satir(1002, "1", "Tam", gelen: 2),
                // Güncel durumu Fazla Geldi olan eski kayıt.
                Satir(1003, "1", "Eski fazla", gelen: 1, ucK: UcKDurum.FazlaGeldi),
                Satir(1004, "1", "Eksik", gelen: 1, ucK: UcKDurum.EksikGeldi));
            db.SandikIcerikleri.Add(new SandikIcerik { SandikId = 700, CekiSatiriId = 1002, TahsisMiktari = 2, KonulanAdet = 2 });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var once = await GoruntuAsync(db);

            var fazlaGeldi = await Getir(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.FazlaGeldi });
            Assert.Equal([1001, 1003], fazlaGeldi.Liste.Items.Select(x => x.CekiSatiriId));
            Assert.Equal(((int?)(int)UcKDurum.FazlaGeldi, "Tam Geldi"), (fazlaGeldi.Liste.Items[0].UcKKarsilamaTipiId, fazlaGeldi.Liste.Items[0].UcKDurumuMetni));
            // Özet süzgeçten bağımsız ve SQL'de: 1002 tamamen açık sandıkta olduğu için sayılmaz; 3 satır, 5 adet, 1 proje.
            Assert.Equal((3, 5m, 1, 3), (fazlaGeldi.Ozet.SatirSayisi, fazlaGeldi.Ozet.ToplamMiktar, fazlaGeldi.Ozet.ProjeSayisi, fazlaGeldi.Ozet.SandikDisiSatir));
            Assert.Equal([1001], (await Getir(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.TamGeldi })).Liste.Items.Select(x => x.CekiSatiriId));
            Assert.Equal([1004], (await Getir(new GetUcKSahaUrunleriQuery { UcKDurumuId = (int)UcKDurum.EksikGeldi })).Liste.Items.Select(x => x.CekiSatiriId));

            Assert.Equal(once, await GoruntuAsync(db));
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UrunlerSorgusu_YalnizSandikDisiMiktarGorunur_KapaliVeAcikSandiktakiDuser_TahsissizKapaliEslesmeGizlenir_VeriDegismez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            db.Projeler.Add(new Proje { Id = 500, ProjeNo = "PA-500", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal });
            db.Cekiler.Add(new Ceki { Id = 600, ProjeId = 500 });
            db.Sandiklar.AddRange(
                new Sandik { Id = 700, ProjeId = 500, SandikNo = "1", DurumId = (int)SandikDurum.Hazirlaniyor },
                new Sandik { Id = 701, ProjeId = 500, SandikNo = "2", DurumId = (int)SandikDurum.Kapandi },
                new Sandik { Id = 702, ProjeId = 500, SandikNo = "3", DurumId = (int)SandikDurum.Kapandi });
            var fiiliAcik = Satir(1005, "2", "Fiili açık sandıkta", gelen: 2);
            fiiliAcik.FiiliSandikNo = "1";
            var fiiliKapali = Satir(1006, "9", "Fiili kapalı sandıkta", gelen: 3);
            fiiliKapali.FiiliSandikNo = "3";
            db.CekiSatirlari.AddRange(
                // Bölünmüş: 6 Kapandı sandıkta, 3 açık sandıkta; sahada yalnız sandık dışındaki 1.
                Satir(1001, "1", "Bölünmüş", gelen: 10),
                // Tamamı Kapandı sandıkta: sahada 0, listelenmez.
                Satir(1002, "2", "Tamamı kapalı", gelen: 5),
                // Tahsissiz, çekideki numarası Kapandı sandık: gizlenir.
                Satir(1003, "2", "Tahsissiz kapalı", gelen: 2),
                // Tahsissiz, eşleşen sandık yok: görünür, tamamı dışarıda.
                Satir(1004, "9", "Tahsissiz eşleşmesiz", gelen: 2),
                fiiliAcik,
                fiiliKapali,
                // 5 geldi, 3'ü açık sandıkta: sahada 2, sandığa konan 3.
                Satir(1007, "1", "Kısmen açık sandıkta", gelen: 5),
                // Tamamı açık sandıkta: listelenmez.
                Satir(1008, "1", "Tamamı açık sandıkta", gelen: 4),
                // Kapandı + açık sandıkta bütün miktar: listelenmez.
                Satir(1009, "1", "Karışık sandıkta", gelen: 5));
            db.SandikIcerikleri.AddRange(
                new SandikIcerik { SandikId = 701, CekiSatiriId = 1001, TahsisMiktari = 6, KonulanAdet = 6 },
                new SandikIcerik { SandikId = 700, CekiSatiriId = 1001, TahsisMiktari = 4, KonulanAdet = 3 },
                new SandikIcerik { SandikId = 701, CekiSatiriId = 1002, TahsisMiktari = 5, KonulanAdet = 5 },
                new SandikIcerik { SandikId = 700, CekiSatiriId = 1007, TahsisMiktari = 3, KonulanAdet = 3 },
                new SandikIcerik { SandikId = 700, CekiSatiriId = 1008, TahsisMiktari = 4, KonulanAdet = 4 },
                new SandikIcerik { SandikId = 702, CekiSatiriId = 1009, TahsisMiktari = 2, KonulanAdet = 2 },
                new SandikIcerik { SandikId = 700, CekiSatiriId = 1009, TahsisMiktari = 3, KonulanAdet = 3 });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var once = await GoruntuAsync(db);

            var handler = new GetUcKSahaUrunleriQueryHandler(
                new UnitOfWork(db, NullLogger<UnitOfWork>.Instance),
                new EntityFrameworkReadQueryExecutor(),
                new Lookup(),
                new OrtakSaha(),
                new UcKHareketOkuyucu(db), SabitGorunurluk.Tumu);
            async Task<UcKSahaUrunleriDto> Getir(GetUcKSahaUrunleriQuery q) => (await handler.Handle(q, CancellationToken.None)).Value!;

            var tumu = await Getir(new GetUcKSahaUrunleriQuery { PageSize = 50 });
            var satirlar = tumu.Liste.Items.OrderBy(x => x.CekiSatiriId).ToList();
            Assert.Equal([1001, 1004, 1005, 1007], satirlar.Select(x => x.CekiSatiriId));
            // Kaynak dökümü (10) − Kapandı sandıktaki (6) − açık sandıktaki (3) = sahadaki (1); eski sandık dışı alanı aynı.
            Assert.Equal((1m, 3m, 1m, 6m), (satirlar[0].UcKMevcutMiktar, satirlar[0].SandigaKonanMiktar, satirlar[0].SandikDisiMiktar, satirlar[0].KapaliSandiktakiMiktar));
            Assert.Equal((2m, 0m, 2m, 0m), (satirlar[1].UcKMevcutMiktar, satirlar[1].SandigaKonanMiktar, satirlar[1].SandikDisiMiktar, satirlar[1].KapaliSandiktakiMiktar));
            Assert.Equal((2m, 0m, 2m, 0m), (satirlar[2].UcKMevcutMiktar, satirlar[2].SandigaKonanMiktar, satirlar[2].SandikDisiMiktar, satirlar[2].KapaliSandiktakiMiktar));
            Assert.Equal((2m, 3m, 2m, 0m), (satirlar[3].UcKMevcutMiktar, satirlar[3].SandigaKonanMiktar, satirlar[3].SandikDisiMiktar, satirlar[3].KapaliSandiktakiMiktar));
            // Özet listeyle aynı kapsamı sayar: 4 satır, sahadaki toplam 7; eski sandık dışı satır sayısı satır sayısına eşit.
            Assert.Equal((4, 7m, 1, 4), (tumu.Ozet.SatirSayisi, tumu.Ozet.ToplamMiktar, tumu.Ozet.ProjeSayisi, tumu.Ozet.SandikDisiSatir));

            // Eski "sandik-disi" kapsamı "tumu" ile aynı sonucu verir (sıra ve toplam dahil).
            var disi = await Getir(new GetUcKSahaUrunleriQuery { Kapsam = UcKSahaKapsami.SandikDisi, PageSize = 50 });
            Assert.Equal(tumu.Liste.Items.Select(x => x.CekiSatiriId), disi.Liste.Items.Select(x => x.CekiSatiriId));
            Assert.Equal(4, disi.Liste.TotalCount);

            // Miktar sıralaması sahadaki miktarı kullanır (açık ve Kapandı sandıktaki adet düşülmüş): 2, 2, 2, 1.
            var miktar = await Getir(new GetUcKSahaUrunleriQuery { Siralama = UcKSahaSiralama.Miktar, Azalan = true, PageSize = 50 });
            Assert.Equal([1005, 1007, 1004, 1001], miktar.Liste.Items.Select(x => x.CekiSatiriId));

            var sayfa2 = await Getir(new GetUcKSahaUrunleriQuery { PageSize = 3, PageNumber = 2 });
            Assert.Single(sayfa2.Liste.Items);
            Assert.Equal((4, 2), (sayfa2.Liste.TotalCount, sayfa2.Liste.TotalPages));

            Assert.Equal(once, await GoruntuAsync(db));
        });
    }

    /// <summary>Çeki satırı, sandık içeriği ve hareket tablolarının durumu: sorgu öncesi/sonrası aynı kalmalıdır.</summary>
    private static async Task<string> GoruntuAsync(AppDbContext db)
    {
        var satirlar = await db.CekiSatirlari.AsNoTracking().OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.GelenMiktar, x.StokKarsilanan, x.ProjeKarsilanan, x.TedarikciKarsilanan, x.ProjeGonderilen, x.UcKDurumuId, x.UcKKarsilamaTipiId, x.GridDurumuId })
            .ToListAsync();
        var icerikler = await db.SandikIcerikleri.AsNoTracking().OrderBy(x => x.Id).Select(x => new { x.Id, x.KonulanAdet, x.TahsisMiktari }).ToListAsync();
        var canli = await db.HareketGecmisleri.AsNoTracking().CountAsync();
        var arsiv = await db.HareketGecmisleriArsiv.AsNoTracking().CountAsync();
        return string.Join(";", satirlar) + "|" + string.Join(";", icerikler) + $"|{canli}|{arsiv}";
    }

    private static Kullanici Kullanici(int id, string ad) => new()
    {
        Id = id, AdSoyad = ad, BasHarf = ad[..1], Email = $"k{id}@ornek.local", SifreHash = "x", RolId = 3
    };

    private static HareketGecmisi Canli(int projeId, IslemTipi tip, int kullanici, DateTime tarih, string referansTipi, string referansId,
        string? eski, string? yeni, string islem, string aciklama) => new()
    {
        ProjeId = projeId, ReferansTipi = referansTipi, ReferansId = referansId, Islem = islem, IslemTipiId = (int)tip,
        KullaniciId = kullanici, Tarih = tarih, EskiDeger = eski, YeniDeger = yeni, Aciklama = aciklama
    };

    private static CekiSatiri Satir(int id, string sandikNo, string aciklama, decimal gelen, UcKDurum ucK = UcKDurum.TamGeldi,
        GridDurum grid = GridDurum.TamGeldi, int cekiId = 600) => new()
    {
        Id = id, CekiId = cekiId, SiraNo = id, BarkodNo = "B-" + id, Aciklama = aciklama, CekideGecenSandikNo = sandikNo, IstenenAdet = 10,
        BirimId = (int)Birim.Adet, GridDurumuId = (int)grid, GelenMiktar = gelen, UcKDurumuId = (int)ucK,
        UcKKarsilamaTipiId = (int)ucK
    };

    private sealed class Lookup : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase =>
            typeof(TLookup) == typeof(LookupUcKDurum)
                ? id switch { 1 => "Bekliyor", 2 => "Tam Geldi", 8 => "Projeden Karşılandı", 10 => "Tedarikçiden Geldi", 14 => "Fazla Geldi", _ => "?" }
                : typeof(TLookup) == typeof(LookupBirim) && id == (int)Birim.Adet ? "Adet" : "?";
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }
}
