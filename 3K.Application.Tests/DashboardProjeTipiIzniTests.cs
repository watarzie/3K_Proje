using _3K.Application.Features.DashboardIslemleri.Queries;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Mevcut dashboard uçlarının proje tipi izni süzgeci: <c>dashboard</c> R yanında yalnız proje okuma izni olan tiplerin
/// verisi döner; tipi görünmeyen tek proje görünmeyen projeyle aynı 403'ü alır; bütün tipleri gören kullanıcıda sonuç
/// değişmez. Özet sayaçlarının SQL karşılığı <c>ProjeGorunurlukListePostgresTests.Postgres_DashboardOzet_SayilarGorunurKumeden</c>.
/// </summary>
public sealed class DashboardProjeTipiIzniTests
{
    private static readonly OrtakRoller YalnizNormal =
        OrtakRoller.Yalniz(YetkiKodlari.Dashboard, YetkiKodlari.Proje.AktifProjeler);

    [Fact]
    public async Task Ozet_SaglayiciyaYalnizGorunenTiplerVerilir()
    {
        var saglayici = new OzetSaglayici();
        async Task<ProjeTipiKapsami> Tipler(OrtakRoller roller)
        {
            var sonuc = await new DashboardOzetQueryHandler(saglayici, SabitGorunurluk.Tumu, roller, new OrtakUser())
                .Handle(new DashboardOzetQuery(), default);
            Assert.True(sonuc.IsSuccess);
            return saglayici.SonTipler!;
        }

        Assert.Equal([(int)ProjeTipi.Normal], (await Tipler(YalnizNormal)).Tipler);
        Assert.Equal([(int)ProjeTipi.Saha], (await Tipler(OrtakRoller.Yalniz(YetkiKodlari.Dashboard, YetkiKodlari.Saha.Sandiklar))).Tipler);
        Assert.True((await Tipler(OrtakRoller.Yalniz(YetkiKodlari.Dashboard))).Bos);
        Assert.True((await Tipler(OrtakRoller.TumIzinler())).Hepsi);
    }

    [Fact]
    public async Task TekProjeSandikDurumu_TipiGorunmeyenProje403_AyniRetMesaji_TipIzniyleGorunur()
    {
        var uow = new OrtakMemoryUow();
        uow.Repo<Proje>().Rows.Add(new Proje { Id = 10, ProjeNo = "PA-SAHA", ProjeTipiId = (int)ProjeTipi.Saha });
        uow.Repo<Sandik>().Rows.Add(new Sandik { Id = 40, ProjeId = 10, DurumId = (int)SandikDurum.Kapandi });

        Task<_3K.Application.Common.Result<_3K.Application.Features.DashboardIslemleri.DTOs.DashboardProjeSandikDurumDto>> Calistir(
            OrtakRoller roller) =>
            new DashboardProjeSandikDurumQueryHandler(uow, new Etiketler(), new OrtakSaha(), roller, new OrtakUser())
                .Handle(new DashboardProjeSandikDurumQuery { ProjeId = 10 }, default);

        var ret = await Calistir(YalnizNormal);
        Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), (ret.StatusCode, ret.Error!.Message));

        var gorunur = await Calistir(OrtakRoller.Yalniz(YetkiKodlari.Dashboard, YetkiKodlari.Saha.Sandiklar));
        Assert.True(gorunur.IsSuccess);
        Assert.Equal(1, gorunur.Value!.ToplamSandik);
    }

    [Fact]
    public async Task TekProjeSandiklari_TipiGorunmeyenProje403_SandikSorgusuCalismaz()
    {
        var uow = new OrtakMemoryUow();
        uow.Repo<Proje>().Rows.Add(new Proje { Id = 10, ProjeNo = "PA-YEDEK", ProjeTipiId = (int)ProjeTipi.Yedek });
        var sandiklar = new SandikDeposu();

        var ret = await new DashboardProjeSandiklariDrillDownQueryHandler(sandiklar, uow, new OrtakSaha(), YalnizNormal, new OrtakUser())
            .Handle(new DashboardProjeSandiklariDrillDownQuery { ProjeId = 10, DurumId = 1 }, default);
        Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), (ret.StatusCode, ret.Error!.Message));
        Assert.Equal(0, sandiklar.Cagri);

        var gorunur = await new DashboardProjeSandiklariDrillDownQueryHandler(sandiklar, uow, new OrtakSaha(),
                OrtakRoller.TumIzinler(), new OrtakUser())
            .Handle(new DashboardProjeSandiklariDrillDownQuery { ProjeId = 10, DurumId = 1 }, default);
        Assert.True(gorunur.IsSuccess);
        Assert.Equal(1, sandiklar.Cagri);
    }

    [Fact]
    public async Task ProjeListesi_GorunmeyenTipIstenirseBos_TipsizIstekteGorunenTiplerVerilir()
    {
        var repo = new ProjeDeposu();
        DashboardProjelerQueryHandler Handler(OrtakRoller roller) =>
            new(repo, new Etiketler(), new OrtakSaha(), SabitGorunurluk.Tumu, roller, new OrtakUser());

        var saha = await Handler(YalnizNormal).Handle(new DashboardProjelerQuery { ProjeTipiId = (int)ProjeTipi.Saha }, default);
        Assert.True(saha.IsSuccess);
        Assert.Equal(0, saha.Value!.TotalCount);
        Assert.Equal(0, repo.Cagri);

        await Handler(YalnizNormal).Handle(new DashboardProjelerQuery(), default);
        Assert.Equal([(int)ProjeTipi.Normal], repo.SonTipler!.Tipler);

        await Handler(OrtakRoller.TumIzinler()).Handle(new DashboardProjelerQuery(), default);
        Assert.True(repo.SonTipler!.Hepsi);

        var bos = await Handler(OrtakRoller.Yalniz(YetkiKodlari.Dashboard)).Handle(new DashboardProjelerQuery(), default);
        Assert.Equal(0, bos.Value!.TotalCount);
        Assert.Equal(2, repo.Cagri);
    }

    [Fact]
    public async Task KritikEksiklerVeEksikSiralama_GorunmeyenTipinProjesiSiralamayaGirmez()
    {
        var uow = new OrtakMemoryUow();
        // Normal: karşılanmamış çeki satırı; Saha: tamamlanmamış elle eklenmiş içerik. İkisi de eksiklidir.
        var normal = new Proje { Id = 1, ProjeNo = "PA-NORMAL", ProjeTipiId = (int)ProjeTipi.Normal };
        var ceki = new Ceki { Id = 11, ProjeId = 1, Proje = normal };
        var satir = new CekiSatiri { Id = 21, CekiId = 11, Ceki = ceki, IstenenAdet = 5 };
        normal.Cekiler.Add(ceki);
        ceki.CekiSatirlari.Add(satir);
        var saha = new Proje { Id = 2, ProjeNo = "PA-SAHA", ProjeTipiId = (int)ProjeTipi.Saha };
        var sahaSandik = new Sandik { Id = 31, ProjeId = 2, Proje = saha };
        var icerik = new SandikIcerik { Id = 41, SandikId = 31, Sandik = sahaSandik, Miktar = 3, KonulanAdet = 0 };
        saha.Sandiklar.Add(sahaSandik);
        sahaSandik.SandikIcerikleri.Add(icerik);
        uow.Repo<Proje>().Rows.AddRange([normal, saha]);
        uow.Repo<CekiSatiri>().Rows.Add(satir);
        uow.Repo<Sandik>().Rows.Add(sahaSandik);
        uow.Repo<SandikIcerik>().Rows.Add(icerik);

        async Task<(string[] Kritik, string[] Siralama)> Calistir(OrtakRoller roller)
        {
            var kritik = await new DashboardKritikEksiklerQueryHandler(uow, new OrtakSaha(), SabitGorunurluk.Tumu, roller, new OrtakUser())
                .Handle(new DashboardKritikEksiklerQuery(), default);
            var siralama = await new DashboardEksikSiralamaQueryHandler(uow, new OrtakSaha(), SabitGorunurluk.Tumu, roller, new OrtakUser())
                .Handle(new DashboardEksikSiralamaQuery(), default);
            return (kritik.Value!.Items.Select(x => x.ProjeNo).Order().ToArray(),
                siralama.Value!.Items.Select(x => x.ProjeNo).Order().ToArray());
        }

        var normalci = await Calistir(YalnizNormal);
        Assert.Equal(["PA-NORMAL"], normalci.Kritik);
        Assert.Equal(["PA-NORMAL"], normalci.Siralama);
        var hepsi = await Calistir(OrtakRoller.TumIzinler());
        Assert.Equal(["PA-NORMAL", "PA-SAHA"], hepsi.Kritik);
        Assert.Equal(["PA-NORMAL", "PA-SAHA"], hepsi.Siralama);
    }

    [Fact]
    public async Task SahayaAktarilanSandiklar_KaynagiVeyaSahasiGorunmeyenSatirListelenmez()
    {
        var uow = AktarimVerisi();
        async Task<int[]> Satirlar(OrtakRoller roller)
        {
            var sonuc = await new DashboardSahayaAktarilanSandiklarQueryHandler(uow, new Etiketler(), SabitGorunurluk.Tumu,
                    roller, new OrtakUser())
                .Handle(new DashboardSahayaAktarilanSandiklarQuery(), default);
            Assert.Equal(sonuc.Value!.Items.Count, sonuc.Value.TotalCount);
            return sonuc.Value.Items.Select(x => x.SahaAktarimId).Order().ToArray();
        }

        // Satır 1: Normal → Saha; satır 2: Saha → Saha (sahadan sahaya).
        Assert.Empty(await Satirlar(YalnizNormal));
        Assert.Equal(new[] { 2 }, await Satirlar(YalnizSaha));
        Assert.Equal(new[] { 1, 2 }, await Satirlar(OrtakRoller.TumIzinler()));
    }

    [Fact]
    public async Task ProjeSecenekleri_GorunmeyenTipDonmez_AktarimliSecenekteKaynakVeSahaBirlikteGorunur()
    {
        var uow = AktarimVerisi();
        async Task<int[]> Secenekler(OrtakRoller roller, int? tip = null, bool aktarimli = false)
        {
            var sonuc = await new DashboardProjeFilterOptionsQueryHandler(uow, SabitGorunurluk.Tumu, roller, new OrtakUser())
                .Handle(new DashboardProjeFilterOptionsQuery { ProjeTipiId = tip, SadeceSandikAktarimli = aktarimli }, default);
            return sonuc.Value!.Select(x => x.ProjeTipiId).Distinct().Order().ToArray();
        }

        Assert.Equal(new[] { (int)ProjeTipi.Normal }, await Secenekler(YalnizNormal));
        Assert.Empty(await Secenekler(YalnizNormal, tip: (int)ProjeTipi.Saha));
        Assert.Equal(new[] { (int)ProjeTipi.Normal, (int)ProjeTipi.Saha }, await Secenekler(OrtakRoller.TumIzinler()));
        // Aktarımlı seçenekler: yalnız Normal görünürken her aktarımın sahası Saha'dır, hiçbir seçenek dönmez.
        Assert.Empty(await Secenekler(YalnizNormal, aktarimli: true));
        Assert.Equal(new[] { (int)ProjeTipi.Saha }, await Secenekler(YalnizSaha, aktarimli: true));
    }

    private static readonly OrtakRoller YalnizSaha =
        OrtakRoller.Yalniz(YetkiKodlari.Dashboard, YetkiKodlari.Saha.Sandiklar);

    /// <summary>Normal kaynak, iki saha projesi ve iki sandık bazlı aktarım (Normal → Saha, Saha → Saha).</summary>
    private static OrtakMemoryUow AktarimVerisi()
    {
        var uow = new OrtakMemoryUow();
        var normal = new Proje { Id = 1, ProjeNo = "PA-NORMAL", Musteri = "QA", ProjeTipiId = (int)ProjeTipi.Normal };
        var saha1 = new Proje { Id = 2, ProjeNo = "PA-SAHA-1", Musteri = "QA", ProjeTipiId = (int)ProjeTipi.Saha };
        var saha2 = new Proje { Id = 3, ProjeNo = "PA-SAHA-2", Musteri = "QA", ProjeTipiId = (int)ProjeTipi.Saha };
        uow.Repo<Proje>().Rows.AddRange([normal, saha1, saha2]);
        Sandik S(Proje p, int id) => new() { Id = id, ProjeId = p.Id, Proje = p, SandikNo = id.ToString(), DurumId = (int)SandikDurum.Hazirlaniyor };

        void Aktarim(int id, Proje kaynak, Proje hedef)
        {
            uow.Repo<SahaAktarimKalemi>().Rows.Add(new SahaAktarimKalemi
            {
                Id = id, SahaAktarimId = id, SahaAktarim = new SahaAktarim { Id = id, Tarih = new DateTime(2026, 12, id) },
                KaynakProjeId = kaynak.Id, KaynakProje = kaynak, SahaProjeId = hedef.Id, SahaProje = hedef,
                KaynakSandik = S(kaynak, 100 + id), KaynakSandikId = 100 + id, SahaSandik = S(hedef, 200 + id), SahaSandikId = 200 + id,
                KaynakCekiSatiriId = 300 + id, Miktar = 1, AktarimTipiId = (int)SahaAktarimTipi.SandikBazli,
                DurumId = (int)SahaAktarimDurum.Planlandi
            });
        }
        Aktarim(1, normal, saha1);
        Aktarim(2, saha1, saha2);
        return uow;
    }

    private sealed class OzetSaglayici : IDashboardStatsProvider
    {
        public ProjeTipiKapsami? SonTipler { get; private set; }
        public Task<DashboardOzetRawStats> GetOzetStatsAsync(ProjeGorunurlukKapsami kapsam, ProjeTipiKapsami projeTipleri,
            CancellationToken ct = default)
        {
            SonTipler = projeTipleri;
            return Task.FromResult(new DashboardOzetRawStats());
        }
    }

    private sealed class SandikDeposu : IDashboardSandikQueryRepository
    {
        public int Cagri { get; private set; }
        public Task<DashboardSandikDrillDownSonucu> GetProjeSandiklariAsync(DashboardSandikDrillDownFiltresi filtre,
            CancellationToken cancellationToken = default)
        {
            Cagri++;
            return Task.FromResult(new DashboardSandikDrillDownSonucu { ProjeBulundu = true });
        }
    }

    private sealed class ProjeDeposu : IProjeRepository
    {
        public int Cagri { get; private set; }
        public ProjeTipiKapsami? SonTipler { get; private set; }

        public Task<(IEnumerable<Proje> Items, int TotalCount)> GetFilteredPagedAsync(int? projeTipiId, string? searchTerm,
            bool? isSevkEdilen, int? projeMuduruKullaniciId, int pageNumber, int pageSize, ProjeGorunurlukKapsami kapsam,
            CancellationToken cancellationToken = default) =>
            GetFilteredPagedAsync(projeTipiId, searchTerm, isSevkEdilen, projeMuduruKullaniciId, pageNumber, pageSize, kapsam,
                ProjeTipiKapsami.Tumu, cancellationToken);

        public Task<(IEnumerable<Proje> Items, int TotalCount)> GetFilteredPagedAsync(int? projeTipiId, string? searchTerm,
            bool? isSevkEdilen, int? projeMuduruKullaniciId, int pageNumber, int pageSize, ProjeGorunurlukKapsami kapsam,
            ProjeTipiKapsami tipKapsami, CancellationToken cancellationToken = default)
        {
            Cagri++;
            SonTipler = tipKapsami;
            return Task.FromResult<(IEnumerable<Proje>, int)>(([], 0));
        }

        public Task<IReadOnlyDictionary<int, string>> ProjeMuduruAdlariAsync(IReadOnlyCollection<int> kullaniciIdleri,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IEnumerable<Proje>> GetAllWithDetailsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IEnumerable<Proje>> GetPagedWithDetailsAsync(int page, int pageSize, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IEnumerable<Proje>> GetAllLightAsync(ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IEnumerable<Proje>> GetLightFilteredAsync(int? projeTipiId, string? searchTerm, bool? isSevkEdilen,
            int? projeMuduruKullaniciId, int take, IReadOnlyCollection<int>? includeIds, ProjeGorunurlukKapsami kapsam,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Etiketler : ILookupCacheService
    {
        public string GetDeger<TLookup>(int id) where TLookup : LookupBase => $"Durum {id}";
        public Task WarmupAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAsync<TLookup>(CancellationToken ct = default) where TLookup : LookupBase => Task.CompletedTask;
    }
}
