namespace _3K.Core.Entities
{
    /// <summary>
    /// Sandık kalite kontrol listesinin bir maddesi (C-20, parametrik liste). Bütün proje tipleri için tek ortak listedir;
    /// <c>sandik-kalite-maddeleri</c> W izniyle eklenir, düzenlenir, sıralanır ve kaldırılır. Kaldırma pasifleştirmedir
    /// (<see cref="AktifMi"/> false): kayıt silinmez, sandıklardaki işaret geçmişi bu tanıma bağlı kalır. Sandığın kontrolü
    /// bütün aktif maddeler geçerli işaretliyken tamamdır; tanım değişikliği hiçbir sandığı kendiliğinden değiştirmez.
    /// Denetim alanları (ekleyen, son değiştiren ya da pasifleştiren ve tarihleri) <see cref="BaseEntity"/>'dedir.
    /// </summary>
    public class KaliteKontrolMaddeTanimi : BaseEntity
    {
        /// <summary>Kısa başlık (zorunlu, en fazla 200 karakter); işaret anında işaret kaydına kopyalanır.</summary>
        public string Baslik { get; set; } = string.Empty;
        /// <summary>Kontrolün ayrıntısı (isteğe bağlı, en fazla 1000 karakter).</summary>
        public string? Aciklama { get; set; }
        /// <summary>Aktif maddeler arasında 1'den başlayan gösterim sırası (aktif maddelerde boşluksuz tutulur).</summary>
        public int Sira { get; set; }
        /// <summary>false: madde listeden kaldırılmıştır; işareti sayılmaz, yeni işaret alamaz.</summary>
        public bool AktifMi { get; set; } = true;
        /// <summary>
        /// PostgreSQL <c>xmin</c> (iyimser eşzamanlılık): aynı tanımı eşzamanlı değiştiren iki işlemden sonra yazan
        /// eşzamanlılık hatası (409) alır.
        /// </summary>
        public uint Version { get; set; }
    }
}
