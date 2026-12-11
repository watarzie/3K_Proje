using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MediatR;
using Npgsql;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Constants;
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
/// Sandık kalite kontrol maddeleri (C-20) gerçek PostgreSQL'de, üretimdeki interceptor zinciriyle: açık sandıkta işaretlenen
/// madde sandık kapanınca geçerli kalır, son madde yalnız kapalı sandıkta işaretlenir ve 5/5 kalite onayını yazar; sandık
/// geri açılınca (Açıldı olayı) bütün maddeler düşer, aynı numaranın yeniden işaretlenmesi bayat kaydı "geçersizleşti" yapar.
/// İçerik değişince açık ve kapalı sandığın maddeleri commit'ten sonra "içerik değişti" ile kapanır; geri alınan iş
/// düşürmez. Onaylı sandıkta madde kaldırmak gerekçe ister ve onayı da kapatır. Kısmi benzersiz indeks her maddenin tek açık
/// kaydını garanti eder; madde tanımı silinemez (RESTRICT). 49 numaralı betik madde listesini beş başlangıç maddesiyle
/// kurar (dolu listeye dokunmaz) ve geçerli onayların sandıklarını bütün aktif maddelerle bir kez doldurur. Kurgu,
/// betiğin tohumuyla aynı beş tanımı (kimlik 1–5) yazar.
/// </summary>
public sealed class SandikKaliteMaddePostgresTests
{
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_AcikSandiktaIsaretlenenMaddeler_KapanincaKalir_BesinciOnayVerir_GeriAcilincaDuser()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            await k.SandikGuncelleAsync(k.SandikId, s => s.DurumId = (int)SandikDurum.Hazirlaniyor);

            SandikKaliteKontrolDto? son = null;
            for (var no = 1; no <= 4; no++)
                son = await k.MaddeAsync(k.SandikId, no, isaretli: true);
            Assert.Equal((4, false), (son!.UygunSayisi, son.GecerliOnayVar));
            var acikta = await k.MaddeSonucAsync(k.SandikId, 5, isaretli: true);
            Assert.Equal((400, SandikKaliteMaddeKurali.SonMaddeKapaliDegilMesaji), (acikta.StatusCode, acikta.Error!.Message));

            // Açıkken işaretlenen dört madde sandık kapanınca da geçerlidir (işaretten sonra Açıldı olayı yok).
            await k.SandikGuncelleAsync(k.SandikId, s => s.DurumId = (int)SandikDurum.Kapandi);
            var kapali = await k.ListeAsync(k.SandikId);
            Assert.Equal((4, false), (kapali.KaliteMaddeSayisi, kapali.KaliteOnayliMi));

            var besinci = await k.MaddeAsync(k.SandikId, 5, isaretli: true);
            Assert.Equal((5, true), (besinci.UygunSayisi, besinci.GecerliOnayVar));
            Assert.All(besinci.Maddeler, m => Assert.Equal((true, "Kalite Sorumlusu"), (m.Sonuc == SandikKaliteMaddeSonucu.Uygun, m.IsaretleyenAdi)));
            var kapanma = (await k.SandikAsync(k.SandikId)).KapanmaTarihi;
            Assert.Equal(new DateTime?[] { null, null, null, null, kapanma }, (await k.MaddelerAsync()).Select(m => m.KapanmaTarihi));
            var onay = Assert.Single(await k.OnaylarAsync());
            Assert.Equal(((DateTime?)null, kapanma), (onay.KaldirmaTarihi, onay.KapanmaTarihi));
            var onayli = await k.ListeAsync(k.SandikId);
            Assert.Equal((5, true), (onayli.KaliteMaddeSayisi, onayli.KaliteOnayliMi));
            Assert.Equal(5, await k.HareketSayisiAsync("Kalite Kontrol Maddesi İşaretlendi"));
            Assert.Equal(1, await k.HareketSayisiAsync("Sandık Kalite Onayı"));

            // Geri açma: kayıtlar açık kalır ama hiçbiri geçerli değildir; yeniden kapanma da geri getirmez.
            await k.SandikGuncelleAsync(k.SandikId, s => s.DurumId = (int)SandikDurum.Hazirlaniyor);
            Assert.Equal((0, false), ((await k.ListeAsync(k.SandikId)).KaliteMaddeSayisi, (await k.ListeAsync(k.SandikId)).KaliteOnayliMi));
            await k.SandikGuncelleAsync(k.SandikId, s => s.DurumId = (int)SandikDurum.Kapandi);
            var kontrol = await k.KontrolAsync(k.SandikId);
            Assert.Equal((0, false), (kontrol.UygunSayisi, kontrol.GecerliOnayVar));
            Assert.All(kontrol.Maddeler, m => Assert.True(m.Sonuc == null && m.IsaretleyenAdi is null && m.IsaretTarihi is null));
            Assert.Equal(0, (await k.ListeAsync(k.SandikId)).KaliteMaddeSayisi);
            Assert.All(await k.MaddelerAsync(), m => Assert.Null(m.KaldirmaTarihi));

            // Yeniden işaretleme: aynı numaranın bayat kaydı "geçersizleşti" ile kapanır, yeni kayıt açılır.
            Assert.Equal(1, (await k.MaddeAsync(k.SandikId, 1, isaretli: true)).UygunSayisi);
            var maddeler = await k.MaddelerAsync();
            Assert.Equal(6, maddeler.Count);
            Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.Gecersizlesti, 1), (maddeler[0].KaldirmaTuruId, maddeler[0].MaddeTanimId));
            Assert.Equal((1, (DateTime?)null), (maddeler[5].MaddeTanimId, maddeler[5].KaldirmaTarihi));
            Assert.Equal(1, (await k.ListeAsync(k.SandikId)).KaliteMaddeSayisi);
        });
    }

    /// <summary>
    /// İçerik değişince açık ve kapalı sandığın geçerli maddeleri iş commit'inden sonra "içerik değişti" ile kapanır; geri
    /// alınan iş düşürmez, ürün bilgisi (seri no) içerik sayılmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IcerikDegisince_AcikVeKapaliSandiginMaddeleriDuser_GeriAlinanIsDusurmez()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            await k.SandikGuncelleAsync(k.IkinciSandikId, s => s.DurumId = (int)SandikDurum.Hazirlaniyor);
            await k.MaddeAsync(k.SandikId, 1, isaretli: true);
            await k.MaddeAsync(k.SandikId, 2, isaretli: true);
            await k.MaddeAsync(k.IkinciSandikId, 1, isaretli: true);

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
            Assert.All(await k.MaddelerAsync(), m => Assert.Null(m.KaldirmaTarihi));

            await k.IcerikGuncelleAsync(k.SandikId, i => i.KonulanAdet = 3);
            await k.IcerikGuncelleAsync(k.IkinciSandikId, i => i.KonulanAdet = 3);

            var maddeler = await k.MaddelerAsync();
            Assert.Equal(3, maddeler.Count);
            Assert.All(maddeler, m => Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, (int?)k.KullaniciId),
                (m.KaldirmaTuruId, m.KaldiranKullaniciId)));
            Assert.Equal(0, (await k.ListeAsync(k.SandikId)).KaliteMaddeSayisi);
            Assert.Equal(0, (await k.ListeAsync(k.IkinciSandikId)).KaliteMaddeSayisi);

            // Değişiklikten sonra verilen işaret kalır; seri no değişikliği düşürmez.
            await k.MaddeAsync(k.SandikId, 1, isaretli: true);
            await k.IcerikGuncelleAsync(k.SandikId, i => i.UrunBilgisi = "SN-1");
            Assert.Equal(1, (await k.ListeAsync(k.SandikId)).KaliteMaddeSayisi);
        });
    }

    /// <summary>
    /// Onaylı sandıkta madde kaldırmak gerekçe ister (ret veriyi değiştirmez); gerekçeyle madde ve onay elle kaldırıldı olur.
    /// Sevk edilmiş sandıkta yeni işaret reddedilir, kaldırma çalışır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_OnayliSandiktaMaddeKaldirma_GerekceIsterOnayiDeKapatir_SevkliSandiktaYalnizKaldirilir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            for (var no = 1; no <= 5; no++)
                await k.MaddeAsync(k.SandikId, no, isaretli: true);
            Assert.True((await k.ListeAsync(k.SandikId)).KaliteOnayliMi);

            var red = await k.MaddeSonucAsync(k.SandikId, 3, isaretli: false);
            Assert.Equal(400, red.StatusCode);
            Assert.All(await k.MaddelerAsync(), m => Assert.Null(m.KaldirmaTarihi));
            Assert.Null(Assert.Single(await k.OnaylarAsync()).KaldirmaTarihi);

            var kaldir = await k.MaddeAsync(k.SandikId, 3, isaretli: false, gerekce: " Kapak hasarlı ");
            Assert.Equal((4, false), (kaldir.UygunSayisi, kaldir.GecerliOnayVar));
            var ucuncu = (await k.MaddelerAsync()).Single(m => m.MaddeTanimId == 3);
            Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, "Kapak hasarlı"), (ucuncu.KaldirmaTuruId, ucuncu.KaldirmaGerekcesi));
            var onay = Assert.Single(await k.OnaylarAsync());
            Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, "Kapak hasarlı"), (onay.KaldirmaTuruId, onay.KaldirmaGerekcesi));
            Assert.Equal(1, await k.HareketSayisiAsync("Sandık Kalite Onayı Kaldırıldı"));

            // Sevk edilmiş sandık: yeni işaret 400, onaysız kaldırma gerekçesiz çalışır.
            await k.SandikGuncelleAsync(k.SandikId, s => s.DurumId = (int)SandikDurum.Sevkedildi);
            var sevkli = await k.MaddeSonucAsync(k.SandikId, 3, isaretli: true);
            Assert.Equal((400, SandikKaliteMaddeKurali.SevkliSandikMesaji), (sevkli.StatusCode, sevkli.Error!.Message));
            Assert.Equal(3, (await k.MaddeAsync(k.SandikId, 2, isaretli: false)).UygunSayisi);
            Assert.Equal(1, await k.HareketSayisiAsync("Kalite Kontrol Maddesi Kaldırıldı"));
        });
    }

    /// <summary>
    /// C-21 yazma yolu handler üzerinden gerçek PostgreSQL'de, onaylı Kapandı sandıkta:
    /// <list type="bullet">
    /// <item>Uygun madde Uygun değil (açıklamalı) yapılır: eski kayıt "sonuç değişti" (5) ile kapanır, yeni açık kayıt
    /// açıklamayı taşır; onay "elle kaldırıldı" ve uygunsuzluk gerekçesiyle kapanır, "onay kaldırıldı" hareketi yazılır; sonuç
    /// ve açıklama CHECK'leri ile kaldırma türü CHECK'i (1–5) geçer.</item>
    /// <item>Aynı maddede yalnız açıklama değişir: yine "sonuç değişti" ile kapanış ve yeni kayıt (kapanmış onay yeniden
    /// kapanmaz).</item>
    /// <item>Uygun değil → Uygun: bütün maddeler Uygun olduğu için yeni onay yazılır.</item>
    /// <item>Açıklamasız Uygun değil 400 alır ve hiçbir kayıt, onay ya da hareket değişmez.</item>
    /// <item>Sevk edilmiş sandıkta yalnız açıklamayı düzenleme (aynı sonuç, yeni açıklama) de yeni sonuçtur: 400.</item>
    /// </list>
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SonucDegisikligi_OnayiDusurur_AciklamaDuzenlemesiTur5_UygunaDonusOnaylar_AciklamasizRet()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            for (var no = 1; no <= 5; no++)
                await k.MaddeAsync(k.SandikId, no, isaretli: true);
            Assert.True((await k.ListeAsync(k.SandikId)).KaliteOnayliMi);
            var sonucDegisti = (int?)(int)SandikKaliteOnayKaldirmaTuru.SonucDegisti;

            // 1) Uygun → Uygun değil: onay düşer, gerekçe açıklamadan üretilir.
            var uygunsuz = await k.SonucAsync(k.SandikId, 3, SandikKaliteMaddeSonucu.UygunDegil, "  Kapak hasarlı ");
            Assert.True(uygunsuz.IsSuccess, uygunsuz.Error?.Message);
            Assert.Equal((false, (SandikKaliteDurumu?)SandikKaliteDurumu.DuzeltmeBekliyor, 4, 1),
                (uygunsuz.Value!.GecerliOnayVar, uygunsuz.Value.KaliteDurumu, uygunsuz.Value.UygunSayisi, uygunsuz.Value.UygunsuzSayisi));
            var ucuncu = (await k.MaddelerAsync()).Where(m => m.MaddeTanimId == 3).ToList();
            Assert.Equal(2, ucuncu.Count);
            Assert.Equal((sonucDegisti, SandikKaliteMaddeSonucu.Uygun, (string?)null, (string?)null),
                (ucuncu[0].KaldirmaTuruId, ucuncu[0].Sonuc, ucuncu[0].UygunsuzlukAciklamasi, ucuncu[0].KaldirmaGerekcesi));
            Assert.Equal(((DateTime?)null, SandikKaliteMaddeSonucu.UygunDegil, "Kapak hasarlı"),
                (ucuncu[1].KaldirmaTarihi, ucuncu[1].Sonuc, ucuncu[1].UygunsuzlukAciklamasi));
            var dusen = Assert.Single(await k.OnaylarAsync());
            var tanim3 = (await k.TanimlarAsync()).Single(t => t.Id == 3);
            Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi,
                    SandikKaliteMaddeKurali.UygunsuzlukGerekcesi(tanim3.Baslik, "Kapak hasarlı"), (int?)k.KullaniciId),
                (dusen.KaldirmaTuruId, dusen.KaldirmaGerekcesi, dusen.KaldiranKullaniciId));
            Assert.Equal(1, await k.HareketSayisiAsync("Sandık Kalite Onayı Kaldırıldı"));
            var liste = await k.ListeAsync(k.SandikId);
            Assert.Equal((false, 4, 1, (SandikKaliteDurumu?)SandikKaliteDurumu.DuzeltmeBekliyor),
                (liste.KaliteOnayliMi, liste.KaliteMaddeSayisi, liste.KaliteUygunsuzSayisi, liste.KaliteDurumu));

            // 2) Yalnız açıklama değişir: yine tür 5 ile kapanış ve yeni kayıt; onay zaten kapalı, ikinci hareket yok.
            var duzenle = await k.SonucAsync(k.SandikId, 3, SandikKaliteMaddeSonucu.UygunDegil, "Kapak ve köşe hasarlı");
            Assert.True(duzenle.IsSuccess, duzenle.Error?.Message);
            ucuncu = (await k.MaddelerAsync()).Where(m => m.MaddeTanimId == 3).ToList();
            Assert.Equal(3, ucuncu.Count);
            Assert.Equal((sonucDegisti, "Kapak hasarlı"), (ucuncu[1].KaldirmaTuruId, ucuncu[1].UygunsuzlukAciklamasi));
            Assert.Equal(((DateTime?)null, SandikKaliteMaddeSonucu.UygunDegil, "Kapak ve köşe hasarlı"),
                (ucuncu[2].KaldirmaTarihi, ucuncu[2].Sonuc, ucuncu[2].UygunsuzlukAciklamasi));
            Assert.Equal(1, await k.HareketSayisiAsync("Sandık Kalite Onayı Kaldırıldı"));
            Assert.Single(await k.OnaylarAsync());

            // 3) Açıklamasız Uygun değil: 400, hiçbir kayıt ya da hareket değişmez.
            var maddelerOnce = await k.MaddelerAsync();
            var hareketOnce = await k.HareketSayisiAsync("Kalite Kontrol Maddesi İşaretlendi");
            var aciklamasiz = await k.SonucAsync(k.SandikId, 4, SandikKaliteMaddeSonucu.UygunDegil, "   ");
            Assert.Equal((400, SandikKaliteMaddeKurali.UygunsuzlukAciklamasiBosMesaji), (aciklamasiz.StatusCode, aciklamasiz.Error!.Message));
            Assert.Equal(maddelerOnce.Select(m => (m.Id, m.KaldirmaTarihi, m.Sonuc)), (await k.MaddelerAsync()).Select(m => (m.Id, m.KaldirmaTarihi, m.Sonuc)));
            Assert.Equal(hareketOnce, await k.HareketSayisiAsync("Kalite Kontrol Maddesi İşaretlendi"));
            Assert.Single(await k.OnaylarAsync());

            // 4) Uygun değil → Uygun: bütün aktif maddeler Uygun ve sandık Kapandı → yeni onay.
            var uygun = await k.SonucAsync(k.SandikId, 3, SandikKaliteMaddeSonucu.Uygun, "yok sayılır");
            Assert.True(uygun.IsSuccess, uygun.Error?.Message);
            Assert.Equal((true, (SandikKaliteDurumu?)SandikKaliteDurumu.Onaylandi, 5, 0),
                (uygun.Value!.GecerliOnayVar, uygun.Value.KaliteDurumu, uygun.Value.UygunSayisi, uygun.Value.UygunsuzSayisi));
            ucuncu = (await k.MaddelerAsync()).Where(m => m.MaddeTanimId == 3).ToList();
            Assert.Equal((4, sonucDegisti), (ucuncu.Count, ucuncu[2].KaldirmaTuruId));
            Assert.Equal((SandikKaliteMaddeSonucu.Uygun, (string?)null), (ucuncu[3].Sonuc, ucuncu[3].UygunsuzlukAciklamasi));
            var onaylar = await k.OnaylarAsync();
            Assert.Equal(2, onaylar.Count);
            Assert.Null(onaylar[1].KaldirmaTarihi);
            Assert.Equal(2, await k.HareketSayisiAsync("Sandık Kalite Onayı"));

            // 5) Sevk edilmiş sandıkta yalnız açıklama düzenlemesi (aynı sonuç, yeni açıklama) de yeni sonuçtur: 400, veri
            // değişmez. Aynı sonuç ve açıklama ise değişiklik değildir.
            Assert.True((await k.SonucAsync(k.SandikId, 2, SandikKaliteMaddeSonucu.UygunDegil, "Etiket eksik")).IsSuccess);
            await k.SandikGuncelleAsync(k.SandikId, s => s.DurumId = (int)SandikDurum.Sevkedildi);
            var sevkOnce = await k.MaddelerAsync();
            var sevkliDuzenleme = await k.SonucAsync(k.SandikId, 2, SandikKaliteMaddeSonucu.UygunDegil, "Etiket ve barkod eksik");
            Assert.Equal((400, SandikKaliteMaddeKurali.SevkliSandikMesaji), (sevkliDuzenleme.StatusCode, sevkliDuzenleme.Error!.Message));
            Assert.True((await k.SonucAsync(k.SandikId, 2, SandikKaliteMaddeSonucu.UygunDegil, "Etiket eksik")).IsSuccess);
            Assert.Equal(sevkOnce.Select(m => (m.Id, m.KaldirmaTarihi, m.UygunsuzlukAciklamasi)),
                (await k.MaddelerAsync()).Select(m => (m.Id, m.KaldirmaTarihi, m.UygunsuzlukAciklamasi)));
        });
    }

    /// <summary>
    /// Her maddenin tek açık kaydı (kısmi benzersiz indeks); kapalı kayıtlar serbest. Olmayan tanıma işaret yazılamaz,
    /// işareti olan tanım silinemez (RESTRICT: kaldırma pasifleştirmedir).
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_AcikMaddeBenzersiz_KapaliKayitlarSerbest_TanimSilinemez()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            await using (var db = k.Db())
            {
                using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
                db.SandikKaliteKontrolMaddeleri.AddRange(k.YeniMadde(1, kapali: true), k.YeniMadde(1, kapali: true),
                    k.YeniMadde(1, kapali: false), k.YeniMadde(2, kapali: false));
                await uow.SaveChangesAsync();
                db.SandikKaliteKontrolMaddeleri.Add(k.YeniMadde(1, kapali: false));
                var ihlal = await Assert.ThrowsAsync<UniqueConstraintViolationException>(() => uow.SaveChangesAsync());
                Assert.Equal("IX_SandikKaliteKontrolMaddeleri_SandikId_MaddeTanimId_Aktif", ihlal.ConstraintName);
            }

            await using (var db = k.Db())
            {
                db.SandikKaliteKontrolMaddeleri.Add(k.YeniMadde(99, kapali: false));
                var hata = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
                Assert.Equal("FK_SandikKaliteKontrolMaddeleri_MaddeTanimlari", Assert.IsType<PostgresException>(hata.InnerException).ConstraintName);
            }
            await using (var db = new AppDbContext(temel))
            {
                var hata = await Assert.ThrowsAsync<PostgresException>(() =>
                    db.Database.ExecuteSqlRawAsync("""DELETE FROM "KaliteKontrolMaddeTanimlari" WHERE "Id" = 1"""));
                Assert.Equal("FK_SandikKaliteKontrolMaddeleri_MaddeTanimlari", hata.ConstraintName);
            }
            Assert.Equal(4, (await k.MaddelerAsync()).Count);
        });
    }

    /// <summary>
    /// 49 numaralı betik madde listesini beş başlangıç maddesiyle (kimlik, sıra ve metinler testteki tohumla aynı) kurar;
    /// geçerli onayın sandığına onaydaki kapanma tarihi, onaylayan, onay tarihi ve tanım başlığıyla beş madde yazılır
    /// (onaylı sandık 5/5 görünür); kapalı onay ve bayat (kapanma tarihi sandığınkinden farklı) açık onay doldurulmaz.
    /// Tekrar çalıştırma, betikten sonra kaldırılan maddeyi geri getirmez ve uygulamanın değiştirdiği listeye dokunmaz;
    /// uygulamanın eklediği tanım tohumdan sonraki kimliği alır.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik49GeriDoldurma_AcikOnayaBesMaddeYazar_TekrarCalistirmaDegistirmez()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            var kapanma = (await k.SandikAsync(k.SandikId)).KapanmaTarihi;
            var onayTarihi = new DateTime(2026, 12, 1, 10, 30, 0);
            await using (var db = k.Db())
            {
                await db.Database.ExecuteSqlRawAsync("""DROP TABLE "SandikKaliteKontrolMaddeleri"; DROP TABLE "KaliteKontrolMaddeTanimlari";""");
                db.SandikKaliteOnaylari.AddRange(
                    k.YeniOnay(k.SandikId, "7", kapanma, onayTarihi, kapali: false),
                    k.YeniOnay(k.IkinciSandikId, "8", kapanma, onayTarihi, kapali: true),
                    k.YeniOnay(k.IkinciSandikId, "8", kapanma!.Value.AddDays(-1), onayTarihi, kapali: false));
                await db.SaveChangesAsync();
            }

            const string betik = "uygulandi/2026-12/20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql";
            await using (var db = new AppDbContext(temel))
                await BetikVeSonucBetigiAsync(db, betik);

            var tanimlar = await k.TanimlarAsync();
            Assert.Equal(KaliteMaddeTestDestegi.Tohum.Select(t => (t.Id, t.Baslik, (string?)t.Aciklama, t.Id, true)),
                tanimlar.Select(t => (t.Id, t.Baslik, t.Aciklama, t.Sira, t.AktifMi)));
            var maddeler = await k.MaddelerAsync();
            // İkinci sandığın kapalı ve bayat açık onayı doldurulmadı.
            Assert.Equal([1, 2, 3, 4, 5], maddeler.Select(m => m.MaddeTanimId));
            Assert.Equal(KaliteMaddeTestDestegi.Tohum.Select(t => t.Baslik), maddeler.Select(m => m.MaddeBasligi));
            Assert.All(maddeler, m => Assert.Equal((k.SandikId, kapanma, k.KullaniciId, onayTarihi, (DateTime?)null),
                (m.SandikId, m.KapanmaTarihi, m.IsaretleyenKullaniciId, m.IsaretTarihi, m.KaldirmaTarihi)));
            var dolu = await k.ListeAsync(k.SandikId);
            Assert.Equal((5, 5, true), (dolu.KaliteMaddeSayisi, dolu.KaliteMaddeToplam, dolu.KaliteOnayliMi));
            Assert.Equal("Kalite Sorumlusu", (await k.KontrolAsync(k.SandikId)).Maddeler[0].IsaretleyenAdi);

            await k.MaddeAsync(k.SandikId, 2, isaretli: false, gerekce: "Yeniden kontrol");
            // Uygulama listeyi değiştirir: yeni madde tohumdan sonraki kimliği alır, bir madde kaldırılır.
            var yeni = await k.TanimKomutuAsync(new KaliteMaddeTanimiEkleCommand { Baslik = "Nem kontrolü" });
            Assert.Equal(6, yeni.Last().Id);
            await k.TanimKomutuAsync(new KaliteMaddeTanimiKaldirCommand { Id = 4 });
            var degisenListe = await k.TanimlarAsync();
            await using (var db = new AppDbContext(temel))
                await BetikVeSonucBetigiAsync(db, betik);
            maddeler = await k.MaddelerAsync();
            Assert.Equal(5, maddeler.Count);
            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, maddeler.Single(m => m.MaddeTanimId == 2).KaldirmaTuruId);
            Assert.Equal(degisenListe.Select(t => (t.Id, t.Baslik, t.Sira, t.AktifMi)),
                (await k.TanimlarAsync()).Select(t => (t.Id, t.Baslik, t.Sira, t.AktifMi)));
            // Aktif maddeler 1, 2, 3, 5, 6: geçerli işaretli 1, 3 ve 5 (2 elle kaldırıldı, onay da kalktı).
            var liste = await k.ListeAsync(k.SandikId);
            Assert.Equal((3, 5, false), (liste.KaliteMaddeSayisi, liste.KaliteMaddeToplam, liste.KaliteOnayliMi));
        });
    }

    /// <summary>
    /// Yarış: içerik değişikliği commit edildi, uzlaştırması sandık kilidini beklerken kuyrukta önde bekleyen beşinci madde
    /// komutu kilidi alır ve kesimden sonraki anla madde 5 + onay yazar. Uzlaştırma eski dört maddeyi kapatırken onayı da
    /// (onay anına bakmadan) kapatır: sandık "onaylı ama 1/5" kalmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_IcerikCommitindenSonraKilidiOnceAlanBesinciMadde_OnayEskiMaddelerleBirlikteDuser()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            for (var no = 1; no <= 4; no++)
                await k.MaddeAsync(k.SandikId, no, isaretli: true);

            await using var tutucuDb = new AppDbContext(temel);
            await using var tutucu = await tutucuDb.Database.BeginTransactionAsync();
            await new SandikKaliteOnayKilidi(tutucuDb).KilitleAsync([k.SandikId], default);
            // Beşinci madde komutu kilit kuyruğunda ilk sıradadır.
            var besinci = Task.Run(() => k.MaddeSonucAsync(k.SandikId, 5, isaretli: true));
            await Task.Delay(400);
            // İçerik değişikliği commit edilir; uzlaştırması kuyrukta beşinci maddenin arkasında bekler.
            var icerik = Task.Run(() => k.IcerikGuncelleAsync(k.SandikId, i => i.KonulanAdet = 3));
            await Task.Delay(600);
            Assert.False(besinci.IsCompleted);
            Assert.False(icerik.IsCompleted);
            await tutucu.RollbackAsync();

            var sonuc = await besinci;
            await icerik;
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            Assert.True(sonuc.Value!.GecerliOnayVar);

            var onay = Assert.Single(await k.OnaylarAsync());
            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, onay.KaldirmaTuruId);
            var maddeler = await k.MaddelerAsync();
            Assert.All(maddeler.Where(m => m.MaddeTanimId <= 4),
                m => Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, m.KaldirmaTuruId));
            Assert.Null(maddeler.Single(m => m.MaddeTanimId == 5).KaldirmaTarihi);
            var liste = await k.ListeAsync(k.SandikId);
            Assert.Equal((false, 1), (liste.KaliteOnayliMi, liste.KaliteMaddeSayisi));
        });
    }

    /// <summary>
    /// İki kullanıcı dördüncü ve beşinci maddeyi aynı anda işaretler: iki transaction'ın anlık görüntüsü kilitten önce
    /// alınır (bariyer), ikisi de üç madde görür. Sonuç ya ikisinin de başarısı ve onaydır ya da birinin 409'u (hiçbir şey
    /// yazmaz); hiçbir sonuçta sandık 5/5 onaysız kalmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_EszamanliDorduncuVeBesinciMadde_YaOnayYa409_AsikDurumYok()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            for (var no = 1; no <= 3; no++)
                await k.MaddeAsync(k.SandikId, no, isaretli: true);

            using var bariyer = new Barrier(2);
            var dorduncu = Task.Run(() => k.MaddeSonucAsync(k.SandikId, 4, isaretli: true, ek: new KilittenOnceBariyer(bariyer)));
            var besinci = Task.Run(() => k.MaddeSonucAsync(k.SandikId, 5, isaretli: true, ek: new KilittenOnceBariyer(bariyer)));
            var sonuclar = await Task.WhenAll(dorduncu, besinci);

            Assert.All(sonuclar, s => Assert.True(s.IsSuccess ||
                (s.StatusCode == 409 && s.Error!.Message == SandikKaliteMaddeKurali.EszamanliDegisiklikMesaji), s.Error?.Message));
            Assert.Contains(sonuclar, s => s.IsSuccess);
            var liste = await k.ListeAsync(k.SandikId);
            var beklenen = sonuclar.All(s => s.IsSuccess) ? (5, true) : (4, false);
            Assert.Equal(beklenen, (liste.KaliteMaddeSayisi, liste.KaliteOnayliMi));
            Assert.Equal(beklenen.Item1, (await k.MaddelerAsync()).Count);
        });
    }

    /// <summary>
    /// Uzlaştırmanın kilit beklemesi (2 sn) bir kez aşılırsa transaction geri alınır, Warning yazılır ve bir kez yeniden
    /// denenir; ikinci denemede kilit alınınca onay ve maddeler kapanır, Error yazılmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UzlastirmaKilitAsimi_BirKezYenidenDenerSonraKapatir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            for (var no = 1; no <= 5; no++)
                await k.MaddeAsync(k.SandikId, no, isaretli: true);
            var logger = new ToplayanLogger<SandikKaliteOnayInterceptor>();

            await using var tutucuDb = new AppDbContext(temel);
            await using var tutucu = await tutucuDb.Database.BeginTransactionAsync();
            await new SandikKaliteOnayKilidi(tutucuDb).KilitleAsync([k.SandikId], default);
            var icerik = Task.Run(() => k.IcerikGuncelleAsync(k.SandikId, i => i.KonulanAdet = 3, logger));
            // İlk deneme ~2 sn'de aşar, ikinci deneme kilidi bekler.
            await Task.Delay(3000);
            Assert.False(icerik.IsCompleted);
            await tutucu.RollbackAsync();
            await icerik;

            Assert.Single(logger.Kayitlar, x => x.Seviye == LogLevel.Warning);
            Assert.DoesNotContain(logger.Kayitlar, x => x.Seviye >= LogLevel.Error);
            Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, Assert.Single(await k.OnaylarAsync()).KaldirmaTuruId);
            Assert.All(await k.MaddelerAsync(), m => Assert.Equal((int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti, m.KaldirmaTuruId));
        });
    }

    /// <summary>
    /// İkinci deneme de kilit beklemesini aşarsa iş bozulmaz (içerik commit edildi), hata sandık kimliğiyle Error loglanır;
    /// onay ve maddeler bu değişiklik için düşmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_UzlastirmaIkiKezKilitAsimi_ErrorLoglarIcerikKorunur()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            for (var no = 1; no <= 5; no++)
                await k.MaddeAsync(k.SandikId, no, isaretli: true);
            var logger = new ToplayanLogger<SandikKaliteOnayInterceptor>();

            await using (var tutucuDb = new AppDbContext(temel))
            {
                await using var tutucu = await tutucuDb.Database.BeginTransactionAsync();
                await new SandikKaliteOnayKilidi(tutucuDb).KilitleAsync([k.SandikId], default);
                await k.IcerikGuncelleAsync(k.SandikId, i => i.KonulanAdet = 3, logger);
                await tutucu.RollbackAsync();
            }

            Assert.Single(logger.Kayitlar, x => x.Seviye == LogLevel.Warning);
            var hata = Assert.Single(logger.Kayitlar, x => x.Seviye == LogLevel.Error);
            Assert.Contains(k.SandikId.ToString(), hata.Mesaj);
            Assert.Null(Assert.Single(await k.OnaylarAsync()).KaldirmaTarihi);
            Assert.All(await k.MaddelerAsync(), m => Assert.Null(m.KaldirmaTarihi));
            await using var kontrol = new AppDbContext(temel);
            Assert.Equal(3, (await kontrol.SandikIcerikleri.AsNoTracking().FirstAsync(i => i.SandikId == k.SandikId)).KonulanAdet);
        });
    }

    /// <summary>
    /// Madde kaydı <c>xmin</c> taşır: eski okumayla (ör. transaction'sız düzeltmeye açma) kapatma, arada elle kaldırılmış
    /// kaydın izini ezemez; yazım eşzamanlılık hatasıyla reddedilir.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_MaddeIzi_EskiOkumaylaKapatilamaz()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            await k.MaddeAsync(k.SandikId, 1, isaretli: true);

            await using var eski = k.Db();
            using var uow = new UnitOfWork(eski, NullLogger<UnitOfWork>.Instance);
            var okunan = Assert.Single(await uow.GetRepository<SandikKaliteKontrolMaddesi>().FindAsync(m => m.KaldirmaTarihi == null));
            await k.MaddeAsync(k.SandikId, 1, isaretli: false, gerekce: "Elle");

            SandikKaliteMaddeKurali.Kapat(okunan, SandikKaliteOnayKaldirmaTuru.DuzeltmeyeAcildi, k.KullaniciId, TurkeyTime.Now);
            uow.GetRepository<SandikKaliteKontrolMaddesi>().Update(okunan);
            await Assert.ThrowsAsync<ConcurrencyConflictException>(() => uow.SaveChangesAsync());

            var madde = Assert.Single(await k.MaddelerAsync());
            Assert.Equal(((int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, "Elle"), (madde.KaldirmaTuruId, madde.KaldirmaGerekcesi));
        });
    }

    /// <summary>
    /// Madde tablosu silinip tanım listesi duruyorsa (uygulama listeyi değiştirmiş: bir madde pasif, yeni madde eklenmiş)
    /// betik tohum yazmaz ve geçerli onayın sandığını yalnız AKTİF maddelerle, tanımın güncel başlığıyla doldurur.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik49_DoluTanimListesi_TohumYazmaz_YalnizAktifleriDoldurur()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            var k = await Kurgu.KurAsync(temel);
            await k.TanimKomutuAsync(new KaliteMaddeTanimiKaldirCommand { Id = 2 });
            await k.TanimKomutuAsync(new KaliteMaddeTanimiEkleCommand { Baslik = "Nem kontrolü" });
            await k.TanimKomutuAsync(new KaliteMaddeTanimiGuncelleCommand { Id = 3, Baslik = "Fotoğraf" });
            var kapanma = (await k.SandikAsync(k.SandikId)).KapanmaTarihi;
            await using (var db = k.Db())
            {
                await db.Database.ExecuteSqlRawAsync("""DROP TABLE "SandikKaliteKontrolMaddeleri";""");
                db.SandikKaliteOnaylari.Add(k.YeniOnay(k.SandikId, "7", kapanma, new DateTime(2026, 12, 1, 10, 30, 0), kapali: false));
                await db.SaveChangesAsync();
            }
            var onceki = await k.TanimlarAsync();

            await using (var db = new AppDbContext(temel))
                await BetikVeSonucBetigiAsync(db, "uygulandi/2026-12/20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql");

            Assert.Equal(onceki.Select(t => (t.Id, t.Baslik, t.Sira, t.AktifMi)),
                (await k.TanimlarAsync()).Select(t => (t.Id, t.Baslik, t.Sira, t.AktifMi)));
            var maddeler = await k.MaddelerAsync();
            Assert.Equal([(1, "Proje doğrulama ve ürün hazırlığı"), (3, "Fotoğraf"), (4, "Sandık kapatma ve dış kontrol"),
                (5, "Mühür ve ISPM 15 kontrolü"), (6, "Nem kontrolü")], maddeler.Select(m => (m.MaddeTanimId, m.MaddeBasligi)));
            var liste = await k.ListeAsync(k.SandikId);
            Assert.Equal((5, 5, true), (liste.KaliteMaddeSayisi, liste.KaliteMaddeToplam, liste.KaliteOnayliMi));
        });
    }

    /// <summary>
    /// Betiğin ilk taslağıyla (sabit MaddeNo) kurulmuş madde tablosu varsa 49 anlaşılır bir hatayla durur, hiçbir şey
    /// değiştirmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik49_IlkTaslakTablosuVarsaAnlasilirHatayiVerir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            await using var db = new AppDbContext(temel);
            await db.Database.ExecuteSqlRawAsync("""
                DROP TABLE "SandikKaliteKontrolMaddeleri";
                DROP TABLE "KaliteKontrolMaddeTanimlari";
                CREATE TABLE "SandikKaliteKontrolMaddeleri" ("Id" integer PRIMARY KEY, "SandikId" integer NOT NULL, "MaddeNo" integer NOT NULL);
                """);

            var hata = await Assert.ThrowsAnyAsync<Exception>(() =>
                CanliyaAlimBetikleriTests.CalistirAsync(db, "uygulandi/2026-12/20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql"));

            Assert.Contains("ilk taslağıyla", hata.Message);
            await using var kontrol = new AppDbContext(temel);
            Assert.False(await kontrol.Database.SqlQueryRaw<bool>(
                """SELECT to_regclass('"KaliteKontrolMaddeTanimlari"') IS NOT NULL AS "Value" """).SingleAsync());
            Assert.False(await kontrol.MenuTanimlari.AnyAsync(m => m.Kod == YetkiKodlari.Sandik.KaliteMaddeleri));
        });
    }

    /// <summary>43 numaralı betik (onay tablosu) yoksa 49 anlaşılır bir hatayla durur, hiçbir şey kurmaz.</summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik49_OnayTablosuYoksaAnlasilirHatayiVerir()
    {
        await FinansPostgresTests.InDatabase(async temel =>
        {
            await using var db = new AppDbContext(temel);
            await db.Database.ExecuteSqlRawAsync(
                """DROP TABLE "SandikKaliteKontrolMaddeleri"; DROP TABLE "KaliteKontrolMaddeTanimlari"; DROP TABLE "SandikKaliteOnaylari";""");

            var hata = await Assert.ThrowsAnyAsync<Exception>(() =>
                CanliyaAlimBetikleriTests.CalistirAsync(db, "uygulandi/2026-12/20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql"));

            Assert.Contains("43 numaralı betik", hata.Message);
            await using var kontrol = new AppDbContext(temel);
            Assert.False(await kontrol.Database.SqlQueryRaw<bool>(
                """SELECT to_regclass('"SandikKaliteKontrolMaddeleri"') IS NOT NULL AS "Value" """).SingleAsync());
        });
    }

    /// <summary>
    /// 49 ve ardından 50 (aynı dağıtımda, 43 → 49 → 50): 49'un kurduğu madde tablosunda sonuç kolonları yoktur; uygulama
    /// modeli onları okuduğu için doğrulama 50'den sonra yapılır.
    /// </summary>
    private static async Task BetikVeSonucBetigiAsync(AppDbContext db, string betik)
    {
        await CanliyaAlimBetikleriTests.CalistirAsync(db, betik);
        await CanliyaAlimBetikleriTests.CalistirAsync(db, "uygulandi/2026-12/20261206_02_Sandik_Kalite_Sonucu_Gunluk_Takip.sql");
    }

    private sealed class Kurgu
    {
        private DbContextOptions<AppDbContext> _temel = null!;
        private string _baglantiCumlesi = string.Empty;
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
                kurgu._baglantiCumlesi = db.Database.GetConnectionString()!;
                var kullanici = new Kullanici { AdSoyad = "Kalite Sorumlusu", BasHarf = "KS", Email = "ks@ornek.invalid", RolId = 1 };
                db.Kullanicilar.Add(kullanici);
                await db.SaveChangesAsync();
                kurgu.KullaniciId = kullanici.Id;
                await KaliteMaddeTestDestegi.TanimlariEkleAsync(db);
            }
            await using (var db = kurgu.Db())
            {
                var proje = new Proje { ProjeNo = "PA-MADDE", Musteri = "Müşteri", ProjeTipiId = (int)ProjeTipi.Normal };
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
            Assert.NotNull((await kurgu.SandikAsync(kurgu.SandikId)).KapanmaTarihi);
            return kurgu;
        }

        /// <summary>Üretimdeki DI sırasıyla interceptor zinciri (olay → kalite onayı/madde → Grid sevk → denetim → kilit).</summary>
        public AppDbContext Db(ILogger<SandikKaliteOnayInterceptor>? logger = null, params IInterceptor[] ek) =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(_baglantiCumlesi)
                .AddInterceptors(
                [
                    new SandikDurumOlayInterceptor(Kullanici),
                    new SandikKaliteOnayInterceptor(Kullanici, logger ?? NullLogger<SandikKaliteOnayInterceptor>.Instance),
                    new GridSevkKaydiInterceptor(new GridSevkBaglamDurumu(), Kullanici, NullLogger<GridSevkKaydiInterceptor>.Instance),
                    new AuditInterceptor(Kullanici),
                    new ProjectLockInterceptor(),
                    .. ek
                ]).Options);

        private async Task<T> CalistirAsync<T>(Func<UnitOfWork, AppDbContext, Task<T>> islem, params IInterceptor[] ek)
        {
            await using var db = Db(ek: ek);
            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
            return await islem(uow, db);
        }

        public Task<Result<SandikKaliteKontrolDto>> MaddeSonucAsync(int sandikId, int maddeNo, bool isaretli, string? gerekce = null,
            params IInterceptor[] ek) =>
            SonucAsync(sandikId, maddeNo, isaretli ? SandikKaliteMaddeSonucu.Uygun : null, aciklama: null, gerekce, ek);

        /// <summary>İşaretleme komutu üretim handler'ıyla, istenen sonuç ve uygunsuzluk açıklamasıyla (C-21).</summary>
        public Task<Result<SandikKaliteKontrolDto>> SonucAsync(int sandikId, int maddeNo, SandikKaliteMaddeSonucu? sonuc,
            string? aciklama, string? gerekce = null, params IInterceptor[] ek) =>
            CalistirAsync((uow, db) => new SandikKaliteMaddesiIsaretleCommandHandler(uow, Kullanici, new EntityFrameworkReadQueryExecutor(),
                    new SahaTamamlamaService(db), new SandikKaliteOnayKilidi(db))
                .Handle(new SandikKaliteMaddesiIsaretleCommand
                {
                    SandikId = sandikId, MaddeTanimId = maddeNo, Sonuc = sonuc, UygunsuzlukAciklamasi = aciklama, Gerekce = gerekce
                }, default),
                ek);

        public async Task<SandikKaliteKontrolDto> MaddeAsync(int sandikId, int maddeNo, bool isaretli, string? gerekce = null)
        {
            var sonuc = await MaddeSonucAsync(sandikId, maddeNo, isaretli, gerekce);
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return sonuc.Value!;
        }

        /// <summary>Tanım komutu (ekle, düzenle, kaldır, sırala) üretim handler'ıyla; başarılı olmalı.</summary>
        public async Task<List<KaliteMaddeTanimiDto>> TanimKomutuAsync(IRequest<Result<List<KaliteMaddeTanimiDto>>> komut)
        {
            var sonuc = await CalistirAsync((uow, _) =>
            {
                var handler = new KaliteMaddeTanimiCommandHandlers(uow, Kullanici, new EntityFrameworkReadQueryExecutor());
                return komut switch
                {
                    KaliteMaddeTanimiEkleCommand x => handler.Handle(x, default),
                    KaliteMaddeTanimiGuncelleCommand x => handler.Handle(x, default),
                    KaliteMaddeTanimiKaldirCommand x => handler.Handle(x, default),
                    KaliteMaddeTanimlariSiralaCommand x => handler.Handle(x, default),
                    _ => throw new NotSupportedException()
                };
            });
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return sonuc.Value!;
        }

        public async Task<List<KaliteKontrolMaddeTanimi>> TanimlarAsync()
        {
            await using var db = new AppDbContext(_temel);
            return await db.KaliteKontrolMaddeTanimlari.AsNoTracking().OrderBy(t => t.Id).ToListAsync();
        }

        public async Task<SandikKaliteKontrolDto> KontrolAsync(int sandikId)
        {
            var sonuc = await CalistirAsync((uow, _) => new GetSandikKaliteKontrolQueryHandler(uow, new EntityFrameworkReadQueryExecutor())
                .Handle(new GetSandikKaliteKontrolQuery { SandikId = sandikId }, default));
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return sonuc.Value!;
        }

        public async Task<SandikDto> ListeAsync(int sandikId)
        {
            var sonuc = await CalistirAsync((uow, db) => new GetProjeSandiklariQueryHandler(new SandikService(uow, db), new Lookup(),
                    new SahaTamamlamaService(db), new SahaAktarimSilmeKorumaService(db), uow, new EntityFrameworkReadQueryExecutor())
                .Handle(new GetProjeSandiklariQuery { ProjeId = ProjeId }, default));
            Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
            return Assert.Single(sonuc.Value!, s => s.Id == sandikId);
        }

        /// <summary>Çoğu yolun kalıbı: izlenmeyen nesne değiştirilip Update edilir (bütün kolonlar yazılır).</summary>
        public async Task IcerikGuncelleAsync(int sandikId, Action<SandikIcerik> degistir,
            ILogger<SandikKaliteOnayInterceptor>? logger = null)
        {
            await using var db = Db(logger);
            var icerik = await db.SandikIcerikleri.AsNoTracking().OrderBy(i => i.Id).FirstAsync(i => i.SandikId == sandikId);
            degistir(icerik);
            db.Update(icerik);
            await db.SaveChangesAsync();
        }

        /// <summary>Durum değişikliği izlenmeyen Update ile: Açıldı/Kapandı olayını üretimdeki interceptor yazar.</summary>
        public async Task SandikGuncelleAsync(int sandikId, Action<Sandik> degistir)
        {
            await using var db = Db();
            var sandik = await db.Sandiklar.AsNoTracking().SingleAsync(s => s.Id == sandikId);
            degistir(sandik);
            db.Update(sandik);
            await db.SaveChangesAsync();
        }

        public async Task<Sandik> SandikAsync(int sandikId)
        {
            await using var db = new AppDbContext(_temel);
            return await db.Sandiklar.AsNoTracking().SingleAsync(s => s.Id == sandikId);
        }

        public async Task<List<SandikKaliteKontrolMaddesi>> MaddelerAsync()
        {
            await using var db = new AppDbContext(_temel);
            return await db.SandikKaliteKontrolMaddeleri.AsNoTracking().OrderBy(m => m.Id).ToListAsync();
        }

        public async Task<List<SandikKaliteOnayi>> OnaylarAsync()
        {
            await using var db = new AppDbContext(_temel);
            return await db.SandikKaliteOnaylari.AsNoTracking().OrderBy(o => o.Id).ToListAsync();
        }

        public async Task<int> HareketSayisiAsync(string islem)
        {
            await using var db = new AppDbContext(_temel);
            return await db.HareketGecmisleri.CountAsync(h => h.Islem == islem);
        }

        public SandikKaliteKontrolMaddesi YeniMadde(int maddeNo, bool kapali) => new()
        {
            SandikId = SandikId, MaddeTanimId = maddeNo, MaddeBasligi = "Madde", IsaretleyenKullaniciId = KullaniciId,
            KaldirmaTarihi = kapali ? new DateTime(2026, 12, 2) : null,
            KaldirmaTuruId = kapali ? (int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi : null
        };

        public SandikKaliteOnayi YeniOnay(int sandikId, string sandikNo, DateTime? kapanma, DateTime onayTarihi, bool kapali) => new()
        {
            ProjeId = ProjeId, SandikId = sandikId, SandikNo = sandikNo, OnaylayanKullaniciId = KullaniciId,
            KapanmaTarihi = kapanma, OnayTarihi = onayTarihi,
            KaldirmaTarihi = kapali ? new DateTime(2026, 12, 2) : null,
            KaldirmaTuruId = kapali ? (int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi : null
        };
    }

    /// <summary>Kilit komutundan hemen önce iki komutu buluşturur: iki transaction'ın anlık görüntüsü kilitten önce alınır.</summary>
    private sealed class KilittenOnceBariyer(Barrier bariyer) : DbCommandInterceptor
    {
        private bool _gecti;

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_gecti && command.CommandText.Contains("pg_advisory_xact_lock", StringComparison.Ordinal))
            {
                _gecti = true;
                Assert.True(bariyer.SignalAndWait(TimeSpan.FromSeconds(10)), "Bariyer zaman aşımı.");
            }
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
