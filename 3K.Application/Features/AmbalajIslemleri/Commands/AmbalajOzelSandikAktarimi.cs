using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;

namespace _3K.Application.Features.AmbalajIslemleri.Commands;

/// <summary>
/// Özel sandığın finansa aktarılmasıyla değişen ambalaj alanlarının tek tanımı. Özel Sandıklar'daki "Finansa aktar"
/// (<see cref="AmbalajOzelSandikFinansCommandHandler"/>) ve üretim formuyla iç sandık aktarımı
/// (<see cref="AmbalajFormOlusturCommandHandler"/>) aynı kuralı kullanır; iki yerde ayrı yazılırsa biri ötekinden
/// sessizce ayrışır.
/// </summary>
internal static class AmbalajOzelSandikAktarimi
{
    /// <summary>
    /// Kaydı üretime alınmış sayar: üretim tarihi yoksa bugündür, planlanmış kayıt üretime geçer. Girilen tarih finans
    /// kaleminin finans tarihidir; boşsa mevcut finans tarihi korunur (aktarım günü, yani üretim tarihi kullanılır).
    /// </summary>
    public static void AktarimAlanlariniUygula(AmbalajUretimKaydi kayit, DateTime? finansTarihi)
    {
        kayit.UretimeAlindi = true;
        kayit.UretimTarihi ??= TurkeyTime.Now;
        if (finansTarihi.HasValue) kayit.FinansTarihi = finansTarihi.Value.Date;
        if (kayit.UretimDurumu == AmbalajUretimDurumu.Planlandi) kayit.UretimDurumu = AmbalajUretimDurumu.Uretimde;
    }
}
