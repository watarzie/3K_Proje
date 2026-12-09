using _3K.Core.Enums;

namespace _3K.Core.Entities;

/// <summary>
/// Şirketin kendi aracı (Grid Nakliye tanımı). Plaka normalize saklanır ve benzersizdir (boşluk ve tire yok, büyük
/// harf; bkz. <see cref="Models.AracPlakaKurali"/>). Kayıt silinmez, pasife alınır.
/// </summary>
public class Arac : BaseEntity
{
    public string Plaka { get; set; } = string.Empty;
    public AracTipi AracTipi { get; set; }
    public string? MarkaModel { get; set; }

    /// <summary>Azami yük (kg); bilinmiyorsa boş.</summary>
    public decimal? AzamiYukKg { get; set; }

    public string? Aciklama { get; set; }
    public bool Aktif { get; set; } = true;

    /// <summary>PostgreSQL xmin ile iyimser eşzamanlılık: ekranın okuduğu sürümden sonra değişen kayıt güncellenmez (409).</summary>
    public uint Version { get; set; }
}

/// <summary>
/// Şirketin şoförü (Grid Nakliye tanımı). Sistem kullanıcısı değildir; <c>Kullanicilar</c> ile bağı yoktur. TC kimlik
/// numarası kişisel veridir: yalnız şifreli saklanır (<see cref="TcKimlikNoSifreli"/>), ekranda maske için son iki hane
/// ayrıca tutulur. Kayıt silinmez, pasife alınır; pasif şoförün kimlik bilgisi silinebilir.
/// </summary>
public class Sofor : BaseEntity
{
    public string AdSoyad { get; set; } = string.Empty;

    /// <summary>Şifreli TC kimlik numarası (<see cref="Interfaces.ISoforKimlikKoruyucu"/>); düz metin hiçbir kolonda yoktur.</summary>
    public string? TcKimlikNoSifreli { get; set; }

    /// <summary>TC kimlik numarasının son iki hanesi (maskeli gösterim için); şifreli değerle birlikte dolar ve boşalır.</summary>
    public string? TcKimlikNoSonIki { get; set; }

    public string? Aciklama { get; set; }
    public bool Aktif { get; set; } = true;

    /// <summary>PostgreSQL xmin ile iyimser eşzamanlılık: ekranın okuduğu sürümden sonra değişen kayıt güncellenmez (409).</summary>
    public uint Version { get; set; }
}

/// <summary>
/// Grid seferi: şirket aracının Grid'den 3K'ya bir taşıması (araç + şoför + durum). Proje sevkiyatlarıyla
/// (<see cref="SevkSeferi"/>, 3K → müşteri) ilgisi yoktur. Faz 5'ten beri sefer = irsaliye: yalnız Grid Sahası'nda irsaliye
/// oluşturulunca, doğrudan yolda ve irsaliye numaralı doğar (Yükleniyor yalnız eski kayıtlarda kalır). Plaka ve şoför ad
/// soyadı kopyalanır, düzenlemede yenilenir (yola çıkmış seferde irsaliye revizyonu artar). Sefer silinmez; yalnız etkin
/// kaydı yokken iptal edilir (verilmiş irsaliye numarası kalır).
/// </summary>
public class GridSeferi : BaseEntity
{
    /// <summary>"GS-{yıl}-{sıra:D6}"; benzersizdir (<see cref="Models.GridSeferKurali.SeferNo"/>).</summary>
    public string SeferNo { get; set; } = string.Empty;

    /// <summary>
    /// Yeni sefer yolda doğar (Faz 5: sefer = irsaliye). Veritabanında varsayılan yoktur (betik 41 kolonu varsayılansız kurar);
    /// uygulama değeri her zaman açıkça yazar. Yükleniyor yalnız eski kayıtlarda kalır.
    /// </summary>
    public GridSeferDurum Durum { get; set; } = GridSeferDurum.Yolda;
    public int AracId { get; set; }
    public int SoforId { get; set; }

    /// <summary>Aracın normalize plakasının kopyası (araç kartı sonradan değişse de seferde kalır).</summary>
    public string AracPlaka { get; set; } = string.Empty;

    /// <summary>Şoförün ad soyadının kopyası. TC kimlik numarası seferde tutulmaz.</summary>
    public string SoforAdSoyad { get; set; } = string.Empty;

    public string? Aciklama { get; set; }
    public DateTime? CikisTarihi { get; set; }

    /// <summary>Seferi açan kullanıcı (yalnız iz; kullanıcı tablosuna bağ kurulmaz).</summary>
    public int? OlusturanKullaniciId { get; set; }

    /// <summary>Seferi "yola çıktı" yapan kullanıcı.</summary>
    public int? CikaranKullaniciId { get; set; }

    public string? IptalGerekcesi { get; set; }

    /// <summary>
    /// İrsaliye numarası "IRS-{yıl}-{sıra:D6}" (<see cref="Models.GridIrsaliyeKurali.IrsaliyeNo"/>): irsaliye oluşturulurken
    /// (sefer açılışı = yola çıkış) verilir, sonra değişmez; benzersizdir. Yolda seferde her zaman vardır, Yükleniyor (eski)
    /// seferde yoktur; iptal edilen seferde kalabilir (veritabanı kısıtı CK_GridSeferleri_Irsaliye).
    /// </summary>
    public string? IrsaliyeNo { get; set; }

    /// <summary>İrsaliye tarihi: yola çıkış anı; numarayla birlikte dolar.</summary>
    public DateTime? IrsaliyeTarihi { get; set; }

    /// <summary>Kesilmiş irsaliyeye sonradan kalem eklendikçe bir artar (uzlaştırma ya da bağlama başına bir); ilk kesim 0.</summary>
    public int IrsaliyeRevizyonNo { get; set; }

    /// <summary>
    /// İrsaliye oluşturma isteğinin tekrar anahtarı (Grid Nakliye Faz 5): aynı anahtar ve aynı gövdeyle gelen ikinci istek
    /// yeni sefer açmaz, bu seferi döndürür; farklı gövdeyle 409. Benzersizdir (boşlar hariç). Faz 5 öncesi seferlerde boş.
    /// </summary>
    public Guid? IslemAnahtari { get; set; }

    /// <summary>İrsaliye oluşturma isteğinin özeti (SHA-256, onaltılık); <see cref="IslemAnahtari"/> ile birlikte dolar.</summary>
    public string? IstekHash { get; set; }

    /// <summary>PostgreSQL xmin ile iyimser eşzamanlılık: ekranın okuduğu sürümden sonra değişen sefer güncellenmez (409).</summary>
    public uint Version { get; set; }

    public virtual Arac Arac { get; set; } = null!;
    public virtual Sofor Sofor { get; set; } = null!;
    public virtual ICollection<GridSevkKaydi> Kayitlar { get; set; } = new List<GridSevkKaydi>();
}

/// <summary>
/// Grid sevk kaydı: çeki satırının bir Grid sevk partisinin (tamamının ya da bir parçasının) hangi sefere (ya da
/// sefersiz) konduğu. Kayıtlar Grid/3K sayaçlarının girdisi değildir; yalnız iz ve gösterim kaynağıdır ve satırın parti
/// alanları değiştikçe iş commit'inden sonra tek noktadan (<see cref="Models.GridSevkKaydiKurali"/>) uzlaştırılır. Satır
/// ya da proje silinirse kayıt kapanır, bağ boşalır, kopyalar kalır.
/// </summary>
public class GridSevkKaydi : BaseEntity
{
    public int? GridSeferiId { get; set; }
    public int? CekiSatiriId { get; set; }
    public int? ProjeId { get; set; }

    // Kopyalar: satır ya da proje silinse de kayıt okunabilir kalır.
    public string ProjeNo { get; set; } = string.Empty;
    public int ProjeTipiId { get; set; }
    public string BarkodNo { get; set; } = string.Empty;
    public string UrunAciklama { get; set; } = string.Empty;
    public string SandikNo { get; set; } = string.Empty;
    public int BirimId { get; set; }

    /// <summary>Satır başına 1'den artan parti numarası.</summary>
    public int PartiNo { get; set; }

    public GridSevkPartiTuru PartiTuru { get; set; }
    public decimal Miktar { get; set; }
    public decimal TeslimAlinanMiktar { get; set; }
    public GridSevkKaydiDurum Durum { get; set; } = GridSevkKaydiDurum.Yolda;

    /// <summary>
    /// Partisi kapandı (temizlendi, yerine yeni parti açıldı ya da satırı silindi): kayıt artık satırın açık partisi
    /// sayılmaz. Bir partinin bütün kayıtlarında aynıdır.
    /// </summary>
    public bool PartiKapandi { get; set; }

    public DateTime SevkTarihi { get; set; }

    /// <summary>Kaydı oluşturan işlemin kullanıcısı (yalnız iz; kullanıcı tablosuna bağ kurulmaz).</summary>
    public int? SevkEdenKullaniciId { get; set; }

    /// <summary>
    /// Kaydın Geri Alındı'ya geçtiği an (çıkarsa boşalır). İrsaliyenin "kesildikten sonra geri alınan kalemler" bölümü bu
    /// anı kesimle karşılaştırır; sonraki başka yazımlar (parti kapanışı) bunu değiştirmez.
    /// </summary>
    public DateTime? GeriAlinmaTarihi { get; set; }

    /// <summary>Kayıt, irsaliyesi kesilmiş (yola çıkmış) sefere sonradan eklendi; irsaliyede işaretlenir.</summary>
    public bool IrsaliyeSonrasiEklendi { get; set; }

    /// <summary>Kaydın sefere sonradan eklendiği ya da sefer ekranından bağlandığı an.</summary>
    public DateTime? SefereEklenmeTarihi { get; set; }

    /// <summary>Sefere sonradan ekleyen ya da bağlayan kullanıcı (yalnız iz; kullanıcı tablosuna bağ kurulmaz).</summary>
    public int? SefereEkleyenKullaniciId { get; set; }

    /// <summary>
    /// Kaydın irsaliyeye girdiği revizyon (Grid Nakliye Faz 5): irsaliye kesiminde girenler 0, mevcut irsaliyeye sonradan
    /// eklenenler eklendikleri revizyon. Sefersiz kayıtta ve Faz 5 öncesi sonradan eklenmiş kayıtta boştur (tahmin yapılmaz).
    /// "Rev. N ekleri" Excel'i bu alanla süzülür.
    /// </summary>
    public int? EklendigiRevizyonNo { get; set; }

    public virtual GridSeferi? GridSeferi { get; set; }
    public virtual CekiSatiri? CekiSatiri { get; set; }
    public virtual Proje? Proje { get; set; }
}

/// <summary>
/// Mevcut (kesilmiş) irsaliyeye bir ek işlemi (Grid Nakliye Faz 5): tekrar anahtarı ve istek özeti burada tutulur; aynı
/// anahtar ve aynı gövdeyle gelen ikinci istek ikinci kez eklemez (aynı seferi döndürür), farklı gövdeyle 409. Ek, seferin
/// irsaliye revizyonunu bir artırır; <see cref="RevizyonNo"/> eklenen kayıtların <see cref="GridSevkKaydi.EklendigiRevizyonNo"/>
/// değeridir. Silinmez.
/// </summary>
public class GridIrsaliyeEki : BaseEntity
{
    public int GridSeferiId { get; set; }
    public Guid IslemAnahtari { get; set; }
    public string IstekHash { get; set; } = string.Empty;

    /// <summary>Ekle oluşan irsaliye revizyonu (en az 1).</summary>
    public int RevizyonNo { get; set; }

    /// <summary>Eki yapan kullanıcı (yalnız iz; kullanıcı tablosuna bağ kurulmaz).</summary>
    public int? KullaniciId { get; set; }

    public virtual GridSeferi GridSeferi { get; set; } = null!;
}
