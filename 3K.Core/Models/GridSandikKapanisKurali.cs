using _3K.Core.Enums;

namespace _3K.Core.Models
{
    /// <summary>
    /// Sandığın tek bir içerik satırının (<c>SandikIcerik</c>) Grid kapanışı için gereken bilgisi: bağlı çeki satırı ve o
    /// satırın Grid durumu. İçerik sandık kimliğiyle bulunur; bölünmüş satırın her sandıktaki payı kendi içerik kaydıdır.
    /// Çeki satırı bağı yoksa ya da satır bulunamadıysa <see cref="GridDurumuId"/> boştur.
    /// </summary>
    public sealed record GridSandikIcerikDurumu(int? CekiSatiriId, int? GridDurumuId);

    /// <summary>
    /// Grid'den sandık kapatma kuralı (C-18): sandığı Grid modülünden kapatabilmek için içindeki her içerik satırı bir çeki
    /// satırına bağlı ve o satırın Grid durumu Grid Kapandı olmalıdır. Boş sandık, elle eklenmiş (çekiye bağsız) içerik ya da
    /// Grid Kapandı olmayan (Grid İptal dahil) satır kapanışı engeller. Sandığın kendi durumu (C-01) ve sahaya aktarım engeli
    /// (C-02) 3K kapatmasıyla ortak yardımcıdadır; bu kural yalnız içeriğe bakar. Komut ve uygunluk sorgusu aynı fonksiyonu
    /// kullanır.
    /// </summary>
    public static class GridSandikKapanisKurali
    {
        public const string BosSandikMesaji = "Sandıkta ürün yok; boş sandık Grid'den kapatılamaz.";
        public const string BagsizIcerikMesaji =
            "Sandıkta çekiye bağlı olmayan (elle eklenmiş) ürün var; bu sandık Grid'den kapatılamaz.";

        /// <summary>İçerikteki bütün satırlar Grid Kapandı ve çekiye bağlı mı.</summary>
        public static bool UygunMu(IReadOnlyCollection<GridSandikIcerikDurumu> icerikler) =>
            UygunsuzlukNedeni(icerikler) is null;

        /// <summary>
        /// Kapanışı engelleyen ilk neden; uygunsa boş. Sıra: boş sandık, çekiye bağsız içerik, Grid Kapandı olmayan satır
        /// (sayısıyla).
        /// </summary>
        public static string? UygunsuzlukNedeni(IReadOnlyCollection<GridSandikIcerikDurumu> icerikler)
        {
            ArgumentNullException.ThrowIfNull(icerikler);
            if (icerikler.Count == 0)
                return BosSandikMesaji;
            if (icerikler.Any(i => i.CekiSatiriId is null))
                return BagsizIcerikMesaji;

            var kapanmamis = icerikler.Count(i => i.GridDurumuId != (int)GridDurum.GridKapandi);
            return kapanmamis == 0
                ? null
                : $"Sandıktaki bütün ürünler Grid Kapandı olmalıdır; {kapanmamis} ürün Grid Kapandı değil.";
        }
    }
}
