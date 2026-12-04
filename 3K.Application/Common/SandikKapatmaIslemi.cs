using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Interfaces;

namespace _3K.Application.Common
{
    /// <summary>
    /// Tekil sandık kapatmanın ortak parçaları: sandık durumu engeli (C-01), sahaya aktarılmış ürün engeli (C-02) ve
    /// kapatmanın kendisi (durum, olay, hareket). 3K tekil kapatma (<c>SandikIslemleri.SandikKapatCommand</c>) ve Grid'den
    /// kapatma (<c>GridSandikKapatCommand</c>, C-18) aynı kontrolleri ve aynı yazımı kullanır; yalnız olay kaynağı ve hareket
    /// metni farklıdır. Kapanma tarihi kaydetme anında <c>SandikDurumOlayInterceptor</c> ile yazılır.
    /// </summary>
    public static class SandikKapatmaIslemi
    {
        public const string ZatenKapaliMesaji = "Sandık zaten kapalı (Hazır) durumdadır.";
        public const string SahayaAktarilmisMesaji =
            "Bu sandıkta sahaya aktarılmış ürünler var. Kaynak proje sandığı kapatılamaz; işlem saha projesinde yürütülmelidir.";

        /// <summary>C-01: sevk edilmiş sandık kapatılamaz; zaten kapalı sandık tekil işlemde yeniden kapatılamaz.</summary>
        public static string? DurumEngeli(int sandikDurumId) => sandikDurumId switch
        {
            (int)SandikDurum.Sevkedildi => SandikSevkKilidiHelper.SandikKilitliMesaji,
            (int)SandikDurum.Kapandi => ZatenKapaliMesaji,
            _ => null
        };

        /// <summary>
        /// C-02: sandığın çekiye bağlı satırlarından biri aktif olarak sahaya aktarılmışsa kaynak proje sandığı kapatılamaz.
        /// </summary>
        public static async Task<bool> SahayaAktarilmisUrunVarMiAsync(
            ISahaTamamlamaService sahaTamamlamaService,
            IEnumerable<CekiSatiri> icerikSatirlari,
            CancellationToken cancellationToken)
        {
            var aktarilanlar = await SahaAktarimBlokajHelper.GetAktarilanKaynakSatirIdleriAsync(
                sahaTamamlamaService, icerikSatirlari, cancellationToken);
            return aktarilanlar.Count > 0;
        }

        /// <summary>
        /// Sandığı Kapandı yapar, olayı verilen kaynakla aynı kaydetmede ekler ve "Sandık kapatıldı" hareketini yazar.
        /// Sandık izlenen nesne olmalıdır (<c>GetByIdAsync</c>); kontroller çağıranda bu yazımdan önce yapılır.
        /// </summary>
        public static async Task KapatAsync(
            IUnitOfWork unitOfWork,
            IHareketService hareketService,
            Sandik sandik,
            SandikDurumOlayKaynagi kaynak,
            int? kullaniciId,
            string islem,
            string aciklama,
            CancellationToken cancellationToken)
        {
            var eskiDurumId = sandik.DurumId;
            var eskiDurumMetni = Enum.GetName(typeof(SandikDurum), eskiDurumId) ?? eskiDurumId.ToString();

            sandik.DurumId = (int)SandikDurum.Kapandi;
            unitOfWork.GetRepository<Sandik>().Update(sandik);
            await SandikDurumOlayYazici.EkleAsync(unitOfWork, sandik, eskiDurumId, kaynak, kullaniciId);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            var yeniDurumMetni = Enum.GetName(typeof(SandikDurum), SandikDurum.Kapandi) ?? "Hazir";

            await hareketService.HareketKaydetAsync(new HareketGecmisi
            {
                ProjeId = sandik.ProjeId,
                KullaniciId = kullaniciId ?? 0,
                ReferansTipi = "Sandik",
                ReferansId = sandik.Id.ToString(),
                Islem = islem,
                IslemTipiId = (int)IslemTipi.SandikKapatildi,
                EskiDeger = eskiDurumMetni,
                YeniDeger = yeniDurumMetni,
                Aciklama = aciklama
            });
        }
    }
}
