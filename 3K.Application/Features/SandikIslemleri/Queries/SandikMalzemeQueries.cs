using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Queries
{
    /// <summary>
    /// Sandığın malzeme listesi (C-19). Yetki: <c>sandik-malzeme-kullanimi</c> R ve sandığın gerçek proje tipinin
    /// 3K/sandık okuma izni (kalite onaylayıcı bu iki izinle görür). Durum değiştirmez.
    /// </summary>
    public sealed class GetSandikMalzemeleriQuery : IRequest<Result<SandikMalzemeListesiDto>>, ISecuredRequest
    {
        public int SandikId { get; set; }
    }

    public sealed class GetSandikMalzemeleriQueryHandler(
        IUnitOfWork unitOfWork,
        IReadQueryExecutor readQueries,
        ILookupCacheService lookup)
        : IRequestHandler<GetSandikMalzemeleriQuery, Result<SandikMalzemeListesiDto>>
    {
        public async Task<Result<SandikMalzemeListesiDto>> Handle(GetSandikMalzemeleriQuery request, CancellationToken cancellationToken)
        {
            var sandik = (await unitOfWork.GetRepository<Sandik>().FindAsync(s => s.Id == request.SandikId)).FirstOrDefault();
            if (sandik == null)
                return Result<SandikMalzemeListesiDto>.Failure("Sandık bulunamadı.", 404);
            var onayli = await SandikMalzemeListesi.GecerliKaliteOnayiVarMiAsync(unitOfWork, sandik);
            // Kaydetmeyle aynı denetim: ekrandaki "düzenlenebilir" kaydetmenin reddedeceği durumda yanlış umut vermez.
            var neden = await SandikMalzemeListesi.DuzenlemeHatasiAsync(unitOfWork, readQueries, sandik, onayli, cancellationToken);
            var satirlar = await unitOfWork.GetRepository<SandikMalzemeKullanimi>().FindAsync(m => m.SandikId == sandik.Id);
            return Result<SandikMalzemeListesiDto>.Success(SandikMalzemeListesi.Dto(sandik, onayli, neden, satirlar, lookup));
        }
    }

    /// <summary>
    /// Malzeme adı önerisi (yazım birliği için): daha önce girilmiş adlar, aynı malzemenin yazımları tek öneri (en sık
    /// yazımı; <see cref="SandikMalzemeKurali.OneriAdlari"/>), en sık kullanılan önce, en fazla 20. Arama metni verilirse
    /// adın içinde geçenler (büyük/küçük harf duyarsız; veritabanı <c>upper()</c>'ı, Türkçe İ/ı ayrımı yereline bağlıdır). Yalnız malzeme girenlerin işidir
    /// (<c>sandik-malzeme-kullanimi</c> W). Adlar yalnız kullanıcının malzemesini görebildiği proje tiplerinin
    /// sandıklarından gelir (tipin 3K/sandık okuma izni, <see cref="ProjectMenuOperation.CrateMaterialUsage"/>): görme
    /// izni olmayan tipteki projelerin verisi öneriden sızmaz. Durum değiştirmez.
    /// </summary>
    public sealed class GetSandikMalzemeAdlariQuery : IRequest<Result<List<string>>>, ISecuredRequest, IRequiresMenuPermission
    {
        public string? Arama { get; set; }

        public string RequiredMenuKod => YetkiKodlari.Sandik.MalzemeKullanimi;
        public YetkiTipi RequiredYetkiTipi => YetkiTipi.W;
    }

    public sealed class GetSandikMalzemeAdlariQueryHandler(
        IUnitOfWork unitOfWork,
        IReadQueryExecutor readQueries,
        IRolService rolService,
        ICurrentUserService currentUser)
        : IRequestHandler<GetSandikMalzemeAdlariQuery, Result<List<string>>>
    {
        public async Task<Result<List<string>>> Handle(GetSandikMalzemeAdlariQuery request, CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId)
                return Result<List<string>>.Failure("Kullanıcı bilgisi alınamadı.", 401);

            var izin = new MenuIzinDegerlendirici(rolService, kullaniciId);
            var tipler = new List<int>();
            foreach (var tip in Enum.GetValues<ProjeTipi>().Select(t => (int)t))
            {
                if (await izin.SaglarMiAsync(
                        RequestMenuPermissionResolver.ProjectPolicy(tip, ProjectMenuOperation.CrateMaterialUsage, YetkiTipi.R),
                        cancellationToken))
                    tipler.Add(tip);
            }
            if (tipler.Count == 0)
                return Result<List<string>>.Success([]);

            var sorgu = unitOfWork.GetRepository<SandikMalzemeKullanimi>().Queryable()
                .Where(m => tipler.Contains(m.Sandik.Proje.ProjeTipiId));
            // Genel aramayla aynı büyük harf karşılaştırması (sunucuda, dizinsiz içinde-geçer araması; liste kısa tutulur).
            if (SandikMalzemeKurali.Normalize(request.Arama) is { } arama)
            {
                var buyuk = arama.ToUpperInvariant();
                sorgu = sorgu.Where(m => m.MalzemeAdi.ToUpper().Contains(buyuk));
            }

            // Veritabanı tam yazıma göre sayar (en sık yazımlar, sınırlı); Türkçe büyük harf anahtarıyla birleştirme bellekte,
            // Core kuralındadır: sunucunun upper()'ı yerele bağlıdır, "çivi" ile "ÇİVİ"yi her yerelde eşlemez.
            var yazimlar = await readQueries.ToListAsync(readQueries.AsNoTracking(sorgu)
                .GroupBy(m => m.MalzemeAdi)
                .Select(g => new { Ad = g.Key, Sayi = g.Count() })
                .OrderByDescending(x => x.Sayi)
                .ThenBy(x => x.Ad)
                .Take(SandikMalzemeKurali.OneriAdayEnFazla), cancellationToken);
            return Result<List<string>>.Success([.. SandikMalzemeKurali.OneriAdlari(
                yazimlar.Select(y => new SandikMalzemeAdSayisi(y.Ad, y.Sayi)))]);
        }
    }
}
