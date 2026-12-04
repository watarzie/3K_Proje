namespace _3K.Application.Features.GridIslemleri.DTOs
{
    /// <summary>
    /// Grid ürün ekranında seçili sandığın Grid'den kapatılıp kapatılamayacağı (C-18). Ekran "Sandığı kapat" düğmesini
    /// <see cref="Kapatilabilir"/> ile gösterir, engel varsa <see cref="Neden"/> metnini yazar. Komutun kararıyla aynı
    /// denetimden gelir; arada veri değişirse komut yine reddeder.
    /// </summary>
    public sealed class GridSandikKapanisDurumuDto
    {
        public int SandikId { get; init; }
        public string SandikNo { get; init; } = string.Empty;
        /// <summary>Sandığın şimdiki durumu (<c>SandikDurum</c> sayısı: 1 Boş, 2 Hazırlanıyor, 3 Kapandı, 4 Sevk edildi).</summary>
        public int DurumId { get; init; }
        public bool Kapatilabilir { get; init; }
        /// <summary>Kapatılamıyorsa kullanıcıya gösterilecek neden; kapatılabiliyorsa boş.</summary>
        public string? Neden { get; init; }
    }
}
