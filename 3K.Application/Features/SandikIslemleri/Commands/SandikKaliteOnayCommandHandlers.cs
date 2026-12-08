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
    /// Tekil kalite onayı ve "Onayı tamamla": yalnız Kapandı, kilitsiz (sahaya aktarılmamış, saha üzerinden sevk edilmemiş;
    /// <see cref="SandikKaliteOnayKurali.SahaKilidiHatasi"/>) ve geçerli Uygun değil maddesi olmayan sandık (C-21); geçerli onay varsa yeni kayıt yazılmaz. Transaction'da önce sandık kilidi
    /// (<see cref="ISandikKaliteOnayKilidi"/>) alınır, onay anı kilitten sonra alınır: içerik değişikliğinin commit sonrası
    /// uzlaştırması bu onayı ya bekleyip görür ya da onay onun kesiminden sonraya düşer.
    /// </summary>
    public sealed class SandikKaliteOnaylaCommandHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        ISahaTamamlamaService sahaTamamlama,
        ISandikKaliteOnayKilidi? kilit = null) : IRequestHandler<SandikKaliteOnaylaCommand, Result<SandikKaliteOnaySonucDto>>
    {
        public Task<Result<SandikKaliteOnaySonucDto>> Handle(
            SandikKaliteOnaylaCommand request, CancellationToken cancellationToken) =>
            YurutAsync(request.SandikId, kapi: null, cancellationToken);

        /// <summary>
        /// Tekil onayın paylaşılan akışı: 3K ucu kapısız, Grid ucu (C-23) "Grid kapattı" kapısıyla çağırır. Kapı kilitten ve
        /// sandık yüklendikten sonra, onay kurallarından önce çalışır.
        /// </summary>
        internal async Task<Result<SandikKaliteOnaySonucDto>> YurutAsync(
            int sandikId, SandikKaliteKapisi? kapi, CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId || kullaniciId <= 0)
                return Result<SandikKaliteOnaySonucDto>.Failure("Oturum açmanız gerekiyor.", 401);

            try
            {
                return await unitOfWork.ExecuteAtomicAsync(async ct =>
                {
                    if (kilit != null)
                        await kilit.KilitleAsync([sandikId], ct);
                    var sandik = await unitOfWork.GetRepository<Sandik>().GetByIdAsync(sandikId);
                    if (sandik == null)
                        return Result<SandikKaliteOnaySonucDto>.Failure("Sandık bulunamadı.", 404);
                    if (kapi != null && await kapi(sandik, ct) is { } kapiHatasi)
                        return Result<SandikKaliteOnaySonucDto>.Failure(kapiHatasi.Message, kapiHatasi.Code);
                    if (SandikKaliteOnayKurali.VerilebilirlikHatasi(sandik.DurumId) is { } hata)
                        return Result<SandikKaliteOnaySonucDto>.Failure(hata);
                    if ((await SandikKaliteSahaKilidi.HatalarAsync(sahaTamamlama, [sandik], ct)).TryGetValue(sandik.Id, out var kilitHatasi))
                        return Result<SandikKaliteOnaySonucDto>.Failure(kilitHatasi);
                    // Uygun değil madde onayla Uygun'a çevrilmez (C-21): önce madde düzeltilir.
                    if ((await new SandikKaliteMaddeIslemi(unitOfWork).UygunsuzSandikIdleriAsync([sandik])).Count > 0)
                        return Result<SandikKaliteOnaySonucDto>.Failure(SandikKaliteDurumuKurali.OnayEngeliMesaji);

                    var sonuc = await new SandikKaliteOnayIslemi(unitOfWork)
                        .OnaylaAsync([sandik], kullaniciId, toplu: false, ct);
                    return Result<SandikKaliteOnaySonucDto>.Success(sonuc);
                }, cancellationToken);
            }
            catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == SandikKaliteOnayIslemi.AktifOnayIndeksi)
            {
                return Result<SandikKaliteOnaySonucDto>.Failure(SandikKaliteOnayKurali.EszamanliOnayMesaji, 409);
            }
            catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == SandikKaliteMaddeIslemi.AktifMaddeIndeksi)
            {
                // Eksik madde işaretlenirken aynı maddeyi başka bir kullanıcı işaretledi (C-20).
                return Result<SandikKaliteOnaySonucDto>.Failure(SandikKaliteMaddeKurali.EszamanliDegisiklikMesaji, 409);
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
    /// Toplu kalite onayı: bütün sandıklar projede olmalı, Kapandı, kilitsiz ve Uygun değil maddesiz olmalı; biri değilse hiçbiri onaylanmaz (400,
    /// issues = kapalı olmayan, kilitli ya da uygunsuz maddeli sandık numaraları, doğal sırayla). Onaylama ve hareket kaydı tek transaction'dadır. Sandık kilitleri
    /// kimlik sırasıyla, onay anından önce alınır (tekil onayla aynı gerekçe).
    /// </summary>
    public sealed class TopluSandikKaliteOnaylaCommandHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        ISahaTamamlamaService sahaTamamlama,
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

                    // Sahaya aktarılmış ya da saha üzerinden sevk edilmiş sandık (3K listesindeki kilit) onaylanmaz.
                    var kilitHatalari = await SandikKaliteSahaKilidi.HatalarAsync(sahaTamamlama, sandiklar, ct);
                    if (kilitHatalari.Count > 0)
                    {
                        return Result<SandikKaliteOnaySonucDto>.Failure(
                            $"Seçimdeki {kilitHatalari.Count} sandık sahaya aktarılmış ya da saha üzerinden sevk edilmiş; hiçbir sandık onaylanmadı.",
                            400,
                            sandiklar.Where(s => kilitHatalari.ContainsKey(s.Id)).Select(s => s.SandikNo).ToList());
                    }

                    // Uygun değil maddesi olan sandık varsa hiçbiri onaylanmaz (C-21); numaralar doğal sırayla.
                    var uygunsuzlar = await new SandikKaliteMaddeIslemi(unitOfWork).UygunsuzSandikIdleriAsync(sandiklar);
                    if (uygunsuzlar.Count > 0)
                    {
                        return Result<SandikKaliteOnaySonucDto>.Failure(
                            SandikKaliteDurumuKurali.TopluOnayEngeliMesaji(uygunsuzlar.Count),
                            400,
                            sandiklar.Where(s => uygunsuzlar.Contains(s.Id)).Select(s => s.SandikNo).ToList());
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
            catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == SandikKaliteMaddeIslemi.AktifMaddeIndeksi)
            {
                // Eksik madde işaretlenirken aynı maddeyi başka bir kullanıcı işaretledi (C-20).
                return Result<SandikKaliteOnaySonucDto>.Failure(SandikKaliteMaddeKurali.EszamanliDegisiklikMesaji, 409);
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
    /// Elle kaldırma: gerekçe zorunlu; yalnız geçerli onay kaldırılır, kayıt silinmez. Sandığın geçerli kontrol maddeleri
    /// (C-20) de aynı gerekçeyle kapanır. Onay yazan diğer komutlarla aynı sandık kilidini alır (tutarlılık; kapatmalar
    /// sıraya girer).
    /// </summary>
    public sealed class SandikKaliteOnayiKaldirCommandHandler(
        IUnitOfWork unitOfWork,
        IHareketService hareketService,
        ICurrentUserService currentUser,
        ISandikKaliteOnayKilidi? kilit = null) : IRequestHandler<SandikKaliteOnayiKaldirCommand, Result>
    {
        public Task<Result> Handle(SandikKaliteOnayiKaldirCommand request, CancellationToken cancellationToken) =>
            YurutAsync(request.SandikId, request.Gerekce, kapi: null, cancellationToken);

        /// <summary>
        /// Elle kaldırmanın paylaşılan akışı: 3K ucu kapısız, Grid ucu (C-23) "Grid kapattı" kapısıyla çağırır. Kapı kilitten ve
        /// sandık yüklendikten sonra, gerekçe ve onay denetiminden önce çalışır.
        /// </summary>
        internal async Task<Result> YurutAsync(int sandikId, string? gerekceMetni, SandikKaliteKapisi? kapi,
            CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId || kullaniciId <= 0)
                return Result.Failure("Oturum açmanız gerekiyor.", 401);

            return await unitOfWork.ExecuteAtomicAsync(async ct =>
            {
                if (kilit != null)
                    await kilit.KilitleAsync([sandikId], ct);
                var sandik = await unitOfWork.GetRepository<Sandik>().GetByIdAsync(sandikId);
                if (sandik == null)
                    return Result.Failure("Sandık bulunamadı.", 404);
                if (kapi != null && await kapi(sandik, ct) is { } kapiHatasi)
                    return Result.Failure(kapiHatasi.Message, kapiHatasi.Code);
                if (SandikKaliteOnayKurali.KaldirmaGerekcesiHatasi(gerekceMetni) is { } hata)
                    return Result.Failure(hata);

                var repo = unitOfWork.GetRepository<SandikKaliteOnayi>();
                var onay = (await repo.FindAsync(o => o.SandikId == sandik.Id && o.KaldirmaTarihi == null))
                    .FirstOrDefault(o => SandikKaliteOnayKurali.GecerliMi(o, sandik));
                if (onay == null)
                    return Result.Failure(SandikKaliteOnayKurali.GecerliOnayYokMesaji);

                var gerekce = SandikKaliteOnayKurali.GerekceNormalize(gerekceMetni);
                var simdi = TurkeyTime.Now;
                SandikKaliteOnayKurali.Kapat(onay, SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, kullaniciId, simdi, gerekce);
                repo.Update(onay);
                // Onay bütün aktif kontrol maddelerinin işaretli olmasıdır (C-20): onay kalkınca geçerli maddeler de aynı gerekçeyle kapanır.
                await new SandikKaliteMaddeIslemi(unitOfWork).GecerlileriKapatAsync(
                    [sandik], SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, kullaniciId, simdi, gerekce);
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
