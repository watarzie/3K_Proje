using _3K.Core.Constants;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Features.AmbalajIslemleri.Queries
{
    /// <summary>
    /// Tek bir özel sandık türünün (ilave, iç, saha, yedek) aktif kayıtlarından PDF üretim raporu (Raporlar ya da
    /// Özel Sandıklar sekmesi R).
    /// </summary>
    public sealed class GetAmbalajRaporDosyasiQuery : AmbalajQuery<DosyaIcerigi>
    {
        public override IReadOnlyList<string> Sekmeler => AmbalajSekmeleri.OzelSandikRaporu;
        public AmbalajSandikTuru Tur { get; init; }
    }

    /// <summary>
    /// Projenin formu oluşturulmuş sandıklarının güncel üretim formunu PDF olarak döndürür. Proje sandıklarının formu
    /// Üretim sekmesinde, özel sandıklarınki (<see cref="BagimsizKayitMi"/>) Özel Sandıklar sekmesinde de indirilir.
    /// </summary>
    public sealed class GetAmbalajUretimFormuDosyasiQuery : AmbalajQuery<DosyaIcerigi>
    {
        public override IReadOnlyList<string> Sekmeler =>
            BagimsizKayitMi ? AmbalajSekmeleri.UretimVeOzelSandik : [YetkiKodlari.Ambalaj.SekmeUretim];
        public int ProjeId { get; init; }
        /// <summary>Boşsa formdaki bütün türler alınır.</summary>
        public AmbalajSandikTuru? Tur { get; init; }
        public bool BagimsizKayitMi { get; init; }
    }
}
