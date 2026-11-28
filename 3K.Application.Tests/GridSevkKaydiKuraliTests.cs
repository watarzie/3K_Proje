using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;

namespace _3K.Application.Tests;

/// <summary>
/// Grid sevk kaydı kuralı (Grid Nakliye Faz 2), veritabanısız. Uzlaştırma commit sonrası satırın GÜNCEL değerleriyle
/// yapılır; ipucu (<see cref="GridSevkIpucu"/>) yalnız yeni partiyi ve yeni kaydın seferini/türünü belirler. Senaryolar:
/// yeni parti, aynı partide mutlak düzeltme (G-031 artırma ve azaltma), kaydı olmayan eski parti, devam partileri, FIFO
/// teslim dağıtımı, erken sonuç, 3K geri almasıyla yeniden açılma, parti temizleme ve aynı uzlaştırmanın tekrarının
/// (ters sıra) hiçbir şey yazmaması.
/// </summary>
public sealed class GridSevkKaydiKuraliTests
{
    private const int SeferA = 11, SeferB = 12, SeferC = 13;

    private static GridSevkPartiDegerleri Parti(decimal? miktar, decimal? karsilanan = 0m, bool? erken = false,
        UcKDurum ucK = UcKDurum.Bekliyor, decimal gelen = 0m) => new(miktar, karsilanan, erken, (int)ucK, gelen);

    private static GridSevkKaydi Kayit(int id, int partiNo, decimal miktar, int? sefer,
        GridSevkKaydiDurum durum = GridSevkKaydiDurum.Yolda, decimal alinan = 0m,
        GridSevkPartiTuru tur = GridSevkPartiTuru.IlkSevk, bool kapandi = false) => new()
    {
        Id = id, PartiNo = partiNo, Miktar = miktar, GridSeferiId = sefer, Durum = durum, TeslimAlinanMiktar = alinan,
        PartiTuru = tur, PartiKapandi = kapandi
    };

    /// <summary>Kaydetme anındaki eski → yeni geçişin ipucu (interceptor'ın yakaladığı).</summary>
    private static GridSevkIpucu Ipucu(GridSevkPartiDegerleri eski, GridSevkPartiDegerleri yeni,
        GridSevkPartiTuru? sevk = null, int? sefer = null) => GridSevkIpucu.Yakala(eski, yeni, sevk, sefer);

    /// <summary>Miktar değiştirmeyen, sefer ve tür vermeyen ipucu (ör. 3K işlemi): yalnız güncel durum uzlaştırılır.</summary>
    private static GridSevkIpucu Degismedi => GridSevkIpucu.Degismedi(Parti(null, null, null));

    private static decimal EtkinToplam(IEnumerable<GridSevkKaydi> kayitlar) =>
        kayitlar.Where(GridSevkKaydiKurali.Etkin).Sum(k => k.Miktar);

    [Fact]
    public void Ipucu_YeniPartiYalnizDevamTurundeYaDaOncekiPartiYokken()
    {
        // İlk sevk: önceki parti yok → yeni parti.
        Assert.Equal(new GridSevkIpucu(true, true, SeferA, GridSevkPartiTuru.IlkSevk, Parti(10m)),
            Ipucu(Parti(null, null, null), Parti(10m), GridSevkPartiTuru.IlkSevk, SeferA));
        // G-031: önceki parti varken İlk Sevk türüyle yeniden yazmak aynı partinin düzeltmesidir.
        Assert.Equal(new GridSevkIpucu(true, false, SeferB, GridSevkPartiTuru.IlkSevk, Parti(10m)),
            Ipucu(Parti(6m), Parti(10m), GridSevkPartiTuru.IlkSevk, SeferB));
        // Devam türü her zaman yeni parti açar (miktar aynı olsa da).
        Assert.True(Ipucu(Parti(5m, null, null, UcKDurum.Gelmedi), Parti(5m), GridSevkPartiTuru.YenidenSevk).YeniParti);
        // Sevk komutu dışındaki yol: miktar değişikliği düzeltmedir; sefer ve tür yoktur.
        Assert.Equal(new GridSevkIpucu(true, false, null, null, Parti(6m, 6m)), Ipucu(Parti(10m), Parti(6m, 6m), null, SeferA));
        // ... önceki parti yokken yazılan parti yine yeni partidir.
        Assert.True(Ipucu(Parti(null, null, null), Parti(6m, 6m)).YeniParti);
        // Temizleme yeni parti değildir.
        Assert.False(Ipucu(Parti(10m), Parti(null, null, null), GridSevkPartiTuru.IlkSevk).YeniParti);
        // Birleştirme: değişiklikler birleşir, sefer ve tür son sevkten gelir.
        var birlesik = new GridSevkIpucu(false, true, SeferA, GridSevkPartiTuru.YenidenSevk, Parti(3m))
            .Birlestir(new(true, false, null, null, Parti(4m)));
        Assert.Equal(new GridSevkIpucu(true, true, SeferA, GridSevkPartiTuru.YenidenSevk, Parti(4m)), birlesik);
        // Tazelik değerlere bakar: ipucunun yazdığı parti alanları güncelle aynıysa tazedir (saat kullanılmaz).
        Assert.True(Ipucu(Parti(6m), Parti(10m)).Taze(Parti(10m)));
        Assert.False(Ipucu(Parti(6m), Parti(10m)).Taze(Parti(10m, 3m)));
        Assert.False(Ipucu(Parti(6m), Parti(10m)).Taze(Parti(12m)));
    }

    [Fact]
    public void IlkSevk_KayitYokken_PartiMiktariKadarTekKayitSeciliSefere()
    {
        var karar = GridSevkKaydiKurali.Uzlastir(Parti(10m), [], Ipucu(Parti(null, null, null), Parti(10m), GridSevkPartiTuru.IlkSevk, SeferA));

        var yeni = Assert.Single(karar.Yeni);
        Assert.Equal((1, GridSevkPartiTuru.IlkSevk, 10m, 0m, GridSevkKaydiDurum.Yolda, (int?)SeferA, false),
            (yeni.PartiNo, yeni.PartiTuru, yeni.Miktar, yeni.TeslimAlinanMiktar, yeni.Durum, yeni.GridSeferiId, yeni.PartiKapandi));
        Assert.Empty(karar.Degisen);
    }

    /// <summary>Sevk komutu dışındaki yol önceki parti yokken parti yazarsa kayıt sefersizdir; tür ilk partide İlk Sevk.</summary>
    [Fact]
    public void SevkKomutuDisindakiYol_SefersizVeIlkPartideIlkSevk_SonrakindeBilinmiyor()
    {
        var ilk = Assert.Single(GridSevkKaydiKurali.Uzlastir(Parti(4m, 4m), [], Ipucu(Parti(null, null, null), Parti(4m, 4m))).Yeni);
        Assert.Equal((1, GridSevkPartiTuru.IlkSevk, (int?)null, GridSevkKaydiDurum.TeslimAlindi), (ilk.PartiNo, ilk.PartiTuru, ilk.GridSeferiId, ilk.Durum));

        var kapali = Kayit(1, 1, 4m, SeferA, GridSevkKaydiDurum.TeslimAlindi, 4m, kapandi: true);
        var sonraki = Assert.Single(GridSevkKaydiKurali.Uzlastir(Parti(3m), [kapali], Ipucu(Parti(null, null, null), Parti(3m))).Yeni);
        Assert.Equal((2, GridSevkPartiTuru.Bilinmiyor), (sonraki.PartiNo, sonraki.PartiTuru));
    }

    /// <summary>G-031: 10'un 6'sı A'da, 3K almadan 10'a düzeltme B seçiliyken → fark 4 B'ye; parti numarası ve türü aynı.</summary>
    [Fact]
    public void MutlakDuzeltme_Artirma_FarkSeciliSefereYeniKayit()
    {
        var a = Kayit(1, 1, 6m, SeferA);
        var karar = GridSevkKaydiKurali.Uzlastir(Parti(10m), [a], Ipucu(Parti(6m), Parti(10m), GridSevkPartiTuru.IlkSevk, SeferB));

        var b = Assert.Single(karar.Yeni);
        Assert.Equal((1, GridSevkPartiTuru.IlkSevk, 4m, (int?)SeferB, GridSevkKaydiDurum.Yolda),
            (b.PartiNo, b.PartiTuru, b.Miktar, b.GridSeferiId, b.Durum));
        Assert.Empty(karar.Degisen);
        Assert.Equal(10m, EtkinToplam([a, b]));
    }

    /// <summary>G-031/G-033: azalış en yeni kayıttan düşülür; tamamı düşülen kayıt Geri Alındı olur, miktarı iz için kalır.</summary>
    [Fact]
    public void MutlakDuzeltme_Azaltma_EnYenidenDusulur_SifirlananGeriAlinir()
    {
        var a = Kayit(1, 1, 6m, SeferA);
        var b = Kayit(2, 1, 4m, SeferB);

        var ilk = GridSevkKaydiKurali.Uzlastir(Parti(7m), [a, b], Ipucu(Parti(10m), Parti(7m), GridSevkPartiTuru.IlkSevk));
        Assert.Empty(ilk.Yeni);
        Assert.Equal([b], ilk.Degisen);
        Assert.Equal((6m, 1m, GridSevkKaydiDurum.Yolda), (a.Miktar, b.Miktar, b.Durum));

        GridSevkKaydiKurali.Uzlastir(Parti(5m), [a, b], Ipucu(Parti(7m), Parti(5m)));
        Assert.Equal((5m, GridSevkKaydiDurum.Yolda, 1m, GridSevkKaydiDurum.GeriAlindi), (a.Miktar, a.Durum, b.Miktar, b.Durum));
        Assert.Equal(5m, EtkinToplam([a, b]));

        // 3→3 gibi aynı değerin tekrarı hiçbir kaydı değiştirmez (idempotent).
        Assert.True(GridSevkKaydiKurali.Uzlastir(Parti(5m), [a, b], Ipucu(Parti(5m), Parti(5m), GridSevkPartiTuru.IlkSevk, SeferC)).BosMu);
    }

    /// <summary>
    /// Kaydı olmayan eski parti: miktar değişmeden (yalnız 3K işlemi ya da aynı miktarın tekrarı) kayıt yazılmaz; miktar
    /// ilk kez değişince toplam 0 sayılır ve tam miktar kadar kayıt yazılır.
    /// </summary>
    [Fact]
    public void KayitsizEskiParti_MiktarIlkKezDegisinceKayitGirer()
    {
        Assert.True(GridSevkKaydiKurali.Uzlastir(Parti(5m), [], Ipucu(Parti(5m, null, null), Parti(5m), GridSevkPartiTuru.IlkSevk, SeferA)).BosMu);
        Assert.True(GridSevkKaydiKurali.Uzlastir(Parti(5m, 5m, false, UcKDurum.TamGeldi, 5m), [],
            Ipucu(Parti(5m, null, null), Parti(5m, 5m, false, UcKDurum.TamGeldi, 5m))).BosMu);

        var artan = Assert.Single(GridSevkKaydiKurali.Uzlastir(Parti(8m), [], Ipucu(Parti(5m, null, null), Parti(8m), GridSevkPartiTuru.IlkSevk, SeferA)).Yeni);
        Assert.Equal((1, 8m, (int?)SeferA, GridSevkPartiTuru.IlkSevk), (artan.PartiNo, artan.Miktar, artan.GridSeferiId, artan.PartiTuru));
    }

    /// <summary>3K Eksik Geldi 7 (erken sonuç): karşılanan eskiden yeniye dağıtılır; ikinci uzlaştırma bir şey yazmaz.</summary>
    [Fact]
    public void Karsilama_FifoDagitilir_ErkenSonuctaKalanEksikTeslim_TekrarYazmaz()
    {
        var a = Kayit(1, 1, 6m, SeferA);
        var b = Kayit(2, 1, 4m, SeferB);
        var guncel = Parti(10m, 7m, true, UcKDurum.EksikGeldi, 7m);

        var karar = GridSevkKaydiKurali.Uzlastir(guncel, [a, b], Degismedi);

        Assert.Empty(karar.Yeni);
        Assert.Equal((6m, GridSevkKaydiDurum.TeslimAlindi), (a.TeslimAlinanMiktar, a.Durum));
        Assert.Equal((1m, GridSevkKaydiDurum.EksikTeslim), (b.TeslimAlinanMiktar, b.Durum));
        Assert.Equal(10m, EtkinToplam([a, b]));
        Assert.True(GridSevkKaydiKurali.Uzlastir(guncel, [a, b], Degismedi).BosMu);
    }

    [Fact]
    public void Karsilama_ErkenSonucSifirla_TeslimAlinmadi_AcikPartideYolda()
    {
        var a = Kayit(1, 1, 6m, SeferA);
        var b = Kayit(2, 1, 4m, SeferB);
        GridSevkKaydiKurali.Uzlastir(Parti(10m, 0m, true, UcKDurum.Gelmedi), [a, b], Degismedi);
        Assert.Equal((GridSevkKaydiDurum.TeslimAlinmadi, GridSevkKaydiDurum.TeslimAlinmadi), (a.Durum, b.Durum));

        GridSevkKaydiKurali.Uzlastir(Parti(10m, 8m), [a, b], Degismedi);
        Assert.Equal((6m, GridSevkKaydiDurum.TeslimAlindi, 2m, GridSevkKaydiDurum.Yolda),
            (a.TeslimAlinanMiktar, a.Durum, b.TeslimAlinanMiktar, b.Durum));
    }

    /// <summary>3K tam geldi → Teslim Alındı; 3K sıfırlama partiyi yeniden açınca kayıtlar Yolda'ya döner.</summary>
    [Fact]
    public void UcKTamGeldi_SonraGeriAlma_KayitlarYoldayaDoner()
    {
        var a = Kayit(1, 1, 6m, SeferA);
        var b = Kayit(2, 1, 4m, SeferB);

        GridSevkKaydiKurali.Uzlastir(Parti(10m, 10m, false, UcKDurum.TamGeldi, 10m), [a, b], Degismedi);
        Assert.Equal((GridSevkKaydiDurum.TeslimAlindi, 6m, GridSevkKaydiDurum.TeslimAlindi, 4m),
            (a.Durum, a.TeslimAlinanMiktar, b.Durum, b.TeslimAlinanMiktar));

        var geriAlma = GridSevkKaydiKurali.Uzlastir(Parti(10m), [a, b], Degismedi);
        Assert.Empty(geriAlma.Yeni);
        Assert.Equal(2, geriAlma.Degisen.Count);
        Assert.Equal((GridSevkKaydiDurum.Yolda, 0m, GridSevkKaydiDurum.Yolda, 0m),
            (a.Durum, a.TeslimAlinanMiktar, b.Durum, b.TeslimAlinanMiktar));
    }

    /// <summary>G-112: sayaçsız eski partide 3K Tam Geldi ve gelen = parti ise parti karşılanmış sayılır.</summary>
    [Fact]
    public void EskiTamGeldiIstisnasi_SayacsizPartiKarsilanmisSayilir()
    {
        var a = Kayit(1, 1, 5m, null);
        GridSevkKaydiKurali.Uzlastir(Parti(5m, null, null, UcKDurum.TamGeldi, 5m), [a], Degismedi);
        Assert.Equal((GridSevkKaydiDurum.TeslimAlindi, 5m), (a.Durum, a.TeslimAlinanMiktar));
    }

    /// <summary>Erken sonuçlanmış partinin yeniden sevki (devam): eski kayıtlar son hâlinde kapanır, yeni parti numarası seçili sefere.</summary>
    [Fact]
    public void DevamPartisi_YeniPartiNo_EskiKayitlarSonHalindeKapanir()
    {
        var a = Kayit(1, 1, 6m, SeferA, GridSevkKaydiDurum.TeslimAlindi, 6m);
        var b = Kayit(2, 1, 4m, SeferB, GridSevkKaydiDurum.EksikTeslim, 1m);

        var karar = GridSevkKaydiKurali.Uzlastir(Parti(3m, 0m, false, UcKDurum.Bekliyor, 7m), [a, b],
            Ipucu(Parti(10m, 7m, true, UcKDurum.EksikGeldi, 7m), Parti(3m, 0m, false, UcKDurum.Bekliyor, 7m), GridSevkPartiTuru.YenidenSevk, SeferC));

        var c = Assert.Single(karar.Yeni);
        Assert.Equal((2, GridSevkPartiTuru.YenidenSevk, 3m, (int?)SeferC, GridSevkKaydiDurum.Yolda),
            (c.PartiNo, c.PartiTuru, c.Miktar, c.GridSeferiId, c.Durum));
        Assert.Equal((GridSevkKaydiDurum.TeslimAlindi, GridSevkKaydiDurum.EksikTeslim, true, true),
            (a.Durum, b.Durum, a.PartiKapandi, b.PartiKapandi));
    }

    /// <summary>Devam türü veri aynı partiye benzese de yeni parti açar (sayaçsız eski Gelmedi partisinin yeniden sevki).</summary>
    [Fact]
    public void DevamTuru_VeriAyniPartiyeBenzese_DeYeniPartiAcar()
    {
        var eski = Kayit(1, 1, 5m, SeferA);
        var karar = GridSevkKaydiKurali.Uzlastir(Parti(5m), [eski],
            Ipucu(Parti(5m, null, null, UcKDurum.Gelmedi), Parti(5m), GridSevkPartiTuru.YenidenSevk, SeferB));

        var yeni = Assert.Single(karar.Yeni);
        Assert.Equal((2, GridSevkPartiTuru.YenidenSevk, 5m), (yeni.PartiNo, yeni.PartiTuru, yeni.Miktar));
        Assert.Equal((GridSevkKaydiDurum.TeslimAlinmadi, true), (eski.Durum, eski.PartiKapandi));
    }

    /// <summary>
    /// Sevk komutu dışındaki yol (saha ürün güncellemesi) miktarı ardışık iki kez değiştirse de tek partide kalır:
    /// her düzenleme aynı partinin düzeltmesidir.
    /// </summary>
    [Fact]
    public void SevkDisiYol_ArdisikDuzenlemeler_TekPartideKalir()
    {
        var ilk = Assert.Single(GridSevkKaydiKurali.Uzlastir(Parti(6m, 6m), [], Ipucu(Parti(null, null, null), Parti(6m, 6m))).Yeni);
        ilk.Id = 1;
        var ikinci = GridSevkKaydiKurali.Uzlastir(Parti(8m, 8m), [ilk], Ipucu(Parti(6m, 6m), Parti(8m, 8m)));
        var ek = Assert.Single(ikinci.Yeni);
        Assert.Equal((1, 2m, GridSevkKaydiDurum.TeslimAlindi), (ek.PartiNo, ek.Miktar, ek.Durum));
        var ucuncu = GridSevkKaydiKurali.Uzlastir(Parti(7m, 7m), [ilk, ek], Ipucu(Parti(8m, 8m), Parti(7m, 7m)));
        Assert.Empty(ucuncu.Yeni);
        Assert.Equal((6m, 1m), (ilk.Miktar, ek.Miktar));
        Assert.Equal(7m, EtkinToplam([ilk, ek]));
    }

    /// <summary>
    /// Normal sıra, uzlaştırma sürerken sonraki commit: ilk commit (sevk 6, sefer A) uzlaşırken satır henüz 6'dır; sonraki
    /// commit (10'a düzeltme, sefer B) uzlaşınca ipucu tazedir (yazdığı değerler güncelle aynı) ve fark 4 B'ye yazılır.
    /// Kaydın oluşma zamanı sonuca girmez.
    /// </summary>
    [Fact]
    public void NormalSira_SonrakiCommitinIpucuTaze_FarkSeferineYazilir()
    {
        var ilk = Assert.Single(GridSevkKaydiKurali.Uzlastir(Parti(6m), [],
            Ipucu(Parti(null, null, null), Parti(6m), GridSevkPartiTuru.IlkSevk, SeferA)).Yeni);
        ilk.Id = 1;
        ilk.CreatedDate = DateTime.MaxValue;

        var ek = Assert.Single(GridSevkKaydiKurali.Uzlastir(Parti(10m), [ilk],
            Ipucu(Parti(6m), Parti(10m), GridSevkPartiTuru.IlkSevk, SeferB)).Yeni);
        Assert.Equal([(6m, (int?)SeferA), (4m, SeferB)], new[] { ilk, ek }.Select(k => (k.Miktar, k.GridSeferiId)));
    }

    /// <summary>
    /// Ters sıra: sonraki commit (10'a düzeltme, sefer B) önce uzlaşıp 10'luk partiyi açtı. Gecikmiş ilk uzlaştırmanın
    /// "yeni parti" ipucu (yazdığı değer 6) güncel durumla (10) uyuşmadığı için eskidir: ikinci parti açılmaz.
    /// </summary>
    [Fact]
    public void TersSira_EskimisYeniPartiIpucu_IkinciPartiAcmaz()
    {
        var sonrakininKaydi = Kayit(1, 1, 10m, SeferB);

        var karar = GridSevkKaydiKurali.Uzlastir(Parti(10m), [sonrakininKaydi],
            Ipucu(Parti(null, null, null), Parti(6m), GridSevkPartiTuru.IlkSevk, SeferA));

        Assert.True(karar.BosMu);
        Assert.Equal((10m, (int?)SeferB, false), (sonrakininKaydi.Miktar, sonrakininKaydi.GridSeferiId, sonrakininKaydi.PartiKapandi));
    }

    /// <summary>
    /// Taze miktar ipucu yokken tutarsız kalan parti (sıra dışı ya da başarısız uzlaştırma): toplam sefersiz onarılır ve
    /// karşılama dağıtılır. Gecikmiş düzeltme ipucu artık eskidir (karşılanan değişti) ve bir şey yazmaz; ters sırada
    /// sefer dağılımı kaybolabilir, parti toplamı kaybolmaz.
    /// </summary>
    [Fact]
    public void TazeMiktarIpucuYokken_TutarsizParti_SefersizOnarilir_KarsilamaDagitilir()
    {
        var a = Kayit(1, 1, 6m, SeferA);
        var onarim = GridSevkKaydiKurali.Uzlastir(Parti(10m, 3m), [a], Degismedi);
        var ek = Assert.Single(onarim.Yeni);
        Assert.Equal((4m, (int?)null, 1), (ek.Miktar, ek.GridSeferiId, ek.PartiNo));
        Assert.Equal((3m, GridSevkKaydiDurum.Yolda), (a.TeslimAlinanMiktar, a.Durum));

        var gecikmis = GridSevkKaydiKurali.Uzlastir(Parti(10m, 3m), [a, ek], Ipucu(Parti(6m), Parti(10m), GridSevkPartiTuru.IlkSevk, SeferB));
        Assert.True(gecikmis.BosMu);
        Assert.Equal(10m, EtkinToplam([a, ek]));
    }

    /// <summary>Grid Gelmedi / İptal / sıfırlama: hiç alınmamış kayıt Geri Alındı; parti kapanır, tekrar bir şey yazmaz.</summary>
    [Fact]
    public void PartiTemizlendi_KarsilanmamisKayitlarGeriAlinir()
    {
        var a = Kayit(1, 1, 6m, SeferA);
        var b = Kayit(2, 1, 4m, SeferB);

        var karar = GridSevkKaydiKurali.Uzlastir(Parti(null, null, null), [a, b], Ipucu(Parti(10m), Parti(null, null, null)));

        Assert.Empty(karar.Yeni);
        Assert.Equal((GridSevkKaydiDurum.GeriAlindi, 6m, GridSevkKaydiDurum.GeriAlindi, 4m, true), (a.Durum, a.Miktar, b.Durum, b.Miktar, a.PartiKapandi));
        Assert.Equal(0m, EtkinToplam([a, b]));
        Assert.True(GridSevkKaydiKurali.Uzlastir(Parti(null, null, null), [a, b], Degismedi).BosMu);
    }

    /// <summary>Karşılanmış kısmı olan partinin temizlenmesi: son uzlaştırılan teslim kalır (Teslim Alındı / Eksik Teslim).</summary>
    [Fact]
    public void KarsilanmisKismiOlanPartiTemizlendi_AlinanKisimKalir()
    {
        var a = Kayit(1, 1, 6m, SeferA, GridSevkKaydiDurum.TeslimAlindi, 6m);
        var b = Kayit(2, 1, 4m, SeferB, GridSevkKaydiDurum.Yolda, 1m);
        var c = Kayit(3, 1, 2m, SeferC);

        GridSevkKaydiKurali.Uzlastir(Parti(null, null, null), [a, b, c], Degismedi);

        Assert.Equal((GridSevkKaydiDurum.TeslimAlindi, 6m), (a.Durum, a.TeslimAlinanMiktar));
        Assert.Equal((GridSevkKaydiDurum.EksikTeslim, 1m), (b.Durum, b.TeslimAlinanMiktar));
        Assert.Equal((GridSevkKaydiDurum.GeriAlindi, 0m), (c.Durum, c.TeslimAlinanMiktar));
        Assert.All(new[] { a, b, c }, k => Assert.True(k.PartiKapandi));
    }

    /// <summary>
    /// Kapanmış partiden sonra (temizlenmiş ama alınan kısmı kalmış) sevk dışı bir yolun yazdığı parti, kapalı kayıtların
    /// düzeltmesi sayılmaz: yeni parti açılır.
    /// </summary>
    [Fact]
    public void KapanmisPartidenSonraYazilanParti_YeniPartidir()
    {
        var kapali = Kayit(1, 1, 6m, SeferA, GridSevkKaydiDurum.EksikTeslim, 2m, kapandi: true);
        var yeni = Assert.Single(GridSevkKaydiKurali.Uzlastir(Parti(4m), [kapali], new GridSevkIpucu(true, false, null, null, Parti(4m))).Yeni);
        Assert.Equal((2, 4m), (yeni.PartiNo, yeni.Miktar));
        Assert.Equal(GridSevkKaydiDurum.EksikTeslim, kapali.Durum);
        // Miktar değişmediyse (yalnız 3K işlemi) kapalı partiye kayıt eklenmez.
        Assert.True(GridSevkKaydiKurali.Uzlastir(Parti(4m, 1m), [kapali], Degismedi).BosMu);
    }

    [Fact]
    public void SilinenSatirDurumu_TeslimeGore()
    {
        Assert.Equal(GridSevkKaydiDurum.GeriAlindi, GridSevkKaydiKurali.SilinenSatirDurumu(5m, 0m));
        Assert.Equal(GridSevkKaydiDurum.EksikTeslim, GridSevkKaydiKurali.SilinenSatirDurumu(5m, 2m));
        Assert.Equal(GridSevkKaydiDurum.TeslimAlindi, GridSevkKaydiKurali.SilinenSatirDurumu(5m, 5m));
    }

    /// <summary>Kural yalnız en büyük parti numaralı kayıtlarla çalışır; eski partinin kayıtlarına dokunmaz.</summary>
    [Fact]
    public void EskiPartiKayitlari_AktifPartiDisindaKalir()
    {
        var eski = Kayit(1, 1, 4m, SeferA, GridSevkKaydiDurum.TeslimAlindi, 4m, kapandi: true);
        var aktif = Kayit(2, 2, 3m, SeferB, tur: GridSevkPartiTuru.ParcaliDevam);

        var karar = GridSevkKaydiKurali.Uzlastir(Parti(5m), [eski, aktif], Ipucu(Parti(3m), Parti(5m), GridSevkPartiTuru.IlkSevk, SeferC));

        var ek = Assert.Single(karar.Yeni);
        Assert.Equal((2, GridSevkPartiTuru.ParcaliDevam, 2m), (ek.PartiNo, ek.PartiTuru, ek.Miktar));
        Assert.Equal((GridSevkKaydiDurum.TeslimAlindi, 4m), (eski.Durum, eski.Miktar));
    }

    /// <summary>Ondalıklı miktar (G-034) kayıtlarda da kaybolmaz.</summary>
    [Fact]
    public void OndalikliMiktar_Korunur()
    {
        var a = Kayit(1, 1, 1.2345m, SeferA);
        var ek = Assert.Single(GridSevkKaydiKurali.Uzlastir(Parti(2.5m), [a], Ipucu(Parti(1.2345m), Parti(2.5m), GridSevkPartiTuru.IlkSevk, SeferB)).Yeni);
        Assert.Equal(1.2655m, ek.Miktar);
    }
}
