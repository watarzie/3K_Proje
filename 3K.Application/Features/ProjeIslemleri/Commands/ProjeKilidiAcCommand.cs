using MediatR;
using _3K.Application.Common;
using _3K.Application.Features.SandikIslemleri.Services;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;

namespace _3K.Application.Features.ProjeIslemleri.Commands
{
    public class ProjeKilidiAcCommand : IRequest<Result>, ISecuredRequest, IAlwaysRequireApproval, IApprovalOperation, IApprovalReference
    {
        public int ProjeId { get; set; }
        public string? ProjeNo { get; set; }
        public int KilitAcmaTipiId { get; set; } = (int)SevkiyatKilitAcmaTipi.SevkiyatGeriAlinarakAc;
        public string? Aciklama { get; set; }

        public string GetApprovalOperationCode()
        {
            return OnayIslemKodlari.ProjeKilidiAc;
        }

        public ApprovalReference GetApprovalReference()
        {
            return new ApprovalReference(
                OnayReferansTipleri.Proje,
                ProjeId,
                ProjeId,
                $"/sandik-yonetimi/{ProjeId}");
        }

        public string GetApprovalDescription()
        {
            var tip = KilitAcmaTipiId == (int)SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc
                ? "Sevkiyat kaydı korunarak proje kilidi açma"
                : "Sevkiyat geri alınarak proje kilidi açma";

            var projeBilgisi = string.IsNullOrWhiteSpace(ProjeNo)
                ? $"ProjeId: {ProjeId}"
                : $"Proje: {ProjeNo}";

            var gerekceBilgisi = string.IsNullOrWhiteSpace(Aciklama)
                ? string.Empty
                : $" Gerekçe: {TekSatir(Aciklama)}";

            return $"{tip} talebi. {projeBilgisi}.{gerekceBilgisi}";
        }

        private static string TekSatir(string value)
        {
            var normalized = string.Join(" ", value
                .Replace("\r", " ")
                .Replace("\n", " ")
                .Replace("\t", " ")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries));

            return normalized.Length > 250 ? normalized[..250] + "..." : normalized;
        }
    }

    public class ProjeKilidiAcCommandHandler : IRequestHandler<ProjeKilidiAcCommand, Result>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IHareketService _hareketService;
        private readonly ICurrentUserService _currentUserService;
        private readonly ISahaTamamlamaService _sahaTamamlamaService;
        private readonly IReadQueryExecutor _readQueries;
        private readonly ISandikKaliteOnayKilidi? _kaliteOnayKilidi;

        public ProjeKilidiAcCommandHandler(
            IUnitOfWork unitOfWork,
            IHareketService hareketService,
            ICurrentUserService currentUserService,
            ISahaTamamlamaService sahaTamamlamaService,
            IReadQueryExecutor readQueries,
            ISandikKaliteOnayKilidi? kaliteOnayKilidi = null)
        {
            _unitOfWork = unitOfWork;
            _hareketService = hareketService;
            _currentUserService = currentUserService;
            _sahaTamamlamaService = sahaTamamlamaService;
            _readQueries = readQueries;
            _kaliteOnayKilidi = kaliteOnayKilidi;
        }

        public async Task<Result> Handle(ProjeKilidiAcCommand request, CancellationToken cancellationToken)
        {
            var repo = _unitOfWork.GetRepository<Proje>();
            var sandikRepo = _unitOfWork.GetRepository<Sandik>();
            var sevkiyatSandikRepo = _unitOfWork.GetRepository<SevkiyatSandik>();
            var proje = await repo.GetByIdAsync(request.ProjeId);

            if (proje == null)
                return Result.Failure("Proje bulunamadı.");

            if (proje.DurumId != (int)ProjeDurum.SevkEdildi && proje.DurumId != (int)ProjeDurum.EksikSevkEdildi)
                return Result.Failure("Proje sevk edilmediği için kilidi açılamaz.");

            if (!Enum.IsDefined(typeof(SevkiyatKilitAcmaTipi), request.KilitAcmaTipiId))
                return Result.Failure("Geçersiz kilit açma tipi.");

            var kilitAcmaTipi = (SevkiyatKilitAcmaTipi)request.KilitAcmaTipiId;
            int eskiDurum = proje.DurumId;
            var eskiGerceklesenSevkTarihi = proje.GerceklesenSevkTarihi;

            // ===== Kilit açma tipine göre sandıkları geri al veya düzeltmeye aç =====
            // Kilit denetimi, yalnız düzeltme bayrağının değiştiğini özgün değerlerden doğrular.
            var sandiklar = await _readQueries.ToListAsync(
                sandikRepo.Queryable().Where(s => s.ProjeId == request.ProjeId),
                cancellationToken);
            var kaynakSandikSahaDurumu = proje.ProjeTipiId == (int)ProjeTipi.Normal
                ? await _sahaTamamlamaService.GetKaynakSandikSahaAktarimDurumuAsync(
                    sandiklar.Select(s => s.Id),
                    cancellationToken)
                : new _3K.Core.Models.KaynakSandikSahaAktarimDurumu();

            var fizikselSevkEdilmisSandikVarMi = sandiklar.Any(s =>
                s.DurumId == (int)SandikDurum.Sevkedildi);
            var yalnizSahaUzerindenSevkEdilmisNormalProje =
                proje.ProjeTipiId == (int)ProjeTipi.Normal &&
                !fizikselSevkEdilmisSandikVarMi &&
                kaynakSandikSahaDurumu.SahaUzerindenSevkEdilenSandikIds.Count > 0;

            if (yalnizSahaUzerindenSevkEdilmisNormalProje)
            {
                return Result.Failure(
                    "Bu projenin sevkiyatı yalnızca saha projesi üzerinden gerçekleşti. Ana proje kilidi açılamaz; önce ilgili saha sevkiyatını geri alın.",
                    409);
            }

            int geriDondurulenSandik = 0;
            var kilidiAcilanSandikIds = new List<int>();
            var duzeltmeKayitIslemi = new SandikDuzeltmeKayitIslemi(_unitOfWork);
            var duzeltmeyeAcilanlar = new List<Sandik>();
            foreach (var sandik in sandiklar)
            {
                if (sandik.DurumId == (int)SandikDurum.Sevkedildi)
                {
                    kilidiAcilanSandikIds.Add(sandik.Id);
                    if (kilitAcmaTipi == SevkiyatKilitAcmaTipi.SevkiyatGeriAlinarakAc)
                    {
                        var sevkiyatBaglari = (await sevkiyatSandikRepo.FindAsync(ss => ss.SandikId == sandik.Id)).ToList();
                        foreach (var sevkiyatBag in sevkiyatBaglari)
                            sevkiyatSandikRepo.Remove(sevkiyatBag);
                    }

                    if (kilitAcmaTipi == SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc)
                    {
                        // Sevk sonrası düzeltme kaydı: açılış görüntüsü her yeni açılan sandık için ayrı saklanır.
                        if (!sandik.SevkiyatDuzeltmeAcikMi)
                        {
                            await duzeltmeKayitIslemi.AcAsync(
                                sandik, request.Aciklama, _currentUserService.UserId ?? 0, cancellationToken);
                            duzeltmeyeAcilanlar.Add(sandik);
                        }
                        sandik.SevkiyatDuzeltmeAcikMi = true;
                    }
                    else
                    {
                        sandik.DurumId = sandik.SevkOncesiDurumId ?? (int)SandikDurum.Kapandi;
                        sandik.SevkOncesiDurumId = null;
                        sandik.SevkiyatDuzeltmeAcikMi = false;
                    }

                    // Takipli sandıkta gerçek değişiklik EF tarafından algılanır; zaten açık
                    // bir düzeltme bayrağı için gereksiz tüm-alan Update yapılmaz.
                    geriDondurulenSandik++;
                }
            }

            if (geriDondurulenSandik == 0)
                return Result.Failure("Kilidi açılacak sevk edilmiş sandık bulunamadı.");

            // Düzeltmeye açılan sandıkların kalite onayı düşer (tekil sandık kilidi açmayla aynı kural; tek sorgu).
            await SandikKaliteOnayDusurucu.DusurAsync(
                _unitOfWork, duzeltmeyeAcilanlar, SandikKaliteOnayKaldirmaTuru.DuzeltmeyeAcildi, _currentUserService.IslemKullaniciId,
                _kaliteOnayKilidi, cancellationToken);

            if (proje.ProjeTipiId == (int)ProjeTipi.Normal)
            {
                var sahaUzerindenSevkEdilenSandikIds = kaynakSandikSahaDurumu.SahaUzerindenSevkEdilenSandikIds;
                var etkinSevkEdilenSandikSayisi = sandiklar.Count(s =>
                    s.DurumId == (int)SandikDurum.Sevkedildi ||
                    sahaUzerindenSevkEdilenSandikIds.Contains(s.Id));
                proje.DurumId = await NormalProjeSevkDurumHesaplayici.HesaplaAsync(
                    _unitOfWork, _readQueries, _sahaTamamlamaService,
                    proje.Id, proje.DurumId, sandiklar,
                    sahaUzerindenSevkEdilenSandikIds, cancellationToken);

                if (kilitAcmaTipi == SevkiyatKilitAcmaTipi.SevkiyatGeriAlinarakAc &&
                    etkinSevkEdilenSandikSayisi == 0)
                {
                    proje.GerceklesenSevkTarihi = null;
                }
            }
            else
            {
                proje.DurumId = ProjeSevkDurumHelper.Hesapla(sandiklar, proje.DurumId);
                if (kilitAcmaTipi == SevkiyatKilitAcmaTipi.SevkiyatGeriAlinarakAc &&
                    sandiklar.All(s => s.DurumId != (int)SandikDurum.Sevkedildi))
                {
                    proje.GerceklesenSevkTarihi = null;
                }
            }
            // Sevkiyat korunurken değişmeyen projeyi Modified işaretlemek proje kilidine takılır.
            if (proje.DurumId != eskiDurum || proje.GerceklesenSevkTarihi != eskiGerceklesenSevkTarihi)
                repo.Update(proje);

            await _unitOfWork.SaveChangesAsync();

            if (proje.ProjeTipiId == (int)ProjeTipi.Saha)
            {
                await _sahaTamamlamaService.SenkronizeKaynakProjelerBySahaSandikIdsAsync(
                    kilidiAcilanSandikIds,
                    cancellationToken);
            }

            var aciklamaNotu = string.IsNullOrWhiteSpace(request.Aciklama)
                ? "Açıklama yok"
                : request.Aciklama.Trim();

            var islemAdi = kilitAcmaTipi == SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc
                ? "Proje Kilidi Açıldı - Sevkiyat Kaydı Korundu"
                : "Proje Kilidi Açıldı - Sevkiyat Geri Alındı";

            await _hareketService.HareketKaydetAsync(new HareketGecmisi
            {
                ProjeId = proje.Id,
                KullaniciId = _currentUserService.UserId ?? 0,
                ReferansTipi = "Proje",
                ReferansId = proje.Id.ToString(),
                Islem = islemAdi,
                IslemTipiId = null,
                EskiDeger = eskiDurum.ToString(),
                YeniDeger = proje.DurumId.ToString(),
                Aciklama = $"Proje kilidi açıldı. Mod: {GetKilitAcmaTipiMetni(kilitAcmaTipi)}. {geriDondurulenSandik} sandık işlem için açıldı. Not: {aciklamaNotu}"
            });

            return Result.Success();
        }

        private static string GetKilitAcmaTipiMetni(SevkiyatKilitAcmaTipi tip)
        {
            return tip == SevkiyatKilitAcmaTipi.SevkiyatKaydiKorunarakAc
                ? "Sevkiyat kaydı korundu"
                : "Sevkiyat geri alındı";
        }
    }
}
