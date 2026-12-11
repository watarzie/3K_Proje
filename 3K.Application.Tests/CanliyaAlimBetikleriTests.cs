using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using _3K.Core.Constants;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Models;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Services.Finans;

namespace _3K.Application.Tests;

/// <summary>
/// Canlıya alım provası: bu sürümün veritabanı betikleri (README sıra 22 <c>20261021_02_Sahadan_Sahaya_Tasima.sql</c>,
/// 23 <c>20261023_01_Grid_Saha_Gorunumu_Yetkisi.sql</c>, 24 <c>20261023_02_Sevk_Sonrasi_Duzeltme.sql</c>,
/// 25 <c>20261024_01_Proje_Baglanti_Turu.sql</c>, 26 <c>20261024_02_Barkod_Urun_Arama_Yetkisi.sql</c>,
/// 27 <c>20261024_03_Sandik_Acilis_Kapanis_Gecmisi.sql</c>, 28 <c>20261025_01_Giris_Kilidi.sql</c>,
/// 29 <c>20261026_01_Barkod_Etiket_Yetkisi.sql</c>; hepsi <c>uygulandi/2026-10/</c> altında; 34
/// <c>uygulandi/2026-11/20261112_01_Saha_Iptal_Proje_Sevk_Durumu.sql</c>; 30 <c>uygulandi/2026-11/20261105_01_Yuk_Turu.sql</c>,
/// 31 <c>uygulandi/2026-11/20261105_02_Yukleme_Planlama.sql</c>, 32 <c>uygulandi/2026-11/20261105_03_Yukleme_Yerlesim.sql</c>,
/// 33 <c>uygulandi/2026-11/20261109_01_Arac_Yukleme.sql</c>, 35
/// <c>uygulandi/2026-11/20261117_01_Saha_Kapanis_Proje_Sevk_Durumu.sql</c>, 36
/// <c>uygulandi/2026-11/20261119_01_Geri_Gonderim_Sevk_Partisi_Sayaci.sql</c>, 37 <c>uygulandi/2026-11/20261119_02_Yukleme_Arac_Aileleri.sql</c>,
/// 38 <c>uygulandi/2026-11/20261123_01_Ic_Sandik_Tipi_Aktif.sql</c>; 39 <c>uygulandi/2026-12/20261126_01_Finans_OzelIs_Agirlik.sql</c>,
/// 40 <c>uygulandi/2026-12/20261127_01_Arac_Sofor_Tanimlari.sql</c>, 41 <c>uygulandi/2026-12/20261127_02_Grid_Seferleri.sql</c>,
/// 42 <c>uygulandi/2026-12/20261128_01_Grid_Irsaliye.sql</c>, 43 <c>uygulandi/2026-12/20261128_02_Sandik_Kalite_Onayi.sql</c>,
/// 44 <c>uygulandi/2026-12/20261203_01_Grid_Irsaliye_Sahadan.sql</c>, 45 <c>uygulandi/2026-12/20261204_01_Grid_Sandik_Kapat_Yetkisi.sql</c>,
/// 46 <c>uygulandi/2026-12/20261204_02_Sandik_Malzeme_Kullanimi.sql</c>, 47 <c>uygulandi/2026-12/20261204_03_UcK_Saha_Gorunumu_Yetkisi.sql</c>,
/// 48 <c>uygulandi/2026-12/20261205_01_Proje_Mudurleri.sql</c>, 49 <c>uygulandi/2026-12/20261206_01_Sandik_Kalite_Kontrol_Maddeleri.sql</c>,
/// 50 <c>uygulandi/2026-12/20261206_02_Sandik_Kalite_Sonucu_Gunluk_Takip.sql</c>, 51 <c>uygulandi/2026-12/20261208_01_Ambalaj_Sekme_Yetkisine_Gecis.sql</c>,
/// 52 <c>uygulandi/2026-12/20261208_02_Grid_Sandik_Kalite_Onayi_Yetkisi.sql</c>, 53 <c>uygulandi/2026-12/20261210_01_Finans_M3_Fiyat_Basamagi.sql</c>,
/// 54 <c>bekleyen/20261211_01_Finans_Satir_Yuvarlama_Farki.sql</c>, 55 <c>bekleyen/20261211_02_Onay_Gecmisi_Tumu_Yetkisi.sql</c>)
/// önceki sürümün şemasında çalıştırılır. Sonuç şeması EF modeliyle
/// aynıdır (kolon, kısıt, ON DELETE kuralı, indeks). Betiklerin tekrarı hiçbir şeyi değiştirmez: var olan taşıma izi ve
/// verilmiş izinler korunur. Salt okunur durum sorgusu (<c>kontrol/Betik_Durumu.sql</c>) klasördeki her betiği listeler
/// ve öncesini/sonrasını doğru gösterir. 1–20 numaralı betikler canlıya uygulanıp depodan kaldırıldığı için burada yoktur.
/// </summary>
public sealed class CanliyaAlimBetikleriTests
{
    /// <summary>30–33: yükleme simülasyonu betikleri; kayıt bloğuyla yazıldıkları için kendi kayıtlarını bırakırlar. Statik başlatma sırası için listeden önce tanımlıdır.</summary>
    private static readonly string[] YuklemeBetikleri =
        ["20261105_01_Yuk_Turu", "20261105_02_Yukleme_Planlama", "20261105_03_Yukleme_Yerlesim", "20261109_01_Arac_Yukleme"];

    /// <summary>37: araç aileleri ve tip sadelik sırası (36'dan sonra, ad sırasıyla).</summary>
    private const string AracAileleriBetigi = "20261119_02_Yukleme_Arac_Aileleri";

    /// <summary>38: iç sandık tipine aktif/pasif durumu (AmbalajIcSandikSablonlari.Aktif).</summary>
    private const string IcSandikTipiBetigi = "20261123_01_Ic_Sandik_Tipi_Aktif";

    /// <summary>39: tek seferlik işte sandık net/brüt ağırlığı (FinansIsKayitlari.NetKg, GrossKg).</summary>
    private const string OzelIsAgirlikBetigi = "20261126_01_Finans_OzelIs_Agirlik";

    /// <summary>40: Grid Nakliye araç ve şoför tanımları (Araclar, Soforler) ve modül izinleri (5269, 5270).</summary>
    private const string AracSoforBetigi = "20261127_01_Arac_Sofor_Tanimlari";

    /// <summary>41: Grid Nakliye seferleri ve sevk kayıtları (GridSeferleri, GridSevkKayitlari) ve ekran izni (5271).</summary>
    private const string GridSeferleriBetigi = "20261127_02_Grid_Seferleri";

    /// <summary>42: Grid sefer irsaliyesi (irsaliye no/tarih/revizyon, irsaliye sonrası ek izi) ve irsaliye izni (5272).</summary>
    private const string GridIrsaliyeBetigi = "20261128_01_Grid_Irsaliye";

    /// <summary>43: sandık kalite onayı (SandikKaliteOnaylari) ve işlem izni (5273, kök düzeyde, rotasız).</summary>
    private const string SandikKaliteOnayiBetigi = "20261128_02_Sandik_Kalite_Onayi";

    /// <summary>44: Grid Sahası irsaliyesi (tekrar anahtarı, eklendiği revizyon, irsaliye ekleri) ve Yükleniyor sefer geçişi.</summary>
    private const string GridIrsaliyeSahadanBetigi = "20261203_01_Grid_Irsaliye_Sahadan";

    /// <summary>45: Grid'den sandık kapatma işlem izni (5274, kök düzeyde, rotasız); şema değişikliği yok.</summary>
    private const string GridSandikKapatBetigi = "20261204_01_Grid_Sandik_Kapat_Yetkisi";

    /// <summary>46: sandık malzeme kullanımı (SandikMalzemeKullanimlari) ve izni (5275, kök düzeyde, rotasız).</summary>
    private const string SandikMalzemeBetigi = "20261204_02_Sandik_Malzeme_Kullanimi";

    /// <summary>47: 3K Sahası ekran izni (5276, Sandık Yönetimi altında, rotasız); şema değişikliği yok.</summary>
    private const string UcKSahaBetigi = "20261204_03_UcK_Saha_Gorunumu_Yetkisi";

    /// <summary>
    /// 48: proje müdürü = kullanıcı (Projeler.ProjeMuduruKullaniciId, ProjeMuduruYazilislari) ve izinler (5277 ve 5278 kökte
    /// rotasız).
    /// </summary>
    private const string ProjeMudurleriBetigi = "20261205_01_Proje_Mudurleri";

    /// <summary>
    /// 49: sandık kalite kontrol maddeleri (KaliteKontrolMaddeTanimlari tohumu, SandikKaliteKontrolMaddeleri), geçerli
    /// onaylardan geri doldurma ve madde yönetimi izni (5279 kökte rotasız).
    /// </summary>
    private const string KaliteKontrolMaddeleriBetigi = "20261206_01_Sandik_Kalite_Kontrol_Maddeleri";

    /// <summary>
    /// 50: madde sonucu (SandikKaliteKontrolMaddeleri.Sonuc, UygunsuzlukAciklamasi, kaldırma türü 5), onay tarihi indeksi ve
    /// Günlük Sandık Takibi izni (5280, Sandık Yönetimi altında, rotalı).
    /// </summary>
    private const string KaliteSonucuBetigi = "20261206_02_Sandik_Kalite_Sonucu_Gunluk_Takip";

    /// <summary>
    /// 51: Ambalaj yetkisinin sekme düzeyine indirilmesi (5281–5285, ambalaj-uretim-listesi altında, rotasız); eski kodları
    /// onayla siler (model tohumunda eski kod olmadığı için burada onay istemez).
    /// </summary>
    private const string AmbalajSekmeBetigi = "20261208_01_Ambalaj_Sekme_Yetkisine_Gecis";

    /// <summary>51'in yedek eşi (51'den önce) ve geri alma eşi (geri-alma/ altında; durum sorgusunda listelenmez).</summary>
    private const string AmbalajSekmeYedek = "geri-alma/20261208_01_Ambalaj_Sekme_Yedek.sql";

    private const string AmbalajSekmeGeriAlma = "geri-alma/20261208_01_Ambalaj_Sekme_Geri_Al.sql";

    /// <summary>52: Grid'den sandık kalite onayı işlem izni (5286, kök düzeyde, rotasız); şema değişikliği yok.</summary>
    private const string GridKaliteOnayiBetigi = "20261208_02_Grid_Sandik_Kalite_Onayi_Yetkisi";

    /// <summary>53: Finans m³ tutar basamağı (FinansIsKayitlari.M3FiyatBasamagi; aktif PO'lu kayıt 6, diğerleri 3).</summary>
    private const string M3FiyatBasamagiBetigi = "20261210_01_Finans_M3_Fiyat_Basamagi";

    /// <summary>54: Finans aylık satır yuvarlama farkı (FinansIsKayitlari.SatirYuvarlamaFarki; serbest kayıtlara dağıtım).</summary>
    private const string SatirYuvarlamaBetigi = "20261211_01_Finans_Satir_Yuvarlama_Farki";

    /// <summary>55: bütün onay geçmişini görme izni (5287, kök düzeyde, rotasız); şema değişikliği yok.</summary>
    private const string OnayGecmisiTumuBetigi = "20261211_02_Onay_Gecmisi_Tumu_Yetkisi";

    /// <summary>51'in eklediği Ambalaj düğümleri: Id, kod, etiket, sıra.</summary>
    private static readonly (int Id, string Kod, string LabelKey, int Sira)[] AmbalajSekmeDugumleri =
    [
        (5281, YetkiKodlari.Ambalaj.SekmeUretim, "MENU.AMBALAJ_SEKME_URETIM", 1),
        (5282, YetkiKodlari.Ambalaj.SekmeOzelSandik, "MENU.AMBALAJ_SEKME_OZEL_SANDIK", 2),
        (5283, YetkiKodlari.Ambalaj.SekmeIcSandik, "MENU.AMBALAJ_SEKME_IC_SANDIK", 3),
        (5284, YetkiKodlari.Ambalaj.SekmeRaporlar, "MENU.AMBALAJ_SEKME_RAPORLAR", 4),
        (5285, YetkiKodlari.Ambalaj.KritikIslem, "MENU.AMBALAJ_KRITIK_ISLEM", 5)
    ];

    /// <summary>Canlıda çalıştırma sırası (scripts/database/README.md, sıra 22–29, 34, 30–33, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54 ve 55).</summary>
    private static readonly string[] Betikler =
        [.. new[]
        {
            "20261021_02_Sahadan_Sahaya_Tasima", "20261023_01_Grid_Saha_Gorunumu_Yetkisi",
            "20261023_02_Sevk_Sonrasi_Duzeltme", "20261024_01_Proje_Baglanti_Turu",
            "20261024_02_Barkod_Urun_Arama_Yetkisi", "20261024_03_Sandik_Acilis_Kapanis_Gecmisi",
            "20261025_01_Giris_Kilidi", "20261026_01_Barkod_Etiket_Yetkisi"
        }.Select(ad => $"uygulandi/2026-10/{ad}.sql"), $"uygulandi/2026-11/{VeriOnarimBetigi}.sql",
        .. YuklemeBetikleri.Select(ad => $"uygulandi/2026-11/{ad}.sql"), $"uygulandi/2026-11/{VeriOnarimBetigi35}.sql", $"uygulandi/2026-11/{VeriOnarimBetigi36}.sql",
        $"uygulandi/2026-11/{AracAileleriBetigi}.sql", $"uygulandi/2026-11/{IcSandikTipiBetigi}.sql",
        $"uygulandi/2026-12/{OzelIsAgirlikBetigi}.sql", $"uygulandi/2026-12/{AracSoforBetigi}.sql", $"uygulandi/2026-12/{GridSeferleriBetigi}.sql",
        $"uygulandi/2026-12/{GridIrsaliyeBetigi}.sql", $"uygulandi/2026-12/{SandikKaliteOnayiBetigi}.sql", $"uygulandi/2026-12/{GridIrsaliyeSahadanBetigi}.sql",
        $"uygulandi/2026-12/{GridSandikKapatBetigi}.sql", $"uygulandi/2026-12/{SandikMalzemeBetigi}.sql", $"uygulandi/2026-12/{UcKSahaBetigi}.sql",
        $"uygulandi/2026-12/{ProjeMudurleriBetigi}.sql", $"uygulandi/2026-12/{KaliteKontrolMaddeleriBetigi}.sql", $"uygulandi/2026-12/{KaliteSonucuBetigi}.sql",
        $"uygulandi/2026-12/{AmbalajSekmeBetigi}.sql", $"uygulandi/2026-12/{GridKaliteOnayiBetigi}.sql", $"uygulandi/2026-12/{M3FiyatBasamagiBetigi}.sql",
        $"bekleyen/{SatirYuvarlamaBetigi}.sql", $"bekleyen/{OnayGecmisiTumuBetigi}.sql"];

    /// <summary>Kayıt bloğu taşıyan betikler, ad sırasıyla (kayıt tablosu da ada göre okunur).</summary>
    private static readonly string[] KayitYazanlar =
        [.. YuklemeBetikleri.Append(VeriOnarimBetigi).Append(VeriOnarimBetigi35).Append(VeriOnarimBetigi36).Append(AracAileleriBetigi)
            .Append(IcSandikTipiBetigi).Append(OzelIsAgirlikBetigi).Append(AracSoforBetigi).Append(GridSeferleriBetigi).Append(GridIrsaliyeBetigi).Append(SandikKaliteOnayiBetigi)
            .Append(GridIrsaliyeSahadanBetigi).Append(GridSandikKapatBetigi).Append(SandikMalzemeBetigi).Append(UcKSahaBetigi)
            .Append(ProjeMudurleriBetigi).Append(KaliteKontrolMaddeleriBetigi).Append(KaliteSonucuBetigi).Append(AmbalajSekmeBetigi)
            .Append(GridKaliteOnayiBetigi).Append(M3FiyatBasamagiBetigi).Append(SatirYuvarlamaBetigi).Append(OnayGecmisiTumuBetigi).Order(StringComparer.Ordinal)];

    private static bool KayitYazar(string betik) => KayitYazanlar.Contains(betik);

    /// <summary>
    /// 34 numaralı veri onarımı iz bırakmaz: onarılacak proje yoksa uygulanmış görünür. Seçimi ve C# kuralıyla eşliği
    /// <see cref="SahaIptalSevkKapanisPostgresTests"/> sınar.
    /// </summary>
    private const string VeriOnarimBetigi = "20261112_01_Saha_Iptal_Proje_Sevk_Durumu";

    /// <summary>35 numaralı veri onarımı da iz bırakmaz; seçimi <see cref="SahaIptalSevkKapanisPostgresTests"/> sınar.</summary>
    private const string VeriOnarimBetigi35 = "20261117_01_Saha_Kapanis_Proje_Sevk_Durumu";

    /// <summary>36 numaralı veri onarımı da iz bırakmaz; seçimi <see cref="GeriGonderimSevkPartisiOnarimPostgresTests"/> sınar.</summary>
    private const string VeriOnarimBetigi36 = "20261119_01_Geri_Gonderim_Sevk_Partisi_Sayaci";

    private static bool VeriOnarimi(string betik) => betik is VeriOnarimBetigi or VeriOnarimBetigi35 or VeriOnarimBetigi36;

    /// <summary>31 ve 33 numaralı betiklerin izin düğümleri: kod, Id, rota, üst düğüm.</summary>
    private static readonly (string Kod, int Id, string? Route, int? ParentId)[] YuklemeDugumleri =
    [
        (YetkiKodlari.YuklemePlanlama.Modul, 5263, null, null),
        (YetkiKodlari.YuklemePlanlama.Planlar, 5264, "/yukleme-planlari", 5263),
        (YetkiKodlari.YuklemePlanlama.EkipmanKitapligi, 5265, "/ekipman-kitapligi", 5263),
        (YetkiKodlari.YuklemePlanlama.EkipmanDogrulama, 5266, null, 5265),
        (YetkiKodlari.YuklemePlanlama.AracYukleme, 5268, "/arac-yukleme", 5263)
    ];

    /// <summary>40, 41 ve 42 numaralı betiklerin izin düğümleri: kod, Id, rota, üst düğüm.</summary>
    private static readonly (string Kod, int Id, string? Route, int? ParentId)[] GridNakliyeDugumleri =
    [
        (YetkiKodlari.GridNakliye.Modul, 5269, null, null),
        (YetkiKodlari.GridNakliye.AracSoforTanimlari, 5270, "/arac-sofor", 5269),
        (YetkiKodlari.GridNakliye.GridSeferleri, 5271, "/grid-seferleri", 5269),
        (YetkiKodlari.GridNakliye.GridSeferIrsaliye, 5272, null, 5271)
    ];

    /// <summary>Önceki sürümün (master) şeması: bu sürümün eklediği tablo, kolon, kısıt ve indeksler yoktur.</summary>
    private const string OncekiSema = """
        DROP TABLE "SahaTasimaKalemleri";
        DROP TABLE "SandikDuzeltmeKayitlari";
        ALTER TABLE "SahaAktarimlari" DROP CONSTRAINT "FK_SahaAktarimlari_Projeler_KaynakSahaProjeId";
        DROP INDEX "IX_SahaAktarimlari_KaynakSahaProjeId";
        DROP INDEX "IX_SahaAktarimlari_IslemAnahtari";
        ALTER TABLE "SahaAktarimlari" DROP COLUMN "KaynakSahaProjeId", DROP COLUMN "IslemAnahtari";
        ALTER TABLE "ProjeFotografBaglantilari" DROP COLUMN "Tur";
        DROP TABLE "SandikDurumOlaylari";
        DROP TABLE "LookupSandikAcilmaSebepleri";
        ALTER TABLE "Sandiklar" DROP COLUMN "KapanmaTarihi";
        DROP TABLE "YuklemeOturumYukleri";
        DROP TABLE "YuklemeOturumlari";
        DROP TABLE "YuklemePlanYukleri";
        DROP TABLE "YuklemePlanProjeleri";
        DROP TABLE "YuklemePlanRevizyonlari";
        DROP TABLE "YuklemePlanlari";
        DROP TABLE "EkipmanKonfigurasyonRevizyonlari";
        DROP TABLE "EkipmanKonfigurasyonlari";
        DROP TABLE "EkipmanModelleri";
        DROP TABLE "EkipmanTipleri";
        DROP TABLE "EkipmanAileleri";
        ALTER TABLE "Sandiklar" DROP CONSTRAINT "FK_Sandiklar_LookupYukTurleri_YukTuruId";
        DROP INDEX "IX_Sandiklar_YukTuruId";
        ALTER TABLE "Sandiklar" DROP COLUMN "YukTuruId";
        DROP TABLE "LookupYukTurleri";
        ALTER TABLE "AmbalajIcSandikSablonlari" DROP COLUMN "Aktif";
        ALTER TABLE "FinansIsKayitlari" DROP COLUMN "NetKg", DROP COLUMN "GrossKg";
        ALTER TABLE "FinansIsKayitlari" DROP COLUMN "M3FiyatBasamagi";
        ALTER TABLE "FinansIsKayitlari" DROP COLUMN "SatirYuvarlamaFarki";
        DROP TABLE "GridIrsaliyeEkleri";
        DROP TABLE "GridSevkKayitlari";
        DROP TABLE "GridSeferleri";
        DROP TABLE "Araclar";
        DROP TABLE "Soforler";
        DROP TABLE "SandikKaliteKontrolMaddeleri";
        DROP TABLE "KaliteKontrolMaddeTanimlari";
        DROP TABLE "SandikKaliteOnaylari";
        DROP TABLE "SandikMalzemeKullanimlari";
        """;

    /// <summary>
    /// Önceki sürümün proje tablosu (48 numaralı betikten önce: proje müdürü kullanıcı bağı ve hatırlanan yazılış yok).
    /// Hazırlık verisi EF ile proje yazdığı için veriden sonra uygulanır.
    /// </summary>
    private const string OncekiProjeMuduruSemasi = """
        ALTER TABLE "Projeler" DROP COLUMN "ProjeMuduruKullaniciId";
        DROP TABLE "ProjeMuduruYazilislari";
        """;

    /// <summary>
    /// Önceki sürümün kullanıcı tablosu (28 numaralı betikten önce). Hazırlık verisi EF ile kullanıcı yazdığı için
    /// veriden sonra uygulanır.
    /// </summary>
    private const string OncekiKullaniciSemasi = """
        ALTER TABLE "Kullanicilar" DROP CONSTRAINT "CK_Kullanicilar_BasarisizGirisSayisi";
        ALTER TABLE "Kullanicilar" DROP COLUMN "BasarisizGirisSayisi", DROP COLUMN "GirisKilitBitisTarihi";
        """;

    /// <summary>Kolon (tip, uzunluk, hassasiyet, boşluk, kimlik), kısıt ve indeks tanımları.</summary>
    private const string SemaSorgusu = """
        SELECT 'S ' || table_name || '.' || column_name || ' ' || data_type || ' ' || coalesce(character_maximum_length::text, '-')
               || ' ' || coalesce(numeric_precision::text, '-') || ',' || coalesce(numeric_scale::text, '-')
               || ' ' || is_nullable || ' ' || is_identity AS "Value"
        FROM information_schema.columns WHERE table_schema = 'public'
        UNION ALL
        SELECT 'K ' || conrelid::regclass::text || ' ' || conname || ' ' || pg_get_constraintdef(oid)
        FROM pg_constraint WHERE connamespace = 'public'::regnamespace
        UNION ALL
        SELECT 'I ' || indexdef FROM pg_indexes WHERE schemaname = 'public'
        """;

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik_SemayiModeleGetirir_TekrarindaTasimaIziniKorur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            await db.Database.OpenConnectionAsync();
            var modelSemasi = await SemaAsync(db);
            await db.Database.ExecuteSqlRawAsync(OncekiSema);
            await GridIsListesiRolleriniKurAsync(db);
            // Önceki sürümde türü olmayan bağlantı: betik sonrası fotoğraf (1) sayılır.
            var projeId = await ProjeVeTursuzBaglantiYazAsync(db);
            // Önceki sürümde sandık olayları yalnız hareket geçmişindedir (biri arşivde): betik bir kez aktarır.
            var gecmis = await SandikHareketGecmisiYazAsync(db);
            await db.Database.ExecuteSqlRawAsync(OncekiKullaniciSemasi);
            await db.Database.ExecuteSqlRawAsync(OncekiProjeMuduruSemasi);

            // Durum sorgusu: klasördeki her betik bir satırdır; önceki sürümde uygulanmamıştır.
            // Durum sorgusu bekleyen/ ve uygulandi/ altındaki her betiği listeler (geri-alma/ ve kontrol/ hariç).
            var kok = Path.GetDirectoryName(Betik(Path.Combine("kontrol", "Betik_Durumu.sql")))! + "/..";
            var dosyalar = new[] { "bekleyen", "uygulandi" }
                .SelectMany(k => Directory.GetFiles(Path.Combine(kok, k), "*.sql", SearchOption.AllDirectories))
                .Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).ToList();
            Assert.Equal(Betikler.Length, dosyalar.Count);
            var durum = await BetikDurumuAsync(db);
            Assert.Equal(dosyalar, durum.Keys.Order(StringComparer.Ordinal));
            Assert.All(durum, x => Assert.Equal(VeriOnarimi(x.Key) ? "uygulanmış" : "UYGULANMAMIŞ", x.Value));

            foreach (var betik in Betikler)
                await CalistirAsync(db, betik);

            Assert.All(await BetikDurumuAsync(db), x => Assert.Equal("uygulanmış", x.Value));
            // Betik kaydı: 30–55 kendi satırını yazar (kaynak "kayıt"); kayıt bloğundan önceki 22–29 izden tanınır.
            var kayitlar = await BetikKayitlariAsync(db);
            Assert.Equal(KayitYazanlar, kayitlar.Keys);
            Assert.All(await BetikKaynagiAsync(db), x => Assert.Equal(KayitYazar(x.Key) ? "kayıt" : "iz", x.Value));
            var gridSaha = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.GridSahaGorunumu);
            // Rotasız izin düğümü: kenar menüde görünmez, ekran proje listesindeki düğmeyle açılır.
            Assert.Equal((5258, (string?)null, "MENU.GRID_SAHA_GORUNUMU", 5, 10), (gridSaha.Id, gridSaha.Route, gridSaha.LabelKey, gridSaha.ParentId!.Value, gridSaha.Sira));
            var izinler = await GridSahaIzinleriAsync(db);
            // Admin W; Grid iş listesini gören PersonelGrid R; Grid iş listesi izni olmayan Personel3K izin almaz.
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W), (3, (int)YetkiTipi.R)], izinler);
            var duzeltme = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.SevkSonrasiDuzeltme);
            Assert.Equal((5259, (string?)null, "MENU.SEVK_SONRASI_DUZELTME", 5), (duzeltme.Id, duzeltme.Route, duzeltme.LabelKey, duzeltme.ParentId!.Value));
            var duzeltmeIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.SevkSonrasiDuzeltme);
            // Yalnız Admin W; Grid iş listesini gören PersonelGrid dahil başka rol almaz.
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], duzeltmeIzinleri);
            var barkod = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.BarkodUrunArama);
            // Rotasız izin düğümü: kenar menüde görünmez, ekran üst çubuktaki genel aramadan açılır.
            Assert.Equal((5260, (string?)null, "MENU.BARKOD_URUN_ARAMA", 5), (barkod.Id, barkod.Route, barkod.LabelKey, barkod.ParentId!.Value));
            // 27 numaralı betiğin düğümü (5261) barkod aramadan sonra eklenir.
            Assert.True(barkod.Sira > (await db.MenuTanimlari.AsNoTracking().Where(m => m.ParentId == 5 && m.Id != 5260 && m.Id != 5261 && m.Id != 5262 && m.Id != 5276 && m.Id != 5280).MaxAsync(m => m.Sira)));
            var barkodIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.BarkodUrunArama);
            // Admin W; Sandık Yönetimi'ni gören roller R (tohumdaki rollerin sandik-yonetimi izni).
            Assert.Equal(await SandikYonetimiRolleriAsync(db), barkodIzinleri);
            var baglanti = await db.Set<ProjeFotografBaglantisi>().AsNoTracking().SingleAsync(b => b.ProjeId == projeId);
            Assert.Equal(ProjeBaglantiTuru.Fotograf, baglanti.Tur);
            var istatistik = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.SandikAcilisIstatistigi);
            // Rotasız izin düğümü: ekran Projeler ve 3K sandık listesinin "Diğer" menüsünden açılır.
            Assert.Equal((5261, (string?)null, "MENU.SANDIK_ACILIS_ISTATISTIGI", 5), (istatistik.Id, istatistik.Route, istatistik.LabelKey, istatistik.ParentId!.Value));
            Assert.True(istatistik.Sira > (await db.MenuTanimlari.AsNoTracking().Where(m => m.ParentId == 5 && m.Id != 5261 && m.Id != 5262 && m.Id != 5276 && m.Id != 5280).MaxAsync(m => m.Sira)));
            var istatistikIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.SandikAcilisIstatistigi);
            Assert.Equal(await SandikYonetimiRolleriAsync(db), istatistikIzinleri);
            var etiket = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.BarkodEtiket);
            // Rotasız izin düğümü: ekran Projeler ve 3K sandık listesinin "Diğer" menüsünden açılır; 47 ve 50'den önceki son çocuk.
            Assert.Equal((5262, (string?)null, "MENU.BARKOD_ETIKET", 5), (etiket.Id, etiket.Route, etiket.LabelKey, etiket.ParentId!.Value));
            Assert.True(etiket.Sira > (await db.MenuTanimlari.AsNoTracking().Where(m => m.ParentId == 5 && m.Id != 5262 && m.Id != 5276 && m.Id != 5280).MaxAsync(m => m.Sira)));
            var etiketIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.BarkodEtiket);
            Assert.Equal(await SandikYonetimiRolleriAsync(db), etiketIzinleri);
            Assert.Equal(["Trafo kurulum", "Tadilat"],
                await db.LookupSandikAcilmaSebepleri.AsNoTracking().OrderBy(s => s.Id).Select(s => s.Deger).ToListAsync());
            await GecmisAktarildiAsync(db, gecmis, gecmis.SonKapanma);
            // 28: var olan kullanıcı sayaç 0, kilitsiz başlar.
            Assert.Equal((0, (DateTime?)null), await GirisKilidiAsync(db, gecmis.KullaniciId));
            // 30: var olan sandıklar "Sandık" (1) başlar; hiçbir sandık betikle Trafo yapılmaz.
            Assert.All(await db.Database.SqlQueryRaw<int>("SELECT \"YukTuruId\" AS \"Value\" FROM \"Sandiklar\"").ToListAsync(),
                tur => Assert.Equal((int)YukTuru.Sandik, tur));
            Assert.Equal(["Sandık", "Trafo", "Diğer özel yük"],
                await db.LookupYukTurleri.AsNoTracking().OrderBy(t => t.Id).Select(t => t.Deger).ToListAsync());
            // 31 ve 33: modül düğümleri (araç yükleme dahil), yalnız Admin W; aile ve tip tohumları.
            var yukleme = await YuklemeDurumuAsync(db);
            Assert.Equal(YuklemeDugumleri.Select(d => (d.Id, d.Route, d.ParentId)), yukleme.Dugumler.Select(d => (d.Id, d.Route, d.ParentId)));
            // 40 numaralı betiğin grubu (5269) yükleme planlamadan sonra eklenir.
            Assert.True(yukleme.Dugumler[0].Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5263 && m.Id != 5269 && m.Id != 5273 && m.Id != 5274 && m.Id != 5275 && m.Id != 5277 && m.Id != 5278 && m.Id != 5279 && m.Id != 5286 && m.Id != 5287).MaxAsync(m => m.Sira)));
            Assert.All(yukleme.Izinler, x => Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], x));
            Assert.Equal((8, 37), yukleme.Tohumlar);
            // 36: lowbed ve ağır yük tipleri kendi ailesinde; tohum tiplerin sadelik sırası EF tohumuyla aynı.
            var tipler = await db.EkipmanTipleri.AsNoTracking().OrderBy(t => t.Id)
                .Select(t => new { t.Id, t.AileId, t.OtomatikSecimSirasi }).ToListAsync();
            Assert.Equal(EkipmanTohumu.Tipler.Select(t => (t.Id, t.AileId, t.OtomatikSecimSirasi)),
                tipler.Select(t => (t.Id, t.AileId, t.OtomatikSecimSirasi)));
            Assert.Equal(EkipmanTohumu.Aileler.OrderBy(a => a.Id).Select(a => (a.Id, a.Ad, a.Sira)),
                (await db.EkipmanAileleri.AsNoTracking().OrderBy(a => a.Id).Select(a => new { a.Id, a.Ad, a.Sira }).ToListAsync()).Select(a => (a.Id, a.Ad, a.Sira)));
            // 40, 41 ve 42: Grid Nakliye grubu üst düzeyin sonunda ve rotasız; ekranlar onun altında, irsaliye izni sefer
            // ekranının altında ve rotasız; yalnız Admin W.
            var nakliye = await GridNakliyeDurumuAsync(db);
            Assert.Equal(GridNakliyeDugumleri.Select(d => (d.Id, d.Route, d.ParentId)), nakliye.Dugumler.Select(d => (d.Id, d.Route, d.ParentId)));
            Assert.Equal(["MENU.GRID_NAKLIYE", "MENU.ARAC_SOFOR_TANIMLARI", "MENU.GRID_SEFERLERI", "MENU.GRID_SEFER_IRSALIYE"], nakliye.Etiketler);
            Assert.True(nakliye.Dugumler[0].Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5269 && m.Id != 5273 && m.Id != 5274 && m.Id != 5275 && m.Id != 5277 && m.Id != 5278 && m.Id != 5279 && m.Id != 5286 && m.Id != 5287).MaxAsync(m => m.Sira)));
            Assert.All(nakliye.Izinler, x => Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], x));
            // 43: kalite onayı izni kök düzeyin sonunda (Grid Nakliye grubundan sonra, 45'ten önce), rotasız; yalnız Admin W.
            var kalite = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.KaliteOnayi);
            Assert.Equal((5273, (string?)null, (int?)null, "MENU.SANDIK_KALITE_ONAYI", "ri-shield-check-line"),
                (kalite.Id, kalite.Route, kalite.ParentId, kalite.LabelKey, kalite.Icon));
            Assert.True(kalite.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5273 && m.Id != 5274 && m.Id != 5275 && m.Id != 5277 && m.Id != 5278 && m.Id != 5279 && m.Id != 5286 && m.Id != 5287).MaxAsync(m => m.Sira)));
            var kaliteIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.KaliteOnayi);
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], kaliteIzinleri);
            // 45: Grid'den sandık kapatma izni kök düzeyin sonunda (kalite onayından sonra, 46'dan önce), rotasız; yalnız Admin W.
            var gridKapat = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.GridSandikKapat);
            Assert.Equal((5274, (string?)null, (int?)null, "MENU.GRID_SANDIK_KAPAT", "ri-lock-line"),
                (gridKapat.Id, gridKapat.Route, gridKapat.ParentId, gridKapat.LabelKey, gridKapat.Icon));
            Assert.True(gridKapat.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5274 && m.Id != 5275 && m.Id != 5277 && m.Id != 5278 && m.Id != 5279 && m.Id != 5286 && m.Id != 5287).MaxAsync(m => m.Sira)));
            var gridKapatIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.GridSandikKapat);
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], gridKapatIzinleri);
            // 46: sandık malzeme kullanımı izni kök düzeyin sonunda (Grid'den kapatmadan sonra), rotasız; yalnız Admin W.
            var malzeme = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.MalzemeKullanimi);
            Assert.Equal((5275, (string?)null, (int?)null, "MENU.SANDIK_MALZEME_KULLANIMI", "ri-tools-line"),
                (malzeme.Id, malzeme.Route, malzeme.ParentId, malzeme.LabelKey, malzeme.Icon));
            Assert.True(malzeme.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5275 && m.Id != 5277 && m.Id != 5278 && m.Id != 5279 && m.Id != 5286 && m.Id != 5287).MaxAsync(m => m.Sira)));
            var malzemeIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.MalzemeKullanimi);
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], malzemeIzinleri);
            // 47: 3K Sahası izni Sandık Yönetimi'nin altında (Grid Sahası gibi), rotasız, 50'den önceki son çocuk; yalnız Admin W.
            var ucKSaha = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.UcKSahaGorunumu);
            Assert.Equal((5276, (string?)null, (int?)5, "MENU.UCK_SAHA_GORUNUMU", "ri-archive-drawer-line"),
                (ucKSaha.Id, ucKSaha.Route, ucKSaha.ParentId, ucKSaha.LabelKey, ucKSaha.Icon));
            Assert.True(ucKSaha.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == 5 && m.Id != 5276 && m.Id != 5280).MaxAsync(m => m.Sira)));
            var ucKSahaIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.UcKSahaGorunumu);
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], ucKSahaIzinleri);
            // 48: bütün projeleri görme izni kök düzeyin sonunda, rotasız; her rol R. Müdür tanımları ekranı kullanicilar'ın
            // üst düğümü altında (kök) sonda; yalnız Admin W.
            var tumProjeler = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Proje.TumProjeler);
            Assert.Equal((5277, (string?)null, (int?)null, "MENU.PROJE_TUM_PROJELER", "ri-eye-line"),
                (tumProjeler.Id, tumProjeler.Route, tumProjeler.ParentId, tumProjeler.LabelKey, tumProjeler.Icon));
            Assert.True(tumProjeler.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5277 && m.Id != 5278 && m.Id != 5279 && m.Id != 5286 && m.Id != 5287).MaxAsync(m => m.Sira)));
            var tumProjelerIzinleri = await IzinlerAsync(db, YetkiKodlari.Proje.TumProjeler);
            Assert.Equal(
                (await db.Roller.AsNoTracking().OrderBy(r => r.Id).Select(r => r.Id).ToListAsync()).Select(id => (id, (int)YetkiTipi.R)),
                tumProjelerIzinleri);
            // Atama izni ekran değildir (ayrı tanım ekranı yok): kökte, rotasız, 5277'den sonra.
            var mudurEkrani = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Proje.ProjeMudurleri);
            Assert.Equal((5278, (string?)null, (int?)null, "MENU.PROJE_MUDURLERI", "ri-user-star-line"),
                (mudurEkrani.Id, mudurEkrani.Route, mudurEkrani.ParentId, mudurEkrani.LabelKey, mudurEkrani.Icon));
            Assert.True(mudurEkrani.Sira > tumProjeler.Sira);
            var mudurEkraniIzinleri = await IzinlerAsync(db, YetkiKodlari.Proje.ProjeMudurleri);
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], mudurEkraniIzinleri);
            // 49: kalite kontrol maddesi yönetimi izni kök düzeyin sonunda (48'den sonra), rotasız; yalnız Admin W. Madde
            // listesi beş başlangıç maddesiyle kurulur.
            var kaliteMaddeleri = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.KaliteMaddeleri);
            Assert.Equal((5279, (string?)null, (int?)null, "MENU.SANDIK_KALITE_MADDELERI", "ri-list-check-2"),
                (kaliteMaddeleri.Id, kaliteMaddeleri.Route, kaliteMaddeleri.ParentId, kaliteMaddeleri.LabelKey, kaliteMaddeleri.Icon));
            Assert.True(kaliteMaddeleri.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5279 && m.Id != 5286 && m.Id != 5287).MaxAsync(m => m.Sira)));
            var kaliteMaddeleriIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.KaliteMaddeleri);
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], kaliteMaddeleriIzinleri);
            Assert.Equal(KaliteMaddeTestDestegi.Tohum.Select(t => (t.Id, t.Baslik, t.Id, true)),
                (await db.KaliteKontrolMaddeTanimlari.AsNoTracking().OrderBy(t => t.Id).ToListAsync())
                    .Select(t => (t.Id, t.Baslik, t.Sira, t.AktifMi)));
            // 50: Günlük Sandık Takibi Sandık Yönetimi'nin altında, rotalı, kardeşlerinin sonunda. Admin W; kalite onayı izni
            // (43) yalnız Admin'de olduğu için başka rol almaz (rollere R verilmesi ayrı testte).
            var gunluk = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.GunlukSandikTakibi);
            Assert.Equal((5280, (string?)"/gunluk-sandik-takibi", (int?)5, "MENU.GUNLUK_SANDIK_TAKIBI", "ri-calendar-check-line"),
                (gunluk.Id, gunluk.Route, gunluk.ParentId, gunluk.LabelKey, gunluk.Icon));
            Assert.True(gunluk.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == 5 && m.Id != 5280).MaxAsync(m => m.Sira)));
            var gunlukIzinleri = await IzinlerAsync(db, YetkiKodlari.Sandik.GunlukSandikTakibi);
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], gunlukIzinleri);
            // 51: beş Ambalaj düğümü ambalaj-uretim-listesi (46) altında, rotasız; eski kod olmadığı için yalnız Admin W.
            foreach (var ambalajDugumu in AmbalajSekmeDugumleri)
            {
                var dugum = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == ambalajDugumu.Kod);
                Assert.Equal((ambalajDugumu.Id, (string?)null, (int?)46, ambalajDugumu.LabelKey, ambalajDugumu.Sira),
                    (dugum.Id, dugum.Route, dugum.ParentId, dugum.LabelKey, dugum.Sira));
                Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], await IzinlerAsync(db, ambalajDugumu.Kod));
            }
            Assert.Equal(AmbalajSekmeDugumleri.Select(x => x.Id).Order(),
                await db.MenuTanimlari.AsNoTracking().Where(m => m.ParentId == 46).Select(m => m.Id).OrderBy(x => x).ToListAsync());
            // 52: Grid'den kalite onayı izni kök düzeyin sonunda, rotasız; grid-sandik-kapat W'si yalnız Admin'de olduğu için
            // yalnız Admin W (o rollere W verilmesi ayrı testte).
            var gridKalite = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.GridSandikKaliteOnayi);
            Assert.Equal((5286, (string?)null, (int?)null, "MENU.GRID_SANDIK_KALITE_ONAYI", "ri-shield-check-line"),
                (gridKalite.Id, gridKalite.Route, gridKalite.ParentId, gridKalite.LabelKey, gridKalite.Icon));
            Assert.True(gridKalite.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5286 && m.Id != 5287).MaxAsync(m => m.Sira)));
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], await IzinlerAsync(db, YetkiKodlari.Sandik.GridSandikKaliteOnayi));
            // 55: bütün onay geçmişi izni kök düzeyin sonunda (52'den sonra), rotasız; yalnız Admin W.
            var onayGecmisi = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Onay.GecmisiTumu);
            Assert.Equal((5287, (string?)null, (int?)null, "MENU.ONAY_GECMISI_TUMU", "ri-history-line"),
                (onayGecmisi.Id, onayGecmisi.Route, onayGecmisi.ParentId, onayGecmisi.LabelKey, onayGecmisi.Icon));
            Assert.True(onayGecmisi.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5287).MaxAsync(m => m.Sira)));
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], await IzinlerAsync(db, YetkiKodlari.Onay.GecmisiTumu));
            // Var olan projeler müdürsüz kalır; betik yazılış üretmez.
            Assert.All(await db.Projeler.AsNoTracking().Select(p => p.ProjeMuduruKullaniciId).ToListAsync(), Assert.Null);
            Assert.Equal(0, await db.ProjeMuduruYazilislari.CountAsync());
            var sema = await SemaAsync(db);
            var fark = modelSemasi.Except(sema).Select(x => "eksik: " + x).Concat(sema.Except(modelSemasi).Select(x => "fazla: " + x)).ToList();
            Assert.True(fark.Count == 0, string.Join(Environment.NewLine, fark));

            // Betik sonrası taşıma izi yazılır; tekrar çalıştırma şemayı ve izi değiştirmez.
            var izId = await TasimaIziYazAsync(db);
            // 48: rol yönetiminden Admin'in iki izni (5277 R, 5278 W) kaldırılır; tekrar çalıştırma geri vermez.
            await db.Database.ExecuteSqlRawAsync("""DELETE FROM "RolYetkileri" WHERE "RolId" = 1 AND "MenuTanimiId" IN (5277, 5278)""");
            // 49, 50, 52 ve 55: rol yönetiminden Admin'in madde yönetimi, Günlük Sandık Takibi, Grid kalite onayı ve bütün onay
            // geçmişi izinleri kaldırılır, madde listesi düzenlenir; tekrar çalıştırma izinleri geri vermez, tohumu yeniden yazmaz.
            await db.Database.ExecuteSqlRawAsync("""
                DELETE FROM "RolYetkileri" WHERE "RolId" = 1 AND "MenuTanimiId" IN (5279, 5280, 5286, 5287);
                UPDATE "KaliteKontrolMaddeTanimlari" SET "AktifMi" = FALSE WHERE "Id" = 2;
                UPDATE "KaliteKontrolMaddeTanimlari" SET "Baslik" = 'Fotoğraf', "Sira" = 2 WHERE "Id" = 3;
                """);
            // Betiğin ilk sürümü düğümü kenar menü rotasıyla kurmuştu: tekrar çalıştırma yalnız rotayı boşaltır.
            await db.Database.ExecuteSqlRawAsync("""UPDATE "MenuTanimlari" SET "Route" = '/grid-saha' WHERE "Kod" = 'grid-saha-gorunumu'""");
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))["20261023_01_Grid_Saha_Gorunumu_Yetkisi"]);
            // 26'nın ilk sürümü de kenar menü rotasıyla kurmuştu: tekrar çalıştırma yalnız rotayı boşaltır.
            await db.Database.ExecuteSqlRawAsync("""UPDATE "MenuTanimlari" SET "Route" = '/barkod-arama' WHERE "Kod" = 'barkod-urun-arama'""");
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))["20261024_02_Barkod_Urun_Arama_Yetkisi"]);
            // 27: dolu kapanma tarihi tekrarda değişmez; Hazırlanıyor sandıkta kalmış (bayat) tarih boşaltılır.
            var elleTarih = new DateTime(2026, 9, 30, 12, 0, 0);
            await db.Database.ExecuteSqlAsync(
                $"""UPDATE "Sandiklar" SET "KapanmaTarihi" = {elleTarih} WHERE "Id" IN ({gecmis.KapaliSandikId}, {gecmis.AcikSandikId})""");
            // 36: elle değiştirilen tip sadelik sırası ve aile sırası tekrar çalıştırmada korunur.
            await db.Database.ExecuteSqlRawAsync("""UPDATE "EkipmanTipleri" SET "OtomatikSecimSirasi" = 9 WHERE "Kod" = 'k40-hc'""");
            await db.Database.ExecuteSqlRawAsync("""UPDATE "EkipmanAileleri" SET "Sira" = 20 WHERE "Kod" = 'tenteli'""");
            // 28: tekrar çalıştırma var olan sayaç ve kilide dokunmaz.
            var kilit = new DateTime(2026, 10, 25, 9, 30, 0);
            await db.Database.ExecuteSqlAsync(
                $"""UPDATE "Kullanicilar" SET "BasarisizGirisSayisi" = 3, "GirisKilitBitisTarihi" = {kilit} WHERE "Id" = {gecmis.KullaniciId}""");
            // 40: betik sonrası yazılan araç ve şoför tekrar çalıştırmada korunur.
            db.Araclar.Add(new Arac { Plaka = "34ABC123", AracTipi = AracTipi.Cekici });
            db.Soforler.Add(new Sofor { AdSoyad = "Deneme Şoför", Aktif = false });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            // 41: betiğin ilk sürümüyle kurulmuş tabloda PartiKapandi yoktu; tekrar çalıştırma kolonu ekler, var olan kayıt
            // açık parti (false) sayılır. Şemanın modelle aynı olduğu aşağıda yine karşılaştırılır.
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "GridSevkKayitlari" ("ProjeNo", "ProjeTipiId", "BarkodNo", "UrunAciklama", "SandikNo", "BirimId", "PartiNo",
                    "PartiTuru", "Miktar", "TeslimAlinanMiktar", "Durum", "PartiKapandi", "SevkTarihi", "CreatedDate")
                VALUES ('PA-ESKI', 1, 'B', 'Ürün', '1', 1, 1, 1, 5, 0, 1, TRUE, now(), now());
                ALTER TABLE "GridSevkKayitlari" DROP COLUMN "PartiKapandi";
                """);
            // 42: yalnız 41 uygulanmış veritabanı (irsaliye kolonları yok) ve numarasız Yolda seferler: tekrar çalıştırma
            // kolonları ekler ve numaraları çıkış tarihi sırasıyla (eşitlikte kimlik sırasıyla) çıkış yılına göre verir;
            // yükleniyor seferde numara yok. Kayıt izi (sonradan eklendi) var olan kayıtta false.
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE "GridSeferleri" DROP COLUMN "IrsaliyeNo", DROP COLUMN "IrsaliyeTarihi", DROP COLUMN "IrsaliyeRevizyonNo";
                ALTER TABLE "GridSevkKayitlari" DROP COLUMN "IrsaliyeSonrasiEklendi", DROP COLUMN "SefereEklenmeTarihi", DROP COLUMN "SefereEkleyenKullaniciId",
                    DROP COLUMN "GeriAlinmaTarihi";
                INSERT INTO "GridSeferleri" ("SeferNo", "Durum", "AracId", "SoforId", "AracPlaka", "SoforAdSoyad", "CikisTarihi", "CreatedDate")
                SELECT x.no, x.durum, a."Id", s."Id", a."Plaka", s."AdSoyad", x.cikis, timestamp '2025-12-01 08:00'
                FROM "Araclar" a CROSS JOIN "Soforler" s
                CROSS JOIN (VALUES ('GS-2025-000001', 2, timestamp '2026-01-05 10:00'), ('GS-2025-000002', 2, timestamp '2025-12-31 23:00'),
                                   ('GS-2025-000003', 2, timestamp '2026-01-05 10:00'), ('GS-2025-000004', 1, NULL::timestamp)) AS x(no, durum, cikis);
                """);
            foreach (var betik in Betikler)
                await CalistirAsync(db, betik);
            Assert.Equal((3, (DateTime?)kilit), await GirisKilidiAsync(db, gecmis.KullaniciId));
            Assert.Equal(9, (await db.EkipmanTipleri.AsNoTracking().SingleAsync(t => t.Kod == "k40-hc")).OtomatikSecimSirasi);
            Assert.Equal(20, (await db.EkipmanAileleri.AsNoTracking().SingleAsync(a => a.Kod == "tenteli")).Sira);
            Assert.Null((await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.GridSahaGorunumu)).Route);
            Assert.Null((await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.BarkodUrunArama)).Route);

            Assert.Equal(sema, await SemaAsync(db));
            // Tekrar çalıştırma kaydı çoğaltmaz, ilk tarihi korur.
            Assert.Equal(kayitlar, await BetikKayitlariAsync(db));
            Assert.Equal(izinler, await GridSahaIzinleriAsync(db));
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.GridSahaGorunumu));
            Assert.Equal(duzeltmeIzinleri, await IzinlerAsync(db, YetkiKodlari.Sandik.SevkSonrasiDuzeltme));
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.SevkSonrasiDuzeltme));
            Assert.Equal(barkodIzinleri, await IzinlerAsync(db, YetkiKodlari.Sandik.BarkodUrunArama));
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.BarkodUrunArama));
            Assert.Equal(ProjeBaglantiTuru.Fotograf, (await db.Set<ProjeFotografBaglantisi>().AsNoTracking().SingleAsync(b => b.ProjeId == projeId)).Tur);
            Assert.Equal(istatistikIzinleri, await IzinlerAsync(db, YetkiKodlari.Sandik.SandikAcilisIstatistigi));
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.SandikAcilisIstatistigi));
            Assert.Equal(etiketIzinleri, await IzinlerAsync(db, YetkiKodlari.Sandik.BarkodEtiket));
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.BarkodEtiket));
            Assert.Equal(2, await db.LookupSandikAcilmaSebepleri.CountAsync());
            // 31: tekrar çalıştırma düğüm, izin ve tohum sayısını değiştirmez.
            var yuklemeTekrar = await YuklemeDurumuAsync(db);
            Assert.Equal(yukleme.Dugumler, yuklemeTekrar.Dugumler);
            Assert.Equal(yukleme.Izinler.SelectMany(x => x), yuklemeTekrar.Izinler.SelectMany(x => x));
            Assert.Equal(yukleme.Tohumlar, yuklemeTekrar.Tohumlar);
            Assert.Equal(3, await db.LookupYukTurleri.CountAsync());
            // 40: tekrar çalıştırma düğüm ve izinleri değiştirmez; araç ve şoför kayıtları yerindedir (pasif şoför pasif kalır).
            var nakliyeTekrar = await GridNakliyeDurumuAsync(db);
            Assert.Equal(nakliye.Dugumler, nakliyeTekrar.Dugumler);
            Assert.Equal(nakliye.Izinler.SelectMany(x => x), nakliyeTekrar.Izinler.SelectMany(x => x));
            // 43: tekrar çalıştırma düğümü çoğaltmaz, izni değiştirmez.
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.KaliteOnayi));
            Assert.Equal(kaliteIzinleri, await IzinlerAsync(db, YetkiKodlari.Sandik.KaliteOnayi));
            // 45: tekrar çalıştırma düğümü çoğaltmaz, izni değiştirmez.
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.GridSandikKapat));
            Assert.Equal(gridKapatIzinleri, await IzinlerAsync(db, YetkiKodlari.Sandik.GridSandikKapat));
            // 46: tekrar çalıştırma düğümü çoğaltmaz, izni değiştirmez.
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.MalzemeKullanimi));
            Assert.Equal(malzemeIzinleri, await IzinlerAsync(db, YetkiKodlari.Sandik.MalzemeKullanimi));
            // 47: tekrar çalıştırma düğümü çoğaltmaz, sırasını ve iznini değiştirmez.
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.UcKSahaGorunumu));
            Assert.Equal(ucKSaha.Sira, (await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.UcKSahaGorunumu)).Sira);
            Assert.Equal(ucKSahaIzinleri, await IzinlerAsync(db, YetkiKodlari.Sandik.UcKSahaGorunumu));
            // 48: tekrar çalıştırma düğümleri çoğaltmaz, sıralarını ve izinlerini değiştirmez; Admin'den kaldırılan 5277 R ve
            // 5278 W geri gelmez (izinler yalnız düğümün eklendiği çalıştırmada verilir).
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Proje.TumProjeler));
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Proje.ProjeMudurleri));
            Assert.Equal((tumProjeler.Sira, mudurEkrani.Sira),
                ((await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5277)).Sira,
                 (await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5278)).Sira));
            Assert.Equal(tumProjelerIzinleri.Where(x => x.RolId != SistemRolleri.AdminId),
                await IzinlerAsync(db, YetkiKodlari.Proje.TumProjeler));
            Assert.Empty(await IzinlerAsync(db, YetkiKodlari.Proje.ProjeMudurleri));
            // 49: düğüm çoğalmaz, sırası değişmez; kaldırılan izin geri gelmez; düzenlenen liste korunur.
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.KaliteMaddeleri));
            Assert.Equal(kaliteMaddeleri.Sira, (await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5279)).Sira);
            Assert.Empty(await IzinlerAsync(db, YetkiKodlari.Sandik.KaliteMaddeleri));
            Assert.Equal([(1, true, 1), (2, false, 2), (3, true, 2), (4, true, 4), (5, true, 5)],
                (await db.KaliteKontrolMaddeTanimlari.AsNoTracking().OrderBy(t => t.Id).ToListAsync()).Select(t => (t.Id, t.AktifMi, t.Sira)));
            Assert.Equal("Fotoğraf", (await db.KaliteKontrolMaddeTanimlari.AsNoTracking().SingleAsync(t => t.Id == 3)).Baslik);
            // 51: düğümler çoğalmaz, Admin izni değişmez.
            foreach (var (_, kod, _, _) in AmbalajSekmeDugumleri)
            {
                Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == kod));
                Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], await IzinlerAsync(db, kod));
            }
            // 50: düğüm çoğalmaz, sırası değişmez; kaldırılan izin geri gelmez.
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.GunlukSandikTakibi));
            Assert.Equal(gunluk.Sira, (await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5280)).Sira);
            Assert.Empty(await IzinlerAsync(db, YetkiKodlari.Sandik.GunlukSandikTakibi));
            // 52: düğüm çoğalmaz, sırası değişmez; kaldırılan izin geri gelmez.
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.GridSandikKaliteOnayi));
            Assert.Equal(gridKalite.Sira, (await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5286)).Sira);
            Assert.Empty(await IzinlerAsync(db, YetkiKodlari.Sandik.GridSandikKaliteOnayi));
            // 55: düğüm çoğalmaz, sırası değişmez; kaldırılan izin geri gelmez.
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Onay.GecmisiTumu));
            Assert.Equal(onayGecmisi.Sira, (await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5287)).Sira);
            Assert.Empty(await IzinlerAsync(db, YetkiKodlari.Onay.GecmisiTumu));
            var arac = await db.Araclar.AsNoTracking().SingleAsync();
            Assert.Equal(("34ABC123", AracTipi.Cekici, true), (arac.Plaka, arac.AracTipi, arac.Aktif));
            var sofor = await db.Soforler.AsNoTracking().SingleAsync();
            Assert.Equal(("Deneme Şoför", false, (string?)null), (sofor.AdSoyad, sofor.Aktif, sofor.TcKimlikNoSifreli));
            // 41: sonradan eklenen kolon var olan kayıtta varsayılan false.
            var eskiKayit = await db.GridSevkKayitlari.AsNoTracking().SingleAsync();
            Assert.Equal(("PA-ESKI", false), (eskiKayit.ProjeNo, eskiKayit.PartiKapandi));
            // 42: geri doldurma; kayıt izi false.
            Assert.Equal((false, (DateTime?)null), (eskiKayit.IrsaliyeSonrasiEklendi, eskiKayit.GeriAlinmaTarihi));
            var numaralar = (await db.GridSeferleri.AsNoTracking().OrderBy(s => s.SeferNo).ToListAsync())
                .Select(s => (s.SeferNo, s.IrsaliyeNo, s.IrsaliyeTarihi, s.IrsaliyeRevizyonNo)).ToList();
            Assert.Equal(
                [("GS-2025-000001", (string?)"IRS-2026-000001", (DateTime?)new DateTime(2026, 1, 5, 10, 0, 0), 0),
                 ("GS-2025-000002", "IRS-2025-000001", new DateTime(2025, 12, 31, 23, 0, 0), 0),
                 ("GS-2025-000003", "IRS-2026-000002", new DateTime(2026, 1, 5, 10, 0, 0), 0),
                 ("GS-2025-000004", null, null, 0)],
                numaralar);
            // 44: kaydı olmayan Yükleniyor sefer İptal olur (numara yok); yola çıkmışlar Yolda kalır.
            Assert.Equal([GridSeferDurum.Yolda, GridSeferDurum.Yolda, GridSeferDurum.Yolda, GridSeferDurum.Iptal],
                await db.GridSeferleri.AsNoTracking().OrderBy(s => s.SeferNo).Select(s => s.Durum).ToListAsync());
            Assert.Equal("Faz 5 geçişi: manuel sefer kaldırıldı",
                (await db.GridSeferleri.AsNoTracking().SingleAsync(s => s.SeferNo == "GS-2025-000004")).IptalGerekcesi);
            // Tekrar çalıştırma dolu numarayı değiştirmez.
            foreach (var betik in Betikler)
                await CalistirAsync(db, betik);
            Assert.Equal(numaralar, (await db.GridSeferleri.AsNoTracking().OrderBy(s => s.SeferNo).ToListAsync())
                .Select(s => (s.SeferNo, s.IrsaliyeNo, s.IrsaliyeTarihi, s.IrsaliyeRevizyonNo)).ToList());
            // Geçmiş ikinci kez aktarılmaz; dolu kapanma tarihi korunur, açık sandığınki boşalır.
            await GecmisAktarildiAsync(db, gecmis, elleTarih);
            var iz = await db.SahaTasimaKalemleri.AsNoTracking().SingleAsync();
            Assert.Equal((izId, "PA-SAHA-A", "PA-SAHA-B", 3m), (iz.Id, iz.KaynakSahaProjeNo, iz.HedefSahaProjeNo, iz.Miktar));
            Assert.NotNull((await db.SahaAktarimlari.AsNoTracking().SingleAsync(a => a.Id == iz.SahaAktarimId)).IslemAnahtari);
        });
    }

    /// <summary>
    /// 50 tek başına (49 uygulanmış veritabanı): 49'suz veritabanında anlaşılır hatayla durur ve hiçbir şey değiştirmez;
    /// eski madde kaydı Uygun olur (açıklama boş); şema EF modeline gelir; kalite onayı izninde R ya da W'si olan roller
    /// Günlük Sandık Takibi R'si alır (N'li rol almaz), Admin W; sandik-yonetimi izni N ya da hiç olmayan rol için "üst
    /// düğüm izni yok, etkisiz" uyarısı yazılır. Uygun değil sonucu açıklamasız yazılamaz, kaldırma türü 5 yalnız madde
    /// kaydına yazılır; tekrar çalıştırma hiçbir şeyi değiştirmez (kaldırma türü kısıtı yeniden kurulmaz: aynı nesne kalır).
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik50_EskiMaddeUygunKaliteOnayiRolleriROkur49suzDurur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            await db.Database.OpenConnectionAsync();
            var modelSemasi = await SemaAsync(db);

            // 49 sonrası, 50 öncesi veri: işaretli madde (tik modeli) ve kalite onayı izinleri (rol 4 R, 5 W, 6 N).
            var kullanici = new Kullanici { AdSoyad = "Kalite Sorumlusu", BasHarf = "KS", Email = "ks@ornek.invalid", RolId = 1 };
            var proje = new Proje { ProjeNo = "PA-50", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal };
            db.AddRange(kullanici, proje);
            await db.SaveChangesAsync();
            await KaliteMaddeTestDestegi.TanimlariEkleAsync(db);
            var sandik = new Sandik { ProjeId = proje.Id, SandikNo = "1", DurumId = (int)SandikDurum.Kapandi, KapanmaTarihi = new DateTime(2026, 12, 5, 9, 0, 0) };
            db.Sandiklar.Add(sandik);
            db.MenuTanimlari.Add(new MenuTanimi
            {
                Id = 5273, Kod = YetkiKodlari.Sandik.KaliteOnayi, LabelKey = "MENU.SANDIK_KALITE_ONAYI", Icon = "ri-shield-check-line", Sira = 90
            });
            db.RolYetkileri.AddRange(
                new RolYetki { RolId = SistemRolleri.AdminId, MenuTanimiId = 5273, YetkiTipiId = (int)YetkiTipi.W },
                new RolYetki { RolId = 4, MenuTanimiId = 5273, YetkiTipiId = (int)YetkiTipi.R },
                new RolYetki { RolId = 5, MenuTanimiId = 5273, YetkiTipiId = (int)YetkiTipi.W },
                new RolYetki { RolId = 6, MenuTanimiId = 5273, YetkiTipiId = (int)YetkiTipi.N },
                // Üst düğüm (sandik-yonetimi, 5): rol 4 N (yeni izni etkisiz), rol 5 R; Admin tohumda W.
                new RolYetki { RolId = 4, MenuTanimiId = 5, YetkiTipiId = (int)YetkiTipi.N },
                new RolYetki { RolId = 5, MenuTanimiId = 5, YetkiTipiId = (int)YetkiTipi.R });
            await db.SaveChangesAsync();
            db.SandikKaliteKontrolMaddeleri.Add(new SandikKaliteKontrolMaddesi
            {
                SandikId = sandik.Id, MaddeTanimId = 1, MaddeBasligi = KaliteMaddeTestDestegi.Baslik(1), KapanmaTarihi = sandik.KapanmaTarihi,
                IsaretleyenKullaniciId = kullanici.Id, IsaretTarihi = new DateTime(2026, 12, 5, 9, 30, 0)
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE "SandikKaliteKontrolMaddeleri" DROP CONSTRAINT "CK_SandikKaliteKontrolMaddeleri_Uygunsuzluk_Aciklama",
                    DROP CONSTRAINT "CK_SandikKaliteKontrolMaddeleri_Sonuc", DROP CONSTRAINT "CK_SandikKaliteKontrolMaddeleri_KaldirmaTuruId";
                ALTER TABLE "SandikKaliteKontrolMaddeleri" DROP COLUMN "Sonuc", DROP COLUMN "UygunsuzlukAciklamasi";
                ALTER TABLE "SandikKaliteKontrolMaddeleri"
                    ADD CONSTRAINT "CK_SandikKaliteKontrolMaddeleri_KaldirmaTuruId" CHECK ("KaldirmaTuruId" IN (1, 2, 3, 4));
                DROP INDEX "IX_SandikKaliteOnaylari_OnayTarihi";
                """);
            var oncekiSema = await SemaAsync(db);

            // 49 uygulanmamış (madde tablosu yok): betik durur, hiçbir şey değişmez.
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "SandikKaliteKontrolMaddeleri" RENAME TO "GeciciMaddeler" """);
            var hata = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() => CalistirAsync(db, $"uygulandi/2026-12/{KaliteSonucuBetigi}.sql"));
            Assert.Contains("49 numaralı betik", hata.Message);
            // psql'deki gibi: hata, betiğin açtığı transaction'ı geri alır (açık kalmışsa kapatılır; yoksa ROLLBACK yalnız uyarır).
            await db.Database.ExecuteSqlRawAsync("ROLLBACK");
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "GeciciMaddeler" RENAME TO "SandikKaliteKontrolMaddeleri" """);
            Assert.Equal(oncekiSema, await SemaAsync(db));
            Assert.False(await db.MenuTanimlari.AnyAsync(m => m.Id == 5280));
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))[KaliteSonucuBetigi]);

            var bildirimler = new List<string>();
            ((NpgsqlConnection)db.Database.GetDbConnection()).Notice += (_, e) => bildirimler.Add(e.Notice.MessageText);
            await CalistirAsync(db, $"uygulandi/2026-12/{KaliteSonucuBetigi}.sql");

            // Rol × seviye listesi; üst düğüm izni N olan rol 4 (Yonetici) ayrıca uyarılır, rol 5 ve Admin uyarılmaz.
            Assert.Contains("Rol \"Kalite\": gunluk-sandik-takibi = R", bildirimler);
            var uyari = Assert.Single(bildirimler, b => b.StartsWith("UYARI:", StringComparison.Ordinal));
            Assert.Equal("UYARI: Rol \"Yonetici\": sandik-yonetimi izni N olduğu için gunluk-sandik-takibi R etkisiz (üst düğüm izni yok); rol yönetiminden sandik-yonetimi R verin.",
                uyari);

            var sema = await SemaAsync(db);
            var fark = modelSemasi.Except(sema).Select(x => "eksik: " + x).Concat(sema.Except(modelSemasi).Select(x => "fazla: " + x)).ToList();
            Assert.True(fark.Count == 0, string.Join(Environment.NewLine, fark));
            Assert.Equal("uygulanmış", (await BetikDurumuAsync(db))[KaliteSonucuBetigi]);
            var eski = await db.SandikKaliteKontrolMaddeleri.AsNoTracking().SingleAsync();
            Assert.Equal((SandikKaliteMaddeSonucu.Uygun, (string?)null), (eski.Sonuc, eski.UygunsuzlukAciklamasi));
            var izinler = await IzinlerAsync(db, YetkiKodlari.Sandik.GunlukSandikTakibi);
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W), (4, (int)YetkiTipi.R), (5, (int)YetkiTipi.R)], izinler);
            var dugum = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5280);
            Assert.True(dugum.Sira > (await db.MenuTanimlari.AsNoTracking().Where(m => m.ParentId == 5 && m.Id != 5280).MaxAsync(m => m.Sira)));

            // Uygun değil açıklamasız, Uygun açıklamalı ve tanımsız sonuç yazılamaz; kaldırma türü 5 madde kaydına yazılır,
            // onay kaydına yazılamaz.
            foreach (var sql in new[]
                     {
                         """UPDATE "SandikKaliteKontrolMaddeleri" SET "Sonuc" = 2""",
                         """UPDATE "SandikKaliteKontrolMaddeleri" SET "UygunsuzlukAciklamasi" = 'x'""",
                         """UPDATE "SandikKaliteKontrolMaddeleri" SET "Sonuc" = 3, "UygunsuzlukAciklamasi" = 'x'"""
                     })
                Assert.Equal(PostgresErrorCodes.CheckViolation,
                    (await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql))).SqlState);
            await db.Database.ExecuteSqlRawAsync("""UPDATE "SandikKaliteKontrolMaddeleri" SET "Sonuc" = 2, "UygunsuzlukAciklamasi" = 'Fotoğraf eksik'""");
            await db.Database.ExecuteSqlAsync($"""
                UPDATE "SandikKaliteKontrolMaddeleri" SET "KaldirmaTuruId" = 5, "KaldirmaTarihi" = now(), "KaldiranKullaniciId" = {kullanici.Id}
                """);

            // Tekrar: rol 4'ün izni rol yönetiminden kaldırılır, geri gelmez; şema, veri ve kayıt değişmez.
            await db.Database.ExecuteSqlRawAsync("""DELETE FROM "RolYetkileri" WHERE "RolId" = 4 AND "MenuTanimiId" = 5280""");
            var kayitlar = await BetikKayitlariAsync(db);
            var kisitOnce = await KaldirmaTuruKisitiAsync(db);
            await CalistirAsync(db, $"uygulandi/2026-12/{KaliteSonucuBetigi}.sql");
            Assert.Equal(sema, await SemaAsync(db));
            // Kısıt tanımında 5 olduğu için düşürülüp yeniden kurulmaz: aynı nesne (oid) ve tanım kalır.
            Assert.Equal(kisitOnce, await KaldirmaTuruKisitiAsync(db));
            Assert.Contains("5", kisitOnce.Tanim);
            Assert.Equal(kayitlar, await BetikKayitlariAsync(db));
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W), (5, (int)YetkiTipi.R)], await IzinlerAsync(db, YetkiKodlari.Sandik.GunlukSandikTakibi));
            Assert.Equal(dugum.Sira, (await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5280)).Sira);
            var sonra = await db.SandikKaliteKontrolMaddeleri.AsNoTracking().SingleAsync();
            Assert.Equal((SandikKaliteMaddeSonucu.UygunDegil, (string?)"Fotoğraf eksik", (int?)5),
                (sonra.Sonuc, sonra.UygunsuzlukAciklamasi, sonra.KaldirmaTuruId));
        });
    }

    /// <summary>
    /// 52 tek başına (43, 45, 49 ve 50 uygulanmış veritabanı): 45'siz ya da 50'siz veritabanında ve kod başka kimlikte
    /// kayıtlıyken anlaşılır hatayla durur, hiçbir şey değiştirmez; düğüm kökte, rotasız, kök düzeyin sonuna eklenir;
    /// Admin ve grid-sandik-kapat W rolü W alır, R/N rolü almaz; rol × seviye NOTICE yazılır. Tekrar çalıştırma rol
    /// yönetiminden kaldırılan izni geri vermez, sonradan grid-sandik-kapat W'si alan role izin vermez, kaydı çoğaltmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik52_GridKapatmaWRolleriWAlir45ve50suzDurur()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            await db.Database.OpenConnectionAsync();
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))[GridKaliteOnayiBetigi]);
            var betik = $"uygulandi/2026-12/{GridKaliteOnayiBetigi}.sql";

            // 45 uygulanmamış (grid-sandik-kapat yok): betik durur, hiçbir şey değişmez.
            var hata45 = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() => CalistirAsync(db, betik));
            Assert.Contains("45 numaralı betik", hata45.Message);
            await db.Database.ExecuteSqlRawAsync("ROLLBACK");
            Assert.False(await db.MenuTanimlari.AnyAsync(m => m.Id == 5286));

            // 45 sonrası: grid-sandik-kapat Admin W, PersonelGrid (3) W, Yonetici (4) R, Surec (6) N.
            db.MenuTanimlari.Add(new MenuTanimi
            {
                Id = 5274, Kod = YetkiKodlari.Sandik.GridSandikKapat, LabelKey = "MENU.GRID_SANDIK_KAPAT", Icon = "ri-lock-line", Sira = 90
            });
            db.RolYetkileri.AddRange(
                new RolYetki { RolId = SistemRolleri.AdminId, MenuTanimiId = 5274, YetkiTipiId = (int)YetkiTipi.W },
                new RolYetki { RolId = 3, MenuTanimiId = 5274, YetkiTipiId = (int)YetkiTipi.W },
                new RolYetki { RolId = 4, MenuTanimiId = 5274, YetkiTipiId = (int)YetkiTipi.R },
                new RolYetki { RolId = 6, MenuTanimiId = 5274, YetkiTipiId = (int)YetkiTipi.N });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            // 50 uygulanmamış (madde sonucu kolonu yok): betik durur.
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "SandikKaliteKontrolMaddeleri" RENAME COLUMN "Sonuc" TO "GeciciSonuc" """);
            var hata50 = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() => CalistirAsync(db, betik));
            Assert.Contains("50 numaralı betik", hata50.Message);
            await db.Database.ExecuteSqlRawAsync("ROLLBACK");
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "SandikKaliteKontrolMaddeleri" RENAME COLUMN "GeciciSonuc" TO "Sonuc" """);
            Assert.False(await db.MenuTanimlari.AnyAsync(m => m.Id == 5286));

            // Kod başka kimlikte kayıtlı: betik durur.
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "MenuTanimlari" ("Id", "Kod", "LabelKey", "Icon", "Sira", "CreatedDate")
                VALUES (5299, 'grid-sandik-kalite-onayi', 'MENU.X', '', 99, now())
                """);
            var cakisma = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() => CalistirAsync(db, betik));
            Assert.Contains("5286 numaralı menü tanımı", cakisma.Message);
            await db.Database.ExecuteSqlRawAsync("ROLLBACK");
            await db.Database.ExecuteSqlRawAsync("""DELETE FROM "MenuTanimlari" WHERE "Id" = 5299""");
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))[GridKaliteOnayiBetigi]);

            var bildirimler = new List<string>();
            ((NpgsqlConnection)db.Database.GetDbConnection()).Notice += (_, e) => bildirimler.Add(e.Notice.MessageText);
            await CalistirAsync(db, betik);

            var dugum = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == YetkiKodlari.Sandik.GridSandikKaliteOnayi);
            Assert.Equal((5286, (string?)null, (int?)null, "MENU.GRID_SANDIK_KALITE_ONAYI"),
                (dugum.Id, dugum.Route, dugum.ParentId, dugum.LabelKey));
            Assert.True(dugum.Sira > (await db.MenuTanimlari.AsNoTracking()
                .Where(m => m.ParentId == null && m.Id != 5286).MaxAsync(m => m.Sira)));
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W), (3, (int)YetkiTipi.W)],
                await IzinlerAsync(db, YetkiKodlari.Sandik.GridSandikKaliteOnayi));
            Assert.Contains("Rol \"Admin\": grid-sandik-kalite-onayi = W", bildirimler);
            Assert.Contains("Rol \"PersonelGrid\": grid-sandik-kalite-onayi = W", bildirimler);
            Assert.Equal("uygulanmış", (await BetikDurumuAsync(db))[GridKaliteOnayiBetigi]);

            // Tekrar: PersonelGrid'in izni kaldırılır, Kalite (5) rolüne sonradan grid-sandik-kapat W verilir; ikisi de
            // değişmez, kayıt çoğalmaz.
            await db.Database.ExecuteSqlRawAsync("""
                DELETE FROM "RolYetkileri" WHERE "RolId" = 3 AND "MenuTanimiId" = 5286;
                INSERT INTO "RolYetkileri" ("RolId", "MenuTanimiId", "YetkiTipiId", "CreatedDate") VALUES (5, 5274, 3, now());
                """);
            var kayitlar = await BetikKayitlariAsync(db);
            await CalistirAsync(db, betik);
            Assert.Equal([(SistemRolleri.AdminId, (int)YetkiTipi.W)], await IzinlerAsync(db, YetkiKodlari.Sandik.GridSandikKaliteOnayi));
            Assert.Equal(1, await db.MenuTanimlari.CountAsync(m => m.Kod == YetkiKodlari.Sandik.GridSandikKaliteOnayi));
            Assert.Equal(dugum.Sira, (await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Id == 5286)).Sira);
            Assert.Equal(kayitlar, await BetikKayitlariAsync(db));
        });
    }

    /// <summary>
    /// 53: kolonun eklendiği çalıştırmada aktif (iptal edilmemiş) PO kalemi olan kayıt eski kuralda (6), PO'suz ya da
    /// yalnız iptal edilmiş PO'lu kayıt yeni kuralda (3) kalır; kolon varsayılanı 3'tür ve 3/6 dışı değer reddedilir.
    /// Tekrar çalıştırma veriyi yeniden yazmaz: sonradan yeni kuralla PO açılan kayıt 6'ya çevrilmez, kayıt çoğalmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik53_AktifPoluKayitEskiKuraldaKalirTekrardaVeriDegismez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            await db.Database.OpenConnectionAsync();
            FinansIsKaydi Kayit(string ad) => new()
            {
                IsAdi = ad, ProjeNo = "PA600-27", Musteri = "QA", IsTuru = FinansIsTuru.AnaAmbalaj, KaynakTuru = "Manuel",
                KaynakAktif = true, Adet = 1, Birim = "m³", BirimM3 = 11.0812m, ToplamM3 = 11.0812m,
                FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup, BirimFiyatSnapshot = 561m, ParaBirimiSnapshot = "EUR",
                KdvOraniSnapshot = 20, UretimTarihi = new(2026, 12, 1), FinansTarihi = new(2026, 12, 1), FinansDonemi = new(2026, 12, 1),
                KayitTarihi = new(2026, 12, 1)
            };
            FinansSiparis Po(string no, bool iptal, params FinansIsKaydi[] isler)
            {
                var po = new FinansSiparis { KayitNo = $"SIP-{no}", PoNumarasi = no, SiparisTarihi = new(2026, 12, 2), ParaBirimi = "EUR", IptalEdildi = iptal };
                foreach (var isKaydi in isler)
                    po.Kalemler.Add(new FinansSiparisKalemi
                    {
                        FinansIsKaydi = isKaydi, Adet = 1, M3 = 11.0812m, FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup,
                        BirimFiyatSnapshot = 561m, ParaBirimiSnapshot = "EUR", KdvOraniSnapshot = 20,
                        NetTutarSnapshot = 6216.55m, KdvTutariSnapshot = 1243.31m, ToplamTutarSnapshot = 7459.86m
                    });
                return po;
            }
            var posuz = Kayit("PO'suz");
            var aktifPolu = Kayit("Aktif PO'lu");
            var iptalPolu = Kayit("Yalnız iptal PO'lu");
            var ikisi = Kayit("İptal ve aktif PO'lu");
            db.AddRange(Po("PO-AKTIF", false, aktifPolu, ikisi), Po("PO-IPTAL", true, iptalPolu, ikisi));
            db.Add(posuz);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            // Önceki sürüm: kolon yok.
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "FinansIsKayitlari" DROP COLUMN "M3FiyatBasamagi" """);
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))[M3FiyatBasamagiBetigi]);

            var betik = $"uygulandi/2026-12/{M3FiyatBasamagiBetigi}.sql";
            // Betiğin başındaki yorumdaki salt okunur önizleme: 2 kayıt eski kuralda kalır, 2 kayıt yeni kurala geçer ve ikisinin
            // de neti 6.216,55'ten 6.216,44'e iner (toplam −0,22); onayı düşecek kayıt yok.
            var metin = await File.ReadAllTextAsync(Betik(betik));
            var onizlemeBasi = metin.IndexOf("/*", StringComparison.Ordinal) + 2;
            await using (var onizleme = db.Database.GetDbConnection().CreateCommand())
            {
                onizleme.CommandText = metin[onizlemeBasi..metin.IndexOf("*/", onizlemeBasi, StringComparison.Ordinal)];
                await using var okuyucu = await onizleme.ExecuteReaderAsync();
                Assert.True(await okuyucu.ReadAsync());
                Assert.Equal(("EUR", 2L, 2L, 2L, -0.22m, 0L), (okuyucu.GetString(0), okuyucu.GetInt64(1), okuyucu.GetInt64(2),
                    okuyucu.GetInt64(3), okuyucu.GetDecimal(4), okuyucu.GetInt64(5)));
                Assert.False(await okuyucu.ReadAsync());
            }
            await CalistirAsync(db, betik);

            async Task<short[]> Basamaklar() => await db.Set<FinansIsKaydi>().AsNoTracking()
                .Where(x => new[] { posuz.Id, aktifPolu.Id, iptalPolu.Id, ikisi.Id }.Contains(x.Id))
                .OrderBy(x => x.Id == posuz.Id ? 0 : x.Id == aktifPolu.Id ? 1 : x.Id == iptalPolu.Id ? 2 : 3)
                .Select(x => x.M3FiyatBasamagi).ToArrayAsync();
            Assert.Equal(new short[] { 3, 6, 3, 6 }, await Basamaklar());
            Assert.Equal("uygulanmış", (await BetikDurumuAsync(db))[M3FiyatBasamagiBetigi]);

            // Kolon varsayılanı 3; 3/6 dışı değer kısıtla reddedilir.
            Assert.Equal("3", await db.Database.SqlQueryRaw<string>("""
                SELECT column_default AS "Value" FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name = 'FinansIsKayitlari' AND column_name = 'M3FiyatBasamagi'
                """).SingleAsync());
            await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(
                """UPDATE "FinansIsKayitlari" SET "M3FiyatBasamagi" = 4 WHERE "Id" = {0}""", posuz.Id));

            // Tekrar: PO'suz kayda yeni kuralla PO açılır (aktif PO'lu olur); basamağı 3 kalır, kayıt çoğalmaz.
            db.Add(Po("PO-YENI", false, await db.Set<FinansIsKaydi>().SingleAsync(x => x.Id == posuz.Id)));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var kayitlar = await BetikKayitlariAsync(db);
            await CalistirAsync(db, betik);
            Assert.Equal(new short[] { 3, 6, 3, 6 }, await Basamaklar());
            Assert.Equal(kayitlar, await BetikKayitlariAsync(db));
        });
    }

    /// <summary>
    /// 54: kolonun eklendiği çalıştırmada satır yuvarlama farkı C# kuralıyla (<see cref="FinansSatirYuvarlamasi"/>) birebir
    /// aynı yazılır: PA600-27 SARF satırı 609,50, NET satırı 6.216,44; donuk (aktif PO'lu, elle netli, PO öncesi onaylı ya
    /// da onay bekleyen) kayıt değişmez ve neti hedeften düşülür, onay düşmez; reddedilen talebin kaydı serbesttir;
    /// malzemeli satırda kontra ve ahşap ayrı yuvarlanır; negatif fark ve yarım (x,xxx5) m³ C# ile aynı; sıfır m³ kayda fark
    /// yazılmaz, küçük tabanlı kaydın neti eksiye inmez, güvenlik sınırını aşan satıra dokunulmaz; m³ dışı, iptal edilmiş ve
    /// bütünüyle donuk satır değişmez. Betikten sonra uygulamanın yeniden hesaplaması hiçbir farkı değiştirmez. Önizleme
    /// sayıları gerçek sonuçla tutar. Tekrar çalıştırma veriyi yeniden yazmaz.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik54_SatirFarkiCSharpKuraliylaAyniTekrardaVeriDegismez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            await db.Database.OpenConnectionAsync();
            var donem = new DateTime(2026, 12, 1);
            FinansIsKaydi Kayit(string projeNo, decimal m3, decimal fiyat, FinansIsTuru tur = FinansIsTuru.AnaAmbalaj) => new()
            {
                IsAdi = projeNo, ProjeNo = projeNo, Musteri = "QA", IsTuru = tur, KaynakTuru = "Manuel", KaynakAktif = true, Adet = 1,
                Birim = "m³", BirimM3 = m3, ToplamM3 = m3, AhsapM3 = m3, FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup,
                BirimFiyatSnapshot = fiyat, ParaBirimiSnapshot = "EUR", KdvOraniSnapshot = 20, UretimTarihi = donem,
                FinansTarihi = donem.AddDays(9), FinansDonemi = donem, KayitTarihi = donem
            };
            List<FinansIsKaydi> Satir(string projeNo, decimal fiyat, IEnumerable<decimal> m3ler, FinansIsTuru tur = FinansIsTuru.AnaAmbalaj)
                => m3ler.Select(m3 => Kayit(projeNo, m3, fiyat, tur)).ToList();
            FinansSiparis Po(string no, params FinansIsKaydi[] isler)
            {
                var po = new FinansSiparis { KayitNo = $"SIP-{no}", PoNumarasi = no, SiparisTarihi = donem, ParaBirimi = "EUR" };
                foreach (var isKaydi in isler)
                    po.Kalemler.Add(new FinansSiparisKalemi
                    {
                        FinansIsKaydi = isKaydi, Adet = 1, M3 = isKaydi.ToplamM3, FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Metrekup,
                        BirimFiyatSnapshot = isKaydi.BirimFiyatSnapshot, ParaBirimiSnapshot = "EUR", KdvOraniSnapshot = 20,
                        NetTutarSnapshot = FinansTutarKurallari.TabanNet(isKaydi)
                    });
                return po;
            }

            var sarf = Satir("PA600-27", 500m, [0.048555m, 0.069223m, 0.050592m, 0.067529m, 0.024737m, 0.062987m, 0.044185m,
                0.069396m, 0.054051m, 0.100379m, 0.030174m, 0.055255m, 0.028183m, 0.053561m, 0.050876m, 0.151829m, 0.058350m,
                0.058350m, 0.070360m, 0.070360m], FinansIsTuru.SarfKereste);
            var net = Satir("PA600-27", 561m, [0.441412m, 0.629300m, 0.459925m, 0.613898m, 0.224882m, 0.572608m, 0.401680m,
                0.630870m, 0.491375m, 0.912533m, 0.274313m, 0.502317m, 0.256211m, 0.486920m, 0.462512m, 1.380262m, 0.530451m,
                0.530451m, 0.639640m, 0.639640m]);
            // PO öncesi onaylı kayıt donuktur: satır kuruşu en büyük kalıntılı (17.) sandığa gidecekken o onaylı olduğu için
            // başka sandığa gider; onay düşmez.
            (net[16].PoOnayNetTutar, net[16].PoOnayParaBirimi) = (FinansTutarKurallari.TabanNet(net[16]), "EUR");
            var donuklu = Satir("PA600-25", 561m, [0.553416m, 0.553416m, 0.553416m]);
            var malzemeli = Satir("KONTRA", 600m, [0.003m, 0.003m]);
            malzemeli.ForEach(x => (x.AhsapBirimFiyatSnapshot, x.AhsapM3, x.KontraM3) = (400m, 0.0016m, 0.0014m));
            // Onay bekleyen kayıt donuktur; reddedilen talebin kaydı serbesttir.
            var negatif = Satir("NEGATIF", 100m, [0.0015m, 0.0015m, 0.0015m]);
            var reddedilen = Satir("RED", 100m, [0.0015m, 0.0015m, 0.0015m]);
            // Yarım m³ (0,0005 → 0,001) C# ve PostgreSQL'de sıfırdan uzağa yuvarlanır.
            var yarim = Satir("YARIM", 1000m, [0.0005m, 0.0005m]);
            var tumuDonuk = Satir("DONUK", 100m, [0.0015m, 0.0015m]);
            // Sıfır m³ kayıt dağıtıma girmez; küçük tabanlı kayda tabanından fazlası düşülmez; sınırı aşan satıra dokunulmaz.
            var sifir = Satir("SIFIR", 1000m, [0.0014m, 0.0014m, 0m]);
            var kucuk = Satir("KUCUK", 10m, [0.0005m, 0.0105m, 0.002m, 0.002m, 0.002m]);
            kucuk.Skip(2).ToList().ForEach(x => x.ManuelNetTutar = 0.03m);
            var sinir = Satir("SINIR", 100m, [0.0015m, 0.0015m, 0.0015m]);
            sinir[0].ManuelNetTutar = 5.00m;
            var ozel = Kayit("OZEL", 0.0014m, 1000m, FinansIsTuru.OzelIs);
            var adetli = Kayit("ADET", 0.0014m, 10m);
            adetli.FiyatlandirmaBirimiSnapshot = FinansFiyatlandirmaBirimi.Adet;
            var iptal = Kayit("PA600-25", 0.553416m, 561m);
            iptal.IptalEdildi = true;
            var talepEden = new Kullanici
            {
                AdSoyad = "Sentetik betik", Email = $"betik-{Guid.NewGuid():N}@example.invalid", SifreHash = "synthetic",
                RolId = SistemRolleri.AdminId
            };
            db.Add(talepEden);
            await db.SaveChangesAsync();
            FinansPoOnayTalebi Talep(FinansIsKaydi isKaydi, OnayDurumu karar)
            {
                var talep = new FinansPoOnayTalebi
                {
                    ProjeNo = isKaydi.ProjeNo, Musteri = "QA", IsTuru = isKaydi.IsTuru, ParaBirimi = "EUR", KalemSayisi = 1,
                    NetTutar = FinansTutarKurallari.TabanNet(isKaydi), OnizlemeJson = """{"kalemler":[{}]}""",
                    OnizlemeHash = new string('0', 64), TalepEdenKullaniciId = talepEden.Id
                };
                isKaydi.PoOnayTalebi = talep;
                db.Add(talep);
                db.Add(new OnayBekleyenIslem
                {
                    IslemKodu = OnayIslemKodlari.FinansPoIsOnayi, IslemAciklamasi = "PO öncesi iş onayı", CommandType = "test",
                    PayloadJson = "{}", TalepEdenKullaniciId = talepEden.Id, Durum = karar,
                    ReferansTipi = OnayReferansTipleri.FinansPoOnayTalebi
                });
                return talep;
            }
            var bekleyenTalep = Talep(negatif[0], OnayDurumu.Bekliyor);
            var redTalep = Talep(reddedilen[0], OnayDurumu.Reddedildi);
            db.AddRange([.. sarf, .. net, .. donuklu, .. malzemeli, .. negatif, .. reddedilen, .. yarim, .. tumuDonuk, .. sifir,
                .. kucuk, .. sinir, ozel, adetli, iptal]);
            db.AddRange(Po("PO-DONUK", donuklu[0]), Po("PO-TUMU", [.. tumuDonuk]));
            await db.SaveChangesAsync();
            // Onay kaydı talebe kimliğiyle bağlanır (Onay Merkezi'nin referansı).
            var kuyruk = await db.OnayBekleyenIslemler.OrderBy(x => x.Id).ToListAsync();
            (kuyruk[0].ReferansId, kuyruk[1].ReferansId) = (bekleyenTalep.Id, redTalep.Id);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            // Önceki sürüm: kolon yok.
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "FinansIsKayitlari" DROP COLUMN "SatirYuvarlamaFarki" """);
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))[SatirYuvarlamaBetigi]);

            var betik = $"bekleyen/{SatirYuvarlamaBetigi}.sql";
            // Salt okunur önizleme: 12 m³ satırı; 9'unda dağıtım var (SARF, NET, PO'lu, malzemeli, negatif, reddedilen, yarım,
            // sıfır, küçük); tümü PO'lu satırın uygun kaydı yok, sınır satırı sınırı aşar; 36 kaydın farkı değişir, en büyüğü 0,50.
            var metin = await File.ReadAllTextAsync(Betik(betik));
            var onizlemeBasi = metin.IndexOf("/*", StringComparison.Ordinal) + 2;
            await using (var onizleme = db.Database.GetDbConnection().CreateCommand())
            {
                onizleme.CommandText = metin[onizlemeBasi..metin.IndexOf("*/", onizlemeBasi, StringComparison.Ordinal)];
                await using var okuyucu = await onizleme.ExecuteReaderAsync();
                Assert.True(await okuyucu.ReadAsync());
                Assert.Equal(("EUR", 12L, 9L, 1L, 1L, 36L, 0.50m), (okuyucu.GetString(0), okuyucu.GetInt64(1), okuyucu.GetInt64(2),
                    okuyucu.GetInt64(3), okuyucu.GetInt64(4), okuyucu.GetInt64(5), okuyucu.GetDecimal(6)));
                Assert.False(await okuyucu.ReadAsync());
            }
            await CalistirAsync(db, betik);
            Assert.Equal("uygulanmış", (await BetikDurumuAsync(db))[SatirYuvarlamaBetigi]);

            async Task<List<FinansIsKaydi>> Kayitlar() => await db.Set<FinansIsKaydi>().AsNoTracking()
                .Include(x => x.SiparisKalemleri).ThenInclude(x => x.FinansSiparis).OrderBy(x => x.Id).ToListAsync();
            var sonuc = (await Kayitlar()).ToDictionary(x => x.Id);
            decimal[] Farklar(IEnumerable<FinansIsKaydi> grup) => grup.Select(x => sonuc[x.Id].SatirYuvarlamaFarki).ToArray();
            decimal Net(IEnumerable<FinansIsKaydi> grup) => grup.Sum(x => FinansTutarKurallari.IsNet(sonuc[x.Id]));
            Assert.Equal((609.50m, 6216.44m, 931.26m, 3.00m, 0.50m, 0.50m, 1.00m),
                (Net(sarf), Net(net), Net(donuklu), Net(malzemeli), Net(negatif), Net(reddedilen), Net(yarim)));
            Assert.Equal((0m, FinansTutarKurallari.TabanNet(sonuc[net[16].Id])), (sonuc[net[16].Id].SatirYuvarlamaFarki, sonuc[net[16].Id].PoOnayNetTutar!.Value));
            Assert.True(FinansPoOnayKurali.OnayGecerli(sonuc[net[16].Id]));
            Assert.Equal([0m, 0.29m, 0.28m], Farklar(donuklu));
            Assert.Equal([0.10m, 0.10m], Farklar(malzemeli));
            Assert.Equal([0m, -0.05m, -0.05m], Farklar(negatif));
            // Talepli kayıt talepten sonra eklendiği için kimlik sırası liste sırasından farklı olabilir; kalıntılar eşit, Id sırası.
            Assert.Equal([-0.04m, -0.03m, -0.03m], Farklar(reddedilen.OrderBy(x => x.Id)));
            Assert.Equal([-0.50m, -0.50m], Farklar(yarim));
            Assert.Equal([0.50m, 0.50m, 0m], Farklar(sifir));
            Assert.Equal([-0.01m, -0.03m, 0m, 0m, 0m], Farklar(kucuk));
            Assert.Equal((0m, 0.08m), (FinansTutarKurallari.IsNet(sonuc[kucuk[0].Id]), FinansTutarKurallari.IsNet(sonuc[kucuk[1].Id])));
            Assert.Equal([0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m], Farklar([.. tumuDonuk, .. sinir, ozel, adetli, iptal]));

            // C# kuralı (onay bekleyen kayıt aynı tanımla) betiğin yazdığını birebir verir; uygulamanın yeniden hesaplaması
            // hiçbir farkı değiştirmez ve sınırı aşan satırı atlar.
            var cSharp = FinansSatirYuvarlamasi.Hesapla([.. sonuc.Values], x => x.Id == negatif[0].Id);
            Assert.All(cSharp.Farklar, x => Assert.Equal(x.Value, x.Key.SatirYuvarlamaFarki));
            Assert.Equal("SINIR", Assert.Single(cSharp.Atlananlar).Anahtar.ProjeNo);
            var izlenen = await db.Set<FinansIsKaydi>().ToListAsync();
            await new FinansSatirYuvarlamaYurutucu(db, new FinansDenetimKaydi(db, new BetikKullanicisi()), new FinansPoOnayOkuyucu(db),
                    NullLogger<FinansSatirYuvarlamaYurutucu>.Instance)
                .YenidenHesaplaAsync([], izlenen, CancellationToken.None);
            Assert.False(await db.Set<FinansDegisiklikGecmisi>().AnyAsync());
            db.ChangeTracker.Clear();

            // Tekrar: kolon var, hiçbir fark yeniden yazılmaz (elle değiştirilen fark yerinde kalır), kayıt çoğalmaz.
            await db.Database.ExecuteSqlRawAsync("""UPDATE "FinansIsKayitlari" SET "SatirYuvarlamaFarki" = 0.05 WHERE "Id" = {0}""", sarf[0].Id);
            var kayitlar = await BetikKayitlariAsync(db);
            await CalistirAsync(db, betik);
            Assert.Equal(0.05m, (await Kayitlar()).Single(x => x.Id == sarf[0].Id).SatirYuvarlamaFarki);
            Assert.Equal(kayitlar, await BetikKayitlariAsync(db));
        });
    }

    private sealed class BetikKullanicisi : _3K.Core.Interfaces.ICurrentUserService
    {
        public int? UserId => 7;
        public bool IsAuthenticated => true;
    }

    /// <summary>
    /// 51: eski Ambalaj işlem/alan kodlarının seviyesi sekmelere taşınır (görüntüleme kodu en fazla R, işlem kodu yalnız
    /// kendisi ve rolün kökü W ise, kök R İç Sandık Tipleri'ne R, PDF indirme tek başına hiçbir şey; rolün kök seviyesi
    /// tavandır; kök R iken işlem W'si eski modelde hiçbir şey açmadığı için sekme R'si de vermez). Onaysız
    /// çalıştırma listeyi yazar ve hiçbir şeyi değiştirmeden durur; onaylı çalıştırma eski kodları izinleriyle siler.
    /// Tekrar çalıştırma onay istemez ve sonradan düşürülen izni (Admin'inki dahil) geri yükseltmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik51_EskiAmbalajKodlariSekmeyeTasinirOnaysizHicbirSeyDegismez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            await db.Database.OpenConnectionAsync();
            (int Id, string Kod)[] eskiKodlar =
            [
                (5100, "ambalaj-kayit-duzenle"), (5101, "ambalaj-plan-goruntule"), (5102, "ambalaj-m3-goruntule"),
                (5103, "ambalaj-rapor-goruntule"), (5104, "ambalaj-iptal"), (5105, "ambalaj-bekleyen-goruntule"),
                (5106, "ambalaj-pdf-indir"), (5107, "ambalaj-kayit-ekle")
            ];
            db.MenuTanimlari.AddRange(eskiKodlar.Select((x, i) => new MenuTanimi
            {
                Id = x.Id, Kod = x.Kod, LabelKey = "MENU." + x.Kod, Icon = "", Sira = i + 1, ParentId = 46
            }));
            // Rol 7: tohumda yok; kök R + yalnız işlem kodlarında W.
            db.Roller.Add(new Rol { Id = 7, Ad = "AmbalajIslemW" });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""DELETE FROM "RolYetkileri" WHERE "RolId" IN (4, 5, 6) AND "MenuTanimiId" = 46""");
            RolYetki Izin(int rol, int menu, YetkiTipi seviye) => new() { RolId = rol, MenuTanimiId = menu, YetkiTipiId = (int)seviye };
            db.RolYetkileri.AddRange(
                // Rol 4: kök W; plan görüntüleme W (görüntüleme → en fazla R), kayıt ekle R (işlem R'si taşınmaz),
                // iptal W (kritik W), PDF indirme R (tek başına hiçbir şey).
                Izin(4, 46, YetkiTipi.W), Izin(4, 5101, YetkiTipi.W), Izin(4, 5107, YetkiTipi.R), Izin(4, 5104, YetkiTipi.W),
                Izin(4, 5106, YetkiTipi.R),
                // Rol 5: kök R (tavan); kayıt düzenle W, m³ ve bekleyen görüntüleme R, rapor R.
                Izin(5, 46, YetkiTipi.R), Izin(5, 5100, YetkiTipi.W), Izin(5, 5102, YetkiTipi.R), Izin(5, 5105, YetkiTipi.R),
                Izin(5, 5103, YetkiTipi.R),
                // Rol 6: kök izni yok; kayıt düzenle W hiçbir şey açmaz.
                Izin(6, 5100, YetkiTipi.W),
                // Rol 7: kök R + yalnız işlem W (kayıt ekle, kayıt düzenle, iptal): eski modelde kök tavan olduğu için bu
                // W'ler hiçbir işlem açmıyordu; Üretim/Özel Sandıklar/kritik işleme R da taşımaz, yalnız kökten İç Sandık R.
                Izin(7, 46, YetkiTipi.R), Izin(7, 5107, YetkiTipi.W), Izin(7, 5100, YetkiTipi.W), Izin(7, 5104, YetkiTipi.W));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var once = await db.RolYetkileri.AsNoTracking().CountAsync();
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))[AmbalajSekmeBetigi]);

            // Onaysız: liste yazılır, hiçbir şey değişmez.
            var hata = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() => CalistirAsync(db, $"uygulandi/2026-12/{AmbalajSekmeBetigi}.sql"));
            Assert.Contains("Onay yok", hata.Message);
            await db.Database.ExecuteSqlRawAsync("ROLLBACK");
            Assert.False(await db.MenuTanimlari.AnyAsync(m => m.Id >= 5281 && m.Id <= 5285));
            Assert.Equal(eskiKodlar.Length, await db.MenuTanimlari.CountAsync(m => m.ParentId == 46));
            Assert.Equal(once, await db.RolYetkileri.CountAsync());
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))[AmbalajSekmeBetigi]);

            // Onaylı.
            await db.Database.ExecuteSqlRawAsync("SELECT set_config('uc_k.ambalaj_sekme_yetkisi', current_database(), false)");
            await CalistirAsync(db, $"uygulandi/2026-12/{AmbalajSekmeBetigi}.sql");
            async Task<List<(int RolId, int YetkiTipiId)>> Roller456Async(string kod) =>
                (await IzinlerAsync(db, kod)).Where(x => x.RolId is 4 or 5 or 6 or 7).ToList();
            Assert.Equal([(4, (int)YetkiTipi.R), (5, (int)YetkiTipi.R)], await Roller456Async(YetkiKodlari.Ambalaj.SekmeUretim));
            Assert.Equal([(5, (int)YetkiTipi.R)], await Roller456Async(YetkiKodlari.Ambalaj.SekmeOzelSandik));
            Assert.Equal([(4, (int)YetkiTipi.R), (5, (int)YetkiTipi.R), (7, (int)YetkiTipi.R)],
                await Roller456Async(YetkiKodlari.Ambalaj.SekmeIcSandik));
            Assert.Equal([(5, (int)YetkiTipi.R)], await Roller456Async(YetkiKodlari.Ambalaj.SekmeRaporlar));
            Assert.Equal([(4, (int)YetkiTipi.W)], await Roller456Async(YetkiKodlari.Ambalaj.KritikIslem));
            foreach (var (_, kod, _, _) in AmbalajSekmeDugumleri)
                Assert.Contains((SistemRolleri.AdminId, (int)YetkiTipi.W), await IzinlerAsync(db, kod));
            Assert.Equal(AmbalajSekmeDugumleri.Select(x => x.Id).Order(),
                await db.MenuTanimlari.AsNoTracking().Where(m => m.ParentId == 46).Select(m => m.Id).OrderBy(x => x).ToListAsync());
            Assert.False(await db.RolYetkileri.AnyAsync(ry => ry.MenuTanimiId >= 5100 && ry.MenuTanimiId <= 5107));
            Assert.Equal("uygulanmış", (await BetikDurumuAsync(db))[AmbalajSekmeBetigi]);

            // Tekrar: onay gerekmez; Admin'in düşürülen Üretim izni geri yükselmez, hiçbir izin değişmez.
            await db.Database.ExecuteSqlRawAsync("SELECT set_config('uc_k.ambalaj_sekme_yetkisi', '', false)");
            await db.Database.ExecuteSqlRawAsync("""UPDATE "RolYetkileri" SET "YetkiTipiId" = 2 WHERE "RolId" = 1 AND "MenuTanimiId" = 5281""");
            var izinlerOnce = await db.RolYetkileri.AsNoTracking().OrderBy(x => x.RolId).ThenBy(x => x.MenuTanimiId)
                .Select(x => new { x.RolId, x.MenuTanimiId, x.YetkiTipiId }).ToListAsync();
            await CalistirAsync(db, $"uygulandi/2026-12/{AmbalajSekmeBetigi}.sql");
            Assert.Equal(izinlerOnce, await db.RolYetkileri.AsNoTracking().OrderBy(x => x.RolId).ThenBy(x => x.MenuTanimiId)
                .Select(x => new { x.RolId, x.MenuTanimiId, x.YetkiTipiId }).ToListAsync());
        });
    }

    /// <summary>
    /// 51'in yedek ve geri alma eşi: yedek 51'den önce eski Ambalaj kodlarını (alt düğüm dahil) ve izinlerini yazar. Geri
    /// alma yedek yoksa hata verir; onaysız listeyi yazıp hiçbir şeyi değiştirmeden durur; onaylı eski kodları aynı kimlik,
    /// üst düğüm ve izinle geri ekler, sekme düğümlerini izinleriyle siler, başka izne dokunmaz ve 51'i uygulanmamış
    /// gösterir. Tekrarı onay istemez ve geri eklenmiş düğümde sonradan değiştirilen izni ezmez.
    /// </summary>
    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_Betik51_YedekVeGeriAlma_EskiKodlarVeIzinlerGeriGelir()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            await db.Database.OpenConnectionAsync();
            var yedeksiz = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() => CalistirAsync(db, AmbalajSekmeGeriAlma));
            Assert.Contains("Yedek tablosu", yedeksiz.Message);

            // Eski kodlar: biri kökün, biri onun altında (üst düğüm önce geri eklenmeli, alt düğüm önce silinmeli).
            db.MenuTanimlari.AddRange(
                new MenuTanimi { Id = 5100, Kod = "ambalaj-kayit-duzenle", LabelKey = "MENU.AMBALAJ_KAYIT_DUZENLE", Icon = "ri-edit-line", Sira = 3, ParentId = 46 },
                new MenuTanimi { Id = 5101, Kod = "ambalaj-m3-goruntule", LabelKey = "MENU.AMBALAJ_M3_GORUNTULE", Icon = "", Route = "/x", Sira = 7, ParentId = 5100 });
            await db.SaveChangesAsync();
            db.RolYetkileri.AddRange(
                new RolYetki { RolId = 4, MenuTanimiId = 5100, YetkiTipiId = (int)YetkiTipi.W },
                new RolYetki { RolId = 5, MenuTanimiId = 5101, YetkiTipiId = (int)YetkiTipi.R },
                new RolYetki { RolId = 6, MenuTanimiId = 5101, YetkiTipiId = (int)YetkiTipi.N });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            async Task<List<(int Id, string Kod, string LabelKey, string Icon, string? Route, int Sira, int? ParentId)>> EskiMenulerAsync() =>
                (await db.MenuTanimlari.AsNoTracking().Where(m => m.Id == 5100 || m.Id == 5101).OrderBy(m => m.Id)
                    .Select(m => new { m.Id, m.Kod, m.LabelKey, m.Icon, m.Route, m.Sira, m.ParentId }).ToListAsync())
                .Select(m => (m.Id, m.Kod, m.LabelKey, m.Icon, m.Route, m.Sira, m.ParentId)).ToList();
            async Task<List<(int RolId, int MenuTanimiId, int YetkiTipiId)>> IzinListesiAsync(Func<int, bool> menu) =>
                (await db.RolYetkileri.AsNoTracking().OrderBy(x => x.MenuTanimiId).ThenBy(x => x.RolId)
                    .Select(x => new { x.RolId, x.MenuTanimiId, x.YetkiTipiId }).ToListAsync())
                .Where(x => menu(x.MenuTanimiId)).Select(x => (x.RolId, x.MenuTanimiId, x.YetkiTipiId)).ToList();
            static bool Eski(int id) => id is 5100 or 5101;
            static bool Sekme(int id) => id is >= 5281 and <= 5285;
            var eskiMenuler = await EskiMenulerAsync();
            var eskiIzinler = await IzinListesiAsync(Eski);
            var digerIzinler = await IzinListesiAsync(id => !Eski(id) && !Sekme(id));

            await CalistirAsync(db, AmbalajSekmeYedek);
            await db.Database.ExecuteSqlRawAsync("SELECT set_config('uc_k.ambalaj_sekme_yetkisi', current_database(), false)");
            await CalistirAsync(db, $"uygulandi/2026-12/{AmbalajSekmeBetigi}.sql");
            Assert.Empty(await EskiMenulerAsync());
            Assert.Equal(5, await db.MenuTanimlari.CountAsync(m => m.Id >= 5281 && m.Id <= 5285));
            // 51'den sonra tekrar alınan yedek ilk değeri korur.
            await CalistirAsync(db, AmbalajSekmeYedek);

            // Onaysız: liste yazılır, hiçbir şey değişmez.
            var hata = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(() => CalistirAsync(db, AmbalajSekmeGeriAlma));
            Assert.Contains("Onay yok", hata.Message);
            await db.Database.ExecuteSqlRawAsync("ROLLBACK");
            Assert.Empty(await EskiMenulerAsync());
            Assert.Equal(5, await db.MenuTanimlari.CountAsync(m => m.Id >= 5281 && m.Id <= 5285));
            Assert.Equal("uygulanmış", (await BetikDurumuAsync(db))[AmbalajSekmeBetigi]);

            // Onaylı.
            await db.Database.ExecuteSqlRawAsync("SELECT set_config('uc_k.ambalaj_sekme_geri_al', current_database(), false)");
            await CalistirAsync(db, AmbalajSekmeGeriAlma);
            Assert.Equal(eskiMenuler, await EskiMenulerAsync());
            Assert.Equal(eskiIzinler, await IzinListesiAsync(Eski));
            Assert.False(await db.MenuTanimlari.AnyAsync(m => m.Id >= 5281 && m.Id <= 5285));
            Assert.Empty(await IzinListesiAsync(Sekme));
            Assert.Equal(digerIzinler, await IzinListesiAsync(id => !Eski(id) && !Sekme(id)));
            Assert.Equal("UYGULANMAMIŞ", (await BetikDurumuAsync(db))[AmbalajSekmeBetigi]);
            var kayitlar = await BetikKayitlariAsync(db);
            Assert.DoesNotContain(AmbalajSekmeBetigi, kayitlar.Keys);
            Assert.Contains("20261208_01_Ambalaj_Sekme_Yedek", kayitlar.Keys);
            Assert.Contains("20261208_01_Ambalaj_Sekme_Geri_Al", kayitlar.Keys);

            // Tekrar: onay gerekmez; geri eklenmiş düğümde sonradan düşürülen izin ezilmez.
            await db.Database.ExecuteSqlRawAsync("SELECT set_config('uc_k.ambalaj_sekme_geri_al', '', false)");
            await db.Database.ExecuteSqlRawAsync("""UPDATE "RolYetkileri" SET "YetkiTipiId" = 2 WHERE "RolId" = 4 AND "MenuTanimiId" = 5100""");
            var izinlerOnce = await IzinListesiAsync(_ => true);
            await CalistirAsync(db, AmbalajSekmeGeriAlma);
            Assert.Equal(izinlerOnce, await IzinListesiAsync(_ => true));
            Assert.Equal(eskiMenuler, await EskiMenulerAsync());
        });
    }

    /// <summary>Madde tablosunun kaldırma türü kısıtının nesne kimliği ve tanımı (yeniden kurulduysa oid değişir).</summary>
    private static async Task<(uint Oid, string Tanim)> KaldirmaTuruKisitiAsync(AppDbContext db)
    {
        await db.Database.OpenConnectionAsync();
        await using var komut = db.Database.GetDbConnection().CreateCommand();
        komut.CommandText = """
            SELECT oid, pg_get_constraintdef(oid) FROM pg_constraint
            WHERE conrelid = '"SandikKaliteKontrolMaddeleri"'::regclass AND conname = 'CK_SandikKaliteKontrolMaddeleri_KaldirmaTuruId'
            """;
        await using var okuyucu = await komut.ExecuteReaderAsync();
        Assert.True(await okuyucu.ReadAsync());
        return (okuyucu.GetFieldValue<uint>(0), okuyucu.GetString(1));
    }

    /// <summary>
    /// Canlıdaki Grid iş listesi düğümü (EF tohumunda yok) ve onu R ile gören PersonelGrid rolü; 23 numaralı betik bu
    /// rollere Grid Sahası R'si verir, Sira'yı da bu düğümden türetir.
    /// </summary>
    private static async Task GridIsListesiRolleriniKurAsync(AppDbContext db)
    {
        db.MenuTanimlari.Add(new MenuTanimi
        {
            Id = 117, Kod = YetkiKodlari.Sandik.GridIsListesi, LabelKey = "MENU.GRID_IS_LISTESI", Icon = "ri-list-check-3-line",
            Route = null, Sira = 9, ParentId = 5
        });
        db.RolYetkileri.Add(new RolYetki { RolId = 3, MenuTanimiId = 117, YetkiTipiId = (int)YetkiTipi.R });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    /// <summary>
    /// Türü olmayan (önceki sürüm) bağlantı ham SQL ile yazılır; EF modeli Tur kolonunu beklediği için kullanılamaz.
    /// </summary>
    private static async Task<int> ProjeVeTursuzBaglantiYazAsync(AppDbContext db)
    {
        var proje = new Proje { ProjeNo = "PA-FOTO", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal };
        db.Projeler.Add(proje);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"ProjeFotografBaglantilari\" (\"ProjeId\", \"Adres\", \"CreatedDate\") VALUES ({proje.Id}, 'https://foto.ornek.com/pa', now())");
        return proje.Id;
    }

    private sealed record SandikGecmisi(
        int KapaliSandikId, int AcikSandikId, int SevkliSandikId, int KullaniciId, DateTime SonKapanma, DateTime SevkliKapanma);

    /// <summary>
    /// Önceki sürümün sandık hareketleri: kapalı sandıkta kapatma → geri açma (arşivde) → toplu kapatma; açık sandıkta
    /// kapatma → geri açma ve başka bir işlem; sevkli sandıkta arşivde kullanıcısız (0) otomatik kapanma; silinmiş
    /// sandığın ve sayısal olmayan referansın kapatması. Sandık ham SQL ile yazılır (KapanmaTarihi kolonu henüz yok).
    /// </summary>
    private static async Task<SandikGecmisi> SandikHareketGecmisiYazAsync(AppDbContext db)
    {
        var kullanici = new Kullanici { AdSoyad = "Geçmiş Kullanıcı", BasHarf = "GK", Email = "gecmis@ornek.com", RolId = SistemRolleri.AdminId };
        var proje = new Proje { ProjeNo = "PA-GECMIS", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal };
        db.Kullanicilar.Add(kullanici);
        db.Projeler.Add(proje);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        async Task<int> SandikAsync(string no, int durumId) =>
            (await db.Database.SqlQueryRaw<int>(
                "INSERT INTO \"Sandiklar\" (\"ProjeId\", \"SandikNo\", \"TipId\", \"DurumId\", \"DepoLokasyonId\", \"SevkiyatDuzeltmeAcikMi\", \"CreatedDate\") " +
                "VALUES ({0}, {1}, 1, {2}, 1, false, now()) RETURNING \"Id\" AS \"Value\"",
                proje.Id, no, durumId).ToListAsync()).Single();
        var kapali = await SandikAsync("1", (int)SandikDurum.Kapandi);
        var acik = await SandikAsync("2", (int)SandikDurum.Hazirlaniyor);
        var sevkli = await SandikAsync("3", (int)SandikDurum.Sevkedildi);
        var t1 = new DateTime(2026, 9, 1, 8, 0, 0);
        var t2 = new DateTime(2026, 9, 2, 9, 0, 0);
        var t3 = new DateTime(2026, 9, 3, 10, 0, 0);
        async Task HareketAsync(bool arsiv, string referansId, string islem, int tip, DateTime tarih, int? kullaniciId = null)
        {
            var kim = kullaniciId ?? kullanici.Id;
            await (arsiv
                ? db.Database.ExecuteSqlAsync($"""
                    INSERT INTO "HareketGecmisleriArsiv" ("ProjeId", "ReferansTipi", "ReferansId", "Islem", "IslemTipiId", "KullaniciId", "Tarih", "Aciklama", "CreatedDate")
                    VALUES ({proje.Id}, 'Sandik', {referansId}, {islem}, NULLIF({tip}, 0), {kim}, {tarih}, 'eski açıklama', now())
                    """)
                : db.Database.ExecuteSqlAsync($"""
                    INSERT INTO "HareketGecmisleri" ("ProjeId", "ReferansTipi", "ReferansId", "Islem", "IslemTipiId", "KullaniciId", "Tarih", "Aciklama", "CreatedDate")
                    VALUES ({proje.Id}, 'Sandik', {referansId}, {islem}, NULLIF({tip}, 0), {kim}, {tarih}, 'eski açıklama', now())
                    """));
        }
        await HareketAsync(false, kapali.ToString(), "Sandık Manuel Kapatma", (int)IslemTipi.SandikKapatildi, t1);
        await HareketAsync(true, kapali.ToString(), "Sandık Geri Açıldı", 0, t2);
        await HareketAsync(false, kapali.ToString(), "Toplu Sandık Kapatma", (int)IslemTipi.TopluSandikKapatildi, t3);
        await HareketAsync(false, acik.ToString(), "Sandık Manuel Kapatma", (int)IslemTipi.SandikKapatildi, t1);
        await HareketAsync(false, acik.ToString(), "Sandık Geri Açıldı", 0, t2);
        await HareketAsync(false, acik.ToString(), "Sandık Lokasyon Güncellendi", (int)IslemTipi.SandikLokasyonGuncellendi, t3);
        // Arşivde kullanıcısı bilinmeyen (0) otomatik kapanma: olayın kullanıcısı boş kalır.
        await HareketAsync(true, sevkli.ToString(), "Sandık Otomatik Hazır", (int)IslemTipi.SandikOtomatikHazirlandi, t2, kullaniciId: 0);
        // Silinmiş sandığın ve sayısal olmayan referansın hareketi aktarılmaz.
        await HareketAsync(false, "999999", "Sandık Manuel Kapatma", (int)IslemTipi.SandikKapatildi, t1);
        await HareketAsync(false, "S-1", "Sandık Manuel Kapatma", (int)IslemTipi.SandikKapatildi, t1);
        return new SandikGecmisi(kapali, acik, sevkli, kullanici.Id, t3, t2);
    }

    private static async Task GecmisAktarildiAsync(AppDbContext db, SandikGecmisi gecmis, DateTime kapaliKapanma)
    {
        var olaylar = await db.SandikDurumOlaylari.AsNoTracking().OrderBy(o => o.SandikId).ThenBy(o => o.Tarih).ToListAsync();
        Assert.Equal(
            [(gecmis.KapaliSandikId, SandikDurumOlayTuru.Kapandi), (gecmis.KapaliSandikId, SandikDurumOlayTuru.Acildi),
             (gecmis.KapaliSandikId, SandikDurumOlayTuru.Kapandi), (gecmis.AcikSandikId, SandikDurumOlayTuru.Kapandi),
             (gecmis.AcikSandikId, SandikDurumOlayTuru.Acildi), (gecmis.SevkliSandikId, SandikDurumOlayTuru.Kapandi)],
            olaylar.Select(o => (o.SandikId!.Value, o.Tur)));
        Assert.All(olaylar, o =>
        {
            Assert.Equal(SandikDurumOlayKaynagi.GecmistenAktarildi, o.Kaynak);
            Assert.Equal(o.SandikId == gecmis.SevkliSandikId ? null : gecmis.KullaniciId, o.KullaniciId);
            Assert.Null(o.SebepId);
            Assert.StartsWith("Geçmiş kayıt: ", o.Not);
        });
        var sandiklar = await db.Sandiklar.AsNoTracking()
            .Where(s => s.Id == gecmis.KapaliSandikId || s.Id == gecmis.AcikSandikId || s.Id == gecmis.SevkliSandikId)
            .ToDictionaryAsync(s => s.Id, s => s.KapanmaTarihi);
        // Kapalı ve sevkli sandık son kapanmayı alır; açık sandığın kapanma tarihi yoktur.
        Assert.Equal(kapaliKapanma, sandiklar[gecmis.KapaliSandikId]);
        Assert.Equal(gecmis.SevkliKapanma, sandiklar[gecmis.SevkliSandikId]);
        Assert.Null(sandiklar[gecmis.AcikSandikId]);
    }

    /// <summary>
    /// Sandık Yönetimi'nden türeyen salt okuma izinlerinin (barkod arama 26, açılış istatistiği 27, barkod etiketi 29)
    /// beklentisi: Admin W, sandik-yonetimi'nde R/W olan diğer roller R.
    /// </summary>
    private static async Task<List<(int RolId, int YetkiTipiId)>> SandikYonetimiRolleriAsync(AppDbContext db) =>
        (await IzinlerAsync(db, YetkiKodlari.Sandik.Yonetimi))
        .Where(x => x.YetkiTipiId is (int)YetkiTipi.R or (int)YetkiTipi.W)
        .Select(x => (x.RolId, x.RolId == SistemRolleri.AdminId ? (int)YetkiTipi.W : (int)YetkiTipi.R))
        .Union([(SistemRolleri.AdminId, (int)YetkiTipi.W)])
        .OrderBy(x => x.Item1)
        .ToList();

    private static Task<List<(int RolId, int YetkiTipiId)>> GridSahaIzinleriAsync(AppDbContext db) =>
        IzinlerAsync(db, YetkiKodlari.Sandik.GridSahaGorunumu);

    private sealed record YuklemeBetikDurumu(
        List<(int Id, string? Route, int? ParentId, int Sira)> Dugumler,
        List<List<(int RolId, int YetkiTipiId)>> Izinler,
        (int Aile, int Tip) Tohumlar);

    /// <summary>31 ve 33 numaralı betiklerin bıraktıkları: düğümler (betikteki sırayla), her düğümün izinleri ve tohum sayıları.</summary>
    private static async Task<YuklemeBetikDurumu> YuklemeDurumuAsync(AppDbContext db)
    {
        var dugumler = new List<(int Id, string? Route, int? ParentId, int Sira)>();
        var izinler = new List<List<(int RolId, int YetkiTipiId)>>();
        foreach (var (kod, _, _, _) in YuklemeDugumleri)
        {
            var dugum = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == kod);
            dugumler.Add((dugum.Id, dugum.Route, dugum.ParentId, dugum.Sira));
            izinler.Add(await IzinlerAsync(db, kod));
        }
        var tohumlar = (await db.EkipmanAileleri.CountAsync(), await db.EkipmanTipleri.CountAsync());
        return new YuklemeBetikDurumu(dugumler, izinler, tohumlar);
    }

    private sealed record GridNakliyeBetikDurumu(
        List<(int Id, string? Route, int? ParentId, int Sira)> Dugumler,
        List<string> Etiketler,
        List<List<(int RolId, int YetkiTipiId)>> Izinler);

    /// <summary>40 numaralı betiğin bıraktıkları: düğümler (betikteki sırayla), etiket anahtarları ve her düğümün izinleri.</summary>
    private static async Task<GridNakliyeBetikDurumu> GridNakliyeDurumuAsync(AppDbContext db)
    {
        var dugumler = new List<(int Id, string? Route, int? ParentId, int Sira)>();
        var etiketler = new List<string>();
        var izinler = new List<List<(int RolId, int YetkiTipiId)>>();
        foreach (var (kod, _, _, _) in GridNakliyeDugumleri)
        {
            var dugum = await db.MenuTanimlari.AsNoTracking().SingleAsync(m => m.Kod == kod);
            dugumler.Add((dugum.Id, dugum.Route, dugum.ParentId, dugum.Sira));
            etiketler.Add(dugum.LabelKey);
            izinler.Add(await IzinlerAsync(db, kod));
        }
        return new GridNakliyeBetikDurumu(dugumler, etiketler, izinler);
    }

    private static async Task<List<(int RolId, int YetkiTipiId)>> IzinlerAsync(AppDbContext db, string kod) =>
        (await db.RolYetkileri.AsNoTracking()
            .Where(ry => ry.MenuTanimi.Kod == kod)
            .OrderBy(ry => ry.RolId)
            .Select(ry => new { ry.RolId, ry.YetkiTipiId })
            .ToListAsync())
        .Select(x => (x.RolId, x.YetkiTipiId))
        .ToList();

    /// <summary>Kaynak normal satır, iki saha projesi ve hedef sahada tek taşıma izi.</summary>
    private static async Task<int> TasimaIziYazAsync(AppDbContext db)
    {
        var normal = new Proje { ProjeNo = "PA-NORMAL", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal };
        var kaynakSaha = new Proje { ProjeNo = "PA-SAHA-A", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Saha };
        var hedefSaha = new Proje { ProjeNo = "PA-SAHA-B", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Saha };
        var kok = new CekiSatiri { Ceki = new Ceki { Proje = normal }, BarkodNo = "B-1", Aciklama = "Ürün", IstenenAdet = 3 };
        var baslik = new SahaAktarim { SahaProje = hedefSaha, KaynakProje = normal, KaynakSahaProje = kaynakSaha, IslemAnahtari = Guid.NewGuid() };
        var iz = new SahaTasimaKalemi
        {
            SahaAktarim = baslik,
            KaynakCekiSatiri = kok,
            KaynakSahaProje = kaynakSaha,
            KaynakSahaProjeNo = kaynakSaha.ProjeNo,
            KaynakSahaSandikNo = "1",
            HedefSahaProje = hedefSaha,
            HedefSahaProjeNo = hedefSaha.ProjeNo,
            HedefSahaSandikNo = "3",
            Miktar = 3
        };
        db.SahaTasimaKalemleri.Add(iz);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return iz.Id;
    }

    internal static async Task CalistirAsync(AppDbContext db, string betik)
    {
        var metin = await File.ReadAllTextAsync(Betik(betik));
        try
        {
            // Betik psql'deki gibi olduğu gibi gönderilir: ExecuteSqlRaw metni biçimlendirdiği için JSON'daki süslü
            // parantezler (31 numaralı betiğin kural parametreleri) bozulurdu.
            await db.Database.OpenConnectionAsync();
            await using var komut = db.Database.GetDbConnection().CreateCommand();
            komut.CommandText = metin;
            await komut.ExecuteNonQueryAsync();
        }
        catch (PostgresException hata)
        {
            throw new Xunit.Sdk.XunitException($"{betik}: {hata.MessageText}");
        }
        db.ChangeTracker.Clear();
    }

    internal static string Betik(string ad)
    {
        var dizin = new DirectoryInfo(AppContext.BaseDirectory);
        while (dizin != null && !File.Exists(Path.Combine(dizin.FullName, "scripts", "database", ad)))
            dizin = dizin.Parent;
        Assert.NotNull(dizin);
        return Path.Combine(dizin.FullName, "scripts", "database", ad);
    }

    /// <summary>Betik adı → durum (uygulanmış / UYGULANMAMIŞ / tespit edilemez).</summary>
    private static async Task<Dictionary<string, string>> BetikDurumuAsync(AppDbContext db)
    {
        await using var komut = db.Database.GetDbConnection().CreateCommand();
        komut.CommandText = await File.ReadAllTextAsync(Betik(Path.Combine("kontrol", "Betik_Durumu.sql")));
        await using var okuyucu = await komut.ExecuteReaderAsync();
        var sonuc = new Dictionary<string, string>();
        while (await okuyucu.ReadAsync())
            sonuc.Add(okuyucu.GetString(1), okuyucu.GetString(2));
        return sonuc;
    }

    private static async Task<(int Sayac, DateTime? Kilit)> GirisKilidiAsync(AppDbContext db, int kullaniciId)
    {
        var kullanici = await db.Kullanicilar.AsNoTracking().SingleAsync(k => k.Id == kullaniciId);
        return (kullanici.BasarisizGirisSayisi, kullanici.GirisKilitBitisTarihi);
    }

    /// <summary>
    /// Şema (kayıt tablosu hariç). "BetikKayitlari" EF modelinde yoktur: uygulama okumaz, betiklerin kendisi kurar ve yazar
    /// (scripts/database/README.md, "Betik kaydı").
    /// </summary>
    private static async Task<List<string>> SemaAsync(AppDbContext db) =>
        (await db.Database.SqlQueryRaw<string>(SemaSorgusu).ToListAsync())
        .Where(x => !x.Contains("BetikKayitlari", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal).ToList();

    /// <summary>Betik adı → ilk uygulama zamanı ("BetikKayitlari").</summary>
    private static async Task<Dictionary<string, DateTime>> BetikKayitlariAsync(AppDbContext db)
    {
        await using var komut = db.Database.GetDbConnection().CreateCommand();
        komut.CommandText = "SELECT \"BetikAdi\", \"UygulamaTarihi\" FROM \"BetikKayitlari\" ORDER BY \"BetikAdi\"";
        await using var okuyucu = await komut.ExecuteReaderAsync();
        var sonuc = new Dictionary<string, DateTime>();
        while (await okuyucu.ReadAsync())
            sonuc.Add(okuyucu.GetString(0), okuyucu.GetDateTime(1));
        return sonuc;
    }

    /// <summary>Betik adı → durum sorgusunun kaynak sütunu (kayıt / iz / -).</summary>
    private static async Task<Dictionary<string, string>> BetikKaynagiAsync(AppDbContext db)
    {
        await using var komut = db.Database.GetDbConnection().CreateCommand();
        komut.CommandText = await File.ReadAllTextAsync(Betik(Path.Combine("kontrol", "Betik_Durumu.sql")));
        await using var okuyucu = await komut.ExecuteReaderAsync();
        var sonuc = new Dictionary<string, string>();
        while (await okuyucu.ReadAsync())
            sonuc.Add(okuyucu.GetString(1), okuyucu.GetString(3));
        return sonuc;
    }
}
