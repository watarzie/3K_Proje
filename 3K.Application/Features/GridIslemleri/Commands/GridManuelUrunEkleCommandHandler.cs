using MediatR;
using _3K.Core.Enums;
using _3K.Application.Common;
using _3K.Core.Entities;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.GridIslemleri.Commands
{
    public class GridManuelUrunEkleCommandHandler : IRequestHandler<GridManuelUrunEkleCommand, Result>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IHareketService _hareketService;
        private readonly ICurrentUserService _currentUserService;

        public GridManuelUrunEkleCommandHandler(IUnitOfWork unitOfWork, IHareketService hareketService, ICurrentUserService currentUserService)
        {
            _unitOfWork = unitOfWork;
            _hareketService = hareketService;
            _currentUserService = currentUserService;
        }

        public async Task<Result> Handle(GridManuelUrunEkleCommand request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.SandikNo))
                return Result.Failure("Sandık numarası zorunludur.", 400);

            var cekiRepo = _unitOfWork.GetRepository<Ceki>();
            var cekiSatiriRepo = _unitOfWork.GetRepository<CekiSatiri>();
            var sandikRepo = _unitOfWork.GetRepository<Sandik>();
            var sandikIcerikRepo = _unitOfWork.GetRepository<SandikIcerik>();

            var sonCeki = (await cekiRepo.FindAsync(c => c.ProjeId == request.ProjeId))
                          .OrderByDescending(c => c.YuklemeTarihi)
                          .FirstOrDefault();
            
            if (sonCeki == null) return Result.Failure("Projeye ait çeki bulunamadı.", 404);

            // Sandık kontrolü veya oluşturma
            var sandik = (await sandikRepo.FindAsync(s => s.ProjeId == request.ProjeId && s.SandikNo == request.SandikNo)).FirstOrDefault();
            if (sandik != null && SandikSevkKilidiHelper.SandikKilitliMi(sandik))
                return Result.Failure("Bu sandık sevk edildiği için Grid manuel ürün ekleyemez.");
            // Grid manuel ürünü 3K'da bekler; sevkli sandığa unutulan ürün 3K'sı tamamlanmış olarak Sandık Yönetimi'nden eklenir.
            if (sandik?.DurumId == (int)SandikDurum.Sevkedildi)
                return Result.Failure(
                    "Sevk sonrası düzeltmedeki sandığa unutulan ürün Sandık Yönetimi'nden eklenir; Grid manuel ürün ekleme sevk öncesi içindir.",
                    409);

            if (sandik == null)
            {
                sandik = new Sandik
                {
                    ProjeId = request.ProjeId,
                    SandikNo = request.SandikNo,
                    Ad = request.SandikIsmi,
                    TipId = 1, // Standart Sandık (opsiyonel, 3K'da da genelde 1)
                    DurumId = (int)SandikDurum.Hazirlaniyor,
                    DepoLokasyonId = (int)DepoLokasyon.Belirsiz
                };
                await sandikRepo.AddAsync(sandik);
                await _unitOfWork.SaveChangesAsync(); // Sandik.Id'yi almak için
            }

            var yeniUrun = new CekiSatiri
            {
                CekiId = sonCeki.Id,
                SiraNo = 9999, // Manuel eklenen
                BarkodNo = request.BarkodNo ?? string.Empty,
                Aciklama = request.Aciklama,
                IstenenAdet = request.IstenenAdet,
                BirimId = request.BirimId ?? (int)Birim.Adet,
                CekideGecenSandikNo = request.SandikNo,
                FiiliSandikNo = request.SandikNo,
                DurumId = (int)UrunDurum.Bekliyor,
                IsManuelEklenen = true,
                EklemeNedeni = request.EklemeNedeni,
                // Grid tarafından eklendiğinde doğrudan "Tam Geldi" yapılıp sevk edilmesi bekleniyor
                GridDurumuId = (int)GridDurum.TamGeldi,
                GridGelenAdet = request.IstenenAdet,
                GridSevkDurumuId = 3, // Sevk Edilmedi
                UcKDurumuId = (int)UcKDurum.Bekliyor,
                SurecDurumId = (int)SurecDurum.Tamamlandi
            };

            await cekiSatiriRepo.AddAsync(yeniUrun);
            await _unitOfWork.SaveChangesAsync();

            // Ürün sandığa tahsis edilir ama konmaz: Grid sevk edince 3K teslim alır ve ürün o zaman sandığa girer.
            // (3K'nın kendi manuel ürün eklemesi ürünü teslim alınmış olarak doğrudan sandığa koyar; o ayrı akıştır.)
            await sandikIcerikRepo.AddAsync(new SandikIcerik
            {
                SandikId = sandik.Id,
                CekiSatiriId = yeniUrun.Id,
                TahsisMiktari = request.IstenenAdet,
                KonulanAdet = 0,
                EksikAdet = request.IstenenAdet
            });
            await _unitOfWork.SaveChangesAsync();

            await _hareketService.HareketKaydetAsync(new HareketGecmisi
            {
                ProjeId = request.ProjeId,
                ReferansTipi = GridHareketSabitleri.CekiSatiriReferansi,
                ReferansId = yeniUrun.Id.ToString(),
                Islem = GridHareketSabitleri.ManuelUrunIslemi,
                IslemTipiId = (int)IslemTipi.ManuelUrunEklendi,
                KullaniciId = _currentUserService.UserId ?? 0,
                Aciklama = $"Neden: {request.EklemeNedeni}, Miktar: {request.IstenenAdet} {((Birim?)request.BirimId)?.ToString()}, Sandık: {request.SandikNo}" +
                           GridMalKabulAciklamaKurali.GelenEki(request.IstenenAdet)
            });

            return Result.Success();
        }
    }
}
