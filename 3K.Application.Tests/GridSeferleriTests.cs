using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using _3K.Application.Common;
using _3K.Application.Features.GridIslemleri.Commands;
using _3K.Application.Features.GridIslemleri.Validators;
using _3K.Application.Features.GridSeferIslemleri.Commands;
using _3K.Application.Features.GridSeferIslemleri.Queries;
using _3K.Application.Features.GridSeferIslemleri.Validators;
using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Services.GridNakliye;
using _3K_API.Extensions;

namespace _3K.Application.Tests;

/// <summary>
/// Grid seferleri (Grid Nakliye Faz 2, Faz 5), veritabanısız: istek izinleri (R/W; irsaliye komutlarında sefer W ve satırın
/// proje tipinin Grid W'si), onaysızlık, doğrulayıcılar, sefer numarası ve devam kararının parti türü. Veritabanı davranışı
/// <see cref="GridSeferleriPostgresTests"/>.
/// </summary>
public sealed class GridSeferleriTests
{
    [Fact]
    public void Istekler_GridSeferleriIzniyleKorunur_OnayaBaglanmaz()
    {
        (object Istek, YetkiTipi Tip)[] beklenen =
        [
            (new GridSeferleriQuery(), YetkiTipi.R),
            (new GridSeferDetayQuery(), YetkiTipi.R),
            (new GridSeferGuncelleCommand(), YetkiTipi.W),
            (new GridSeferIptalCommand(), YetkiTipi.W),
            // İrsaliye penceresinin araç/şoför seçenekleri ve mevcut irsaliyeye ek seçenekleri sefer yazma izniyle gelir.
            (new GridSeferSecenekleriQuery(), YetkiTipi.W),
            (new EklenebilirGridSeferleriQuery(), YetkiTipi.W),
            // Sefer raporu, dönem raporu ve irsaliye kalemleri Excel'i (TC'siz) R.
            (new GridSeferRaporuQuery(), YetkiTipi.R),
            (new GridSeferDonemRaporuQuery(), YetkiTipi.R),
            (new GridIrsaliyeExcelQuery(), YetkiTipi.R)
        ];
        Assert.Equal("grid-seferleri", YetkiKodlari.GridNakliye.GridSeferleri);
        Assert.All(beklenen, b =>
        {
            var izin = Assert.IsAssignableFrom<IRequiresMenuPermission>(b.Istek);
            Assert.Equal((YetkiKodlari.GridNakliye.GridSeferleri, b.Tip), (izin.RequiredMenuKod, izin.RequiredYetkiTipi));
            Assert.True(RequestMenuPermissionResolver.HasServerDefinition(b.Istek));
            Assert.False(b.Istek is IRequireApproval or IAlwaysRequireApproval or IApprovalOperation);
        });

        // İrsaliye komutları izin bildirimi taşımaz: izin sunucu kataloğundadır (sefer W + her satırın proje tipinin Grid W'si).
        Assert.All(new object[] { new GridIrsaliyeOlusturCommand(), new GridIrsaliyeyeEkleCommand() }, istek =>
        {
            Assert.False(istek is IRequiresMenuPermission or IRequiresMenuPermissions);
            Assert.True(RequestMenuPermissionResolver.HasServerDefinition(istek));
            Assert.False(istek is IRequireApproval or IAlwaysRequireApproval or IApprovalOperation);
        });

        // Modüldeki bütün istekler listededir: yeni eklenen istek izni sınanmadan kalmaz.
        var moduldekiler = typeof(GridSeferleriQuery).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(MediatR.IBaseRequest).IsAssignableFrom(t) &&
                        t.Namespace!.StartsWith("_3K.Application.Features.GridSeferIslemleri", StringComparison.Ordinal))
            .Select(t => t.Name).Order(StringComparer.Ordinal);
        Assert.Equal(beklenen.Select(b => b.Istek.GetType().Name).Append(nameof(GridSeferIrsaliyeQuery))
            .Append(nameof(GridIrsaliyeOlusturCommand)).Append(nameof(GridIrsaliyeyeEkleCommand)).Order(StringComparer.Ordinal), moduldekiler);
    }

    [Fact]
    public void SeferIstekleri_Dogrulanir()
    {
        var olustur = new GridIrsaliyeOlusturCommandValidator();
        GridIrsaliyeOlusturCommand Irsaliye() => new() { IslemAnahtari = Guid.NewGuid(), AracId = 1, SoforId = 2, Kalemler = [new(5, 1m)] };
        Assert.True(olustur.Validate(Irsaliye()).IsValid);
        Assert.Equal([GridSeferKurali.AracZorunluMesaji, GridSeferKurali.SoforZorunluMesaji],
            olustur.Validate(new GridIrsaliyeOlusturCommand { IslemAnahtari = Guid.NewGuid(), Kalemler = [new(5, 1m)] }).Errors.Select(e => e.ErrorMessage));
        var uzunAciklama = Irsaliye();
        uzunAciklama.Aciklama = new string('a', 501);
        Assert.False(olustur.Validate(uzunAciklama).IsValid);

        var guncelle = new GridSeferGuncelleCommandValidator();
        Assert.True(guncelle.Validate(new GridSeferGuncelleCommand { Id = 1, AracId = 1, SoforId = 2, Version = 5 }).IsValid);
        Assert.Contains(guncelle.Validate(new GridSeferGuncelleCommand { Id = 1, AracId = 1, SoforId = 2 }).Errors,
            e => e.ErrorMessage == NakliyeTanimKurali.SurumEksikMesaji);

        var iptal = new GridSeferIptalCommandValidator();
        Assert.True(iptal.Validate(new GridSeferIptalCommand { Id = 1, Version = 1, Gerekce = "  Arıza " }).IsValid);
        Assert.Equal(GridSeferKurali.GerekceMesaji,
            Assert.Single(iptal.Validate(new GridSeferIptalCommand { Id = 1, Version = 1, Gerekce = " abc  " }).Errors).ErrorMessage);
        Assert.False(iptal.Validate(new GridSeferIptalCommand { Id = 1, Version = 1, Gerekce = new string('g', 501) }).IsValid);

        var liste = new GridSeferleriQueryValidator();
        Assert.True(liste.Validate(new GridSeferleriQuery { Baslangic = new(2026, 11, 27), Bitis = new(2026, 11, 27, 9, 0, 0) }).IsValid);
        Assert.Equal(GridSeferKurali.TarihAraligiMesaji,
            Assert.Single(liste.Validate(new GridSeferleriQuery { Baslangic = new(2026, 11, 27), Bitis = new(2026, 11, 26) }).Errors).ErrorMessage);
        Assert.False(liste.Validate(new GridSeferleriQuery { Durum = (GridSeferDurum)9 }).IsValid);
        Assert.False(liste.Validate(new GridSeferleriQuery { Arama = new string('a', 101) }).IsValid);
    }

    /// <summary>
    /// Faz 5: Grid sevk komutları (tekil durum güncellemesi ve toplu sevk) Faz 1 öncesindeki gövdelerine döndü; sefer alanı
    /// (<c>gridSeferiId</c>, <c>irsaliyeyeEkOnayi</c>) yoktur. Sefere (irsaliyeye) yalnız Grid Sahası irsaliye komutları yazar.
    /// </summary>
    [Fact]
    public void SevkKomutlari_SeferAlaniYok()
    {
        Assert.Equal(
            ["Aciklama", "CekiSatiriId", "GridGelenAdet", "GridSevkDurumuId", "ProjeId", "SevkMiktari", "TrafoSevkAdet", "YeniDurumId"],
            typeof(GridDurumGuncelleCommand).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["Aciklama", "CekiSatiriIdler", "ProjeId"],
            typeof(GridTopluSevkCommand).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
        var tekil = new GridDurumGuncelleCommandValidator();
        Assert.True(tekil.Validate(new GridDurumGuncelleCommand
        {
            CekiSatiriId = 1, ProjeId = 1, YeniDurumId = (int)GridDurum.TamGeldi, GridSevkDurumuId = (int)GridSevkDurum.SevkEdildi,
            SevkMiktari = 5
        }).IsValid);
        Assert.True(new GridTopluSevkCommandValidator().Validate(new GridTopluSevkCommand { ProjeId = 1, CekiSatiriIdler = [1] }).IsValid);
    }

    /// <summary>
    /// Üretim DI kaydı: kayıt interceptor'ı DbContext'e bağlıdır, sevk handler'ları bağlamı alır ve bağlam ile
    /// interceptor aynı istek kapsamındaki durumu paylaşır (DbContext → interceptor → bağlam döngüsü yoktur). Veritabanına
    /// bağlanılmaz.
    /// </summary>
    [Fact]
    public void DiKaydi_InterceptorVeBaglamAyniKapsamdaBirbirineBagli()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=127.0.0.1;Database=di_validation;Username=unused;Password=unused",
            ["JwtSettings:SecretKey"] = new string('k', 64)
        });
        builder.Services.AddApi(builder.Configuration, builder.Environment);
        using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var db = sp.GetRequiredService<AppDbContext>();
        var interceptorlar = db.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()!.Interceptors!;
        Assert.Contains(sp.GetRequiredService<GridSevkKaydiInterceptor>(), interceptorlar);

        sp.GetRequiredService<IGridSevkBaglami>().SatirSevkEdildi(42, GridSevkPartiTuru.YenidenSevk, 5m);
        Assert.Equal(new GridSevkBaglamDurumu.SatirSevki(GridSevkPartiTuru.YenidenSevk, 5m), sp.GetRequiredService<GridSevkBaglamDurumu>().Satir(42));

        // Sevk, irsaliye ve liste handler'ları üretimde çözülür (bağımlılıklar zorunlu).
        Assert.NotNull(sp.GetRequiredService<MediatR.IRequestHandler<GridDurumGuncelleCommand, Result>>());
        Assert.NotNull(sp.GetRequiredService<MediatR.IRequestHandler<GridTopluSevkCommand, Result>>());
        Assert.NotNull(sp.GetRequiredService<MediatR.IRequestHandler<GridIrsaliyeOlusturCommand, Result<GridSeferDetayi>>>());
        Assert.NotNull(sp.GetRequiredService<MediatR.IRequestHandler<GridIrsaliyeyeEkleCommand, Result<GridSeferDetayi>>>());
        Assert.NotNull(sp.GetRequiredService<IGridIrsaliyeKayitService>());
        Assert.NotNull(sp.GetRequiredService<IGridSatirSeferOkuyucu>());
        Assert.NotNull(sp.GetRequiredService<IGridSevkKaydiKapatici>());
    }

    [Fact]
    public void SeferNo_YilVeSiraIle_YilDegisinceBirdenBaslar()
    {
        Assert.Equal("GS-2026-000001", GridSeferKurali.SonrakiSeferNo(2026, null));
        Assert.Equal("GS-2026-000124", GridSeferKurali.SonrakiSeferNo(2026, "GS-2026-000123"));
        Assert.Equal("GS-2027-000001", GridSeferKurali.SonrakiSeferNo(2027, "GS-2026-000123"));
        // Proje sevkiyatlarının sefer numarası (2026-000123) bu sırayı etkilemez.
        Assert.Equal("GS-2026-000001", GridSeferKurali.SonrakiSeferNo(2026, "2026-000123"));
    }

    [Fact]
    public void DevamKarari_PartiTurunuBelirler()
    {
        Assert.Equal(GridSevkPartiTuru.IlkSevk, GridUcKDevamSevkKarari.UygunDegil.SevkPartiTuru);
        Assert.Equal(GridSevkPartiTuru.YenidenSevk, GridUcKDevamSevkKarari.Uygun(GridUcKDevamSevkTipi.YenidenSevk, 3).SevkPartiTuru);
        Assert.Equal(GridSevkPartiTuru.TransferTelafi, GridUcKDevamSevkKarari.Uygun(GridUcKDevamSevkTipi.ProjeTransferTelafi, 3).SevkPartiTuru);
        Assert.Equal(GridSevkPartiTuru.ParcaliDevam, GridUcKDevamSevkKarari.Uygun(GridUcKDevamSevkTipi.ParcaliSevkDevami, 3).SevkPartiTuru);
        Assert.Equal(GridSevkPartiTuru.EksikTamamlama, GridUcKDevamSevkKarari.Uygun(GridUcKDevamSevkTipi.EksikGridTamamlama, 3).SevkPartiTuru);
        // Üst sınırı 0 olan karar yeni parti değildir.
        Assert.Equal(GridSevkPartiTuru.IlkSevk, GridUcKDevamSevkKarari.Uygun(GridUcKDevamSevkTipi.YenidenSevk, 0).SevkPartiTuru);
    }
}
