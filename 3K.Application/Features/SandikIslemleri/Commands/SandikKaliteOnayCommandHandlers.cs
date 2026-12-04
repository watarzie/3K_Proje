using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Core.Common;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Commands
{
    /// <summary>
    /// Tekil kalite onayı: yalnız Kapandı sandık; geçerli onay varsa yeni kayıt yazılmaz. Transaction'da önce sandık kilidi
    /// (<see cref="ISandikKaliteOnayKilidi"/>) alınır, onay anı kilitten sonra alınır: içerik değişikliğinin commit sonrası
    /// uzlaştırması bu onayı ya bekleyip görür ya da onay onun kesiminden sonraya düşer.
    /// </summary>
    public sealed class SandikKaliteOnaylaCommandHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        ISandikKaliteOnayKilidi? kilit = null) : IRequestHandler<SandikKaliteOnaylaCommand, Result<SandikKaliteOnaySonucDto>>
    {
        public async Task<Result<SandikKaliteOnaySonucDto>> Handle(
            SandikKaliteOnaylaCommand request, CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId || kullaniciId <= 0)
                return Result<SandikKaliteOnaySonucDto>.Failure("Oturum açmanız gerekiyor.", 401);

            try
            {
                return await unitOfWork.ExecuteAtomicAsync(async ct =>
                {
                    if (kilit != null)
                        await kilit.KilitleAsync([request.SandikId], ct);
                    var sandik = await unitOfWork.GetRepository<Sandik>().GetByIdAsync(request.SandikId);
                    if (sandik == null)
                        return Result<SandikKaliteOnaySonucDto>.Failure("Sandık bulunamadı.", 404);
                    if (SandikKaliteOnayKurali.VerilebilirlikHatasi(sandik.DurumId) is { } hata)
                        return Result<SandikKaliteOnaySonucDto>.Failure(hata);

                    var sonuc = await new SandikKaliteOnayIslemi(unitOfWork)
                        .OnaylaAsync([sandik], kullaniciId, toplu: false, ct);
                    return Result<SandikKaliteOnaySonucDto>.Success(sonuc);
                }, cancellationToken);
            }
            catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == SandikKaliteOnayIslemi.AktifOnayIndeksi)
            {
                return Result<SandikKaliteOnaySonucDto>.Failure(SandikKaliteOnayKurali.EszamanliOnayMesaji, 409);
            }
            catch (ConcurrencyConflictException)
            {
                // Serileştirme hatası eşzamanlı onaydan da, aynı sandığın malzeme listesinin (C-19) değişmesinden de
                // gelebilir; PostgreSQL hangisi olduğunu söylemez, mesaj ikisini de kapsar.
                return Result<SandikKaliteOnaySonucDto>.Failure(SandikKaliteOnayKurali.EszamanliDegisiklikMesaji, 409);
            }
        }
    }

    /// <summary>
    /// Toplu kalite onayı: bütün sandıklar projede olmalı ve Kapandı olmalı; biri değilse hiçbiri onaylanmaz (400, issues =
    /// kapalı olmayan sandık numaraları, doğal sırayla). Onaylama ve hareket kaydı tek transaction'dadır. Sandık kilitleri
    /// kimlik sırasıyla, onay anından önce alınır (tekil onayla aynı gerekçe).
    /// </summary>
    public sealed class TopluSandikKaliteOnaylaCommandHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        ISandikKaliteOnayKilidi? kilit = null) : IRequestHandler<TopluSandikKaliteOnaylaCommand, Result<SandikKaliteOnaySonucDto>>
    {
        public async Task<Result<SandikKaliteOnaySonucDto>> Handle(
            TopluSandikKaliteOnaylaCommand request, CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId || kullaniciId <= 0)
                return Result<SandikKaliteOnaySonucDto>.Failure("Oturum açmanız gerekiyor.", 401);

            try
            {
                return await unitOfWork.ExecuteAtomicAsync(async ct =>
                {
                    var idler = request.SandikIds.Distinct().ToList();
                    if (kilit != null)
                        await kilit.KilitleAsync(idler, ct);
                    var sandiklar = (await unitOfWork.GetRepository<Sandik>().FindAsync(s => idler.Contains(s.Id)))
                        .OrderBy(s => s.SandikNo, SandikNumarasiComparer.Instance)
                        .ToList();
                    if (sandiklar.Count != idler.Count || sandiklar.Any(s => s.ProjeId != request.ProjeId))
                        return Result<SandikKaliteOnaySonucDto>.Failure("Sandık bulunamadı.", 404);

                    var kapaliOlmayanlar = sandiklar
                        .Where(s => SandikKaliteOnayKurali.VerilebilirlikHatasi(s.DurumId) != null)
                        .Select(s => s.SandikNo)
                        .ToList();
                    if (kapaliOlmayanlar.Count > 0)
                    {
                        return Result<SandikKaliteOnaySonucDto>.Failure(
                            $"{SandikKaliteOnayKurali.YalnizKapaliMesaji} Seçimdeki {kapaliOlmayanlar.Count} sandık kapalı değil; hiçbir sandık onaylanmadı.",
                            400,
                            kapaliOlmayanlar);
                    }

                    var sonuc = await new SandikKaliteOnayIslemi(unitOfWork)
                        .OnaylaAsync(sandiklar, kullaniciId, toplu: true, ct);
                    return Result<SandikKaliteOnaySonucDto>.Success(sonuc);
                }, cancellationToken);
            }
            catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == SandikKaliteOnayIslemi.AktifOnayIndeksi)
            {
                return Result<SandikKaliteOnaySonucDto>.Failure(SandikKaliteOnayKurali.EszamanliOnayMesaji, 409);
            }
            catch (ConcurrencyConflictException)
            {
                // Serileştirme hatası eşzamanlı onaydan da, aynı sandığın malzeme listesinin (C-19) değişmesinden de
                // gelebilir; PostgreSQL hangisi olduğunu söylemez, mesaj ikisini de kapsar.
                return Result<SandikKaliteOnaySonucDto>.Failure(SandikKaliteOnayKurali.EszamanliDegisiklikMesaji, 409);
            }
        }
    }

    /// <summary>
    /// Elle kaldırma: gerekçe zorunlu; yalnız geçerli onay kaldırılır, kayıt silinmez. Onay yazan diğer komutlarla aynı
    /// sandık kilidini alır (tutarlılık; kapatmalar sıraya girer).
    /// </summary>
    public sealed class SandikKaliteOnayiKaldirCommandHandler(
        IUnitOfWork unitOfWork,
        IHareketService hareketService,
        ICurrentUserService currentUser,
        ISandikKaliteOnayKilidi? kilit = null) : IRequestHandler<SandikKaliteOnayiKaldirCommand, Result>
    {
        public async Task<Result> Handle(SandikKaliteOnayiKaldirCommand request, CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId || kullaniciId <= 0)
                return Result.Failure("Oturum açmanız gerekiyor.", 401);

            return await unitOfWork.ExecuteAtomicAsync(async ct =>
            {
                if (kilit != null)
                    await kilit.KilitleAsync([request.SandikId], ct);
                var sandik = await unitOfWork.GetRepository<Sandik>().GetByIdAsync(request.SandikId);
                if (sandik == null)
                    return Result.Failure("Sandık bulunamadı.", 404);
                if (SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(request.Gerekce) is { } hata)
                    return Result.Failure(hata);

                var repo = unitOfWork.GetRepository<SandikKaliteOnayi>();
                var onay = (await repo.FindAsync(o => o.SandikId == sandik.Id && o.KaldirmaTarihi == null))
                    .FirstOrDefault(o => SandikKaliteOnayKurali.GecerliMi(o, sandik));
                if (onay == null)
                    return Result.Failure(SandikKaliteOnayKurali.GecerliOnayYokMesaji);

                var gerekce = SandikKaliteOnayKurali.GerekceNormalize(request.Gerekce);
                SandikKaliteOnayKurali.Kapat(onay, SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, kullaniciId, TurkeyTime.Now, gerekce);
                repo.Update(onay);
                await unitOfWork.SaveChangesAsync(ct);

                await hareketService.HareketKaydetAsync(new HareketGecmisi
                {
                    ProjeId = sandik.ProjeId,
                    KullaniciId = kullaniciId,
                    ReferansTipi = "Sandik",
                    ReferansId = sandik.Id.ToString(),
                    ReferansMetni = $"No: {sandik.SandikNo}",
                    Islem = "Sandık Kalite Onayı Kaldırıldı",
                    Aciklama = $"Sandık {sandik.SandikNo} kalite onayı kaldırıldı. Gerekçe: {gerekce}"
                });
                return Result.Success();
            }, cancellationToken);
        }
    }
}
