using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Services
{
    /// <summary>
    /// Malzeme listesinin okuma ve kaydetme yanıtında ortak kurulumu (C-19): düzenlenebilirlik (proje kilidi, sahaya aktarım
    /// kaynağı ve kalite onayı dahil), kalite onayı ve sürüm aynı kurallardan (<see cref="SandikMalzemeKurali"/>,
    /// <see cref="SandikKaliteOnayKurali.GecerliMi(SandikKaliteOnayi, Sandik)"/>) hesaplanır; okuma ve kaydetme aynı
    /// <see cref="DuzenlemeHatasiAsync"/>'i kullanır.
    /// </summary>
    internal static class SandikMalzemeListesi
    {
        /// <summary>Sandığın açık onay kayıtlarından geçerli olanı var mı (sandık açılınca onay kendiliğinden geçersizdir).</summary>
        public static async Task<bool> GecerliKaliteOnayiVarMiAsync(IUnitOfWork unitOfWork, Sandik sandik) =>
            (await unitOfWork.GetRepository<SandikKaliteOnayi>()
                .FindAsync(o => o.SandikId == sandik.Id && o.KaldirmaTarihi == null))
            .Any(o => SandikKaliteOnayKurali.GecerliMi(o, sandik));

        /// <summary>
        /// Malzeme listesi neden değiştirilemez (<see cref="SandikMalzemeKurali.DuzenlemeHatasi"/>); değiştirilebilirse null.
        /// Projenin kilidi okunur; sahaya aktarım kaynağı yalnız kilitli projede düzeltmeye açık sandıkta sorgulanır.
        /// </summary>
        public static async Task<string?> DuzenlemeHatasiAsync(
            IUnitOfWork unitOfWork, IReadQueryExecutor readQueries, Sandik sandik, bool kaliteOnayli, CancellationToken ct)
        {
            var proje = (await unitOfWork.GetRepository<Proje>().FindAsync(p => p.Id == sandik.ProjeId)).FirstOrDefault();
            var kilitli = proje != null && SandikMalzemeKurali.ProjeKilitliMi(proje.DurumId);
            var sahaKaynagi =
                SandikMalzemeKurali.SahaKaynagiDenetimiGerekir(sandik.DurumId, sandik.SevkiyatDuzeltmeAcikMi, kilitli) &&
                await SahaKaynagiMiAsync(unitOfWork, readQueries, sandik.Id, ct);
            return SandikMalzemeKurali.DuzenlemeHatasi(
                sandik.DurumId, sandik.SevkiyatDuzeltmeAcikMi, kilitli, sahaKaynagi, kaliteOnayli);
        }

        /// <summary>
        /// Sandık, proje kilidi interceptor'ının sevk sonrası düzeltmede koruduğu bir sahaya aktarım kaynağı mı
        /// (<c>ProjectLockInterceptor.LoadSourceGuardsAsync</c> ile aynı tanım): sandığın kendisi ya da içeriğinin bağlı olduğu
        /// çeki satırı geri alınmamış/iptal edilmemiş bir aktarım kaleminin kaynağıdır, ya da o satırdan defter kaydı olmadan
        /// (eski yolla) saha projesine satır türetilmiştir.
        /// </summary>
        private static async Task<bool> SahaKaynagiMiAsync(
            IUnitOfWork unitOfWork, IReadQueryExecutor readQueries, int sandikId, CancellationToken ct)
        {
            var kalemler = unitOfWork.GetRepository<SahaAktarimKalemi>().Queryable();
            // Kimlik projeksiyonu: varlık izlenmez.
            var satirIdleri = await readQueries.ToListAsync(unitOfWork.GetRepository<SandikIcerik>().Queryable()
                .Where(i => i.SandikId == sandikId && i.CekiSatiriId.HasValue)
                .Select(i => i.CekiSatiriId!.Value), ct);
            satirIdleri = satirIdleri.Distinct().ToList();

            var aktifKaynak = await readQueries.CountAsync(readQueries.AsNoTracking(kalemler.Where(k =>
                k.DurumId != (int)SahaAktarimDurum.GeriAlindi && k.DurumId != (int)SahaAktarimDurum.Iptal &&
                ((k.KaynakSandikId.HasValue && k.KaynakSandikId.Value == sandikId) || satirIdleri.Contains(k.KaynakCekiSatiriId)))), ct);
            if (aktifKaynak > 0)
                return true;
            if (satirIdleri.Count == 0)
                return false;

            var eskiKaynak = await readQueries.CountAsync(readQueries.AsNoTracking(
                unitOfWork.GetRepository<CekiSatiri>().Queryable().Where(hedef =>
                    hedef.KaynakCekiSatiriId.HasValue && satirIdleri.Contains(hedef.KaynakCekiSatiriId.Value) &&
                    hedef.Ceki.Proje.ProjeTipiId == (int)ProjeTipi.Saha &&
                    !kalemler.Any(k => k.SahaCekiSatiriId == hedef.Id))), ct);
            return eskiKaynak > 0;
        }

        public static SandikMalzemeListesiDto Dto(
            Sandik sandik, bool kaliteOnayli, string? duzenlemeHatasi, IEnumerable<SandikMalzemeKullanimi> satirlar,
            ILookupCacheService lookup)
        {
            var sirali = satirlar.OrderBy(s => s.Sira).ThenBy(s => s.Id).ToList();
            return new SandikMalzemeListesiDto
            {
                SandikId = sandik.Id,
                ProjeId = sandik.ProjeId,
                SandikNo = sandik.SandikNo,
                Duzenlenebilir = duzenlemeHatasi is null,
                DuzenlenemezNedeni = duzenlemeHatasi,
                KaliteOnayli = kaliteOnayli,
                Surum = SandikMalzemeKurali.Surum(sirali),
                Satirlar = sirali.Select(s => new SandikMalzemeSatiriDto
                {
                    Id = s.Id,
                    MalzemeAdi = s.MalzemeAdi,
                    BirimId = s.BirimId,
                    BirimAdi = lookup.GetDeger<LookupBirim>(s.BirimId),
                    Miktar = s.Miktar,
                    Aciklama = s.Aciklama,
                    Sira = s.Sira
                }).ToList()
            };
        }
    }
}
