using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.AmbalajIslemleri.Commands
{
    public sealed class AmbalajUretimDurumuGuncelleCommandHandler
        : IRequestHandler<AmbalajUretimDurumuGuncelleCommand, Result<AmbalajUretimKaydiDto>>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly ICurrentUserService _currentUserService;
        private readonly IFinansUretimAktarimService _finansService;
        private readonly IRolService _rolService;
        private readonly AmbalajKritikIslemDenetimi _denetim;

        public AmbalajUretimDurumuGuncelleCommandHandler(
            IUnitOfWork unitOfWork,
            ICurrentUserService currentUserService,
            IFinansUretimAktarimService finansService,
            IRolService rolService,
            AmbalajKritikIslemDenetimi denetim)
        {
            _unitOfWork = unitOfWork;
            _currentUserService = currentUserService;
            _finansService = finansService;
            _rolService = rolService;
            _denetim = denetim;
        }

        public Task<Result<AmbalajUretimKaydiDto>> Handle(
            AmbalajUretimDurumuGuncelleCommand request,
            CancellationToken cancellationToken) =>
            _unitOfWork.ExecuteAtomicAsync(async token =>
            {
                var hedefler = _unitOfWork.GetRepository<AmbalajUretimKaydi>().Queryable()
                    .Where(k => k.Id == request.Id).ToList();
                var gereksinim = _denetim.Degerlendir(_denetim.DegisiklikleriHazirla(hedefler,
                    degisiklik => degisiklik with { HedefDurum = request.Durum }));
                var kapi = await _denetim.KapilariDenetleAsync(gereksinim, request.Aciklama, token);
                if (!kapi.IsSuccess)
                    return Result<AmbalajUretimKaydiDto>.Failure(kapi.Error!.Message, kapi.StatusCode);

                var sonuc = await GuncelleAsync(request, token);
                if (sonuc.IsSuccess)
                    await _denetim.KritikIslemiKaydetAsync(
                        gereksinim, hedefler, nameof(AmbalajUretimDurumuGuncelleCommand), request.Aciklama, token);
                return sonuc;
            }, cancellationToken);

        private async Task<Result<AmbalajUretimKaydiDto>> GuncelleAsync(
            AmbalajUretimDurumuGuncelleCommand request,
            CancellationToken cancellationToken)
        {
            var repo = _unitOfWork.GetRepository<AmbalajUretimKaydi>();
            var kayit = await repo.GetByIdAsync(request.Id);
            if (kayit == null)
                return Result<AmbalajUretimKaydiDto>.Failure("Ambalaj üretim kaydı bulunamadı.", 404);
            if (kayit.IptalMi)
                return Result<AmbalajUretimKaydiDto>.Failure("İptal edilmiş kaydın üretim durumu değiştirilemez.", 409);
            if (!await AmbalajYetkilendirmeYardimcisi.KaynakMudahalesineYetkiliMiAsync(
                    kayit, _rolService, _currentUserService, cancellationToken))
                return Result<AmbalajUretimKaydiDto>.Failure(
                    "Kaynak modülden gelen kayda müdahale için Ambalaj Üretim sekmesi yazma yetkisi gereklidir.", 403);

            if (request.Durum != AmbalajUretimDurumu.Planlandi)
            {
                if (!kayit.AmbalajaDahil || !kayit.UretimeAlindi)
                    return Result<AmbalajUretimKaydiDto>.Failure("Yalnız ambalaja dahil edilip üretime alınan kayıt ilerletilebilir.", 409);
                if (!AmbalajUretimYardimcilari.UretimMiktariGecerli(kayit))
                    return Result<AmbalajUretimKaydiDto>.Failure("Ölçüleri ve manuel m³ değeri olmayan kayıt üretime alınamaz.", 409);
            }

            var eski = AmbalajUretimYardimcilari.Snapshot(kayit);
            var ilkTamamlama = kayit.UretimDurumu != AmbalajUretimDurumu.Tamamlandi && request.Durum == AmbalajUretimDurumu.Tamamlandi;
            // A7: Üretimde → Planlandı, proje bazında toplu geri almayla aynı kuralla yapılır (finans kalemi pasifleşir,
            // kaynak kilidi açılır). Tamamlanan kayıt ve PO geçmişli kalem yukarıdaki kapıda 409 aldı.
            var geriAlma = AmbalajUretimGeriAlmaKurali.GeriAlmaMi(kayit, request.Durum);
            if (geriAlma)
            {
                kayit.UretimiPlanaGeriAl();
            }
            else
            {
                kayit.UretimDurumu = request.Durum;
                // Üretime ilerleyen kaydın var olan üretim tarihi korunur; yoksa (ör. plana geri alınıp yeniden üretime
                // giren kayıt) bugün atanır. Üretim tarihi olmayan kayıt finansa aktarıma hazır sayılmadığından tarih
                // atanmasa A7'de pasifleşen finans kalemi yeniden aktifleşmezdi.
                if (request.Durum != AmbalajUretimDurumu.Planlandi)
                    kayit.UretimTarihi ??= TurkeyTime.Now;
                if (request.Durum == AmbalajUretimDurumu.Tamamlandi)
                    kayit.TamamlanmaTarihi ??= TurkeyTime.Now;
                else
                    kayit.TamamlanmaTarihi = null;
            }

            repo.Update(kayit);
            if (ilkTamamlama)
                await AmbalajYasamDongusuYardimcisi.GerceklesmeyiKaydetAsync(_unitOfWork, kayit, _currentUserService.IslemKullaniciId ?? 0);
            await AmbalajUretimYardimcilari.AlanHareketleriniEkleAsync(
                _unitOfWork,
                kayit,
                eski,
                geriAlma ? AmbalajProjeUretimDurumuCommandHandler.GeriAlmaIslemi : "Ambalaj üretim durumu güncellendi",
                _currentUserService.IslemKullaniciId ?? 0,
                request.Aciklama);
            var proje = kayit.ProjeId.HasValue
                ? await _unitOfWork.GetRepository<Proje>().GetByIdAsync(kayit.ProjeId.Value)
                : null;
            await AmbalajFinansSenkronizasyonu.KaydetVeAktarAsync(
                _unitOfWork, _finansService, kayit, proje, cancellationToken);
            var ust = kayit.UstKayitId.HasValue ? await repo.GetByIdAsync(kayit.UstKayitId.Value) : null;
            var dto = AmbalajUretimYardimcilari.DtoOlustur(kayit, proje?.ProjeNo, proje?.Musteri, ust?.SandikNo);
            return Result<AmbalajUretimKaydiDto>.Success(dto);
        }
    }
}
