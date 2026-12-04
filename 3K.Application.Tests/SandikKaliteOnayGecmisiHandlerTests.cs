using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Sandık kalite onayı geçmişi sorgusu (bellek): en yeni önce sıralama, üç durum (Geçerli, Kaldırıldı, Düştü), kaldıranın
/// boş ya da bulunamayan olması, yalnız istenen sandığın kayıtları, kayıt sınırı ve sorgunun veri değiştirmemesi. Yetki
/// <see cref="ServerAuthorizationRegressionTests"/>'te sınanır.
/// </summary>
public sealed class SandikKaliteOnayGecmisiHandlerTests
{
    private const int ProjeId = 3;
    private static readonly DateTime Kapanis = new(2026, 11, 28, 9, 0, 0);

    [Fact]
    public async Task Gecmis_EnYeniOnceAyniTarihteBuyukIdOnce()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Onay(10, 1, Kapanis.AddDays(-3), kaldirma: (SandikKaliteOnayKaldirmaTuru.Gecersizlesti, 5, Kapanis.AddDays(-2)));
        k.Onay(11, 1, Kapanis.AddDays(-1), kaldirma: (SandikKaliteOnayKaldirmaTuru.IcerikDegisti, null, Kapanis));
        k.Onay(12, 1, Kapanis.AddDays(-1), kaldirma: (SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, 5, Kapanis));
        k.Onay(13, 1, Kapanis.AddHours(1));

        var sonuc = await k.Getir(1);

        Assert.True(sonuc.IsSuccess, sonuc.Error?.Message);
        Assert.Equal([13, 12, 11, 10], sonuc.Value!.Kayitlar.Select(x => x.Id));
    }

    [Fact]
    public async Task Gecmis_GecerliVeKaldirilmisKayitlarAdVeKaldirmaBilgisiyleDoner()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Onay(10, 1, Kapanis.AddDays(-2), onaylayan: 5,
            kaldirma: (SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, 8, Kapanis.AddDays(-1)), gerekce: "Kapak hasarlı");
        // Arka plan işi (içerik değişti) kaldıranı yazmaz; silinmiş kullanıcının adı da bulunamaz.
        k.Onay(11, 1, Kapanis.AddDays(-1), onaylayan: 8, kaldirma: (SandikKaliteOnayKaldirmaTuru.IcerikDegisti, null, Kapanis));
        k.Onay(12, 1, Kapanis.AddHours(-1), onaylayan: 5,
            kaldirma: (SandikKaliteOnayKaldirmaTuru.Gecersizlesti, 99, Kapanis.AddMinutes(-10)));
        k.Onay(13, 1, Kapanis, onaylayan: 8);

        var dto = (await k.Getir(1)).Value!;

        Assert.Equal((1, "7", true), (dto.SandikId, dto.SandikNo, dto.GecerliOnayVar));
        var gecerli = dto.Kayitlar.Single(x => x.Id == 13);
        Assert.Equal(((int)SandikKaliteOnayGecmisDurumu.Gecerli, "Veli Kalite", Kapanis, (DateTime?)Kapanis),
            (gecerli.DurumId, gecerli.OnaylayanAdi, gecerli.OnayTarihi, gecerli.KapanmaTarihi));
        Assert.Equal(((string?)null, (DateTime?)null, (int?)null, (string?)null),
            (gecerli.KaldiranAdi, gecerli.KaldirmaTarihi, gecerli.KaldirmaTuruId, gecerli.KaldirmaGerekcesi));

        var elle = dto.Kayitlar.Single(x => x.Id == 10);
        Assert.Equal(((int)SandikKaliteOnayGecmisDurumu.Kaldirildi, "Ayşe Onay", "Veli Kalite", (DateTime?)Kapanis.AddDays(-1),
                (int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, "Kapak hasarlı"),
            (elle.DurumId, elle.OnaylayanAdi, elle.KaldiranAdi, elle.KaldirmaTarihi, elle.KaldirmaTuruId, elle.KaldirmaGerekcesi));

        var otomatik = dto.Kayitlar.Single(x => x.Id == 11);
        Assert.Equal(((int)SandikKaliteOnayGecmisDurumu.Kaldirildi, (string?)null, (int?)(int)SandikKaliteOnayKaldirmaTuru.IcerikDegisti),
            (otomatik.DurumId, otomatik.KaldiranAdi, otomatik.KaldirmaTuruId));
        var silinmisKullanici = dto.Kayitlar.Single(x => x.Id == 12);
        Assert.Equal(((int)SandikKaliteOnayGecmisDurumu.Kaldirildi, (string?)null),
            (silinmisKullanici.DurumId, silinmisKullanici.KaldiranAdi));
    }

    [Theory]
    [InlineData(SandikDurum.Hazirlaniyor, false)]
    [InlineData(SandikDurum.Kapandi, true)]
    public async Task Gecmis_SandikGeriAcilincaAcikKayitDuser(SandikDurum durum, bool yenidenKapandi)
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "7", durum);
        // Onay eski kapanışı taşıyor: sandık geri açıldı (ve ikinci vakada yeni tarihle yeniden kapandı).
        if (yenidenKapandi) sandik.KapanmaTarihi = Kapanis.AddDays(1);
        k.Onay(10, 1, Kapanis);

        var dto = (await k.Getir(1)).Value!;

        Assert.False(dto.GecerliOnayVar);
        var kayit = Assert.Single(dto.Kayitlar);
        Assert.Equal(((int)SandikKaliteOnayGecmisDurumu.Dustu, (DateTime?)null, (int?)null),
            (kayit.DurumId, kayit.KaldirmaTarihi, kayit.KaldirmaTuruId));
    }

    [Fact]
    public async Task Gecmis_SevkEdilmisSandiktaOnayGecerliKalir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Sevkedildi);
        k.Onay(10, 1, Kapanis);

        var dto = (await k.Getir(1)).Value!;

        Assert.True(dto.GecerliOnayVar);
        Assert.Equal((int)SandikKaliteOnayGecmisDurumu.Gecerli, Assert.Single(dto.Kayitlar).DurumId);
    }

    [Fact]
    public async Task Gecmis_BaskaSandiginVeSilinmisSandiginKayitlariGelmez()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        k.Sandik(2, "8", SandikDurum.Kapandi);
        k.Onay(10, 1, Kapanis, kaldirma: (SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, 5, Kapanis.AddHours(1)));
        k.Onay(11, 2, Kapanis);
        // Sandık silinince bağ boşalır; kayıt hiçbir sandığın geçmişine düşmez.
        k.Onay(12, null, Kapanis);

        var dto = (await k.Getir(1)).Value!;

        Assert.Equal(10, Assert.Single(dto.Kayitlar).Id);
        Assert.False(dto.GecerliOnayVar);
    }

    [Fact]
    public async Task Gecmis_KayitYoksaBosListeSandikYoksa404()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Hazirlaniyor);

        var bos = (await k.Getir(1)).Value!;
        Assert.Equal((1, "7", false), (bos.SandikId, bos.SandikNo, bos.GecerliOnayVar));
        Assert.Empty(bos.Kayitlar);

        var yok = await k.Getir(99);
        Assert.Equal((404, "Sandık bulunamadı."), (yok.StatusCode, yok.Error!.Message));
    }

    [Fact]
    public async Task Gecmis_EnFazlaSinirKadarEnYeniKayitDonerGecerlilikSinirdanBagimsizdir()
    {
        var k = new Kurgu();
        k.Sandik(1, "7", SandikDurum.Kapandi);
        // Açık kayıt en eskisi olacak biçimde yapay kurgu: geçerlilik listeden değil açık kayıttan hesaplanmalı.
        k.Onay(1, 1, Kapanis.AddYears(-1));
        var fazla = SandikKaliteOnayKurali.GecmisEnFazlaKayit + 5;
        for (var i = 0; i < fazla; i++)
            k.Onay(100 + i, 1, Kapanis.AddMinutes(i), kaldirma: (SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, 5, Kapanis.AddMinutes(i)));

        var dto = (await k.Getir(1)).Value!;

        Assert.Equal(SandikKaliteOnayKurali.GecmisEnFazlaKayit, dto.Kayitlar.Count);
        Assert.Equal(100 + fazla - 1, dto.Kayitlar[0].Id);
        Assert.DoesNotContain(dto.Kayitlar, x => x.Id == 1);
        Assert.True(dto.GecerliOnayVar);
    }

    [Fact]
    public async Task Gecmis_SorguVeriDegistirmez()
    {
        var k = new Kurgu();
        var sandik = k.Sandik(1, "7", SandikDurum.Hazirlaniyor);
        var dusmus = k.Onay(10, 1, Kapanis);
        var kaldirilmis = k.Onay(11, 1, Kapanis.AddDays(-1),
            kaldirma: (SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, 5, Kapanis), gerekce: "Kapak hasarlı");

        Assert.True((await k.Getir(1)).IsSuccess);

        // Düşmüş açık kayıt sorgu sırasında kapatılmaz; sandık ve kayıtlar olduğu gibi kalır.
        Assert.Equal(0, k.Uow.SaveCount);
        Assert.Equal((0, 0, 0), (k.Uow.Repo<SandikKaliteOnayi>().UpdateCount, k.Uow.Repo<Sandik>().UpdateCount,
            k.Uow.Repo<Kullanici>().UpdateCount));
        Assert.Equal(2, k.Uow.Repo<SandikKaliteOnayi>().Rows.Count);
        Assert.Equal(((DateTime?)null, (int?)null, (int?)null), (dusmus.KaldirmaTarihi, dusmus.KaldirmaTuruId, dusmus.KaldiranKullaniciId));
        Assert.Equal(((DateTime?)Kapanis, (int?)(int)SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, "Kapak hasarlı"),
            (kaldirilmis.KaldirmaTarihi, kaldirilmis.KaldirmaTuruId, kaldirilmis.KaldirmaGerekcesi));
        Assert.Equal(((int)SandikDurum.Hazirlaniyor, (DateTime?)null), (sandik.DurumId, sandik.KapanmaTarihi));
    }

    private sealed class Kurgu
    {
        public OrtakMemoryUow Uow { get; } = new();

        public Kurgu()
        {
            Uow.Repo<Proje>().Rows.Add(new Proje { Id = ProjeId, ProjeNo = "PA-1", ProjeTipiId = (int)ProjeTipi.Normal });
            Uow.Repo<Kullanici>().Rows.Add(new Kullanici { Id = 5, AdSoyad = "Ayşe Onay" });
            Uow.Repo<Kullanici>().Rows.Add(new Kullanici { Id = 8, AdSoyad = "Veli Kalite" });
        }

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

        /// <summary>Kayıt ekler; <paramref name="kaldirma"/> verilirse kayıt Core kuralıyla kapatılmış olur.</summary>
        public SandikKaliteOnayi Onay(int id, int? sandikId, DateTime onayTarihi, int onaylayan = 5,
            (SandikKaliteOnayKaldirmaTuru Tur, int? Kullanici, DateTime Tarih)? kaldirma = null, string? gerekce = null)
        {
            var onay = new SandikKaliteOnayi
            {
                Id = id, ProjeId = ProjeId, SandikId = sandikId, SandikNo = "?", KapanmaTarihi = Kapanis,
                OnaylayanKullaniciId = onaylayan, OnayTarihi = onayTarihi
            };
            if (kaldirma is { } k)
                SandikKaliteOnayKurali.Kapat(onay, k.Tur, k.Kullanici, k.Tarih, gerekce);
            Uow.Repo<SandikKaliteOnayi>().Rows.Add(onay);
            return onay;
        }

        public Task<Result<SandikKaliteOnayGecmisiDto>> Getir(int sandikId) =>
            new GetSandikKaliteOnayGecmisiQueryHandler(Uow, new BellekOkuma())
                .Handle(new GetSandikKaliteOnayGecmisiQuery { SandikId = sandikId }, default);
    }

    private sealed class BellekOkuma : IReadQueryExecutor
    {
        public IQueryable<T> AsNoTracking<T>(IQueryable<T> query) where T : class => query;
        public Task<int> CountAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.Count());
        public Task<List<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken ct = default) => Task.FromResult(query.ToList());
    }
}
