using System.Reflection;
using System.Text.Json;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using _3K.Application.Behaviors;
using _3K.Application.Common;
using _3K.Application.Features.OnayIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Commands;
using _3K.Application.Features.SandikIslemleri.Queries;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Proje görünürlük kapısının üretim hattındaki yeri (Madde 2, Y-21; Faz 5 inceleme düzeltmeleri): pipeline sırası, istek
/// kapsamındaki tek <see cref="ProjeBaglamCozucu"/> (yetki adımının çözümü kapıda yeniden sorgulanmaz) ve onaylı yürütmenin
/// uçtan uca kapıdan geçmesi (karardan önce saklanan komutun kimlikleri). Hat <c>AddApplication</c> ile kurulur; altyapı
/// sahtedir, veri sentetiktir: proje 10 (müdür 3) kapsamda, 11 (müdür 5) kapsam dışı.
/// </summary>
public sealed class ProjeGorunurlukHattiTests
{
    [Fact]
    public void PipelineSirasi_YetkiKapiDogrulamaDisaAktarimOnay()
    {
        var davranislar = new ServiceCollection().AddApplication()
            .Where(d => d.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(d => d.ImplementationType!)
            .ToArray();
        Assert.Equal(
        [
            typeof(IsHatasiLoglamaBehavior<,>), typeof(UnhandledExceptionBehavior<,>), typeof(AuthorizationBehavior<,>),
            typeof(ProjeGorunurlukBehavior<,>), typeof(ValidationBehavior<,>), typeof(DisaAktarimHizSiniriBehavior<,>),
            typeof(ApprovalBehavior<,>)
        ], davranislar);
    }

    [Fact]
    public async Task IstekKapsami_YetkiCozumuKapidaOnbellektenOkunur()
    {
        await using var hat = new Hat();
        using var kapsam = hat.Saglayici.CreateScope();
        var resolver = kapsam.ServiceProvider.GetRequiredService<IRequestMenuPermissionResolver>();
        var cozucu = kapsam.ServiceProvider.GetRequiredService<ProjeBaglamCozucu>();
        var istek = new GetSandikIcerikQuery { SandikId = 40 };

        Assert.NotEmpty((await resolver.ResolveAsync(istek, default)).Groups);
        var yetkiSorgusu = hat.Executor.Sorgu;
        Assert.True(yetkiSorgusu > 0);
        // Kapı aynı kapsamdaki çözücüden aynı kimlikleri okur: ek sorgu yok.
        Assert.NotNull(await cozucu.CozAsync(ProjeBaglamCozucu.Kimlikler(istek)!, default));
        Assert.Equal(yetkiSorgusu, hat.Executor.Sorgu);

        // Başka istek kapsamı kendi çözümünü yapar (önbellek isteğe bağlıdır).
        using var baska = hat.Saglayici.CreateScope();
        Assert.NotNull(await baska.ServiceProvider.GetRequiredService<ProjeBaglamCozucu>()
            .CozAsync(ProjeBaglamCozucu.Kimlikler(istek)!, default));
        Assert.True(hat.Executor.Sorgu > yetkiSorgusu);
    }

    [Fact]
    public async Task OnayliYurutme_UctanUca_KapsamdakiKomutYurutulur_KapsamDisinaDokunanKarardanOnce403()
    {
        // Kayıt projesi (10) iki onayda da görünür. İlkinin saklanan komutu kendi sandığına (40), ikincisininki kapsam dışı
        // projenin sandığına (41) dokunur: ikincisinde karar alınmaz, komut yürütülmez, ret görünürlük reddidir (eskiden
        // karar alınır, ret ancak yürütmede gelirdi).
        await using var hat = new Hat();
        var gorunen = hat.OnayEkle(80, new SandikKilidiAcCommand { ProjeId = 10, SandikId = 40 });
        var gorunmeyen = hat.OnayEkle(81, new SandikKilidiAcCommand { ProjeId = 10, SandikId = 41 });

        var basarili = await hat.GonderAsync(new IslemOnaylaCommand { OnayBekleyenIslemId = gorunen.Id });
        Assert.True(basarili.IsSuccess, basarili.Error?.Message);
        Assert.Equal((1, 1, true), (hat.KararSayisi, hat.YurutulenKomut, hat.YurutmeOnayliydi));

        var ret = await hat.GonderAsync(new IslemOnaylaCommand { OnayBekleyenIslemId = gorunmeyen.Id });
        Assert.Equal((403, ProjeGorunurlukKurali.RetMesaji), (ret.StatusCode, ret.Error!.Message));
        Assert.Equal((1, 1), (hat.KararSayisi, hat.YurutulenKomut));
        Assert.Equal(OnayDurumu.Bekliyor, gorunmeyen.Durum);
    }

    /// <summary>Üretim kaydıyla (<c>AddApplication</c>) kurulan MediatR hattı; altyapı sahte, kapsam kullanıcı 3'ün müdürlüğü.</summary>
    private sealed class Hat : IAsyncDisposable
    {
        public OrtakMemoryUow Uow { get; } = new();
        public ProjeGorunurlukBehaviorTests.SayanExecutor Executor { get; } = new();
        public ServiceProvider Saglayici { get; }
        public int KararSayisi { get; private set; }
        public int YurutulenKomut { get; private set; }
        public bool YurutmeOnayliydi { get; private set; }

        public Hat()
        {
            Uow.Repo<Proje>().Rows.AddRange([
                new() { Id = 10, ProjeTipiId = (int)ProjeTipi.Normal, ProjeMuduruKullaniciId = 3 },
                new() { Id = 11, ProjeTipiId = (int)ProjeTipi.Normal, ProjeMuduruKullaniciId = 5 }
            ]);
            Uow.Repo<Sandik>().Rows.AddRange([new() { Id = 40, ProjeId = 10 }, new() { Id = 41, ProjeId = 11 }]);

            var services = new ServiceCollection().AddApplication();
            services.AddLogging();
            services.AddMemoryCache();
            services.AddSingleton<ICurrentUserService>(new OrtakUser());
            services.AddSingleton<IUnitOfWork>(Uow);
            services.AddSingleton<IReadQueryExecutor>(Executor);
            services.AddSingleton<IRolService>(Proxy<IRolService>((ad, _) => ad == nameof(IRolService.HasUserPermissionAsync)
                ? Task.FromResult(true) : throw new NotSupportedException(ad)));
            services.AddSingleton<IProjeGorunurlukService>(SabitGorunurluk.Mudur(3));
            services.AddSingleton<IDisaAktarimHizSiniri>(Proxy<IDisaAktarimHizSiniri>((_, _) => true));
            services.AddSingleton<ITakipKoduSaglayici>(Proxy<ITakipKoduSaglayici>((_, _) => null));
            services.AddSingleton<ISseNotifier>(Proxy<ISseNotifier>((_, _) => Task.CompletedTask));
            services.AddSingleton<IOnayYetkiService>(Proxy<IOnayYetkiService>((_, _) => Task.FromResult(true)));
            services.AddSingleton<IOnayIslemRepository>(Proxy<IOnayIslemRepository>((ad, args) => ad switch
            {
                nameof(IOnayIslemRepository.GetByIdNoTrackingAsync) =>
                    Task.FromResult(Uow.Repo<OnayBekleyenIslem>().Rows.SingleOrDefault(x => x.Id == (int)args![0]!)),
                nameof(IOnayIslemRepository.OnayKarariniAlVeCalistirmayiBaslatAsync) => Karar((int)args![0]!),
                nameof(IOnayIslemRepository.CalistirmayiTamamlaAsync) => Task.FromResult(true),
                _ => throw new NotSupportedException(ad)
            }));
            // Saklanan komutun gerçek handler'ı yerine sayaç: hattın onu çağırıp çağırmadığı ölçülür.
            services.AddTransient<IRequestHandler<SandikKilidiAcCommand, Result>>(sp =>
                new SayanHandler(this, sp.GetRequiredService<IApprovalExecutionContext>()));
            Saglayici = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        }

        public OnayBekleyenIslem OnayEkle(int id, SandikKilidiAcCommand komut)
        {
            var referans = komut.GetApprovalReference();
            var onay = new OnayBekleyenIslem
            {
                Id = id, ProjeId = referans.ProjeId, ReferansTipi = referans.ReferansTipi, ReferansId = referans.ReferansId,
                IslemKodu = komut.GetApprovalOperationCode(), TalepEdenKullaniciId = 8,
                Durum = OnayDurumu.Bekliyor, CommandType = typeof(SandikKilidiAcCommand).AssemblyQualifiedName!,
                PayloadJson = JsonSerializer.Serialize(komut)
            };
            Uow.Repo<OnayBekleyenIslem>().Rows.Add(onay);
            return onay;
        }

        public async Task<Result> GonderAsync(IslemOnaylaCommand komut)
        {
            using var kapsam = Saglayici.CreateScope();
            return await kapsam.ServiceProvider.GetRequiredService<IMediator>().Send(komut);
        }

        private Task<bool> Karar(int onayId)
        {
            KararSayisi++;
            Uow.Repo<OnayBekleyenIslem>().Rows.Single(x => x.Id == onayId).Durum = OnayDurumu.Onaylandi;
            return Task.FromResult(true);
        }

        public ValueTask DisposeAsync() => Saglayici.DisposeAsync();

        private sealed class SayanHandler(Hat hat, IApprovalExecutionContext yurutme) : IRequestHandler<SandikKilidiAcCommand, Result>
        {
            public Task<Result> Handle(SandikKilidiAcCommand request, CancellationToken cancellationToken)
            {
                hat.YurutulenKomut++;
                hat.YurutmeOnayliydi = yurutme.IsExecutingApprovedCommand;
                return Task.FromResult(Result.Success());
            }
        }
    }

    private static T Proxy<T>(Func<string, object?[]?, object?> invoke) where T : class
    {
        var proxy = DispatchProxy.Create<T, OrtakOnayYurutmeIsKurallariTests.CallbackProxy>();
        ((OrtakOnayYurutmeIsKurallariTests.CallbackProxy)(object)proxy).Callback = invoke;
        return proxy;
    }
}
