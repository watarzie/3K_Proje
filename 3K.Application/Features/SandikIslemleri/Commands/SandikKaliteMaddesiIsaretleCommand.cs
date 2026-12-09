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
    /// Sandığın bir kalite kontrol maddesine sonuç verir (Uygun / Uygun değil) ya da sonucu kaldırır (C-20, C-21). Bütün
    /// aktif maddeler Uygun olunca sandık Kapandı ise kalite onayı (C-17) yazılır. Onaylı sandıkta bir madde Uygun değil
    /// yapılınca onay düşer (gerekçe uygunsuzluk açıklamasından üretilir); onaylı sandıkta sonucu kaldırmak onayı kaldırmaktır
    /// ve gerekçe ister. Bilgi amaçlıdır, onay kuyruğuna alınmaz. Yanıt sandığın güncel kontrol listesidir.
    /// Yetki: <c>sandik-kalite-onayi</c> W ve sandığın gerçek proje tipinin 3K/sandık okuma izni (kalite onayı komutlarıyla aynı).
    /// </summary>
    public sealed class SandikKaliteMaddesiIsaretleCommand : IRequest<Result<SandikKaliteKontrolDto>>, ISecuredRequest
    {
        public int SandikId { get; set; }
        /// <summary>Aktif madde tanımının kimliği (<c>KaliteKontrolMaddeTanimlari</c>).</summary>
        public int MaddeTanimId { get; set; }
        /// <summary>Uygun (1) ya da Uygun değil (2); boşsa maddenin sonucu kaldırılır.</summary>
        public SandikKaliteMaddeSonucu? Sonuc { get; set; }
        /// <summary>Uygun değil sonucunda zorunlu (kırpılır, en fazla 500 karakter); diğer sonuçlarda yok sayılır.</summary>
        public string? UygunsuzlukAciklamasi { get; set; }
        /// <summary>Sonuç kaldırmada gerekçe; sandığın geçerli kalite onayı varsa zorunludur.</summary>
        public string? Gerekce { get; set; }
    }

    /// <summary>
    /// İşaretleme tek transaction'dadır: önce kalite onayı sandık kilidi (<see cref="ISandikKaliteOnayKilidi"/>) alınır,
    /// işaret anı kilitten sonra alınır (onay komutlarıyla aynı gerekçe: içerik değişikliğinin commit sonrası uzlaştırması
    /// bu işareti ya bekleyip görür ya da işaret onun kesiminden sonraya düşer).
    /// <list type="bullet">
    /// <item>Madde tanımı yoksa 404; listeden kaldırılmış (pasif) tanıma sonuç verilemez ve sonucu buradan kaldırılamaz (400;
    /// pasif tanımın kaydı sayılmaz).</item>
    /// <item>Sonuç verme: madde aynı sonuç ve açıklamayla zaten geçerliyse madde yazılmaz. Sevk edilmiş sandığa yeni sonuç
    /// verilmez; son eksik aktif maddeyi tamamlayacak Uygun sonucu sandık Kapandı değilse reddedilir; sahaya aktarılmış ya
    /// da saha üzerinden sevk edilmiş sandık kilitlidir (<see cref="SandikKaliteOnayKurali.SahaKilidiHatasi"/>; hepsi 400,
    /// hiçbir şey yazılmaz). Sonuç ya da açıklama değişiyorsa eski geçerli kayıt "sonuç değişti" ile, bayat açık kayıt
    /// "geçersizleşti" ile kapatılıp önce kaydedilir (kısmi benzersiz indeks); kayıt yerinde güncellenmez. Uygun değil sonucu
    /// sandığın geçerli onayını "elle kaldırıldı" ile kapatır (gerekçe <see cref="SandikKaliteMaddeKurali.UygunsuzlukGerekcesi"/>,
    /// S-6). Uygun sonucundan sonra (ya da madde zaten geçerliyken) bütün aktif maddeler Uygun, sandık Kapandı ve kilitsizse,
    /// geçerli onay yoksa <see cref="SandikKaliteOnayIslemi"/> onayı yazar.</item>
    /// <item>Kaldırma: geçerli kayıt yoksa hiçbir şey yazılmaz. Geçerli onay varsa gerekçe zorunludur; madde ve onay elle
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
        public Task<Result<SandikKaliteKontrolDto>> Handle(
            SandikKaliteMaddesiIsaretleCommand request, CancellationToken cancellationToken) =>
            YurutAsync(request, kapi: null, cancellationToken);

        /// <summary>
        /// İşaretlemenin paylaşılan akışı: 3K ucu kapısız, Grid ucu (C-23) "Grid kapattı" kapısıyla çağırır. Kapı kilitten ve
        /// sandık yüklendikten sonra, madde ve kalite kurallarından önce çalışır.
        /// </summary>
        internal async Task<Result<SandikKaliteKontrolDto>> YurutAsync(
            SandikKaliteMaddesiIsaretleCommand request, SandikKaliteKapisi? kapi, CancellationToken cancellationToken)
        {
            if (currentUser.UserId is not int kullaniciId || kullaniciId <= 0)
                return Result<SandikKaliteKontrolDto>.Failure("Oturum açmanız gerekiyor.", 401);
            // Doğrulayıcıyla aynı Core kuralları: komut doğrudan çağrılsa da hiçbir şey yazılmadan reddedilir.
            if (!SandikKaliteMaddeKurali.SonucGecerliMi(request.Sonuc))
                return Result<SandikKaliteKontrolDto>.Failure(SandikKaliteMaddeKurali.GecersizSonucMesaji);
            if (SandikKaliteMaddeKurali.UygunsuzlukAciklamasiHatasi(request.Sonuc, request.UygunsuzlukAciklamasi) is { } aciklamaHatasi)
                return Result<SandikKaliteKontrolDto>.Failure(aciklamaHatasi);

            try
            {
                return await unitOfWork.ExecuteAtomicAsync(async ct =>
                {
                    if (kilit != null)
                        await kilit.KilitleAsync([request.SandikId], ct);
                    var sandik = await unitOfWork.GetRepository<Sandik>().GetByIdAsync(request.SandikId);
                    if (sandik == null)
                        return Result<SandikKaliteKontrolDto>.Failure("Sandık bulunamadı.", 404);
                    if (kapi != null && await kapi(sandik, ct) is { } kapiHatasi)
                        return Result<SandikKaliteKontrolDto>.Failure(kapiHatasi.Message, kapiHatasi.Code);
                    var tanim = (await unitOfWork.GetRepository<KaliteKontrolMaddeTanimi>()
                        .FindAsync(t => t.Id == request.MaddeTanimId)).FirstOrDefault();
                    if (tanim == null)
                        return Result<SandikKaliteKontrolDto>.Failure(SandikKaliteMaddeKurali.MaddeBulunamadiMesaji, 404);
                    if (!tanim.AktifMi)
                        return Result<SandikKaliteKontrolDto>.Failure(SandikKaliteMaddeKurali.PasifMaddeMesaji);

                    var hata = request.Sonuc is { } sonuc
                        ? await SonucVerAsync(sandik, tanim, sonuc,
                            SandikKaliteMaddeKurali.AciklamaNormalize(sonuc, request.UygunsuzlukAciklamasi), kullaniciId, ct)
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

        private async Task<string?> SonucVerAsync(Sandik sandik, KaliteKontrolMaddeTanimi tanim, SandikKaliteMaddeSonucu sonuc,
            string? aciklama, int kullaniciId, CancellationToken ct)
        {
            var maddeIslemi = new SandikKaliteMaddeIslemi(unitOfWork);
            var aktifTanimlar = await maddeIslemi.AktifTanimlarAsync();
            var durum = await maddeIslemi.OkuAsync([sandik.Id]);
            var gecerliUygun = durum.GecerliUygunAktifSayisi(sandik, aktifTanimlar);
            var kilitHatasi = (await SandikKaliteSahaKilidi.HatalarAsync(sahaTamamlama, [sandik], ct)).GetValueOrDefault(sandik.Id);
            // Kısmi benzersiz indeks yüzünden maddenin en fazla bir açık (dolayısıyla geçerli) kaydı vardır.
            var mevcut = durum.Gecerliler(sandik).FirstOrDefault(m => m.MaddeTanimId == tanim.Id);
            if (mevcut != null && mevcut.Sonuc == sonuc && mevcut.UygunsuzlukAciklamasi == aciklama)
            {
                if (sonuc == SandikKaliteMaddeSonucu.Uygun && kilitHatasi == null)
                    await OnayGerekiyorsaYazAsync(sandik, gecerliUygun, aktifTanimlar.Count, kullaniciId, ct);
                return null;
            }
            var digerUygun = gecerliUygun - (mevcut?.Sonuc == SandikKaliteMaddeSonucu.Uygun ? 1 : 0);
            if (SandikKaliteMaddeKurali.IsaretlemeHatasi(sandik.DurumId, sonuc, digerUygun, aktifTanimlar.Count) is { } hata)
                return hata;
            if (kilitHatasi != null)
                return kilitHatasi;

            var repo = unitOfWork.GetRepository<SandikKaliteKontrolMaddesi>();
            // İşaret anı kilitten sonra alınır.
            var simdi = TurkeyTime.Now;
            var kapananlar = durum.Bayatlar(sandik).Where(m => m.MaddeTanimId == tanim.Id).ToList();
            foreach (var bayat in kapananlar)
            {
                SandikKaliteMaddeKurali.Kapat(bayat, SandikKaliteOnayKaldirmaTuru.Gecersizlesti, kullaniciId, simdi);
                repo.Update(bayat);
            }
            // Sonuç ya da açıklama değişti: eski kayıt silinmez ve yerinde güncellenmez, kapanır (uygunsuzluk izi kalır).
            if (mevcut != null)
            {
                SandikKaliteMaddeKurali.Kapat(mevcut, SandikKaliteOnayKaldirmaTuru.SonucDegisti, kullaniciId, simdi);
                repo.Update(mevcut);
                kapananlar.Add(mevcut);
            }
            // Kapanan kaydın kapanışı önce yazılır: yeni açık kayıt kısmi benzersiz indekse ancak o zaman sığar.
            if (kapananlar.Count > 0)
                await unitOfWork.SaveChangesAsync(ct);

            await repo.AddAsync(SandikKaliteMaddeIslemi.YeniMadde(sandik, tanim, kullaniciId, simdi, sonuc, aciklama));
            var hareketRepo = unitOfWork.GetRepository<HareketGecmisi>();
            await hareketRepo.AddAsync(Hareket(sandik, kullaniciId, simdi, "Kalite Kontrol Maddesi İşaretlendi",
                $"Sandık {sandik.SandikNo}: {tanim.Baslik} — " + (sonuc == SandikKaliteMaddeSonucu.UygunDegil
                    ? $"{SandikKaliteDurumuKurali.SonucEtiketi(sonuc)}: {aciklama}"
                    : SandikKaliteDurumuKurali.SonucEtiketi(sonuc))));

            if (sonuc == SandikKaliteMaddeSonucu.UygunDegil)
            {
                // Uygunsuz madde varken onay geçerli kalamaz (S-6): onay elle kaldırıldı türüyle, açıklamadan üretilen
                // gerekçeyle kapanır; ayrı gerekçe sorulmaz.
                var onayRepo = unitOfWork.GetRepository<SandikKaliteOnayi>();
                var onaylar = (await onayRepo.FindAsync(o => o.SandikId == sandik.Id && o.KaldirmaTarihi == null))
                    .Where(o => SandikKaliteOnayKurali.GecerliMi(o, sandik))
                    .ToList();
                var gerekce = SandikKaliteMaddeKurali.UygunsuzlukGerekcesi(tanim.Baslik, aciklama!);
                foreach (var onay in onaylar)
                {
                    SandikKaliteOnayKurali.Kapat(onay, SandikKaliteOnayKaldirmaTuru.ElleKaldirildi, kullaniciId, simdi, gerekce);
                    onayRepo.Update(onay);
                }
                if (onaylar.Count > 0)
                {
                    await hareketRepo.AddAsync(Hareket(sandik, kullaniciId, simdi, "Sandık Kalite Onayı Kaldırıldı",
                        $"Sandık {sandik.SandikNo} kalite onayı kaldırıldı ({tanim.Baslik} uygun değil). Gerekçe: {gerekce}"));
                }
            }
            await unitOfWork.SaveChangesAsync(ct);

            // Madde yukarıda kaydedildiği için onay işlemi onu geçerli görür, eksik madde eklemez.
            if (sonuc == SandikKaliteMaddeSonucu.Uygun)
                await OnayGerekiyorsaYazAsync(sandik, digerUygun + 1, aktifTanimlar.Count, kullaniciId, ct);
            return null;
        }

        /// <summary>
        /// Bütün aktif maddeler geçerli Uygun ve sandık Kapandı: onay yazılır; geçerli onay varsa onay işlemi hiçbir şey
        /// yazmaz. Kilit denetimini çağıran yapar.
        /// </summary>
        private async Task OnayGerekiyorsaYazAsync(Sandik sandik, int gecerliUygunAktifSayisi, int aktifMaddeSayisi, int kullaniciId,
            CancellationToken ct)
        {
            if (SandikKaliteMaddeKurali.TamamlandiMi(gecerliUygunAktifSayisi, aktifMaddeSayisi) && sandik.DurumId == (int)SandikDurum.Kapandi)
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
