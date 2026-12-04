using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Queries
{
    /// <summary>
    /// Sandığın kalite onayı geçmişi (C-17): kim, ne zaman onayladı; kim, ne zaman, neden kaldırdı ve kaydın bugünkü durumu.
    /// En yeni önce, en fazla <see cref="SandikKaliteOnayKurali.GecmisEnFazlaKayit"/> kayıt. Yetki: sandığın gerçek proje
    /// tipinin 3K/sandık okuma izni (kalite onayı komutlarının tip izni); <c>sandik-kalite-onayi</c> W gerekmez, çünkü
    /// geçmişi görmek onay vermek ya da kaldırmak değildir. Durum değiştirmez.
    /// </summary>
    public sealed class GetSandikKaliteOnayGecmisiQuery : IRequest<Result<SandikKaliteOnayGecmisiDto>>, ISecuredRequest
    {
        public int SandikId { get; set; }
    }

    public sealed class GetSandikKaliteOnayGecmisiQueryHandler(IUnitOfWork unitOfWork, IReadQueryExecutor readQueries)
        : IRequestHandler<GetSandikKaliteOnayGecmisiQuery, Result<SandikKaliteOnayGecmisiDto>>
    {
        public async Task<Result<SandikKaliteOnayGecmisiDto>> Handle(GetSandikKaliteOnayGecmisiQuery request,
            CancellationToken cancellationToken)
        {
            var sandik = (await readQueries.ToListAsync(readQueries.AsNoTracking(unitOfWork.GetRepository<Sandik>().Queryable())
                    .Where(s => s.Id == request.SandikId)
                    .Select(s => new { s.Id, s.SandikNo, s.DurumId, s.KapanmaTarihi }), cancellationToken))
                .FirstOrDefault();
            if (sandik == null)
                return Result<SandikKaliteOnayGecmisiDto>.Failure("Sandık bulunamadı.", 404);

            var onaylar = readQueries.AsNoTracking(unitOfWork.GetRepository<SandikKaliteOnayi>().Queryable())
                .Where(o => o.SandikId == sandik.Id);
            var kayitlar = await readQueries.ToListAsync(onaylar
                .OrderByDescending(o => o.OnayTarihi)
                .ThenByDescending(o => o.Id)
                .Take(SandikKaliteOnayKurali.GecmisEnFazlaKayit), cancellationToken);
            // Geçerlilik sınırdan bağımsız: sandığın tek açık kaydı (kısmi benzersiz indeks) ayrıca okunur.
            var acikKayitlar = await readQueries.ToListAsync(onaylar.Where(o => o.KaldirmaTarihi == null), cancellationToken);

            // Adlar sandık listesindeki "kalite onaylayan" ile aynı kaynaktan (Kullanicilar.AdSoyad). Kaldıran kimliğinin
            // yabancı anahtarı yoktur; kullanıcı silinmişse ad boş döner.
            var kullaniciIdleri = kayitlar.Select(o => o.OnaylayanKullaniciId)
                .Concat(kayitlar.Where(o => o.KaldiranKullaniciId.HasValue).Select(o => o.KaldiranKullaniciId!.Value))
                .Distinct()
                .ToList();
            var adlar = kullaniciIdleri.Count == 0
                ? new Dictionary<int, string>()
                : (await readQueries.ToListAsync(readQueries.AsNoTracking(unitOfWork.GetRepository<Kullanici>().Queryable())
                        .Where(k => kullaniciIdleri.Contains(k.Id))
                        .Select(k => new { k.Id, k.AdSoyad }), cancellationToken))
                    .ToDictionary(k => k.Id, k => k.AdSoyad);

            return Result<SandikKaliteOnayGecmisiDto>.Success(new SandikKaliteOnayGecmisiDto
            {
                SandikId = sandik.Id,
                SandikNo = sandik.SandikNo,
                GecerliOnayVar = acikKayitlar.Any(o => SandikKaliteOnayKurali.GecerliMi(o, sandik.DurumId, sandik.KapanmaTarihi)),
                Kayitlar = kayitlar.Select(o => new SandikKaliteOnayGecmisKaydiDto
                {
                    Id = o.Id,
                    // Onaylayanın yabancı anahtarı RESTRICT'tir; bulunamaması beklenmez, hareket geçmişi gibi boş yazılır.
                    OnaylayanAdi = adlar.GetValueOrDefault(o.OnaylayanKullaniciId) ?? string.Empty,
                    OnayTarihi = o.OnayTarihi,
                    KapanmaTarihi = o.KapanmaTarihi,
                    DurumId = (int)SandikKaliteOnayKurali.GecmisDurumu(o, sandik.DurumId, sandik.KapanmaTarihi),
                    KaldiranAdi = o.KaldiranKullaniciId is int kaldiran ? adlar.GetValueOrDefault(kaldiran) : null,
                    KaldirmaTarihi = o.KaldirmaTarihi,
                    KaldirmaTuruId = o.KaldirmaTuruId,
                    KaldirmaGerekcesi = o.KaldirmaGerekcesi
                }).ToList()
            });
        }
    }
}
