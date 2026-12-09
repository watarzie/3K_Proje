using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Core.Enums;
using _3K.Core.Constants;

namespace _3K.Application.Features.AmbalajIslemleri.Commands
{
    /// <summary>
    /// Tek kaydın üretim durumunu değiştirir (Üretim sekmesi W); geri alma ve tamamlanmışı yeniden açma ayrıca kritik
    /// işlem iznini ister.
    /// </summary>
    public sealed class AmbalajUretimDurumuGuncelleCommand : AmbalajCommand<AmbalajUretimKaydiDto>
    {
        public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
        public int Id { get; set; }
        public AmbalajUretimDurumu Durum { get; set; }
        public string? Aciklama { get; set; }
    }

    /// <summary>
    /// Projenin ambalaja dahil bütün aktif sandıklarının üretimini tek işlemde tamamlar (A2: FB listesindeki
    /// "Tamamla") veya tamamlanmayı geri alır (A3: "Üretimi Tamamlanan" sekmesi). Kayda bağlı izin, ilk form
    /// ve finans (PO/fatura) kuralları her sandıkta tek kayıtlı durum değişikliğiyle aynıdır.
    /// </summary>
    public sealed class AmbalajProjeUretimDurumuCommand : AmbalajCommand<AmbalajProjeUretimDurumuSonucDto>
    {
        public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
        public int ProjeId { get; set; }
        /// <summary>true: tamamla; false: tamamlanan sandıkları üretimde durumuna geri al.</summary>
        public bool Tamamla { get; set; } = true;
        public string? Aciklama { get; set; }
    }

    /// <summary>
    /// A7 "Üretimi geri al": projenin üretimdeki plan sandıklarını tek işlemde Planlandı'ya döndürür (Üretim sekmesi W
    /// + kritik işlem izni + gerekçe). Finans kalemleri pasifleşir, kaynak senkron kilidi açılır; form sürümleri ve
    /// geçmiş silinmez. Tamamlanmış ya da finans kaleminin PO/fatura geçmişi olan bir sandık varsa hiçbir sandık
    /// değişmez, engeller tek 409'da listelenir. Özel sandıklar Özel Sandıklar'daki "Finanstan geri al" ile geri alınır.
    /// </summary>
    public sealed class AmbalajProjeUretimiGeriAlCommand : AmbalajCommand<AmbalajProjeUretimDurumuSonucDto>
    {
        public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
        public int ProjeId { get; set; }
        /// <summary>Kritik işlem gerekçesi (zorunlu).</summary>
        public string? Aciklama { get; set; }
    }
}
