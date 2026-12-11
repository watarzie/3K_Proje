using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using _3K.Core.Interfaces;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Data.Interceptors;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;
using _3K.Infrastructure.Services.Cekiler;
using _3K.Infrastructure.Services.Etiketler;
using _3K.Infrastructure.Services.Finans;
using _3K.Infrastructure.Services.GridNakliye;
using _3K.Infrastructure.Services.Raporlar;
using _3K.Infrastructure.Services.YuklemePlanlama;

namespace _3K.Infrastructure;

/// <summary>Kalıcılık, dış servis ve arka plan iş kayıtlarını tek yerde toplar.</summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddPersistence(configuration);
        services.AddDomainServices();
        services.AddFinansServices();
        services.AddRaporServices();
        services.AddYuklemePlanlamaServices();
        services.AddGridNakliyeServices();
        services.AddCekiServices();
        services.AddBackgroundJobs();

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddSingleton<ITakipKoduSaglayici, TakipKoduSaglayici>();
        services.AddSingleton<ISseNotifier, SseNotifier>();
        services.AddSingleton(TimeProvider.System);
        services.AddMemoryCache();
        services.AddScoped<ILookupCacheService, LookupCacheService>();

        return services;
    }

    private static void AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<SandikDurumOlayInterceptor>();
        services.AddScoped<SandikKaliteOnayInterceptor>();
        services.AddScoped<GridSevkKaydiInterceptor>();
        services.AddScoped<AuditInterceptor>();
        services.AddScoped<ProjectLockInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) =>
            // Şema EF migration ile değil, scripts/database altındaki PostgreSQL betikleriyle yönetilir.
            options.UseNpgsql(configuration.GetConnectionString("DefaultConnection"))
                   .AddInterceptors(
                       // Olay interceptor'ı önce çalışır: eklediği olay kaydı denetim alanlarını da alır.
                       sp.GetRequiredService<SandikDurumOlayInterceptor>(),
                       // İçeriği değişen sandıkları yakalar; onaylarını commit sonrası ayrı bağlantıda kapatır (iş transaction'ı onay tablosuna dokunmaz).
                       sp.GetRequiredService<SandikKaliteOnayInterceptor>(),
                       // Sevk kaydı ipuçlarını yakalar; kayıtlar commit sonrası ayrı bağlantıda uzlaştırılır.
                       sp.GetRequiredService<GridSevkKaydiInterceptor>(),
                       sp.GetRequiredService<AuditInterceptor>(),
                       sp.GetRequiredService<ProjectLockInterceptor>()));

        services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IReadQueryExecutor, EntityFrameworkReadQueryExecutor>();
        services.AddScoped<IProjeRepository, ProjeRepository>();
        services.AddScoped<IDashboardSandikQueryRepository, DashboardSandikQueryRepository>();
        services.AddScoped<IBildirimRepository, BildirimRepository>();
        services.AddScoped<IOnayIslemRepository, OnayIslemRepository>();
        services.AddScoped<IAmbalajKaynakSenkronizasyonKuyrugu, PostgreSqlAmbalajKaynakSenkronizasyonKuyrugu>();
        services.AddScoped<IDatabaseHealthProbe, DatabaseHealthProbe>();
    }

    private static void AddDomainServices(this IServiceCollection services)
    {
        services.AddScoped<ICekiRevizyonGecmisiService, CekiRevizyonGecmisiService>();
        services.AddScoped<IYedekCekiImportService, YedekCekiImportService>();
        services.AddScoped<ISandikService, SandikService>();
        services.AddScoped<IUrunService, UrunService>();
        services.AddScoped<IStokService, StokService>();
        services.AddScoped<IHareketService, HareketService>();
        services.AddScoped<IGridHareketOkuyucu, GridHareketOkuyucu>();
        services.AddScoped<IUcKHareketOkuyucu, UcKHareketOkuyucu>();
        services.AddScoped<IArsivService, ArsivService>();
        services.AddScoped<IMailService, MailService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IIkiFaktorService, IkiFaktorService>();
        services.AddScoped<IDurumHesaplaService, DurumHesaplaService>();
        services.AddScoped<ILookupService, LookupService>();
        services.AddScoped<IRolService, RolService>();
        services.AddScoped<IAmbalajFormIslemKilidi, AmbalajFormIslemKilidi>();
        services.AddScoped<ISandikKaliteOnayKilidi, SandikKaliteOnayKilidi>();
        services.AddScoped<IGridSandikKapanisKilidi, GridSandikKapanisKilidi>();
        services.AddScoped<IRolAtamaService, RolAtamaService>();
        services.AddScoped<IOnayYetkiService, OnayYetkiService>();
        services.AddScoped<IProjectLockService, ProjectLockService>();
        services.AddScoped<IDashboardStatsProvider, DashboardStatsProvider>();
        services.AddScoped<ISahaTamamlamaService, SahaTamamlamaService>();
        services.AddScoped<ISahaAktarimSilmeKorumaService, SahaAktarimSilmeKorumaService>();
        services.AddScoped<IProjeSilmeService, ProjeSilmeService>();
        services.AddScoped<IBildirimService, BildirimService>();
        services.AddScoped<IAmbalajRaporDosyaService, AmbalajRaporDosyaService>();
    }

    /// <summary>
    /// Finans alan servisleri. Transaction, denetim ve fiyat bileşenleri istek kapsamındadır; aynı
    /// istekteki servisler tek transaction ve tek denetim işlem grubunu paylaşır.
    /// </summary>
    internal static IServiceCollection AddFinansServices(this IServiceCollection services)
    {
        services.AddScoped<FinansIslemYurutucu>();
        services.AddScoped<FinansDenetimKaydi>();
        services.AddScoped<FinansFiyatBelirleyici>();
        services.AddScoped<FinansPoOnayOkuyucu>();
        services.AddScoped<FinansSatirYuvarlamaYurutucu>();

        services.AddScoped<IFinansPanelService, FinansPanelService>();
        services.AddScoped<IFinansIsKaydiService, FinansIsKaydiService>();
        services.AddScoped<IFinansAylikOzetService, FinansAylikOzetService>();
        services.AddScoped<IFinansSiparisFaturaService, FinansSiparisFaturaService>();
        services.AddScoped<IFinansGiderService, FinansGiderService>();
        services.AddScoped<IFinansGiderTanimService, FinansGiderTanimService>();
        services.AddScoped<IFinansUrunService, FinansUrunService>();
        services.AddScoped<IFinansParametreService, FinansParametreService>();
        services.AddScoped<IFinansDuzenliIsService, FinansDuzenliIsService>();
        services.AddScoped<IFinansBelgeService, FinansBelgeService>();
        services.AddScoped<IFinansKaliciSilmeService, FinansKaliciSilmeService>();
        services.AddScoped<IFinansRaporVerisiService, FinansRaporVerisiService>();
        services.AddScoped<IFinansUretimAktarimService, FinansUretimAktarimService>();
        services.AddScoped<IFinansRaporService, FinansRaporService>();
        services.AddScoped<IFinansPoOnayService, FinansPoOnayService>();
        return services;
    }

    /// <summary>
    /// Çeki yükleme, revizyon (ön izleme, onaya sunma, uygulama) ve çeki satırı sorgusu. Revizyon
    /// bileşenleri aynı istek kapsamındaki bağlamı ve transaction'ı paylaşır.
    /// </summary>
    internal static IServiceCollection AddCekiServices(this IServiceCollection services)
    {
        services.AddScoped<CekiRevizyonSorgulari>();
        services.AddScoped<CekiRevizyonOnizleyici>();
        services.AddScoped<CekiRevizyonUygulayici>();
        // Proje müdürü = kullanıcı (Madde 2): çeki yüklemesi adı kullanıcıyla eşler, elle atama yazılışı hatırlar;
        // görünürlük kapsamı istek içinde bir kez okunur (scoped önbellek).
        services.AddScoped<IProjeMuduruService, ProjeMuduruService>();
        // Süreç genelinde tek tarama/uygulama (Y-20): kilit tekil olmalıdır.
        services.AddSingleton<ProjeMuduruGecmisDoldurmaKilidi>();
        services.AddScoped<IProjeMuduruGecmisDoldurmaService, ProjeMuduruGecmisDoldurmaService>();
        services.AddScoped<IProjeGorunurlukService, ProjeGorunurlukService>();
        services.AddScoped<ICekiYuklemeService, CekiYuklemeService>();
        services.AddScoped<ICekiRevizyonService, CekiRevizyonService>();
        services.AddScoped<ICekiSorguService, CekiSorguService>();
        return services;
    }

    /// <summary>Operasyon raporları; her rapor ailesi kendi arayüzünün arkasındadır.</summary>
    private static void AddRaporServices(this IServiceCollection services)
    {
        services.AddScoped<IBarkodUrunAramaService, BarkodUrunAramaService>();
        services.AddScoped<IBarkodEtiketService, BarkodEtiketService>();
        services.AddScoped<ISandikDurumIstatistikService, SandikDurumIstatistikService>();
        services.AddScoped<IGunlukSandikTakibiService, GunlukSandikTakibiService>();
        services.AddScoped<IDepoSandikRaporService, DepoSandikRaporService>();
        services.AddScoped<IEksikUrunlerRaporService, EksikUrunlerRaporService>();
        services.AddScoped<IGerceklesenCekiListesiRaporService, GerceklesenCekiListesiRaporService>();
        services.AddScoped<ISahaSandikRaporService, SahaSandikRaporService>();
        services.AddScoped<ISevkiyatRaporDosyaService, SevkiyatRaporDosyaService>();
        services.AddScoped<IStokRaporService, StokRaporService>();
        services.AddScoped<ITalepFormuRaporService, TalepFormuRaporService>();
        services.AddScoped<IUcKSandikDurumRaporService, UcKSandikDurumRaporService>();
        services.AddScoped<ISandikMalzemeRaporService, SandikMalzemeRaporService>();
    }

    /// <summary>Yükleme Simülasyonu ve Araç Planlama: plan ve ekipman kitaplığı.</summary>
    private static void AddYuklemePlanlamaServices(this IServiceCollection services)
    {
        services.AddScoped<IYuklemePlaniService, YuklemePlaniService>();
        services.AddScoped<IYuklemeOturumuService, YuklemePlaniService>();
        services.AddScoped<IEkipmanKitapligiService, EkipmanKitapligiService>();
        services.AddSingleton<IYuklemePlaniRaporOlusturucu, YuklemePlaniPdfOlusturucu>();
    }

    /// <summary>
    /// Grid Nakliye: araç ve şoför tanımları. Kimlik koruyucu durumsuzdur ve Data Protection sağlayıcısı gibi tek örnektir;
    /// sağlayıcıyı (anahtar halkasını) API katmanı kaydeder.
    /// </summary>
    private static void AddGridNakliyeServices(this IServiceCollection services)
    {
        services.AddSingleton<ISoforKimlikKoruyucu, SoforKimlikKoruyucu>();
        services.AddScoped<IAracService, AracService>();
        services.AddScoped<ISoforService, SoforService>();
        services.AddScoped<IGridSeferService, GridSeferService>();
        services.AddScoped<IGridIrsaliyeKayitService, GridIrsaliyeKayitService>();
        services.AddScoped<IGridSeferRaporService, GridSeferRaporService>();
        services.AddScoped<IGridSeferRaporDosyaService, GridSeferRaporDosyaService>();
        services.AddScoped<IGridSatirSeferOkuyucu, GridSatirSeferOkuyucu>();
        services.AddScoped<IGridSevkKaydiKapatici, GridSevkKaydiKapatici>();
        // Sevk bağlamının durumu ayrı kayıttır: kayıt interceptor'ı DbContext'e bağımlı servisleri almadan okur.
        services.AddScoped<GridSevkBaglamDurumu>();
        services.AddScoped<IGridSevkBaglami, GridSevkBaglami>();
    }

    private static void AddBackgroundJobs(this IServiceCollection services)
    {
        services.AddHostedService<ArsivBackgroundService>();
        services.AddHostedService<CekiRevizyonTalebiTemizlemeBackgroundService>();
        services.AddHostedService<FinansDuzenliIsBackgroundService>();
    }
}
