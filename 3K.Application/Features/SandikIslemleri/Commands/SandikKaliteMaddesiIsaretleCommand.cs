using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Exceptions;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Commands
{
    /// <summary>
    /// Sandığın bir kalite kontrol maddesini işaretler ya da işaretini kaldırır (C-20). Bütün aktif maddeler işaretlenince
    /// sandık Kapandı ise kalite onayı (C-17) yazılır; onaylı sandıkta işaret kaldırmak onayı kaldırmaktır ve gerekçe ister.
    /// Bilgi amaçlıdır, onay kuyruğuna alınmaz. Yanıt sandığın güncel kontrol listesidir.
    /// Yetki: <c>sandik-kalite-onayi</c> W ve sandığın gerçek proje tipinin 3K/sandık okuma izni (kalite onayı komutlarıyla aynı).
    /// </summary>
    public sealed class SandikKaliteMaddesiIsaretleCommand : IRequest<Result<SandikKaliteKontrolDto>>, ISecuredRequest
    {
        public int SandikId { get; set; }
        /// <summary>Aktif madde tanımının kimliği (<c>KaliteKontrolMaddeTanimlari</c>).</summary>
        public int MaddeTanimId { get; set; }
        /// <summary>true işaretler, false işareti kaldırır.</summary>
        public bool Isaretli { get; set; }
        /// <summary>İşaret kaldırmada gerekçe; sandığın geçerli kalite onayı varsa zorunludur.</summary>
        public string? Gerekce { get; set; }
    }

    /// <summary>
    /// İşaretleme tek transaction'dadır: önce kalite onayı sandık kilidi (<see cref="ISandikKaliteOnayKilidi"/>) alınır,
    /// işaret anı kilitten sonra alınır (onay komutlarıyla aynı gerekçe: içerik değişikliğinin commit sonrası uzlaştırması
    /// bu işareti ya bekleyip görür ya da işaret onun kesiminden sonraya düşer).
    /// <list type="bullet">
    /// <item>Madde tanımı yoksa 404; listeden kaldırılmış (pasif) tanım işaretlenemez ve işareti buradan kaldırılamaz (400;
    /// pasif tanımın işareti sayılmaz).</item>
    /// <item>İşaretleme: madde zaten geçerli işaretliyse madde yazılmaz. Sevk edilmiş sandığa yeni işaret konmaz; son eksik
    /// aktif maddeyi tamamlayacak işaret sandık Kapandı değilse reddedilir; sahaya aktarılmış ya da saha üzerinden sevk
    /// edilmiş sandık kilitlidir (<see cref="SandikKaliteOnayKurali.SahaKilidiHatasi"/>; hepsi 400, hiçbir şey yazılmaz).
    /// Bayat açık kayıt "geçersizleşti" ile kapatılıp önce kaydedilir (kısmi benzersiz indeks). İşaretten sonra (ya da madde
    /// zaten geçerliyken) bütün aktif maddeler geçerli, sandık Kapandı ve kilitsizse, geçerli onay yoksa
    /// <see cref="SandikKaliteOnayIslemi"/> onayı yazar: N/N onaysız kalmışsa (ör. bir madde pasifleşince ya da eski veride)
    /// işaret onu onarır. Geçerli onay varken yeni eklenen maddenin işareti onayı değiştirmez.</item>
    /// <item>Kaldırma: geçerli işaret yoksa hiçbir şey yazılmaz. Geçerli onay varsa gerekçe zorunludur; madde ve onay elle
    /// kaldırıldı türüyle kapanır. Sevk edilmiş sandıkta da çalışır.</item>
    /// </list>
    /// </summary>
    public sealed class SandikKaliteMaddesiIsaretleCommandHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        IReadQueryExecutor readQueries,
        ISahaTamamlamaService sahaTamamlama,
        ISandikKaliteOnayKilidi? kilit = null) : IRequestHandler<SandikKaliteMaddesiIsaretleCommand, Result<SandikKaliteKontrolDto>>
    {
        public async Task<Result<SandikKaliteKontrolDto>> Handle(
            SandikKaliteMaddesiIsaretleCommand request, CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId || kullaniciId <= 0)
                return Result<SandikKaliteKontrolDto>.Failure("Oturum açmanız gerekiyor.", 401);

            try
            {
                return await unitOfWork.ExecuteAtomicAsync(async ct =>
                {
                    if (kilit != null)
                        await kilit.KilitleAsync([request.SandikId], ct);
                    var sandik = await unitOfWork.GetRepository<Sandik>().GetByIdAsync(request.SandikId);
                    if (sandik == null)
                        return Result<SandikKaliteKontrolDto>.Failure("Sandık bulunamadı.", 404);
                    var tanim = (await unitOfWork.GetRepository<KaliteKontrolMaddeTanimi>()
                        .FindAsync(t => t.Id == request.MaddeTanimId)).FirstOrDefault();
                    if (tanim == null)
                        return Result<SandikKaliteKontrolDto>.Failure(SandikKaliteMaddeKurali.MaddeBulunamadiMesaji, 404);
                    if (!tanim.AktifMi)
                        return Result<SandikKaliteKontrolDto>.Failure(SandikKaliteMaddeKurali.PasifMaddeMesaji);

                    var hata = request.Isaretli
                        ? await IsaretleAsync(sandik, tanim, kullaniciId, ct)
                        : await KaldirAsync(sandik, tanim, request.Gerekce, kullaniciId, ct);
                    if (hata != null)
                        return Result<SandikKaliteKontrolDto>.Failure(hata);

                    return Result<SandikKaliteKontrolDto>.Success(await SandikKaliteKontrolOkuyucu.OkuAsync(
                        unitOfWork, readQueries, sandik.Id, sandik.SandikNo, sandik.DurumId, sandik.KapanmaTarihi, ct));
                }, cancellationToken);
            }
            catch (UniqueConstraintViolationException ex) when (
                ex.ConstraintName is SandikKaliteMaddeIslemi.AktifMaddeIndeksi or SandikKaliteOnayIslemi.AktifOnayIndeksi)
            {
                return Result<SandikKaliteKontrolDto>.Failure(SandikKaliteMaddeKurali.EszamanliDegisiklikMesaji, 409);
            }
            catch (ConcurrencyConflictException)
            {
                // Serileştirme hatası eşzamanlı işaretten, onaydan, madde tanımı değişikliğinden ya da malzeme listesinden
                // (C-19) gelebilir.
                return Result<SandikKaliteKontrolDto>.Failure(SandikKaliteMaddeKurali.EszamanliDegisiklikMesaji, 409);
            }
        }

        private async Task<string?> IsaretleAsync(Sandik sandik, KaliteKontrolMaddeTanimi tanim, int kullaniciId, CancellationToken ct)
        {
            var maddeIslemi = new SandikKaliteMaddeIslemi(unitOfWork);
            var aktifTanimlar = await maddeIslemi.AktifTanimlarAsync();
            var durum = await maddeIslemi.OkuAsync([sandik.Id]);
            var gecerliAktif = durum.GecerliAktifSayisi(sandik, aktifTanimlar);
            var kilitHatasi = (await SandikKaliteSahaKilidi.HatalarAsync(sahaTamamlama, [sandik], ct)).GetValueOrDefault(sandik.Id);
            if (durum.Gecerliler(sandik).Any(m => m.MaddeTanimId == tanim.Id))
            {
                if (kilitHatasi == null)
                    await OnayGerekiyorsaYazAsync(sandik, gecerliAktif, aktifTanimlar.Count, kullaniciId, ct);
                return null;
            }
            if (SandikKaliteMaddeKurali.IsaretlemeHatasi(sandik.DurumId, gecerliAktif, aktifTanimlar.Count) is { } hata)
                return hata;
            if (kilitHatasi != null)
                return kilitHatasi;

            var repo = unitOfWork.GetRepository<SandikKaliteKontrolMaddesi>();
            // İşaret anı kilitten sonra alınır.
            var simdi = TurkeyTime.Now;
            var bayatlar = durum.Bayatlar(sandik).Where(m => m.MaddeTanimId == tanim.Id).ToList();
            foreach (var bayat in bayatlar)
            {
                SandikKaliteMaddeKurali.Kapat(bayat, SandikKaliteOnayKaldirmaTuru.Gecersizlesti, kullaniciId, simdi);
                repo.Update(bayat);
            }
            // Bayat kaydın kapanışı önce yazılır: yeni açık kayıt kısmi benzersiz indekse ancak o zaman sığar.
            if (bayatlar.Count > 0)
                await unitOfWork.SaveChangesAsync(ct);

            await repo.AddAsync(SandikKaliteMaddeIslemi.YeniMadde(sandik, tanim, kullaniciId, simdi));
            await unitOfWork.GetRepository<HareketGecmisi>().AddAsync(Hareket(sandik, kullaniciId, simdi,
                "Kalite Kontrol Maddesi İşaretlendi", $"Sandık {sandik.SandikNo}: {tanim.Baslik}"));
            await unitOfWork.SaveChangesAsync(ct);

            // Madde yukarıda kaydedildiği için onay işlemi onu geçerli görür, eksik madde eklemez.
            await OnayGerekiyorsaYazAsync(sandik, gecerliAktif + 1, aktifTanimlar.Count, kullaniciId, ct);
            return null;
        }

        /// <summary>
        /// Bütün aktif maddeler geçerli ve sandık Kapandı: onay yazılır; geçerli onay varsa onay işlemi hiçbir şey yazmaz.
        /// Kilit denetimini çağıran yapar.
        /// </summary>
        private async Task OnayGerekiyorsaYazAsync(Sandik sandik, int gecerliAktifSayisi, int aktifMaddeSayisi, int kullaniciId,
            CancellationToken ct)
        {
            if (SandikKaliteMaddeKurali.TamamlandiMi(gecerliAktifSayisi, aktifMaddeSayisi) && sandik.DurumId == (int)SandikDurum.Kapandi)
                await new SandikKaliteOnayIslemi(unitOfWork).OnaylaAsync([sandik], kullaniciId, toplu: false, ct);
        }

        private async Task<string?> KaldirAsync(Sandik sandik, KaliteKontrolMaddeTanimi tanim, string? gerekce, int kullaniciId,
            CancellationToken ct)
        {
            var durum = await new SandikKaliteMaddeIslemi(unitOfWork).OkuAsync([sandik.Id]);
            var madde = durum.Gecerliler(sandik).FirstOrDefault(m => m.MaddeTanimId == tanim.Id);
            if (madde == null)
                return null;

            var onayRepo = unitOfWork.GetRepository<SandikKaliteOnayi>();
            var onaylar = (await onayRepo.FindAsync(o => o.SandikId == sandik.Id && o.KaldirmaTarihi == null))
                .Where(o => SandikKaliteOnayKurali.GecerliMi(o, sandik))
                .ToList();
            if (SandikKaliteMaddeKurali.KaldirmaGerekcesiHatasi(gerekce, onayKalkacak: onaylar.Count > 0) is { } hata)
                return hata;

            var temizGerekce = SandikKaliteOnayKurali.GerekceNormalize(gerekce);
            var simdi = TurkeyTime.Now;
            SandikKaliteMaddeKurali.Kapat(madde, SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, kullaniciId, simdi, temizGerekce);
            unitOfWork.GetRepository<SandikKaliteKontrolMaddesi>().Update(madde);
            foreach (var onay in onaylar)
            {
                SandikKaliteOnayKurali.Kapat(onay, SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, kullaniciId, simdi, temizGerekce);
                onayRepo.Update(onay);
            }

            var maddeAdi = tanim.Baslik;
            await unitOfWork.GetRepository<HareketGecmisi>().AddAsync(onaylar.Count > 0
                ? Hareket(sandik, kullaniciId, simdi, "Sandık Kalite Onayı Kaldırıldı",
                    $"Sandık {sandik.SandikNo} kalite onayı kaldırıldı ({maddeAdi} işareti kaldırıldı). Gerekçe: {temizGerekce}")
                : Hareket(sandik, kullaniciId, simdi, "Kalite Kontrol Maddesi Kaldırıldı",
                    $"Sandık {sandik.SandikNo}: {maddeAdi}" + (temizGerekce != null ? $" Gerekçe: {temizGerekce}" : string.Empty)));
            await unitOfWork.SaveChangesAsync(ct);
            return null;
        }

        private static HareketGecmisi Hareket(Sandik sandik, int kullaniciId, DateTime tarih, string islem, string aciklama) => new()
        {
            ProjeId = sandik.ProjeId,
            KullaniciId = kullaniciId,
            Tarih = tarih,
            ReferansTipi = "Sandik",
            ReferansId = sandik.Id.ToString(),
            ReferansMetni = $"No: {sandik.SandikNo}",
            Islem = islem,
            Aciklama = aciklama
        };
    }
}
