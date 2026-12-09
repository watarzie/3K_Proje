using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.DTOs
{
    /// <summary>
    /// Sandığın malzeme listesi (C-19): satırlar ekrandaki sırayla, listenin değiştirilip değiştirilemeyeceği ve nedeni,
    /// kaydetmede geri gönderilecek sürüm. <see cref="Duzenlenebilir"/> yalnız sandığın durumunu söyler (sevk, proje kilidi,
    /// sahaya aktarım kaynağı, kalite onayı; kaydetmeyle aynı denetim); kullanıcının yazma izni ayrıca <c>sandik-malzeme-kullanimi</c> W'dir.
    /// </summary>
    public sealed class SandikMalzemeListesiDto
    {
        public int SandikId { get; init; }
        public int ProjeId { get; init; }
        public string SandikNo { get; init; } = string.Empty;
        public bool Duzenlenebilir { get; init; }
        /// <summary>Düzenlenemiyorsa nedeni (sevk edilmiş, kilitli proje, sahaya aktarım kaynağı ya da kalite onaylı); düzenlenebilirse null.</summary>
        public string? DuzenlenemezNedeni { get; init; }
        /// <summary>Sandığın geçerli kalite onayı var mı (C-17).</summary>
        public bool KaliteOnayli { get; init; }
        /// <summary>Listenin sürümü; kaydetme isteği aynen geri gönderir, güncel değilse 409 döner.</summary>
        public string Surum { get; init; } = string.Empty;
        public List<SandikMalzemeSatiriDto> Satirlar { get; init; } = [];
    }

    public sealed class SandikMalzemeSatiriDto
    {
        public int Id { get; init; }
        public string MalzemeAdi { get; init; } = string.Empty;
        public int BirimId { get; init; }
        public string BirimAdi { get; init; } = string.Empty;
        public decimal Miktar { get; init; }
        public string? Aciklama { get; init; }
        public int Sira { get; init; }
    }

    /// <summary>Kaydedilecek satır; <see cref="Id"/> boşsa yeni satır, doluysa sandığın var olan satırıdır.</summary>
    public sealed record SandikMalzemeKaydetSatiriDto
    {
        public int? Id { get; init; }
        public string? MalzemeAdi { get; init; }
        public int BirimId { get; init; }
        public decimal Miktar { get; init; }
        public string? Aciklama { get; init; }

        public SandikMalzemeSatiri Satir() => new(Id, MalzemeAdi, BirimId, Miktar, Aciklama);
    }
}
