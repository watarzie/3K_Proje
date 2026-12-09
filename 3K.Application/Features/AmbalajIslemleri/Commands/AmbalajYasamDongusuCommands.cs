using _3K.Application.Features.AmbalajIslemleri.DTOs;
using _3K.Core.Constants;

namespace _3K.Application.Features.AmbalajIslemleri.Commands;

/// <summary>Üretim formu oluşturur veya yeniden oluşturur (Üretim sekmesi W).</summary>
public sealed class AmbalajFormOlusturCommand : AmbalajCommand<AmbalajFormSurumuDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public List<int> KayitIdleri { get; set; } = [];
    public int? ProjeId { get; set; }
    public List<int> KaynakSandikIdleri { get; set; } = [];
    public Guid IdempotencyAnahtari { get; set; }
    public bool YenidenOlustur { get; set; }
    public string? Aciklama { get; set; }
    /// <summary>
    /// İsteğe bağlı tarih (A6): verilirse formdaki sandıklardan oluşan finans kalemlerinin varsayılan
    /// Finans Tarihi olur; boşsa finans tarihi üretim tarihinden gelir.
    /// </summary>
    public DateTime? FinansTarihi { get; set; }
}

/// <summary>
/// A8 "Tamamlanan ölçüleri sandıktan güncelle": projenin tamamlanmış, kaynak sandığa bağlı kayıtlarını güncel
/// sandıktan (ad, tip, numara/adet, ölçü → m³ ve sarf) tazeler, gerçekleşmeye yeni sürüm yazar ve finans kalemini
/// yeni ölçüyle günceller (Üretim sekmesi W + kritik işlem izni + gerekçe). Kayıt Tamamlandı ve kilitli kalır.
/// </summary>
public sealed class AmbalajTamamlananOlculeriGuncelleCommand : AmbalajCommand<AmbalajTamamlananOlcuGuncellemeSonucDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public int ProjeId { get; set; }
    /// <summary>İsteğe bağlı seçim; boşsa projedeki bütün tamamlanmış kaynaklı kayıtlar incelenir.</summary>
    public List<int> KayitIdleri { get; set; } = [];
    /// <summary>Kritik düzeltme gerekçesi (zorunlu).</summary>
    public string? Gerekce { get; set; }
}

/// <summary>Gerçekleşen üretimi gerekçeyle yeni sürüm olarak düzeltir (Üretim sekmesi W).</summary>
public sealed class AmbalajGerceklesmeDuzeltCommand : AmbalajCommand<AmbalajGerceklesmeDto>
{
    public override IReadOnlyList<string> Sekmeler => [YetkiKodlari.Ambalaj.SekmeUretim];
    public int Id { get; set; }
    public int BeklenenSurum { get; set; }
    public DateTime Tarih { get; set; }
    public int Adet { get; set; }
    public decimal? NetM3 { get; set; }
    public decimal? SarfM3 { get; set; }
    public string Gerekce { get; set; } = string.Empty;
}
