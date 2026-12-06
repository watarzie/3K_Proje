namespace _3K.Application.Features.SandikIslemleri.DTOs
{
    /// <summary>
    /// Sandığın kalite kontrol maddeleri (C-20): aktif madde tanımları sıra sırasıyla, her birinin geçerli işareti ve sandığın
    /// geçerli kalite onayı (C-17). <see cref="IsaretliSayisi"/> geçerli işaretli aktif madde sayısı, <see cref="ToplamMadde"/>
    /// aktif madde sayısıdır ("x/N"). Onaylı sandık, sonradan eklenen madde işaretsiz olsa da onaylı kalır.
    /// </summary>
    public sealed class SandikKaliteKontrolDto
    {
        public int SandikId { get; init; }
        public string SandikNo { get; init; } = string.Empty;
        public bool GecerliOnayVar { get; init; }
        public int IsaretliSayisi { get; init; }
        public int ToplamMadde { get; init; }
        public List<SandikKaliteMaddesiDto> Maddeler { get; init; } = [];
    }

    /// <summary>
    /// Tek kontrol maddesi (aktif tanım). İşaretli değilse (ya da işaret sandık açılınca veya içeriği değişince düştüyse)
    /// işaretleyen ve tarih boştur. Ad, sandık listesindeki onaylayan adıyla aynı kaynaktandır (<c>Kullanicilar.AdSoyad</c>).
    /// </summary>
    public sealed class SandikKaliteMaddesiDto
    {
        /// <summary>Madde tanımı kimliği; işaretleme komutunun <c>maddeTanimId</c> alanı.</summary>
        public int TanimId { get; init; }
        /// <summary>Aktif maddeler arasındaki gösterim sırası (1'den başlar).</summary>
        public int Sira { get; init; }
        public string Baslik { get; init; } = string.Empty;
        public string? Aciklama { get; init; }
        public bool Isaretli { get; init; }
        public string? IsaretleyenAdi { get; init; }
        public DateTime? IsaretTarihi { get; init; }
    }

    /// <summary>
    /// Kalite kontrol maddesi tanımı (aktif listede): tanım uçlarının yanıtı, sıra sırasıyla. Pasif (kaldırılmış) tanım
    /// dönmez.
    /// </summary>
    public sealed class KaliteMaddeTanimiDto
    {
        public int Id { get; init; }
        public string Baslik { get; init; } = string.Empty;
        public string? Aciklama { get; init; }
        public int Sira { get; init; }
    }
}
