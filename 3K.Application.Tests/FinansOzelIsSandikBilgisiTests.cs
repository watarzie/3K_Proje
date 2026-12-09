using System.Reflection;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using _3K.Application.Common;
using _3K.Application.Features.FinansIslemleri.Commands;
using _3K.Application.Features.FinansIslemleri.DTOs;
using _3K.Application.Features.FinansIslemleri.Validators;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K_API.Controllers;

namespace _3K.Application.Tests;

/// <summary>
/// Tek seferlik (özel) işin isteğe bağlı sandık bilgisi (26.11.2026): dış ölçü (mm) üçü birlikte ya da hiçbiri, net ve
/// brüt kg sandıktaki gibi ayrı ve isteğe bağlı; bilgi amaçlıdır, tutara girmez. Kayıtta ve sonradan "Sandık bilgisi / açıklama" ile girilir; PO açılmış
/// işte de düzeltilir, iptal edilmiş işte düzeltilmez. Açıklama ve ağırlık aylık satırda (liste ve rapor) görünür.
/// </summary>
public sealed class FinansOzelIsSandikBilgisiTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly DateTime Tarih = new(2026, 11, 20);

    [Theory]
    [InlineData(null, null, null, true)]
    [InlineData(1200.0, 800.0, 900.0, true)]
    [InlineData(100000.0, 1.0, 0.5, true)]
    [InlineData(1200.0, null, null, false)]
    [InlineData(1200.0, 800.0, null, false)]
    [InlineData(0.0, 800.0, 900.0, false)]
    [InlineData(-1.0, 800.0, 900.0, false)]
    [InlineData(100001.0, 800.0, 900.0, false)]
    // Kolon numeric(18,4): beşinci ondalık sessizce yuvarlanırdı.
    [InlineData(1200.0001, 800.0, 900.0, true)]
    [InlineData(1200.00005, 800.0, 900.0, false)]
    [InlineData(1200.0, 0.00001, 900.0, false)]
    public void Olcu_UcuBirlikteYaDaHicbiri_SifirdanBuyukVeSinirIcinde(double? boy, double? en, double? yukseklik, bool gecerli)
        => Assert.Equal(gecerli, FinansSandikBilgisiKurali.GecerliOlcu((decimal?)boy, (decimal?)en, (decimal?)yukseklik));

    [Theory]
    [InlineData(null, true)]
    [InlineData(0.001, true)]
    [InlineData(1000000.0, true)]
    [InlineData(0.0, false)]
    [InlineData(-5.0, false)]
    [InlineData(1000000.001, false)]
    // Kolon numeric(18,3): 0,0004 kg sıfır olarak saklanır, 85,5555 kg 85,556'ya yuvarlanırdı.
    [InlineData(85.555, true)]
    [InlineData(85.5555, false)]
    [InlineData(0.0004, false)]
    public void NetVeBrutKg_AyriAyriBosYaDaSifirdanBuyukVeSinirIcinde(double? kg, bool gecerli)
    {
        // Sandıktaki gibi net ve brüt kg birbirinden bağımsızdır: her biri tek başına girilebilir, aynı kuralla denetlenir.
        Assert.Equal(gecerli, FinansSandikBilgisiKurali.GecerliAgirlik((decimal?)kg, null));
        Assert.Equal(gecerli, FinansSandikBilgisiKurali.GecerliAgirlik(null, (decimal?)kg));
        Assert.Equal(gecerli, FinansSandikBilgisiKurali.GecerliAgirlik(10m, (decimal?)kg));
    }

    [Fact]
    public void BrutNettenKucukOlabilir_SandiktakiGibiIliskiDenetlenmez()
        => Assert.True(FinansSandikBilgisiKurali.GecerliAgirlik(95m, 85m));

    [Fact]
    public async Task OzelIs_HamJson_SandikBilgisiniKomutaTasir_DogrulayiciKismiOlcuyuReddeder()
    {
        var alanlar = new Dictionary<string, object?>
        {
            ["isTuru"] = "Test sandığı", ["musteri"] = "GE Vernova", ["isAdi"] = "TEST BUŞİNG SANDIĞI",
            ["miktar"] = 1m, ["birim"] = "Adet", ["isTarihi"] = "2026-11-26T00:00:00",
            ["hesaplamaYontemi"] = 3, ["raporGrubu"] = "Özel İş", ["birimFiyat"] = 350m,
            ["paraBirimi"] = "EUR", ["kdvOrani"] = 20m, ["aciklama"] = "Buşing test sandığı",
            ["boy"] = 1200m, ["en"] = 800m, ["yukseklik"] = 900m, ["netKg"] = 85.5m, ["grossKg"] = 97.25m
        };
        var (komut, sonuc) = await GonderAsync<FinansIsKaydiOlusturCommand>(alanlar,
            (controller, json) => controller.OzelIsOlustur(Oku<FinansOzelIsKaydetDto>(json), Ct));
        Assert.IsType<OkObjectResult>(sonuc);
        Assert.Equal((1200m, 800m, 900m, 85.5m, 97.25m, "Buşing test sandığı", 0m),
            (komut.Model.Boy, komut.Model.En, komut.Model.Yukseklik, komut.Model.NetKg, komut.Model.GrossKg, komut.Model.Aciklama, komut.Model.BirimM3));
        Assert.True((await new FinansIsKaydiOlusturCommandValidator().ValidateAsync(komut)).IsValid);

        // Sandık bilgisi gönderilmeyen eski istek geçerli kalır.
        foreach (var alan in new[] { "boy", "en", "yukseklik", "netKg", "grossKg" }) alanlar.Remove(alan);
        var (eski, _) = await GonderAsync<FinansIsKaydiOlusturCommand>(alanlar,
            (controller, json) => controller.OzelIsOlustur(Oku<FinansOzelIsKaydetDto>(json), Ct));
        Assert.Equal(((decimal?)null, (decimal?)null, (decimal?)null), (eski.Model.Boy, eski.Model.NetKg, eski.Model.GrossKg));
        Assert.True((await new FinansIsKaydiOlusturCommandValidator().ValidateAsync(eski)).IsValid);

        alanlar["boy"] = 1200m;
        alanlar["grossKg"] = 0m;
        var (kismi, _) = await GonderAsync<FinansIsKaydiOlusturCommand>(alanlar,
            (controller, json) => controller.OzelIsOlustur(Oku<FinansOzelIsKaydetDto>(json), Ct));
        var hatalar = (await new FinansIsKaydiOlusturCommandValidator().ValidateAsync(kismi)).Errors.Select(x => x.ErrorMessage).ToList();
        Assert.Contains(FinansSandikBilgisiKurali.OlcuMesaji, hatalar);
        Assert.Contains(FinansSandikBilgisiKurali.AgirlikMesaji, hatalar);
    }

    [Fact]
    public async Task SandikBilgisiUcu_HamJson_KomutaTasir_DogrulayiciKuraliUygular()
    {
        var alanlar = new Dictionary<string, object?>
        {
            ["boy"] = 1200m, ["en"] = 800m, ["yukseklik"] = 900m, ["netKg"] = 85m, ["grossKg"] = 95m, ["aciklama"] = "Ölçü sahada düzeltildi"
        };
        var (komut, sonuc) = await GonderAsync<FinansOzelIsSandikBilgisiGuncelleCommand>(alanlar,
            (controller, json) => controller.OzelIsSandikBilgisiGuncelle(7, Oku<FinansOzelIsSandikBilgisiDto>(json), Ct));
        Assert.IsType<OkObjectResult>(sonuc);
        Assert.Equal(7, komut.Id);
        Assert.Equal(new FinansOzelIsSandikBilgisiModel(1200m, 800m, 900m, 85m, 95m, "Ölçü sahada düzeltildi"), komut.Model);
        var dogrulayici = new FinansOzelIsSandikBilgisiGuncelleCommandValidator();
        Assert.True((await dogrulayici.ValidateAsync(komut)).IsValid);
        // Hepsini temizlemek geçerlidir.
        Assert.True((await dogrulayici.ValidateAsync(new FinansOzelIsSandikBilgisiGuncelleCommand
        {
            Id = 7, Model = new(null, null, null, null, null, null)
        })).IsValid);
        var hatali = await dogrulayici.ValidateAsync(new FinansOzelIsSandikBilgisiGuncelleCommand
        {
            Id = 0, Model = new(1200m, null, 900m, 85m, -1m, new string('a', 2001))
        });
        Assert.Equal(4, hatali.Errors.Count);
        Assert.Contains(hatali.Errors, x => x.ErrorMessage == FinansSandikBilgisiKurali.OlcuMesaji);
        Assert.Contains(hatali.Errors, x => x.ErrorMessage == FinansSandikBilgisiKurali.AgirlikMesaji);
    }

    /// <summary>
    /// Gerçek akış: sandık bilgisiyle kaydedilen tek seferlik iş aylık satırda ölçü, net/brüt kg ve açıklamayla görünür. PO açıldıktan
    /// sonra sandık bilgisi ve açıklama düzeltilir; net tutar ve PO kalemi değişmez, her alan değişiklik geçmişine yazılır.
    /// Kısmi ölçü, iptal edilmiş iş ve özel iş olmayan kayıt reddedilir; ret veriyi değiştirmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_SandikBilgisiKaydedilir_PoSonrasiDuzeltilir_TutarDegismez_IptaldeReddedilir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            var finans = new FinansTestServisleri(db, new TestKullanici());

            var dto = new FinansOzelIsKaydetDto("Test sandığı", "GE Vernova", null, "TEST BUŞİNG SANDIĞI", "  Buşing test sandığı ",
                2m, "Adet", Tarih, FinansHesaplamaYontemi.DegiskenAdet, "Özel İş", 350m, "EUR", 20m, "Aytuğ Hocalar",
                Boy: 1200m, En: 800m, Yukseklik: 900m, NetKg: 85.5m, GrossKg: 97.25m);
            var ozel = await finans.IsKaydi.IsKaydiOlusturAsync(dto.IsKaydiModeli(), Ct);
            Assert.Equal((1200m, 800m, 900m, 85.5m, 97.25m, "Buşing test sandığı", 700m, 0m),
                (ozel.Boy, ozel.En, ozel.Yukseklik, ozel.NetKg, ozel.GrossKg, ozel.Aciklama, ozel.NetTutar, ozel.ToplamM3));
            // Boşluktan ibaret açıklama boş saklanır (düzeltme ucuyla aynı).
            var bosAciklama = await finans.IsKaydi.IsKaydiOlusturAsync((dto with { IsAdi = "Açıklamasız", Aciklama = "   " }).IsKaydiModeli(), Ct);
            Assert.Null(bosAciklama.Aciklama);

            db.ChangeTracker.Clear();
            var satir = Assert.Single(await finans.AylikOzet.AylikOzetAsync(2026, 11, Ct), x => x.OzelIsId == ozel.Id);
            Assert.Equal((1200m, 800m, 900m, 85.5m, 97.25m, "Buşing test sandığı", "Aytuğ Hocalar"),
                (satir.Boy, satir.En, satir.Yukseklik, satir.NetKg, satir.GrossKg, satir.Aciklama, satir.TalepEden));

            db.ChangeTracker.Clear();
            await finans.SiparisFatura.SiparisOlusturAsync(
                new FinansSiparisOlusturModel("PO-SANDIK", Tarih, null, [new FinansSiparisDagitimModel(ozel.Id, 2m, 0m)]), Ct);

            db.ChangeTracker.Clear();
            var sonGecmisId = await db.Set<FinansDegisiklikGecmisi>().MaxAsync(x => (int?)x.Id) ?? 0;
            var duzeltilen = await finans.IsKaydi.OzelIsSandikBilgisiGuncelleAsync(ozel.Id,
                new FinansOzelIsSandikBilgisiModel(1250m, 800m, 950m, null, 97.25m, "  Ölçü sahada düzeltildi "), Ct);
            Assert.NotNull(duzeltilen);
            Assert.Equal((1250m, 950m, (decimal?)null, 97.25m, "Ölçü sahada düzeltildi", 700m, 700m),
                (duzeltilen!.Boy, duzeltilen.Yukseklik, duzeltilen.NetKg, duzeltilen.GrossKg, duzeltilen.Aciklama, duzeltilen.NetTutar, duzeltilen.SiparisNetTutar));
            db.ChangeTracker.Clear();
            Assert.Equal(700m, await db.Set<FinansSiparisKalemi>().Where(x => x.FinansIsKaydiId == ozel.Id).Select(x => x.NetTutarSnapshot).SingleAsync());
            // Değişen her alan (yalnız onlar) bu düzeltmenin geçmişine yazılır; temizlenen net kg boş yeni değerle, aynı kalan
            // En ve brüt kg yazılmaz.
            var gecmis = await db.Set<FinansDegisiklikGecmisi>()
                .Where(x => x.Id > sonGecmisId && x.VarlikTuru == nameof(FinansIsKaydi) && x.VarlikId == ozel.Id)
                .Select(x => new { x.AlanAdi, x.YeniDeger }).ToListAsync();
            Assert.Equal(["Aciklama", "Boy", "NetKg", "Yukseklik"], gecmis.Select(x => x.AlanAdi).Order(StringComparer.Ordinal));
            Assert.True(string.IsNullOrEmpty(gecmis.Single(x => x.AlanAdi == "NetKg").YeniDeger));

            // Kısmi ölçü servis sınırında da reddedilir; veri değişmez.
            db.ChangeTracker.Clear();
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.OzelIsSandikBilgisiGuncelleAsync(ozel.Id,
                new FinansOzelIsSandikBilgisiModel(1300m, null, null, null, null, "değişmemeli"), Ct));
            db.ChangeTracker.Clear();
            var kayit = await db.Set<FinansIsKaydi>().AsNoTracking().SingleAsync(x => x.Id == ozel.Id);
            Assert.Equal((1250m, "Ölçü sahada düzeltildi"), (kayit.Boy, kayit.Aciklama));

            // Özel iş olmayan kayıt bulunamaz sayılır.
            var ana = new FinansIsKaydi
            {
                IsAdi = "Ana", ProjeNo = "QA", Musteri = "QA", IsTuru = FinansIsTuru.AnaAmbalaj, KaynakTuru = "Manuel", KaynakAktif = true,
                Adet = 1, Birim = "Adet", FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Adet, ParaBirimiSnapshot = "EUR",
                UretimTarihi = Tarih, FinansTarihi = Tarih, FinansDonemi = FinansTarihKurallari.AyBasi(Tarih), KayitTarihi = Tarih
            };
            db.Add(ana);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.Null(await finans.IsKaydi.OzelIsSandikBilgisiGuncelleAsync(ana.Id, new(null, null, null, 10m, null, null), Ct));

            // İptal edilmiş iş düzeltilmez.
            var ikinci = await finans.IsKaydi.IsKaydiOlusturAsync((dto with { IsAdi = "İptal edilecek" }).IsKaydiModeli(), Ct);
            db.ChangeTracker.Clear();
            Assert.True(await finans.IsKaydi.IsKaydiIptalAsync(ikinci.Id, "Yanlış girildi, iptal", Ct));
            db.ChangeTracker.Clear();
            await Assert.ThrowsAsync<IsKuraliException>(() => finans.IsKaydi.OzelIsSandikBilgisiGuncelleAsync(ikinci.Id,
                new FinansOzelIsSandikBilgisiModel(null, null, null, null, null, null), Ct));
            db.ChangeTracker.Clear();
            Assert.Equal(85.5m, (await db.Set<FinansIsKaydi>().AsNoTracking().SingleAsync(x => x.Id == ikinci.Id)).NetKg);
        });
    }

    private sealed class TestKullanici : ICurrentUserService
    {
        public int? UserId => 7;
        public bool IsAuthenticated => true;
    }

    private static T Oku<T>(string json) => JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static async Task<(TKomut Komut, ActionResult Sonuc)> GonderAsync<TKomut>(
        Dictionary<string, object?> alanlar,
        Func<FinansIslerController, string, Task<ActionResult>> cagri)
    {
        var mediator = DispatchProxy.Create<IMediator, FinansOzelIsContractTests.CaptureMediator>();
        var sonuc = await cagri(new FinansIslerController(mediator), JsonSerializer.Serialize(alanlar));
        return (Assert.IsType<TKomut>(((FinansOzelIsContractTests.CaptureMediator)(object)mediator).Request), sonuc);
    }
}
