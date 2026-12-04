namespace _3K.Core.Entities
{
    /// <summary>
    /// Sandıkta kullanılan malzemenin bir satırı (C-19): serbest metin ad, birim ve kullanılan miktar. Kalite onaylayıcı
    /// sandığı onaylamadan önce bu listeyi görür. Sandık içeriği (ürün) değildir; sandığın fiziksel içeriğine ve kalite
    /// onayının içerik düşürmesine (<c>SandikKaliteOnayKurali.IcerikAlanlari</c>) girmez. Proje kimliği tutulmaz, sandıktan
    /// gelir. Sandık silinince satırları da silinir (sandığın kendi alt satırlarıdır; iz hareket geçmişinde kalır).
    /// </summary>
    public class SandikMalzemeKullanimi : BaseEntity
    {
        public int SandikId { get; set; }
        /// <summary>Kırpılmış serbest metin, en fazla 200 karakter.</summary>
        public string MalzemeAdi { get; set; } = string.Empty;
        /// <summary><see cref="Enums.Birim"/> / <c>LookupBirimler</c> kimliği.</summary>
        public int BirimId { get; set; }
        /// <summary>Kullanılan miktar; sıfırdan büyük, en fazla 4 ondalık.</summary>
        public decimal Miktar { get; set; }
        public string? Aciklama { get; set; }
        /// <summary>Ekrandaki sıra (1'den başlar); listeler ve raporlar bu sırayla yazar.</summary>
        public int Sira { get; set; }

        public virtual Sandik Sandik { get; set; } = null!;
        public virtual LookupBirim? BirimLookup { get; set; }
    }
}
