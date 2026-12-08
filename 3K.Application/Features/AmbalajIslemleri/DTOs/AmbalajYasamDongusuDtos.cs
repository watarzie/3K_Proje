using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Features.AmbalajIslemleri.DTOs;

/// <summary>Proje bazlı toplu tamamlama/geri alma sonucu: değişen sandık sayısı ve projenin yeni durumu.</summary>
public sealed record AmbalajProjeUretimDurumuSonucDto(int ProjeId, int DegisenKayit, AmbalajUretimDurumu ProjeDurumu);

/// <summary>
/// Tamamlanan ölçüleri sandıktan güncelleme sonucu (A8): incelenen tamamlanmış kaynaklı kayıt sayısı, güncellenen
/// kayıtlar ve kullanıcı mesajı. Hiçbir kayıt değişmediyse <see cref="GuncellenenKayit"/> 0'dır ve hiçbir şey yazılmaz.
/// <see cref="FinanstaElleMiktarliSandikNolari"/>: güncellenen sandıklardan finans kalemi Finans'ta elle miktarlı ya da
/// elle hacimli olduğu için m³'ü Finans'ta güncellenmeyenler (ölçüleri Ambalaj'da yine güncellenir).
/// </summary>
public sealed record AmbalajTamamlananOlcuGuncellemeSonucDto(
    int ProjeId,
    int IncelenenKayit,
    int GuncellenenKayit,
    IReadOnlyList<string> GuncellenenSandikNolari,
    IReadOnlyList<string> FinanstaElleMiktarliSandikNolari,
    string Mesaj);

/// <summary>
/// Proje tamamlamayı ya da üretimi geri almayı engelleyen sandık; 409 yanıtının <c>issues</c> listesinde döner.
/// <see cref="Neden"/>: tamamlamada <c>FormYok</c>, <c>UretimeAlinmadi</c>, <c>OlcuEksik</c> veya
/// <c>FinansaAktarilmadi</c>; geri almada <c>Tamamlandi</c> veya <c>PoGecmisi</c>. Ekran satırı <see cref="KayitId"/> ya da
/// <see cref="KaynakSandikId"/> ile eşler; özel sandık plan çekmecesinde değil Özel Sandıklar listesindedir.
/// </summary>
public sealed record AmbalajTamamlamaEngeliDto(
    int KayitId,
    int? KaynakSandikId,
    string SandikNo,
    string GrupMetni,
    bool OzelSandik,
    string Neden,
    string Mesaj);

public sealed record AmbalajFormSurumuDto(int Id, Guid FormKimligi, int Surum,
    DateTime OlusturmaTarihi, int OlusturanKullaniciId, string? Aciklama,
    AmbalajUretimFormuModel Form);

public sealed class AmbalajGerceklesmeDto
{
    public int Id { get; set; }
    public Guid GerceklesmeKimligi { get; set; }
    public int Surum { get; set; }
    public int KayitId { get; set; }
    public DateTime Tarih { get; set; }
    public int? ProjeId { get; set; }
    public string ProjeNo { get; set; } = string.Empty;
    public string SandikNo { get; set; } = string.Empty;
    public AmbalajSandikCinsi SandikCinsi { get; set; }
    public AmbalajSandikTuru Tur { get; set; }
    public int Adet { get; set; }
    public bool M3HesaplanabilirMi { get; set; }
    public decimal? NetM3 { get; set; }
    public decimal? SarfM3 { get; set; }
    public decimal? SarfDahilM3 { get; set; }
}

public sealed record AmbalajGerceklesmeOzetDto(string Anahtar, int Adet,
    decimal? NetM3, decimal? SarfM3, decimal? SarfDahilM3);

public sealed class AmbalajGerceklesenRaporDto
{
    public DateTime Baslangic { get; set; }
    public DateTime Bitis { get; set; }
    public string M3Tanimi { get; set; } = "İşlenen m³ net ahşap üretimidir; sarf ve sarf dahil toplam ayrı gösterilir.";
    public int TarihiBelirsizEskiKayitSayisi { get; set; }
    public IReadOnlyList<AmbalajGerceklesmeDto> Kayitlar { get; set; } = [];
    public AmbalajGerceklesmeOzetDto Toplam { get; set; } = new("Toplam", 0, null, null, null);
    public IReadOnlyList<AmbalajGerceklesmeOzetDto> Projeler { get; set; } = [];
    public IReadOnlyList<AmbalajGerceklesmeOzetDto> Gunler { get; set; } = [];
    public IReadOnlyList<AmbalajGerceklesmeOzetDto> Aylar { get; set; } = [];
    public IReadOnlyList<AmbalajGerceklesmeOzetDto> Cinsler { get; set; } = [];
}
