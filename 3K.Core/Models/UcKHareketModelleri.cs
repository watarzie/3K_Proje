using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>3K Sahası hareket okumalarının işlem kümesi; ikisi birlikte seçilebilir.</summary>
[Flags]
public enum UcKHareketTuru
{
    /// <summary>
    /// Karşılama: çeki satırının 3K durum hareketi (işlem tipi 5) ve yeni değeri bir karşılama durumu
    /// (<see cref="UcKSahaKurali.KarsilamaDurumlari"/>); tekil ya da toplu, aynı durumun tekrarı da sayılır.
    /// </summary>
    Karsilama = 1,
    /// <summary>
    /// Eski toplu durum güncellemesi (<c>TopluDurumGuncelleCommandHandler</c>, işlem tipi 26): tek kayıt, çok ürün; satırın
    /// son karşılamasına girmez.
    /// </summary>
    Toplu = 2
}

/// <summary>3K hareket kaydı sabitleri: komutların yazdığı ve okumaların aradığı metinler aynı kaynaktan gelir.</summary>
public static class UcKHareketSabitleri
{
    public const string CekiSatiriReferansi = "CekiSatiri";
    /// <summary>Eski toplu durum güncellemesinin referans tipi (referans kimliği virgülle ayrılmış çeki satırı kimlikleri).</summary>
    public const string TopluReferansi = "TopluDurumGuncelleme";
    /// <summary>3K toplu komutlarının işlem metni öneki ("Toplu Sevk Adeti Tam Geldi", "Toplu Tedarikçiden Karşılandı").</summary>
    public const string TopluIslemOneki = "Toplu";
}

/// <summary>
/// 3K Sahası'nın saf kuralları: hangi 3K durum hareketinin karşılama sayıldığı, ürün listesinin durum süzgeci ve sandık
/// dışındaki miktar. "3K'daki miktar" <see cref="Entities.CekiSatiri.KumulatifToplam"/>'dır (K-001); SQL ikizleri
/// Application katmanındaki <c>UcKSorgulari</c>'dır ve eşdeğerliği <c>UcKSahaTests</c> ile sabitlenir.
/// </summary>
public static class UcKSahaKurali
{
    /// <summary>
    /// Karşılama sayılan yeni 3K durumları: Tam Geldi, Eksik Geldi, Projeden, Stoktan, Tedarikçiden, Fazla Geldi. Gelmedi ve
    /// Geri Gönderildi karşılama değildir.
    /// </summary>
    public static readonly IReadOnlyList<int> KarsilamaDurumlari =
    [
        (int)UcKDurum.TamGeldi, (int)UcKDurum.EksikGeldi, (int)UcKDurum.ProjedenKarsilandi,
        (int)UcKDurum.StoktanKarsilandi, (int)UcKDurum.TedarikcidenGeldi, (int)UcKDurum.FazlaGeldi
    ];

    /// <summary>
    /// Ürün listesinin 3K durumu süzgecinde kabul edilen değerler: karşılama durumları ve Geri Gönderildi (geri gönderimden
    /// sonra 3K'da miktarı kalan satır).
    /// </summary>
    public static readonly IReadOnlyList<int> ListeDurumlari = [.. KarsilamaDurumlari, (int)UcKDurum.GeriGonderildi];

    public static bool KarsilamaDurumu(int ucKDurumuId) => KarsilamaDurumlari.Contains(ucKDurumuId);

    public static bool ListeDurumu(int ucKDurumuId) => ListeDurumlari.Contains(ucKDurumuId);

    /// <summary>
    /// 3K Sahası'ndaki miktar (U-257): 3K'daki miktar − Kapandı sandıklara konan, en az 0. Kapandı sandıktaki ürün sahada
    /// açıkta değildir; bölünmüş satırın açık sandıktaki ve sandık dışındaki kısmı kalır.
    /// </summary>
    public static decimal SahadakiMiktar(decimal ucKMevcut, decimal kapaliSandiktaki) => Math.Max(ucKMevcut - kapaliSandiktaki, 0m);

    /// <summary>
    /// Sandık dışında kalan miktar: 3K Sahası'ndaki miktar − açık (ya da sevkiyat düzeltmesi açık) sandıklara konan, en az 0.
    /// Kapandı sandığa konan önce <see cref="SahadakiMiktar"/>'da düşüldüğü için sonuç 3K'daki − bütün sevk edilmemiş
    /// sandıklara konan ile aynıdır.
    /// </summary>
    public static decimal SandikDisiMiktar(decimal sahadaki, decimal sandigaKonan) => Math.Max(sahadaki - sandigaKonan, 0m);

    /// <summary>
    /// Satır 3K Sahası listesinde görünür mü (U-258): sahadaki miktarı pozitif ve tahsissiz satırın sandık numarası
    /// Kapandı bir sandığa eşleşmiyor (<paramref name="tahsissizKapaliSandikta"/> false).
    /// </summary>
    public static bool Gorunur(decimal sahadaki, bool tahsissizKapaliSandikta) => sahadaki > 0m && !tahsissizKapaliSandikta;
}

/// <summary>
/// 3K hareket süzgeci. Canlı (<c>HareketGecmisleri</c>) ve arşiv (<c>HareketGecmisleriArsiv</c>) tabloları aynı süzgeçle
/// okunur. Bitiş tarihi hariçtir. Proje süzgeci ve proje no araması kaydın çeki satırının projesine göredir (satır yoksa
/// hareketin projesi).
/// </summary>
public sealed record UcKHareketFiltresi(
    DateTime BaslangicDahil,
    DateTime BitisHaric,
    UcKHareketTuru Turler,
    int? KullaniciId,
    int? ProjeId,
    string? Arama,
    int SayfaNo,
    int SayfaBoyutu);

/// <summary>Canlı veya arşiv tablosundan gelen tek 3K hareketi; iki tablo aynı biçime indirgenir.</summary>
public sealed class UcKHareketKaydi
{
    public int Id { get; init; }
    /// <summary>Kayıt arşiv tablosundan geldiyse true; canlı ve arşiv kimlikleri çakışabilir.</summary>
    public bool ArsivdenMi { get; init; }
    /// <summary>Referans verilen çeki satırının projesi; satır yoksa hareketin projesi.</summary>
    public int ProjeId { get; init; }
    public string ProjeNo { get; init; } = string.Empty;
    public string ReferansTipi { get; init; } = string.Empty;
    public string? ReferansId { get; init; }
    public string? ReferansMetni { get; init; }
    public string Islem { get; init; } = string.Empty;
    public int? IslemTipiId { get; init; }
    public int KullaniciId { get; init; }
    public string KullaniciAdi { get; init; } = string.Empty;
    public DateTime Tarih { get; init; }
    public string? EskiDeger { get; init; }
    public string? YeniDeger { get; init; }
    public string? Aciklama { get; init; }
}

/// <summary>
/// Süzgeçteki bütün hareketlerin (sayfa değil) personel bazında sayısı ve "Karşılanan" eklerinin toplamı (eki olan kayıt
/// yoksa null); personel süzgeci özeti daraltmaz.
/// </summary>
public sealed record UcKHareketPersonelOzeti(int KullaniciId, string KullaniciAdi, int KayitSayisi, decimal? KarsilananAdet);

/// <summary>Sayfalanmış 3K hareketleri ve süzgecin personel özeti.</summary>
public sealed class UcKHareketSayfasi
{
    public IReadOnlyList<UcKHareketKaydi> Kayitlar { get; init; } = [];
    public int ToplamKayit { get; init; }
    public IReadOnlyList<UcKHareketPersonelOzeti> PersonelOzeti { get; init; } = [];
}

/// <summary>Çeki satırının en son karşılama kaydı (canlı ya da arşiv): ne zaman, kim.</summary>
public sealed record UcKSonKarsilama(int CekiSatiriId, DateTime Tarih, int KullaniciId, string KullaniciAdi);

/// <summary>
/// Sorguda birleştirilen son karşılama tarihi: hareketin referans kimliği (çeki satırı kimliğinin metni) ve o satırın en
/// son karşılama tarihi (canlı ve arşiv). Ürün listesinin tarih sıralaması ve süzgeci bununla SQL'de yapılır.
/// </summary>
public sealed class UcKSonKarsilamaTarihi
{
    public string ReferansId { get; init; } = string.Empty;
    public DateTime Tarih { get; init; }
}
