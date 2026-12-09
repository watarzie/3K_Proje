using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.GridNakliye;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık kalite onayı gerçek PostgreSQL'de, üretimdeki interceptor zinciriyle: onay sevkte ve sevkiyat geri alınarak
/// kilit açmada korunur, ürün bilgisi, değişmeyen içerikle Update ve sandık ölçüsü onayı düşürmez; izlenmeyen Update ile
/// miktar değişince ve kapalı sandığa manuel ürün eklenince <see cref="SandikKaliteOnayInterceptor"/> onu iş commit'inden
/// sonra ayrı bağlantıda "içerik değişti" ile kapatır; geri alınan iş onayı düşürmez. Geri açılan sandığın onayı listede
/// düşer, yeniden onayda bayat kayıt "geçersizleşti" olur. Kapatma commit anına göre yapılır (commit'ten önce verilen onay
/// düşer, sonra verilen kalır); taşınan satır iki sandığın onayını düşürür. Serializable 3K işi açıkken başka sandığa
/// verilen onay iki tarafı da serileştirme hatasına düşürmez ve iş bağlamı onay tablosuna SQL göndermez; tek bağlantılı
/// havuzda iş sırasında ikinci bağlantı alınmaz; onay tablosu yokken içerik kaydetmesi bozulmaz (yalnız log). Sandık
/// kilidi, commit edilmemiş onayın uzlaştırmadan kaçmasını önler ve uzlaştırmadan sonra gelen onayı korur; yeni açılan
/// sandığa taşınan izlenmeyen satır eski sandığın onayını düşürür. Kısmi benzersiz indeks bir sandıkta tek açık kaydı
/// garanti eder.
/// </summary>
public sealed class SandikKaliteOnayPostgresTests
{
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OnayYasamDongusu_IcerikVeGeriAcmaIleDuserSevkteKorunur()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);

            Assert.Equal((1, 0), await k.OnaylaAsync());
            var liste = await k.ListeAsync();
            Assert.Equal((true, "Kalite Sorumlusu"), (liste.KaliteOnayliMi, liste.KaliteOnaylayanAdi));
            Assert.NotNull(liste.KaliteOnayTarihi);

            // Ürün bilgisi (seri no) içerik değildir; izlenmeyen Update bütün kolonları yazsa da (belirsiz satır, commit
            // edilmiş içerikle karşılaştırılır) onay kalır. İzlenen nesnenin değişmeden Update edilmesi de düşürmez.
            await k.IcerikGuncelleAsync(i => i.UrunBilgisi = "SN-1");
            await using (var db = k.Db())
            {
                var izlenen = await db.SandikIcerikleri.FirstAsync(i => i.SandikId == k.SandikId);
                db.Update(izlenen);
                await db.SaveChangesAsync();
            }
            await k.SandikGuncelleAsync(s => s.En = 1200);
            // Sevk ve sevkiyat geri alınarak kilit açma (Sevk edildi → Kapandı) kapanma tarihini korur.
            await k.SandikGuncelleAsync(s => s.DurumId = (int)SandikDurum.Sevkedildi);
            Assert.True((await k.ListeAsync()).KaliteOnayliMi);
            await k.SandikGuncelleAsync(s => s.DurumId = (int)SandikDurum.Kapandi);
            Assert.True((await k.ListeAsync()).KaliteOnayliMi);
            Assert.All(await k.OnaylarAsync(), o => Assert.Null(o.KaldirmaTarihi));

            // Sandık Kapandı kalırken miktar değişti (izlenmeyen Update): onay kaydetmenin commit'inden sonra kapanır.
            await k.IcerikGuncelleAsync(i => i.KonulanAdet = 3);
            var ilk = Assert.Single(await k.OnaylarAsync());
            Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, (int?)k.KullaniciId),
                (ilk.KaldirmaTuruId, ilk.KaldiranKullaniciId));
            Assert.False((await k.ListeAsync()).KaliteOnayliMi);
            await k.IcerikGuncelleAsync(i => i.KonulanAdet = 4);

            // Kapalı sandığa manuel ürün: handler'a onay kodu eklenmeden interceptor düşürür; sandık kapalı kalır.
            Assert.Equal((1, 0), await k.OnaylaAsync());
            var ekle = await k.CalistirAsync((uow, db) => new ManuelUrunEkleCommandHandler(uow, new HareketService(uow, db), k.Kullanici)
                .Handle(new ManuelUrunEkleCommand
                {
                    ProjeId = k.ProjeId, SandikId = k.SandikId, BarkodNo = "B-EK", Aciklama = "Ek ürün", IstenenAdet = 1,
                    EklemeNedeni = "Kalite sonrası ek", KullaniciId = k.KullaniciId
                }, default));
            Assert.True(ekle.IsSuccess, ekle.Error?.Message);
            Assert.Equal((int)SandikDurum.Kapandi, (await k.SandikAsync()).DurumId);
            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, (await k.OnaylarAsync())[1].KaldirmaTuruId);

            // Geri açma onayı listede düşürür (kayıt açık kalır); yeniden kapanma onayı geri getirmez.
            Assert.Equal((1, 0), await k.OnaylaAsync());
            await k.SandikGuncelleAsync(s => s.DurumId = (int)SandikDurum.Hazirlaniyor);
            Assert.False((await k.ListeAsync()).KaliteOnayliMi);
            await k.SandikGuncelleAsync(s => s.DurumId = (int)SandikDurum.Kapandi);
            var yenidenKapali = await k.ListeAsync();
            Assert.Equal((false, (DateTime?)null, (string?)null),
                (yenidenKapali.KaliteOnayliMi, yenidenKapali.KaliteOnayTarihi, yenidenKapali.KaliteOnaylayanAdi));
            Assert.Null((await k.OnaylarAsync())[2].KaldirmaTarihi);
            Assert.Equal((1, 0), await k.OnaylaAsync());
            Assert.Equal((0, 1), await k.OnaylaAsync());
            Assert.True((await k.ListeAsync()).KaliteOnayliMi);

            // Elle kaldırma gerekçeyi saklar; kayıt silinmez.
            var kaldir = await k.CalistirAsync((uow, db) => new SandikKaliteOnayiKaldirCommandHandler(uow, new HareketService(uow, db), k.Kullanici, new SandikKaliteOnayKilidi(db))
                .Handle(new SandikKaliteOnayiKaldirCommand { SandikId = k.SandikId, Gerekce = " Kapak hasarlı " }, default));
            Assert.True(kaldir.IsSuccess, kaldir.Error?.Message);
            var onaylar = await k.OnaylarAsync();
            Assert.Equal([3, 3, 2, 1], onaylar.Select(o => o.KaldirmaTuruId!.Value));
            Assert.Equal(new string?[] { null, null, null, "Kapak hasarlı" }, onaylar.Select(o => o.KaldirmaGerekcesi));
            Assert.All(onaylar, o => Assert.Equal(("7", k.ProjeId), (o.SandikNo, o.ProjeId)));
            Assert.False((await k.ListeAsync()).KaliteOnayliMi);
        });
    }

    /// <summary>
    /// İş transaction'ı içinde içerik değişir: onay commit'e kadar açık kalır (iş transaction'ı onay tablosuna dokunmaz),
    /// commit'ten sonra kapanır; geri alınan işte hiç kapanmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_TransactionIcindeIcerikDegisimi_CommitteDuserGeriAlmadaDusmez()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            Assert.Equal((1, 0), await k.OnaylaAsync());

            await using (var db = k.Db())
            {
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                await Assert.ThrowsAsync<InvalidOperationException>(() => uow.ExecuteInTransactionAsync<int>(async ct =>
                {
                    (await db.SandikIcerikleri.FirstAsync(i => i.SandikId == k.SandikId, ct)).KonulanAdet = 2;
                    await uow.SaveChangesAsync(ct);
                    throw new InvalidOperationException("geri al");
                }));
            }
            Assert.Null(Assert.Single(await k.OnaylarAsync()).KaldirmaTarihi);
            Assert.True((await k.ListeAsync()).KaliteOnayliMi);

            await using (var db = k.Db())
            {
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                await uow.ExecuteInTransactionAsync(async ct =>
                {
                    (await db.SandikIcerikleri.FirstAsync(i => i.SandikId == k.SandikId, ct)).KonulanAdet = 2;
                    await uow.SaveChangesAsync(ct);
                    // Commit'ten önce onay yerinde: iş transaction'ı onay tablosunu yazmadı.
                    Assert.Null(Assert.Single(await k.OnaylarAsync()).KaldirmaTarihi);
                    return 0;
                });
            }
            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, Assert.Single(await k.OnaylarAsync()).KaldirmaTuruId);
        });
    }

    /// <summary>
    /// Serializable 3K işi onaylı sandık A'nın içeriğini değiştirmiş ve açıkken başka bağlantıdan sandık B onaylanır; iki
    /// transaction da serileştirme hatası almadan commit edilir. A'nın onayı 3K commit'inden sonra düşer, B'ninki kalır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SerializableUcKIsiAcikkenBaskaSandigaOnay_IkisiDeCommitEdilir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            Assert.Equal((1, 0), await k.OnaylaAsync());
            var denetim = new OnayTablosuSqlDenetimi();

            await using (var db = k.Db(ek: denetim))
            {
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                await uow.ExecuteInTransactionAsync(async ct =>
                {
                    (await db.SandikIcerikleri.FirstAsync(i => i.SandikId == k.SandikId, ct)).KonulanAdet = 3;
                    await uow.SaveChangesAsync(ct);

                    Assert.Equal((1, 0), await k.OnaylaAsync(k.IkinciSandikId));

                    // 3K işi devam eder: aynı transaction'da yeniden okuyup yazar ve commit eder.
                    (await db.SandikIcerikleri.FirstAsync(i => i.SandikId == k.SandikId, ct)).UrunBilgisi = "SN-2";
                    await uow.SaveChangesAsync(ct);
                    return 0;
                });
            }

            var onaylar = await k.OnaylarAsync();
            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, onaylar.Single(o => o.SandikId == k.SandikId).KaldirmaTuruId);
            Assert.Null(onaylar.Single(o => o.SandikId == k.IkinciSandikId).KaldirmaTarihi);
            // İş bağlamı onay tablosuna hiç SQL göndermedi (kapatma ayrı bağlantıda, commit'ten sonra yapıldı).
            Assert.Empty(denetim.Komutlar);
        });
    }

    /// <summary>
    /// Kapatma kesim anına (commit) göre yapılır: iş içeriği değiştirip kaydettikten sonra, commit'inden önce verilen onay
    /// değişmemiş içeriğe verilmiştir ve commit'te düşer; commit'ten sonra verilen onay kalır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_KararSonrasiCommitOncesiVerilenOnayDuserCommitSonrasiKalir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);

            await using (var db = k.Db())
            {
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                await uow.ExecuteInTransactionAsync(async ct =>
                {
                    (await db.SandikIcerikleri.FirstAsync(i => i.SandikId == k.SandikId, ct)).KonulanAdet = 3;
                    await uow.SaveChangesAsync(ct);
                    Assert.Equal((1, 0), await k.OnaylaAsync());
                    return 0;
                });
            }
            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, Assert.Single(await k.OnaylarAsync()).KaldirmaTuruId);

            Assert.Equal((1, 0), await k.OnaylaAsync());
            var onaylar = await k.OnaylarAsync();
            Assert.Equal(2, onaylar.Count);
            Assert.Null(onaylar[1].KaldirmaTarihi);
            Assert.True((await k.ListeAsync()).KaliteOnayliMi);
        });
    }

    /// <summary>İzlenen satırın sandığı değişti (taşıma): eski ve yeni sandığın onayı da düşer.</summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IzlenenSatirBaskaSandigaTasininca_IkiSandiginOnayiDuser()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            Assert.Equal((1, 0), await k.OnaylaAsync());
            Assert.Equal((1, 0), await k.OnaylaAsync(k.IkinciSandikId));

            await using (var db = k.Db())
            {
                (await db.SandikIcerikleri.FirstAsync(i => i.SandikId == k.SandikId)).SandikId = k.IkinciSandikId;
                await db.SaveChangesAsync();
            }

            var onaylar = await k.OnaylarAsync();
            Assert.Equal(2, onaylar.Count);
            Assert.All(onaylar, o => Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, o.KaldirmaTuruId));
        });
    }

    /// <summary>
    /// Onay tablosu yokken (betik uygulanmamış) içerik kaydetmesi bozulmaz: iş commit edilir, kapatma hatası sandık
    /// kimliğiyle Error loglanır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OnayTablosuYokken_IcerikKaydetmesiBozulmazHataLoglanir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            await using (var db = new AppDbContext(temel))
                await db.Database.ExecuteSqlRawAsync("""DROP TABLE "SandikKaliteOnaylari";""");
            var logger = new ToplayanLogger<SandikKaliteOnayInterceptor>();

            await using (var db = k.Db(logger: logger))
            {
                var icerik = await db.SandikIcerikleri.AsNoTracking().FirstAsync(i => i.SandikId == k.SandikId);
                icerik.KonulanAdet = 3;
                db.Update(icerik);
                await db.SaveChangesAsync();
            }

            await using (var db = new AppDbContext(temel))
                Assert.Equal(3, (await db.SandikIcerikleri.AsNoTracking().FirstAsync(i => i.SandikId == k.SandikId)).KonulanAdet);
            var hata = Assert.Single(logger.Kayitlar, x => x.Seviye == LogLevel.Error);
            Assert.Contains(k.SandikId.ToString(), hata.Mesaj);
        });
    }

    /// <summary>
    /// İş transaction'ı sırasında ikinci bağlantı alınmaz: tek bağlantılı havuzda 3K içerik kaydetmesi (izlenen ve izlenmeyen
    /// satır) zaman aşımına düşmeden commit edilir ve onay commit'ten sonra, bağlantı havuza dönünce kapanır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_TekBaglantiliHavuzda_IsSirasindaIkinciBaglantiAlinmaz()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            Assert.Equal((1, 0), await k.OnaylaAsync());
            var tekBaglanti = new NpgsqlConnectionStringBuilder(k.BaglantiCumlesi) { MaxPoolSize = 1, Timeout = 3 }.ConnectionString;
            var logger = new ToplayanLogger<SandikKaliteOnayInterceptor>();

            await using (var db = k.Db(tekBaglanti, logger))
            {
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                await uow.ExecuteInTransactionAsync(async ct =>
                {
                    (await db.SandikIcerikleri.FirstAsync(i => i.SandikId == k.SandikId, ct)).KonulanAdet = 3;
                    var izlenmeyen = await db.SandikIcerikleri.AsNoTracking().FirstAsync(i => i.SandikId == k.IkinciSandikId, ct);
                    izlenmeyen.KonulanAdet = 2;
                    db.Update(izlenmeyen);
                    await uow.SaveChangesAsync(ct);
                    return 0;
                });
            }

            Assert.DoesNotContain(logger.Kayitlar, x => x.Seviye >= LogLevel.Error);
            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, Assert.Single(await k.OnaylarAsync()).KaldirmaTuruId);
        });
    }

    /// <summary>
    /// <c>CekiSatiriAnaVeriGuncelleCommand</c> kalıbı: hedef sandık aynı bağlamda yeni açılır (izlenen, özgün durum
    /// Hazırlanıyor, aday değil), içerik izlenmeden alınıp yeni sandığa Update edilir. Satırın eski (kapalı) sandığının onayı
    /// düşer: belirsiz satırlar aday süzmesinden önce okunur.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IzlenmeyenSatirYeniAcilanSandigaTasininca_EskiSandiginOnayiDuser()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            Assert.Equal((1, 0), await k.OnaylaAsync());

            await using (var db = k.Db())
            {
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                var hedef = new Sandik { ProjeId = k.ProjeId, SandikNo = "9", DurumId = (int)SandikDurum.Hazirlaniyor };
                await uow.GetRepository<Sandik>().AddAsync(hedef);
                await uow.SaveChangesAsync();
                var icerik = (await uow.GetRepository<SandikIcerik>().FindAsync(i => i.SandikId == k.SandikId)).First();
                icerik.SandikId = hedef.Id;
                uow.GetRepository<SandikIcerik>().Update(icerik);
                await uow.SaveChangesAsync();
            }

            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, Assert.Single(await k.OnaylarAsync()).KaldirmaTuruId);
        });
    }

    /// <summary>
    /// Yarış: onay transaction'ı sandık kilidini almış, kaydı eklemiş ama commit etmemişken içerik değişikliği commit edilir.
    /// Commit sonrası uzlaştırma kilidi bekler; onay commit edilince onu görür ve "içerik değişti" ile kapatır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_CommitEdilmemisOnayiUzlastirmaBekler_SonraKapatir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            await using var onayDb = new AppDbContext(temel);
            await using var onayTransaction = await onayDb.Database.BeginTransactionAsync();
            await new SandikKaliteOnayKilidi(onayDb).KilitleAsync([k.SandikId], default);
            var onay = k.YeniOnay(kapali: false);
            // Onay komutunun yazdığı gibi: onay, sandığın o anki kapanışına bağlıdır (aksi halde baştan geçersizdir).
            onay.KapanmaTarihi = (await k.SandikAsync()).KapanmaTarihi;
            onay.OnayTarihi = TurkeyTime.Now;
            onayDb.SandikKaliteOnaylari.Add(onay);
            await onayDb.SaveChangesAsync();

            var icerikDegisimi = Task.Run(() => k.IcerikGuncelleAsync(i => i.KonulanAdet = 3));
            await Task.Delay(500);
            // İçerik kaydı commit edildi; uzlaştırma (kaydetmenin sonunda) sandık kilidini bekliyor.
            Assert.False(icerikDegisimi.IsCompleted);
            await onayTransaction.CommitAsync();
            await icerikDegisimi;

            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, Assert.Single(await k.OnaylarAsync()).KaldirmaTuruId);
        });
    }

    /// <summary>
    /// Ters yarış: uzlaştırma sandık kilidini sırayla önce alır; arkasından gelen onay komutu kilidi uzlaştırma bitince alır,
    /// onay anı kesimden sonradır ve onay kalır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UzlastirmaKilidiTutarkenGelenOnay_SonraVerilirVeKalir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            // Kilidi önce başka bir işlem tutar: uzlaştırma ve onay komutu bu sırayla arkasında bekler.
            await using var tutucuDb = new AppDbContext(temel);
            await using var tutucu = await tutucuDb.Database.BeginTransactionAsync();
            await new SandikKaliteOnayKilidi(tutucuDb).KilitleAsync([k.SandikId], default);

            var icerikDegisimi = Task.Run(() => k.IcerikGuncelleAsync(i => i.KonulanAdet = 3));
            await Task.Delay(300);
            var onayKomutu = Task.Run(() => k.OnaylaAsync());
            await Task.Delay(300);
            Assert.False(icerikDegisimi.IsCompleted);
            Assert.False(onayKomutu.IsCompleted);
            await tutucu.RollbackAsync();
            await icerikDegisimi;
            Assert.Equal((1, 0), await onayKomutu);

            var onay = Assert.Single(await k.OnaylarAsync());
            Assert.Null(onay.KaldirmaTarihi);
            Assert.True((await k.ListeAsync()).KaliteOnayliMi);
        });
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_AcikOnayBenzersiz_EszamanliIkinciOnayDurur()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);

            // Kısmi benzersiz indeks: kapalı kayıtlar serbest, ikinci açık kayıt reddedilir.
            await using (var db = k.Db())
            {
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                db.SandikKaliteOnaylari.AddRange(k.YeniOnay(kapali: true), k.YeniOnay(kapali: true), k.YeniOnay(kapali: false));
                await uow.SaveChangesAsync();
                db.SandikKaliteOnaylari.Add(k.YeniOnay(kapali: false));
                var ihlal = await Assert.ThrowsAsync<UniqueConstraintViolationException>(() => uow.SaveChangesAsync());
                Assert.Equal("IX_SandikKaliteOnaylari_SandikId_Aktif", ihlal.ConstraintName);
            }
            await using (var db = k.Db())
            {
                db.SandikKaliteOnaylari.RemoveRange(db.SandikKaliteOnaylari);
                await db.SaveChangesAsync();
            }

            // Eşzamanlı onay: handler açık kaydı okuduktan hemen sonra başka bağlantı aynı sandığa açık kayıt yazar.
            var araya = new OkumadanSonraOnayYaz(k);
            Result<SandikKaliteOnaySonucDto>? sonuc = null;
            Exception? hata = null;
            await using (var db = k.Db(ek: araya))
            {
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                try
                {
                    sonuc = await new SandikKaliteOnaylaCommandHandler(uow, k.Kullanici, new SahaTamamlamaService(db), new SandikKaliteOnayKilidi(db))
                        .Handle(new SandikKaliteOnaylaCommand { SandikId = k.SandikId }, default);
                }
                catch (ConcurrencyConflictException ex)
                {
                    // Serializable'da PostgreSQL okunmuş anahtardaki çakışmayı benzersizlik yerine serileştirme hatası
                    // olarak da bildirebilir; pipeline bunu da 409'a çevirir.
                    hata = ex;
                }
            }
            Assert.True(araya.Yazdi);
            // Benzersiz indeks ihlali "başkası onayladı" der; serileştirme hatası hangi değişiklik olduğunu bilmez, genel 409'dur.
            if (hata is null)
            {
                Assert.Equal(409, sonuc!.StatusCode);
                Assert.Contains(sonuc.Error!.Message,
                    new[] { SandikKaliteOnayKurali.EszamanliOnayMesaji, SandikKaliteOnayKurali.EszamanliDegisiklikMesaji });
            }
            var acik = Assert.Single(await k.OnaylarAsync());
            Assert.Null(acik.KaldirmaTarihi);
            // Ret: hareket kaydı da yazılmadı.
            await using var kontrol = k.Db();
            Assert.False(await kontrol.HareketGecmisleri.AnyAsync(h => h.Islem == "Sandık Kalite Onayı"));
        });
    }

    private sealed class Kurgu
    {
        private DbContextOptions<AppDbContext> _temel = null!;
        public string BaglantiCumlesi { get; private set; } = string.Empty;
        public int ProjeId { get; private set; }
        public int SandikId { get; private set; }
        public int IkinciSandikId { get; private set; }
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
                var proje = new Proje { ProjeNo = "PA-KALITE", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Normal };
                var ceki = new Ceki { Proje = proje, OrijinalDosyaYolu = "ceki.xlsx", YuklemeTarihi = new DateTime(2026, 11, 1, 9, 0, 0) };
                Sandik KapaliSandik(string no, int sira)
                {
                    var sandik = new Sandik { Proje = proje, SandikNo = no, DurumId = (int)SandikDurum.Kapandi };
                    db.SandikIcerikleri.Add(new SandikIcerik
                    {
                        Sandik = sandik,
                        TahsisMiktari = 4,
                        KonulanAdet = 4,
                        CekiSatiri = new CekiSatiri
                        {
                            Ceki = ceki, SiraNo = sira, BarkodNo = $"B-{sira}", Aciklama = "Ürün", IstenenAdet = 4, GelenMiktar = 4,
                            DurumId = (int)UrunDurum.Tamamlandi
                        }
                    });
                    return sandik;
                }
                var ilk = KapaliSandik("7", 1);
                var ikinci = KapaliSandik("8", 2);
                await db.SaveChangesAsync();
                (kurgu.ProjeId, kurgu.SandikId, kurgu.IkinciSandikId) = (proje.Id, ilk.Id, ikinci.Id);
            }
            Assert.NotNull((await kurgu.SandikAsync()).KapanmaTarihi);
            return kurgu;
        }

        /// <summary>
        /// Üretimdeki DI sırasıyla, her bağlam için yeni interceptor örnekleri: olay → kalite onayı → Grid sevk kaydı →
        /// denetim alanları → proje kilidi. Bağlantı cümlesi değiştirilebilir (ör. tek bağlantılı havuz).
        /// </summary>
        public AppDbContext Db(string? baglanti = null, ILogger<SandikKaliteOnayInterceptor>? logger = null, params IInterceptor[] ek) =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(baglanti ?? BaglantiCumlesi)
                .AddInterceptors(
                [
                    new SandikDurumOlayInterceptor(Kullanici),
                    new SandikKaliteOnayInterceptor(Kullanici, logger ?? NullLogger<SandikKaliteOnayInterceptor>.Instance),
                    new GridSevkKaydiInterceptor(new GridSevkBaglamDurumu(), Kullanici, NullLogger<GridSevkKaydiInterceptor>.Instance),
                    new AuditInterceptor(Kullanici),
                    new ProjectLockInterceptor(),
                    .. ek
                ]).Options);

        public async Task<T> CalistirAsync<T>(Func<UnitOfWork, AppDbContext, Task<T>> islem)
        {
            await using var db = Db();
            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
            return await islem(uow, db);
        }

        public async Task<(int Onaylanan, int ZatenOnayli)> OnaylaAsync(int? sandikId = null)
        {
            var sonuc = await CalistirAsync((uow, db) => new SandikKaliteOnaylaCommandHandler(uow, Kullanici, new SahaTamamlamaService(db), new SandikKaliteOnayKilidi(db))
                .Handle(new SandikKaliteOnaylaCommand { SandikId = sandikId ?? SandikId }, default));
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return (sonuc.Value!.OnaylananSayisi, sonuc.Value.ZatenOnayliSayisi);
        }

        public async Task<SandikDto> ListeAsync()
        {
            var sonuc = await CalistirAsync((uow, db) => new GetProjeSandiklariQueryHandler(new SandikService(uow, db), new Lookup(),
                    new SahaTamamlamaService(db), new SahaAktarimSilmeKorumaService(db), uow, new EntityFrameworkReadQueryExecutor())
                .Handle(new GetProjeSandiklariQuery { ProjeId = ProjeId }, default));
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return Assert.Single(sonuc.Value!, s => s.Id == SandikId);
        }

        /// <summary>Çoğu yolun kalıbı: izlenmeyen nesne değiştirilip Update edilir (bütün kolonlar yazılır).</summary>
        public async Task IcerikGuncelleAsync(Action<SandikIcerik> degistir)
        {
            await using var db = Db();
            var icerik = await db.SandikIcerikleri.AsNoTracking().OrderBy(i => i.Id).FirstAsync(i => i.SandikId == SandikId);
            degistir(icerik);
            db.Update(icerik);
            await db.SaveChangesAsync();
        }

        public async Task SandikGuncelleAsync(Action<Sandik> degistir)
        {
            await using var db = Db();
            var sandik = await db.Sandiklar.AsNoTracking().SingleAsync(s => s.Id == SandikId);
            degistir(sandik);
            db.Update(sandik);
            await db.SaveChangesAsync();
        }

        public async Task<Sandik> SandikAsync()
        {
            await using var db = Db();
            return await db.Sandiklar.AsNoTracking().SingleAsync(s => s.Id == SandikId);
        }

        public async Task<List<SandikKaliteOnayi>> OnaylarAsync()
        {
            await using var db = new AppDbContext(_temel);
            return await db.SandikKaliteOnaylari.AsNoTracking().OrderBy(o => o.Id).ToListAsync();
        }

        public SandikKaliteOnayi YeniOnay(bool kapali) => new()
        {
            ProjeId = ProjeId, SandikId = SandikId, SandikNo = "7", OnaylayanKullaniciId = KullaniciId,
            KaldirmaTarihi = kapali ? new DateTime(2026, 11, 2) : null,
            KaldirmaTuruId = kapali ? (int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi : null
        };
    }

    /// <summary>Handler'ın açık onay okumasından hemen sonra ayrı bağlantıda aynı sandığa açık onay yazar (bir kez).</summary>
    private sealed class OkumadanSonraOnayYaz(Kurgu kurgu) : DbCommandInterceptor
    {
        public bool Yazdi { get; private set; }

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (!Yazdi && command.CommandText.Contains("FROM \"SandikKaliteOnaylari\""))
            {
                Yazdi = true;
                await using var baglanti = new NpgsqlConnection(kurgu.BaglantiCumlesi);
                await baglanti.OpenAsync(cancellationToken);
                await using var ekle = new NpgsqlCommand("""
                    INSERT INTO "SandikKaliteOnaylari" ("ProjeId", "SandikId", "SandikNo", "OnaylayanKullaniciId", "OnayTarihi", "CreatedDate")
                    SELECT "ProjeId", "Id", "SandikNo", @k, now(), now() FROM "Sandiklar" WHERE "Id" = @s
                    """, baglanti);
                ekle.Parameters.AddWithValue("k", kurgu.KullaniciId);
                ekle.Parameters.AddWithValue("s", kurgu.SandikId);
                await ekle.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }

    /// <summary>Bağlamın onay tablosuna gönderdiği komutları toplar (iş bağlamında boş kalmalı).</summary>
    private sealed class OnayTablosuSqlDenetimi : DbCommandInterceptor
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Komutlar { get; } = new();

        private void Denetle(DbCommand komut)
        {
            if (komut.CommandText.Contains("SandikKaliteOnaylari", StringComparison.Ordinal))
                Komutlar.Enqueue(komut.CommandText);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Denetle(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Denetle(command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class ToplayanLogger<T> : ILogger<T>
    {
        public System.Collections.Concurrent.ConcurrentQueue<(LogLevel Seviye, string Mesaj)> Kayitlar { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Kayitlar.Enqueue((logLevel, formatter(state, exception)));
    }

    private sealed class Lookup : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase => id.ToString();
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }
}
