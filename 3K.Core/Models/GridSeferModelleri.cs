using _3K.Core.Enums;

namespace _3K.Core.Models;

/// <summary>
/// Grid seferinin kuralları: sefer numarası, durum geçişleri, gerekçe ve açıklama sınırları, mesajlar. Proje
/// sevkiyatlarının <see cref="SevkSeferiKurali"/> kuralından ayrıdır (Grid → 3K taşıması).
/// </summary>
public static class GridSeferKurali
{
    /// <summary>"GS-2026-000123" 14 karakterdir; kolon ileride daha uzun sıraya yer bırakır.</summary>
    public const int SeferNoEnFazla = 20;

    public const int GerekceEnAz = 5;
    public const int GerekceEnFazla = 500;

    /// <summary>Açık sefer seçim listesinin üst sınırı (sevk penceresi).</summary>
    public const int AcikSeferEnFazla = 100;

    public const string BulunamadiMesaji = "Grid seferi bulunamadı.";
    public const string DuzenlenemezMesaji = "Yola çıkmış ya da iptal edilmiş sefer düzenlenemez.";
    public const string YolaCikamazDurumMesaji = "Yalnız yüklenmekte olan sefer yola çıkabilir.";
    public const string YolaCikamazBosMesaji = "Seferde yolda olan ürün yok; boş sefer yola çıkamaz.";
    public const string YolaCikisUyusmazlikMesaji = "Sefere arada kalem eklendi ya da çıkarıldı; ekranı yenileyin.";
    public const string YolaCikisOzetMesaji = "Ekranda görülen kalem sayısı ve toplam miktar gönderilmelidir.";
    public const string IptalDurumMesaji = "Yalnız yüklenmekte olan sefer iptal edilebilir.";
    public const string IptalKayitVarMesaji = "Seferde sevk edilmiş ürün var; önce sevkleri geri alın, sonra seferi iptal edin.";
    public const string AracGecersizMesaji = "Araç bulunamadı ya da pasif; aktif bir araç seçin.";
    public const string SoforGecersizMesaji = "Şoför bulunamadı ya da pasif; aktif bir şoför seçin.";
    public const string SoforKimliksizMesaji = "Şoförün TC kimlik numarası kayıtlı değil; şoför kartında numarayı girin.";
    public const string SeferNoCakismasiMesaji = "Sefer numarası aynı anda açılan başka bir seferle çakıştı; tekrar deneyin.";
    public const string TarihAraligiMesaji = "Bitiş tarihi başlangıç tarihinden önce olamaz.";
    public const string AracZorunluMesaji = "Araç seçilmelidir.";
    public const string SoforZorunluMesaji = "Şoför seçilmelidir.";
    public static readonly string GerekceMesaji = $"İptal gerekçesi {GerekceEnAz}–{GerekceEnFazla} karakter olmalıdır.";

    /// <summary>Sefer numarası: oluşturma yılı ve o yılın sırası (ör. GS-2026-000123); benzersizdir.</summary>
    public static string SeferNo(int yil, int sira) => $"GS-{yil}-{sira:D6}";

    /// <summary>Yılın son sefer numarasından sonraki numara; o yıl için ilk seferse 1.</summary>
    public static string SonrakiSeferNo(int yil, string? yilinSonNumarasi)
    {
        var onek = YilOneki(yil);
        var sira = yilinSonNumarasi != null && yilinSonNumarasi.StartsWith(onek, StringComparison.Ordinal) &&
                   int.TryParse(yilinSonNumarasi.AsSpan(onek.Length), out var son)
            ? son + 1
            : 1;
        return SeferNo(yil, sira);
    }

    public static string YilOneki(int yil) => $"GS-{yil}-";

    /// <summary>Gerekçe kırpılmış hâliyle ölçülür.</summary>
    public static bool GerekceGecerli(string? gerekce) =>
        NakliyeTanimKurali.MetinNormalize(gerekce) is { Length: >= GerekceEnAz and <= GerekceEnFazla };

    public static bool AciklamaGecerli(string? aciklama) =>
        NakliyeTanimKurali.IstegeBagliMetinGecerli(aciklama, NakliyeTanimKurali.AciklamaEnFazla);

    /// <summary>Liste süzgecinde bitiş başlangıçtan önce olamaz (gün olarak).</summary>
    public static bool TarihAraligiGecerli(DateTime? baslangic, DateTime? bitis) =>
        baslangic is null || bitis is null || bitis.Value.Date >= baslangic.Value.Date;

    public static bool DurumGecerli(GridSeferDurum durum) => Enum.IsDefined(durum);
}

/// <summary>Sefer listesi süzgeci (oluşturma gününe göre tarih aralığı).</summary>
public sealed record GridSeferFiltresi(
    GridSeferDurum? Durum, DateTime? Baslangic, DateTime? Bitis, string? Arama, int? Sayfa, int? Boyut);

/// <summary>Sefer listesi satırı. Sayılar etkin (geri alınmamış) kayıtlardandır.</summary>
public class GridSeferOzeti
{
    public int Id { get; init; }
    public string SeferNo { get; init; } = string.Empty;
    public GridSeferDurum Durum { get; init; }
    public int AracId { get; init; }

    /// <summary>Gösterim: Türk plakası biçimindeyse "34 ABC 123", değilse normalize hâli.</summary>
    public string AracPlaka { get; init; } = string.Empty;

    public int SoforId { get; init; }
    public string SoforAdSoyad { get; init; } = string.Empty;
    public string? Aciklama { get; init; }
    public DateTime OlusturmaTarihi { get; init; }
    public DateTime? CikisTarihi { get; init; }

    /// <summary>Yola çıkışta verilen irsaliye numarası ("IRS-{yıl}-{sıra}"); yola çıkmamış seferde boş.</summary>
    public string? IrsaliyeNo { get; init; }

    /// <summary>İrsaliye tarihi (yola çıkış anı).</summary>
    public DateTime? IrsaliyeTarihi { get; init; }

    /// <summary>İrsaliyeye sonradan kalem eklendikçe artar; ilk kesim 0.</summary>
    public int IrsaliyeRevizyonNo { get; init; }

    public int ProjeSayisi { get; init; }
    public int KalemSayisi { get; init; }
    public decimal ToplamMiktar { get; init; }
    public decimal TeslimAlinanMiktar { get; init; }
    public int YoldaKalemSayisi { get; init; }

    /// <summary>Eşzamanlılık sürümü (xmin); sefer komutlarında aynen geri gönderilir.</summary>
    public uint Version { get; init; }
}

/// <summary>Sefer detayı: özet alanları, iptal gerekçesi, kullanıcılar ve bütün kayıtlar (geri alınanlar dahil).</summary>
public sealed class GridSeferDetayi : GridSeferOzeti
{
    /// <summary>
    /// Kullanıcının Grid R'si olmayan proje tiplerindeki etkin kayıt sayısı: bu kayıtlar <see cref="Kayitlar"/>'da yoktur,
    /// özet sayılar (kalem, miktar, proje) ise araç yükünün tamamıdır.
    /// </summary>
    public int GizliKalemSayisi { get; init; }

    public string? IptalGerekcesi { get; init; }
    public string? Olusturan { get; init; }
    public string? Cikaran { get; init; }
    public IReadOnlyList<GridSevkKaydiModeli> Kayitlar { get; init; } = [];
}

/// <summary>
/// Sevk penceresindeki sefer seçeneği: yüklenmekte olan sefer ya da çıkışı ek süresi içindeki yola çıkmış sefer (seçilirse
/// kalem kesilmiş irsaliyeye sonradan eklenir).
/// </summary>
public sealed class GridSeferSecenegi
{
    public int Id { get; init; }
    public string SeferNo { get; init; } = string.Empty;
    public GridSeferDurum Durum { get; init; }
    public string AracPlaka { get; init; } = string.Empty;
    public string SoforAdSoyad { get; init; } = string.Empty;
    public int KalemSayisi { get; init; }
    public string? IrsaliyeNo { get; init; }

    /// <summary>Yola çıkmış seferin irsaliye revizyonu (ön yüz uyarısında "Rev. N+1" için); yükleniyor seferde 0.</summary>
    public int IrsaliyeRevizyonNo { get; init; }

    public DateTime? CikisTarihi { get; init; }
}

/// <summary>Sefer açma/düzenleme penceresinin seçenekleri: aktif araçlar, aktif ve kimliği kayıtlı şoförler.</summary>
public sealed class GridSeferSecenekleri
{
    public IReadOnlyList<GridSeferAracSecenegi> Araclar { get; init; } = [];
    public IReadOnlyList<GridSeferSoforSecenegi> Soforler { get; init; } = [];
}

/// <summary>Sefer penceresinde araç seçeneği (plaka gösterim biçiminde).</summary>
public sealed class GridSeferAracSecenegi
{
    public int Id { get; init; }
    public string PlakaGosterim { get; init; } = string.Empty;
}

/// <summary>Sefer penceresinde şoför seçeneği; kimlik bilgisi yoktur.</summary>
public sealed class GridSeferSoforSecenegi
{
    public int Id { get; init; }
    public string AdSoyad { get; init; } = string.Empty;
}

/// <summary>Seferdeki bir sevk kaydı. Satır ya da proje silinmişse kimlikler boştur; kopyalar kalır.</summary>
public sealed class GridSevkKaydiModeli
{
    public int Id { get; init; }
    public int? ProjeId { get; init; }
    public string ProjeNo { get; init; } = string.Empty;
    public int ProjeTipiId { get; init; }
    public int? CekiSatiriId { get; init; }
    public string BarkodNo { get; init; } = string.Empty;
    public string UrunAciklama { get; init; } = string.Empty;
    public string SandikNo { get; init; } = string.Empty;
    public string Birim { get; init; } = string.Empty;
    public int PartiNo { get; init; }
    public GridSevkPartiTuru PartiTuru { get; init; }
    public decimal Miktar { get; init; }
    public decimal TeslimAlinanMiktar { get; init; }
    public GridSevkKaydiDurum Durum { get; init; }
    public DateTime SevkTarihi { get; init; }
    public string? SevkEden { get; init; }

    /// <summary>Kayıt, irsaliyesi kesilmiş (yola çıkmış) sefere sonradan eklendi.</summary>
    public bool IrsaliyeSonrasiEklendi { get; init; }

    /// <summary>Kaydın sefere sonradan eklendiği ya da bağlandığı an; sevkle birlikte yükleniyor sefere yazıldıysa boş.</summary>
    public DateTime? SefereEklenmeTarihi { get; init; }

    /// <summary>Sefere sonradan ekleyen ya da bağlayan kullanıcının adı.</summary>
    public string? SefereEkleyen { get; init; }
}

/// <summary>
/// Ürün listelerinde satırın aktif partisinin etkin bir kaydı (sefersiz kayıtta sefer alanları boştur). Parti satır
/// düzeyindedir: çok sandıklı satırda her sandık satırı aynı listeyi taşır.
/// </summary>
public sealed class GridSatirSeferi
{
    public int? SeferId { get; init; }
    public string? SeferNo { get; init; }
    public string? AracPlaka { get; init; }
    public decimal Miktar { get; init; }
    public decimal TeslimAlinanMiktar { get; init; }
    public GridSevkKaydiDurum Durum { get; init; }
}
