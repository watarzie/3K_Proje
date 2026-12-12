using _3K.Application.Features.ProjeIslemleri.Queries;
using _3K.Application.Features.ProjeMuduruIslemleri.Commands;
using _3K.Application.Features.ProjeMuduruIslemleri.Queries;
using _3K.Application.Features.ProjeMuduruIslemleri.Validators;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Proje müdürü atama komutu, seçenek/aday sorguları ve proje listesi müdür süzgeci (Madde 2, Y-19), veritabanısız:
/// oturumsuz istek (401, servis çağrılmaz), gövdenin aktörle servise gitmesi, kaldırma, doğrulayıcı mesajları, seçeneklerin
/// görünürlük kapsamıyla istenmesi, proje listesinin süzgeci depoya iletmesi, müdür adının kullanıcıdan gelmesi ve ham izin
/// ayrı alanda dönmesi. Kendini atama kısıtı yoktur: atama zaten bütün projeleri görme iznini (proje-tum-projeler R) ister,
/// atayan kendisini atayarak göremediği bir projeyi görür hale gelemez. İzinlerin kendisi
/// <see cref="ServerAuthorizationRegressionTests"/>'te; yazılış hatırlama, 409 ve hareket kayıtları
/// <see cref="ProjeMuduruPostgresTests"/>'te. Adlar sentetiktir.
/// </summary>
public sealed class ProjeMuduruKomutlariTests
{
    [Theory]
    [InlineData(9)]
    [InlineData(7)]
    [InlineData(null)]
    public async Task Ata_AtamaVeKaldirmaServiseAktorleGider(int? hedef)
    {
        var servis = new KayitliServis();
        var sonuc = await new ProjeMuduruAtaCommandHandler(servis, new OrtakUser(7))
            .Handle(new ProjeMuduruAtaCommand { ProjeId = 4, KullaniciId = hedef }, CancellationToken.None);

        Assert.True(sonuc.IsSuccess);
        Assert.Equal([$"ata:4:{hedef}:7"], servis.Cagrilar);
        Assert.Equal((4, hedef), (sonuc.Value!.ProjeId, sonuc.Value.KullaniciId));
    }

    [Fact]
    public async Task Ata_OturumsuzIstek_401ServisCagrilmaz()
    {
        var servis = new KayitliServis();
        var sonuc = await new ProjeMuduruAtaCommandHandler(servis, new OrtakUser(null, false))
            .Handle(new ProjeMuduruAtaCommand { ProjeId = 4, KullaniciId = 9 }, CancellationToken.None);

        Assert.Equal(401, sonuc.StatusCode);
        Assert.Empty(servis.Cagrilar);
    }

    [Fact]
    public void AtaDogrulayici_KullaniciKimligiPozitifOlmali_BosKaldirmaGecerli()
    {
        var dogrulayici = new ProjeMuduruAtaCommandValidator();

        Assert.True(dogrulayici.Validate(new ProjeMuduruAtaCommand { ProjeId = 1 }).IsValid);
        Assert.True(dogrulayici.Validate(new ProjeMuduruAtaCommand { ProjeId = 1, KullaniciId = 2 }).IsValid);
        Assert.Equal(ProjeMuduruKurali.KullaniciBulunamadiMesaji, TekMesaj(dogrulayici.Validate(
            new ProjeMuduruAtaCommand { ProjeId = 1, KullaniciId = 0 })));
        Assert.Equal(ProjeMuduruKurali.KullaniciBulunamadiMesaji, TekMesaj(dogrulayici.Validate(
            new ProjeMuduruAtaCommand { ProjeId = 1, KullaniciId = -3 })));
    }

    [Fact]
    public void AdaylarDogrulayici_AramaSiniri()
    {
        var dogrulayici = new ProjeMuduruAdaylariQueryValidator();

        Assert.True(dogrulayici.Validate(new ProjeMuduruAdaylariQuery()).IsValid);
        Assert.True(dogrulayici.Validate(new ProjeMuduruAdaylariQuery { Arama = new string('a', ProjeMuduruKurali.AramaEnFazla) }).IsValid);
        Assert.Equal(ProjeMuduruKurali.AramaMesaji, TekMesaj(dogrulayici.Validate(
            new ProjeMuduruAdaylariQuery { Arama = new string('a', ProjeMuduruKurali.AramaEnFazla + 1) })));
    }

    [Fact]
    public async Task Secenekler_KullanicininKapsamiylaIstenir_AdaylarAramayla()
    {
        var servis = new KayitliServis();
        var handler = new ProjeMuduruQueryHandlers(servis, SabitGorunurluk.Mudur(7));

        Assert.True((await handler.Handle(new ProjeMuduruSecenekleriQuery(), CancellationToken.None)).IsSuccess);
        Assert.True((await handler.Handle(
            new ProjeMuduruSecenekleriQuery { ProjeTipiId = (int)ProjeTipi.Saha, IsSevkEdilen = true }, CancellationToken.None)).IsSuccess);
        Assert.True((await handler.Handle(new ProjeMuduruAdaylariQuery { Arama = "dene" }, CancellationToken.None)).IsSuccess);

        // Tip ve sevk süzgeci servise iletilir (proje listesiyle aynı koşul), kapsam kullanıcıdan.
        Assert.Equal(["secenekler:::False:7", "secenekler:2:True:False:7", "adaylar:dene"], servis.Cagrilar);
    }

    [Fact]
    public async Task ProjeListesi_MudurSuzgeciDepoyaGider_AdKullanicidan_HamIzAyri()
    {
        var atanmis = new Proje
        {
            Id = 1, ProjeNo = "PA-1", ProjeTipiId = (int)ProjeTipi.Normal, ProjeMuduruKullaniciId = 4, ProjeMuduru = "DENEME MUDUR"
        };
        var gecmis = new Proje { Id = 2, ProjeNo = "PA-2", ProjeTipiId = (int)ProjeTipi.Normal, ProjeMuduru = "Eski Ham Ad" };
        // Ad, kullanıcı varlığından değil ayrı ad okumasından gelir: liste kullanıcı varlığını (parola özeti, 2FA) yüklemez.
        var depo = new SuzgecKaydedenDepo([atanmis, gecmis], new Dictionary<int, string> { [4] = "Deneme Müdür" });

        var sonuc = await new ProjeListeleQueryHandler(depo, new SahaProjeTamamlanmaRegresyonTests.LookupStub(),
                new SahaProjeTamamlanmaRegresyonTests.SahaStub(), OrtakRoller.TumIzinler(), new OrtakUser(), SabitGorunurluk.Tumu)
            .Handle(new ProjeListeleQuery { ProjeMuduruKullaniciId = 4 }, CancellationToken.None);

        Assert.True(sonuc.IsSuccess);
        Assert.Equal(4, depo.SonMudurSuzgeci);
        Assert.Equal([4], depo.SonAdIstegi);
        Assert.Equal(
            new List<(int, int?, string?, string?)> { (1, 4, "Deneme Müdür", "DENEME MUDUR"), (2, null, null, "Eski Ham Ad") },
            sonuc.Value!.Items.Select(p => (p.Id, p.ProjeMuduruKullaniciId, p.ProjeMuduru, p.CekidekiProjeMuduru)).ToList());
    }

    [Fact]
    public async Task ProjeAcilirListesi_MudurSuzgeciFiltreliYolaGider()
    {
        var depo = new SuzgecKaydedenDepo([new Proje { Id = 1, ProjeNo = "PA-1" }]);
        var sonuc = await new ProjeDropdownQueryHandler(depo, SabitGorunurluk.Tumu).Handle(new ProjeDropdownQuery { ProjeMuduruKullaniciId = 6 }, CancellationToken.None);

        Assert.True(sonuc.IsSuccess);
        Assert.Equal((6, false), (depo.SonMudurSuzgeci, depo.TumuOkundu));
    }

    private static string TekMesaj(FluentValidation.Results.ValidationResult sonuc) => Assert.Single(sonuc.Errors).ErrorMessage;

    /// <summary>Çağrıları kaydeden müdür servisi (handler'ın servise ne ilettiğini sınamak için).</summary>
    private sealed class KayitliServis : IProjeMuduruService
    {
        public List<string> Cagrilar { get; } = [];

        public Task<ProjeMuduruEslesmeKurali> EslesmeKuraliAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ProjeMuduruAtamaSonucu> ProjeyeAtaAsync(int projeId, int? kullaniciId, int aktorKullaniciId,
            CancellationToken cancellationToken)
        {
            Cagrilar.Add($"ata:{projeId}:{kullaniciId}:{aktorKullaniciId}");
            return Task.FromResult(new ProjeMuduruAtamaSonucu { ProjeId = projeId, KullaniciId = kullaniciId });
        }

        public Task<IReadOnlyList<ProjeMuduruSecenegi>> SecenekleriAsync(int? projeTipiId, bool? isSevkEdilen,
            ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken)
        {
            Cagrilar.Add($"secenekler:{projeTipiId}:{isSevkEdilen}:{kapsam.TumProjeler}:{kapsam.MudurKullaniciId}");
            return Task.FromResult<IReadOnlyList<ProjeMuduruSecenegi>>([]);
        }

        public Task<IReadOnlyList<ProjeMuduruAdayi>> AdaylariAsync(string? arama, CancellationToken cancellationToken)
        {
            Cagrilar.Add($"adaylar:{arama}");
            return Task.FromResult<IReadOnlyList<ProjeMuduruAdayi>>([]);
        }
    }

    /// <summary>Süzgeç parametresini kaydeden proje deposu; verilen projeleri olduğu gibi döner.</summary>
    private sealed class SuzgecKaydedenDepo(List<Proje> projeler, IReadOnlyDictionary<int, string>? adlar = null) : IProjeRepository
    {
        public int? SonMudurSuzgeci { get; private set; }
        public IReadOnlyCollection<int>? SonAdIstegi { get; private set; }

        public Task<IReadOnlyDictionary<int, string>> ProjeMuduruAdlariAsync(
            IReadOnlyCollection<int> kullaniciIdleri, CancellationToken cancellationToken = default)
        {
            SonAdIstegi = kullaniciIdleri;
            return Task.FromResult(adlar ?? new Dictionary<int, string>());
        }

        public bool TumuOkundu { get; private set; }
        public ProjeGorunurlukKapsami? SonKapsam { get; private set; }

        public Task<(IEnumerable<Proje> Items, int TotalCount)> GetFilteredPagedAsync(int? projeTipiId, string? searchTerm,
            bool? isSevkEdilen, int? projeMuduruKullaniciId, int pageNumber, int pageSize, ProjeGorunurlukKapsami kapsam,
            CancellationToken cancellationToken = default)
        {
            SonMudurSuzgeci = projeMuduruKullaniciId;
            SonKapsam = kapsam;
            return Task.FromResult<(IEnumerable<Proje>, int)>((projeler, projeler.Count));
        }

        public Task<(IEnumerable<Proje> Items, int TotalCount)> GetFilteredPagedAsync(int? projeTipiId, string? searchTerm,
            bool? isSevkEdilen, int? projeMuduruKullaniciId, int pageNumber, int pageSize, ProjeGorunurlukKapsami kapsam,
            ProjeTipiKapsami tipKapsami, CancellationToken cancellationToken = default) =>
            GetFilteredPagedAsync(projeTipiId, searchTerm, isSevkEdilen, projeMuduruKullaniciId, pageNumber, pageSize, kapsam,
                cancellationToken);

        public Task<IEnumerable<Proje>> GetLightFilteredAsync(int? projeTipiId, string? searchTerm, bool? isSevkEdilen,
            int? projeMuduruKullaniciId, int take, IReadOnlyCollection<int>? includeIds, ProjeGorunurlukKapsami kapsam,
            CancellationToken cancellationToken = default)
        {
            SonMudurSuzgeci = projeMuduruKullaniciId;
            SonKapsam = kapsam;
            return Task.FromResult<IEnumerable<Proje>>(projeler);
        }

        public Task<IEnumerable<Proje>> GetAllLightAsync(ProjeGorunurlukKapsami kapsam, CancellationToken cancellationToken = default)
        {
            TumuOkundu = true;
            SonKapsam = kapsam;
            return Task.FromResult<IEnumerable<Proje>>(projeler);
        }

        public Task<IEnumerable<Proje>> GetAllWithDetailsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IEnumerable<Proje>> GetPagedWithDetailsAsync(int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
